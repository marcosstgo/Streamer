using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>El chat en pantalla, sin conectarse a nadie: la ventana, los mensajes que entran y suben, los borrados, un chat muy
    /// movido, quieto y escondido sin gastar, dos escenas con el mismo chat y la portada lista.</summary>
    async Task CheckChat()
    {
        var r = new Dictionary<string, object>();
        _result["chat"] = r;
        var eng = _vm.Engine!;
        SceneVM? cover = null;
        var first = _vm.SelectedScene!;
        async Task<bool> Until(Func<bool> ok, int ms = 6000) { for (int i = 0; i < ms / 50; i++) { if (ok()) return true; await Task.Delay(50); } return ok(); }
        void Shot(string file) { var s = CanvasShot.Grab(eng); s?.Save(Path.Combine(_o.OutDir, file)); }
        try
        {
            var w = _window.OpenPanelWindow(PanelMode.Cover, null, modal: false)!;
            await Task.Delay(300);
            if (w.BotonAceptar.IsEnabled && w.Corillo.Text == "") _failures.Add("chat: deja aceptar sin ningún canal");
            w.Twitch.Text = "no vale"; await Task.Delay(500);
            if (w.BotonAceptar.IsEnabled) _failures.Add("chat: acepta un canal mal escrito");
            w.Twitch.Text = "https://twitch.tv/Prueba_1"; w.Corillo.Text = "prueba"; w.Palabras.Text = "feo";
            var values = ((System.Windows.Controls.StackPanel)w.Datos).Children.OfType<System.Windows.Controls.Grid>().Select(g => (System.Windows.Controls.TextBox)g.Children[1]).ToArray();
            (values[0].Text, values[1].Text, values[2].Text) = ("Fortnite", "@prueba", "corillo.live");
            await Task.Delay(600);
            Draw((System.Windows.FrameworkElement)w.Content, "98-ventana-portada.png");
            int scenes = _vm.Scenes.Count;
            w.Accept();
            await Task.Delay(300);
            if (_vm.Scenes.Count != scenes + 1) { _failures.Add("chat: la portada no se creó"); return; }
            cover = _vm.Scenes[^1];
            if (_vm.SelectedScene != cover) _vm.SelectedScene = cover;
            var chat = cover.Sources.First(s => ChatPanel.Is(s.Config));
            if (cover.Sources.Any(s => s.Obs == null)) _failures.Add("chat: falta una fuente en la portada");
            var feed = ChatHub.FeedOf(chat.Config);
            if (feed == null) { _failures.Add("chat: no quedó conectado"); return; }
            int n = 0;
            ChatMessage M(string text, string user = "dani", string platform = "twitch", string color = "") => new(platform, "p" + n++, user, user, text, color, DateTime.UtcNow, []);
            await Task.Delay(2500);
            Shot("98-portada-vacia.png");

            feed.Add(M("¡Llegué temprano hoy! 🔥🔥"));
            feed.Add(M("Mañana, ¿a qué hora? ñandú 🇵🇷 👨‍👩‍👧 ❤️", "luna_pr", "corillo", "#0000FF"));
            feed.Add(M("esto es feo", "malo"));
            feed.Add(M(new string('j', 200), "elprimo"));
            feed.Add(M(string.Join(' ', Enumerable.Repeat("una frase larguísima para tres líneas", 7)), "sofi", "corillo"));
            PanelArtwork Art() => ObsPanelArt(chat.Config);
            if (!await Until(() => Art().Cards.Count == 4)) _failures.Add($"chat: se esperaban 4 mensajes y hay {Art().Cards.Count}");
            await Task.Delay(1200);
            Shot("98-portada-chat.png");
            r["pintar_ms"] = Math.Round(ChatHub.LastPaintMs, 2);

            // En los dos lienzos a la vez.
            if (_window.SelectFormat(OutputFormat.Both))
            {
                await Task.Delay(1500);
                if (_vm.VerticalObsCanvas is { } vc) CanvasShot.Grab(vc)?.Save(Path.Combine(_o.OutDir, "98-portada-vertical.png"));
                _window.SelectFormat(OutputFormat.Horizontal);
                await Task.Delay(1000);
            }

            // Quieto: ni se dibuja ni se sube nada.
            int r0 = ObsPanel.Renders, u0 = ObsPanel.Uploads; await Task.Delay(1500);
            r["quieto_dibujos"] = ObsPanel.Renders - r0;
            if (ObsPanel.Renders != r0 || ObsPanel.Uploads != u0) _failures.Add($"chat: quieto sigue gastando ({ObsPanel.Renders - r0} dibujos)");

            // Borrado por el moderador.
            var bad = M("bórrame", "troll"); feed.Add(bad);
            await Until(() => Art().Cards.Count == 5);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var ring = Art().Cards[^1]; int before = ObsPanel.Renders;
            feed.Delete(bad.Platform, bad.Id);
            if (!await Until(() => Art().Cards.Count == 4, 1500)) _failures.Add("chat: un mensaje borrado sigue en pantalla");
            if (Art().Cards.Contains(ring)) _failures.Add("chat: se quitó otro mensaje en vez del borrado");
            if (!await Until(() => ObsPanel.Renders > before, 500)) _failures.Add("chat: no se volvió a dibujar al borrar");
            r["borrado_ms"] = clock.ElapsedMilliseconds;

            // Un chat loco: 40 por segundo durante 4 s.
            r0 = ObsPanel.Renders; u0 = ObsPanel.Uploads;
            var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for (int i = 0; i < 160; i++) { feed.Add(M($"mensaje {i} del chat con más ganas 🎉", "persona" + i % 9, i % 2 == 0 ? "twitch" : "corillo")); await Task.Delay(25); }
            r["loco_tarjetas"] = ObsPanel.Uploads - u0;
            r["loco_dibujos"] = ObsPanel.Renders - r0;
            r["loco_cpu_ms"] = Math.Round((System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds);
            Shot("98-portada-loco.png");
            if (Art().Cards.Count is 0 or > 9) _failures.Add($"chat: con el chat loco quedaron {Art().Cards.Count} tarjetas");

            // En otra escena no se pinta; al volver sale lo último.
            _vm.SelectedScene = first; await Task.Delay(2500);
            u0 = ObsPanel.Uploads; r0 = ObsPanel.Renders;
            for (int i = 0; i < 20; i++) feed.Add(M("mientras no se ve " + i));
            await Task.Delay(1000);
            if (ObsPanel.Uploads != u0 || ObsPanel.Renders != r0) _failures.Add("chat: gasta aunque no se ve");
            var hidden = Art();
            _vm.SelectedScene = cover;
            if (!await Until(() => !ReferenceEquals(Art(), hidden))) _failures.Add("chat: al volver a la escena no se puso al día");

            // El mismo chat en otra escena es una sola conexión; al quitarlos se suelta.
            var twin = new SourceConfig { Kind = SourceKind.Image, Name = "gemelo", Transform = ChatPanel.Spot() };
            ChatPanel.Copy(chat.Config, twin);
            _vm.AddSource(twin, first);
            if (ChatHub.Count != 1) _failures.Add($"chat: dos iguales abren {ChatHub.Count} conexiones");
            // Otra palabra escondida: los mensajes siguen ahí.
            var other = new SourceConfig { Kind = SourceKind.Image };
            ChatPanel.Set(other, "prueba_1", "prueba", "feo, nada");
            _vm.UpdatePanel(chat, other);
            if (ChatHub.FeedOf(chat.Config)?.Snapshot().Count is null or 0) _failures.Add("chat: cambiar las palabras borró los mensajes");
            _vm.RemoveScene(cover); cover = null;
            _vm.SelectedScene = first;
            var left = ChatHub.FeedOf(twin);
            if (left?.Add(M("nada de esto")) != true) _failures.Add("chat: al quitar una fuente sus palabras escondidas siguieron activas");
            if (left?.Add(M("esto es feo")) != false) _failures.Add("chat: la que se queda perdió sus palabras escondidas");
            if (first.Sources.FirstOrDefault(s => s.Config.Id == twin.Id) is { } t) _vm.RemoveSource(t);
            if (!await Until(() => ChatHub.Count == 0, 9000)) _failures.Add($"chat: quedaron {ChatHub.Count} conexiones al quitarlo");
            // A mano, con internet: SP4_CHAT_CANAL=canal (Twitch) o SP4_CHAT_CORILLO=canal enseña el chat de verdad, con sus caritas.
            string real = Environment.GetEnvironmentVariable("SP4_CHAT_CANAL") ?? "", corillo = Environment.GetEnvironmentVariable("SP4_CHAT_CORILLO") ?? "";
            if (real + corillo != "")
            {
                ChatHub.Offline = false;
                var live = new SourceConfig { Kind = SourceKind.Image, Name = "real", Transform = ChatPanel.Spot() };
                ChatPanel.Set(live, real, corillo, "");
                _vm.AddSource(live, first);
                await Task.Delay(2000);
                ChatHub.FeedOf(live)?.Add(new("twitch", "carita", "1", "caritas", "Kappa hola PogChamp nada noexiste", "", DateTime.UtcNow, [new("25", 0, 5), new("305954156", 11, 8), new("no-existe-esta", 25, 8)]));
                await Task.Delay(1500); Shot("98-real-caritas.png");
                for (int i = 1; i <= 3; i++) { await Task.Delay(6000); Shot($"98-real-{i}.png"); }
                r["real_escondidos"] = ChatHub.FeedOf(live)?.Hidden ?? -1;
                r["real_mensajes"] = ChatHub.FeedOf(live)?.Snapshot().Count ?? -1;
                if (first.Sources.FirstOrDefault(s => s.Config.Id == live.Id) is { } l) _vm.RemoveSource(l);
            }
            if (ObsPanel.Failed) _failures.Add("chat: la tarjeta de video rechazó un dibujo");
            r["vivos_al_final"] = ObsPanel.Count;
        }
        catch (Exception ex) { _failures.Add("chat: " + ex); }
        finally { if (cover != null) _vm.RemoveScene(cover); }
    }

    static PanelArtwork ObsPanelArt(SourceConfig c) => ChatHub.ArtOf(c) ?? throw new InvalidOperationException("no hay chat");
}
