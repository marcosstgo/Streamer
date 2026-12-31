namespace StreamerPro4.Core;

/// <summary>Los últimos mensajes que se pueden ver. Tamaño fijo: un chat loco no hace crecer la memoria.
/// Lo escriben los lectores y lo lee quien dibuja; «Version» dice si hay algo nuevo sin copiar la lista.</summary>
public sealed class ChatFeed(ChatFilter filter, int capacity = 30)
{
    volatile ChatFilter _filter = filter;
    readonly object _lock = new();
    readonly LinkedList<ChatMessage> _items = new();
    long _version;

    public long Version => Interlocked.Read(ref _version);
    public int Hidden { get; private set; }

    public bool Add(ChatMessage m)
    {
        // Primero se decide con el texto tal como llegó y después se limpia: así un carácter invisible no parte una palabra.
        var filter = _filter;
        var raw = m;
        bool ok = filter.Allows(m);
        if (ok)
        {
            m = m with { User = ChatFilter.Clean(m.User), Text = ChatFilter.Clean(m.Text) };
            ok = !string.IsNullOrWhiteSpace(m.Text) && !string.IsNullOrWhiteSpace(m.User);
        }
        lock (_lock)
        {
            if (!ReferenceEquals(filter, _filter)) ok = ok && _filter.Allows(raw); // cambiaron las palabras mientras tanto
            if (!ok) { Hidden++; return false; }
            // Al reconectar, Corillo repite los últimos mensajes.
            if (m.Id.Length > 0 && _items.Any(x => x.Id == m.Id && x.Platform == m.Platform)) return false;
            _items.AddLast(m);
            if (_items.Count > capacity) _items.RemoveFirst();
            Interlocked.Increment(ref _version);
            return true;
        }
    }

    /// <summary>Otras palabras escondidas: también se quita lo que ya estaba.</summary>
    public void Use(ChatFilter filter) { lock (_lock) { _filter = filter; Remove(m => !filter.Allows(m)); } }

    public void Delete(string platform, string id) => Remove(m => m.Platform == platform && m.Id == id);
    public void DeleteUser(string platform, string userId) => Remove(m => m.Platform == platform && m.UserId == userId);
    public void Clear(string platform) => Remove(m => m.Platform == platform);

    void Remove(Func<ChatMessage, bool> which)
    {
        lock (_lock)
        {
            bool any = false;
            for (var n = _items.First; n != null;)
            {
                var next = n.Next;
                if (which(n.Value)) { _items.Remove(n); any = true; }
                n = next;
            }
            if (any) Interlocked.Increment(ref _version);
        }
    }

    public IReadOnlyList<ChatMessage> Snapshot() { lock (_lock) return _items.ToArray(); }
}
