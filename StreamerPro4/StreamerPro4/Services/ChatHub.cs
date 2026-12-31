using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

/// <summary>
/// Los chats que están puestos en alguna escena: se conecta al crear la fuente, pinta los mensajes nuevos mientras se ve y suelta
/// todo al quitarla. Los lectores escriben en su lista; un solo hilo, de prioridad baja, pinta para todos.
/// </summary>
public static class ChatHub
{
    /// <summary>Lo que se guarda pintado: más de lo que cabe a la vista.</summary>
    const int Shown = 9;
    /// <summary>Mensajes nuevos por vuelta (cada 250 ms): en un chat loco se enseñan los últimos, a un paso que se puede leer.</summary>
    const int NewPerTurn = 2;

    /// <summary>Pruebas: no conectar a ningún sitio.</summary>
    public static bool Offline { get; set; }
    /// <summary>Un canal no se encontró o volvió (plataforma, canal, estado). Sale de otro hilo.</summary>
    public static event Action<string, string, ChatState>? Changed;

    static readonly object Lock = new();
    static readonly Dictionary<string, Room> Rooms = new();
    static readonly Lazy<Dispatcher> Painter = new(MakePainter);

    public static int Count { get { lock (Lock) return Rooms.Count; } }
    public static double LastPaintMs { get; private set; }

    static Dispatcher MakePainter()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "mensajes del chat", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    }

    /// <summary>Lo que se pide: dos fuentes con los mismos canales son el mismo chat, con una sola conexión. Las palabras
    /// escondidas de las dos se suman.</summary>
    static string KeyOf(SourceConfig c) => $"chat|{ChatPanel.TwitchOf(c)}|{ChatPanel.CorilloOf(c)}";

    /// <summary>Los ajustes de libobs de un chat nuevo o que cambió.</summary>
    public static ObsSettings Settings(SourceConfig c)
    {
        lock (Lock)
        {
            string key = KeyOf(c);
            foreach (var other in Rooms.Values) if (other.Key != key) other.Forget(c.Id); // cambió de canal
            if (!Rooms.TryGetValue(key, out var room))
            {
                Rooms[key] = room = new Room(key, ChatPanel.TwitchOf(c), ChatPanel.CorilloOf(c));
                room.Hide(c);
                room.Start();
            }
            else room.Hide(c);
            room.Asked = Environment.TickCount64;
            return ObsPanel.Settings(key, room.Art);
        }
    }

    /// <summary>Se quitó esa fuente: sus palabras escondidas se van con ella, aunque otra siga con el mismo chat.</summary>
    public static void Forget(string sourceId) { lock (Lock) foreach (var r in Rooms.Values) r.Forget(sourceId); }

    public static void StopAll()
    {
        lock (Lock)
        {
            foreach (var r in Rooms.Values) r.Stop();
            Rooms.Clear();
        }
        if (Painter.IsValueCreated) Painter.Value.BeginInvokeShutdown(DispatcherPriority.Send);
    }

    public static PanelArtwork? ArtOf(SourceConfig c) { lock (Lock) return Rooms.GetValueOrDefault(KeyOf(c))?.Art; }
    /// <summary>Pruebas: la lista de ese chat, para escribirle mensajes.</summary>
    public static ChatFeed? FeedOf(SourceConfig c) { lock (Lock) return Rooms.GetValueOrDefault(KeyOf(c))?.Feed; }

    sealed class Room(string key, string twitch, string corillo)
    {
        public readonly string Key = key, Twitch = twitch, Corillo = corillo;
        public readonly ChatFeed Feed = new(new ChatFilter());
        readonly Dictionary<string, string> _words = new(); // por fuente; bajo el candado
        public PanelArtwork Art = null!;
        /// <summary>La última vez que se pidió o que alguna fuente lo usaba.</summary>
        public long Asked;
        readonly CancellationTokenSource _stop = new();
        volatile bool _stopped;
        // Solo los toca la vuelta que pinta.
        readonly Dictionary<ChatMessage, (PanelCard Card, bool Waiting)> _cards = new(ReferenceEqualityComparer.Instance);
        long _painted = -1;
        int _images = -1;
        bool _wasSeen;

        public void Hide(SourceConfig c)
        {
            string words = ChatPanel.WordsOf(c);
            if (_words.GetValueOrDefault(c.Id, "") == words) return;
            _words[c.Id] = words;
            Feed.Use(ChatPanel.FilterOf(_words.Values));
        }

        public void Forget(string id) { if (_words.Remove(id)) Feed.Use(ChatPanel.FilterOf(_words.Values)); }

        // Desde la interfaz: se pinta aquí mismo, sin esperar por el hilo de los mensajes.
        public void Start()
        {
            double density = TitleArt.CanvasDensity;
            Art = new PanelArtwork(ChatPanel.Width, ChatPanel.Height, density, MakeBack(true, density), Array.Empty<PanelCard>(), PanelArt.Area);
            if (!Offline) Connect(_stop.Token);
            _ = Task.Run(() => LoopAsync(_stop.Token));
        }

        PanelCard Back(bool empty, double density) => Painter.Value.Invoke(() => MakeBack(empty, density));
        PanelCard MakeBack(bool empty, double density) =>
            PanelArt.ChatBack(Twitch != "", Corillo != "", L.T("s.chat.cabeza"), empty ? L.T("s.chat.vacio") : null, density);

        void Connect(CancellationToken ct)
        {
            if (Twitch != "")
            {
                var r = new TwitchReader(Twitch, Feed);
                r.StateChanged += s => Tell("Twitch", Twitch, s, ct);
                _ = Guard(r.RunAsync(ct));
            }
            if (Corillo != "")
            {
                var r = new CorilloReader(Corillo, Feed);
                r.StateChanged += s => Tell("Corillo", Corillo, s, ct);
                _ = Guard(r.RunAsync(ct));
            }
        }

        static async Task Guard(Task run)
        {
            try { await run.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppLog.Warn($"[chat] el lector se detuvo: {ex.GetType().Name}: {ex.Message}"); }
        }

        static void Tell(string platform, string channel, ChatState s, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return;
            AppLog.Info($"[chat] {platform}: {s}");
            Changed?.Invoke(platform, channel, s);
        }

        /// <summary>Unos segundos sin ninguna fuente que lo use: se cierra la conexión.</summary>
        bool Unused()
        {
            if (ObsPanel.Has(key)) { Volatile.Write(ref Asked, Environment.TickCount64); return false; }
            lock (Lock)
            {
                if (Environment.TickCount64 - Asked < 4000 || ObsPanel.Has(key)) return false;
                if (Rooms.GetValueOrDefault(key) == this) Rooms.Remove(key);
                Stop();
                return true;
            }
        }

        async Task LoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                if (Unused()) return;
                try { Turn(); }
                catch (Exception ex) when (!_stopped) { AppLog.Warn($"[chat] no se pudo pintar: {ex.GetType().Name}: {ex.Message}"); try { await Task.Delay(5000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; } }
                catch { return; }
                try { await Task.Delay(250, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            }
        }

        /// <summary>Lo borrado se quita siempre y en el acto; lo nuevo se pinta solo si el chat se está viendo.</summary>
        void Turn()
        {
            long version = Feed.Version;
            int images = ChatImages.Version;
            bool seen = ObsPanel.Seen(key), back = seen && !_wasSeen;
            double density = TitleArt.CanvasDensity;
            _wasSeen = seen;
            if (version == _painted && (images == _images || !_cards.Values.Any(c => c.Waiting)) && Art.Density == density) return;
            var now = Feed.Snapshot();
            var alive = new HashSet<ChatMessage>(now, ReferenceEqualityComparer.Instance);
            bool changed = false;
            foreach (var gone in _cards.Keys.Where(m => !alive.Contains(m)).ToArray()) { _cards.Remove(gone); changed = true; }
            if (Art.Density != density) { _cards.Clear(); changed = true; } // otro tamaño de lienzo: se pinta todo de nuevo
            bool more = false;
            if (seen)
            {
                var last = now.Skip(Math.Max(0, now.Count - Shown)).ToArray();
                // Lo que se saltó en una ráfaga no vuelve: entraría en medio de lo que ya se lee.
                var fresh = last.Skip(Array.FindLastIndex(last, _cards.ContainsKey) + 1).ToArray();
                // Un lote grande de golpe (recién conectado, o la escena acaba de salir) entra completo; un chat corriendo, de a poco.
                int take = _cards.Count == 0 || back ? fresh.Length : NewPerTurn;
                var paint = fresh.Skip(Math.Max(0, fresh.Length - take)).Concat(_cards.Where(c => c.Value.Waiting && images != _images).Select(c => c.Key)).ToArray();
                if (paint.Length > 0)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    Painter.Value.Invoke(() =>
                    {
                        foreach (var m in paint)
                        {
                            bool waiting = false;
                            var card = PanelArt.Message(m, density, e => { var got = ChatImages.Get(e); waiting |= got.Image == null && !got.Failed; return got; });
                            _cards[m] = (card, waiting);
                        }
                    });
                    LastPaintMs = clock.Elapsed.TotalMilliseconds / paint.Length;
                    changed = true;
                }
            }
            else more = version != _painted; // al volver a verse se pinta lo que falte
            var order = now.Where(_cards.ContainsKey).ToArray();
            foreach (var old in order.Take(Math.Max(0, order.Length - Shown))) _cards.Remove(old);
            var cards = order.Skip(Math.Max(0, order.Length - Shown)).Select(m => _cards[m].Card).ToArray();
            bool empty = cards.Length == 0, wasEmpty = Art.Cards.Count == 0;
            if (changed)
            {
                bool other = empty != wasEmpty || Art.Density != density;
                var art = new PanelArtwork(ChatPanel.Width, ChatPanel.Height, density, other ? Back(empty, density) : Art.Back, cards, PanelArt.Area);
                lock (Lock)
                {
                    if (_stopped) return;
                    Art = art;
                    ObsPanel.Show(key, art);
                }
            }
            if (!more) (_painted, _images) = (version, images);
        }

        public void Stop()
        {
            _stopped = true;
            _stop.Cancel();
        }
    }
}

/// <summary>Las caritas de Twitch: se bajan una vez de su servidor de imágenes y se guardan en memoria.</summary>
public static class ChatImages
{
    const int MaxPending = 40, MaxKept = 300, MaxBytes = 400 * 1024, MaxSide = 512;
    static readonly ConcurrentDictionary<string, (BitmapSource? Image, bool Failed)> Kept = new();
    static readonly SemaphoreSlim Two = new(2);
    static readonly Lazy<HttpClient> Http = new(() => new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MaxBytes });
    static int _version, _pending;
    /// <summary>Cambia cuando llega una (o se sabe que no va a llegar).</summary>
    public static int Version => Volatile.Read(ref _version);

    public static (BitmapSource? Image, bool Failed) Get(string id)
    {
        if (ChatHub.Offline) return Kept.GetValueOrDefault(id, (null, true));
        if (Kept.TryGetValue(id, out var got)) return got;
        // Con internet lenta y un chat lleno de caritas no se hace una fila sin fin: esa sale con su nombre.
        if (Interlocked.Increment(ref _pending) > MaxPending) { Interlocked.Decrement(ref _pending); return (null, true); }
        if (Kept.Count >= MaxKept) Kept.Clear();
        if (Kept.TryAdd(id, (null, false))) _ = Task.Run(() => LoadAsync(id));
        else Interlocked.Decrement(ref _pending);
        return (null, false);
    }

    static async Task LoadAsync(string id)
    {
        (BitmapSource?, bool) done = (null, true);
        await Two.WaitAsync().ConfigureAwait(false);
        try
        {
            var bytes = await Http.Value.GetByteArrayAsync($"https://static-cdn.jtvnw.net/emoticons/v2/{Uri.EscapeDataString(id)}/static/dark/2.0").ConfigureAwait(false);
            done = (Decode(bytes), false);
        }
        catch (Exception) { } // sin internet, o lo que llegó no es una imagen: sale con su nombre
        finally { Two.Release(); Interlocked.Decrement(ref _pending); }
        Kept[id] = done;
        Interlocked.Increment(ref _version);
    }

    internal static BitmapSource Decode(byte[] bytes)
    {
        using var s = new MemoryStream(bytes);
        var frame = BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth is < 1 or > MaxSide || frame.PixelHeight is < 1 or > MaxSide) throw new NotSupportedException();
        // Copia propia: no queda atada al hilo que la leyó.
        var f = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
        var px = new byte[f.PixelWidth * f.PixelHeight * 4];
        f.CopyPixels(px, f.PixelWidth * 4, 0);
        var b = BitmapSource.Create(f.PixelWidth, f.PixelHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, px, f.PixelWidth * 4);
        b.Freeze();
        return b;
    }
}
