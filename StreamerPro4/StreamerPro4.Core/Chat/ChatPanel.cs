namespace StreamerPro4.Core;

/// <summary>
/// «Chat en vivo»: como un título, es una fuente de imagen sin archivo y con su ajuste. Una versión vieja de la app que abra la
/// escena no enseña nada ahí, pero no pierde la fuente.
/// </summary>
public static class ChatPanel
{
    public const string Key = "chat", Twitch = "chat_twitch", Corillo = "chat_corillo", Words = "chat_palabras";
    /// <summary>El cuadro, en puntos de un lienzo de 1920x1080.</summary>
    public const int Width = 650, Height = 810;
    public const int MaxWords = 2000;

    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Image && c.Settings.ContainsKey(Key);

    static string Get(SourceConfig c, string key) => c.Settings.TryGetValue(key, out var v) ? v : "";
    /// <summary>El canal de Twitch, ya limpio; vacío = no se usa.</summary>
    public static string TwitchOf(SourceConfig c) => TwitchIrc.Channel(Get(c, Twitch)) ?? "";
    public static string CorilloOf(SourceConfig c) => CorilloChannel(Get(c, Corillo)) ?? "";
    public static string WordsOf(SourceConfig c) => Get(c, Words);
    public static ChatFilter FilterOf(SourceConfig c) => FilterOf(new[] { WordsOf(c) });
    public static ChatFilter FilterOf(IEnumerable<string> lists) => new(lists.SelectMany(w => w.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));

    /// <summary>Acepta «marcos», «@Marcos», «corillo.live/marcos/» o el enlace completo. Null si no es un canal.
    /// La clave de transmitir («marcos?secret=…») nunca se guarda aquí.</summary>
    public static string? CorilloChannel(string? typed)
    {
        var s = (typed ?? "").Trim().ToLowerInvariant();
        int at = s.IndexOf("corillo.live/", StringComparison.Ordinal);
        if (at >= 0) s = s[(at + "corillo.live/".Length)..];
        s = s.Split('?', '#')[0].Trim('/').TrimStart('@');
        return CorilloReader.IsChannel(s) ? s : null;
    }

    public static void Set(SourceConfig c, string twitch, string corillo, string words)
    {
        c.Settings[Key] = "1";
        c.Settings[Twitch] = TwitchIrc.Channel(twitch) ?? "";
        c.Settings[Corillo] = CorilloChannel(corillo) ?? "";
        c.Settings[Words] = words.Length > MaxWords ? words[..MaxWords] : words;
    }

    public static void Copy(SourceConfig from, SourceConfig to) => Set(to, TwitchOf(from), CorilloOf(from), WordsOf(from));

    /// <summary>El sitio con que entra: a la izquierda, con aire alrededor.</summary>
    public static SourceTransform Spot() => new() { X = 70 / 1920.0, Y = 80 / 1080.0, W = Width / 1920.0, H = Height / 1080.0 };
}

/// <summary>«Barra de datos»: hasta tres datos (rótulo y valor) en una tarjeta a lo ancho. Se guarda igual que el chat.</summary>
public static class InfoBar
{
    public const string Key = "barra";
    public const int Width = 1780, Height = 114, Items = 3, MaxLabel = 28, MaxValue = 40;

    public static bool Is(SourceConfig c) => c.Kind == SourceKind.Image && c.Settings.ContainsKey(Key);
    static string Get(SourceConfig c, string key) => c.Settings.TryGetValue(key, out var v) ? v : "";
    public static (string Label, string Value)[] Of(SourceConfig c) =>
        Enumerable.Range(1, Items).Select(i => (Get(c, $"barra_r{i}"), Get(c, $"barra_v{i}"))).ToArray();

    public static void Set(SourceConfig c, IReadOnlyList<(string Label, string Value)> items)
    {
        c.Settings[Key] = "1";
        for (int i = 1; i <= Items; i++)
        {
            var (l, v) = i <= items.Count ? items[i - 1] : ("", "");
            c.Settings[$"barra_r{i}"] = Cut(l, MaxLabel);
            c.Settings[$"barra_v{i}"] = Cut(v, MaxValue);
        }
    }

    static string Cut(string s, int max)
    {
        s = string.Join(' ', ChatFilter.Clean(s).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var si = new System.Globalization.StringInfo(s);
        return si.LengthInTextElements <= max ? s : si.SubstringByTextElements(0, max).TrimEnd();
    }

    public static void Copy(SourceConfig from, SourceConfig to) => Set(to, Of(from));
    public static SourceTransform Spot() => new() { X = 70 / 1920.0, Y = 920 / 1080.0, W = Width / 1920.0, H = Height / 1080.0 };
}

/// <summary>Acomoda las tarjetas del chat: la más nueva abajo, las demás suben con suavidad. Sin nada de dibujo, para probarlo.</summary>
public sealed class ChatStack
{
    public sealed class Slot { public required object Card; public double H, Y, Alpha; internal double Target; internal bool Keep; }
    readonly List<Slot> _slots = new(), _order = new();
    public IReadOnlyList<Slot> Slots => _slots;
    /// <summary>¿Queda algo moviéndose?</summary>
    public bool Moving { get; private set; }

    /// <param name="cards">De la más vieja a la más nueva, con su alto.</param>
    /// <param name="still">Sin animación: todo a su sitio (la primera vez que se ve).</param>
    public void Step(IReadOnlyList<(object Card, double H)> cards, double area, double dt, bool still = false)
    {
        foreach (var s in _slots) s.Keep = false;
        var order = _order;
        order.Clear();
        foreach (var (card, h) in cards)
        {
            Slot? s = null;
            foreach (var x in _slots) if (ReferenceEquals(x.Card, card)) { s = x; break; }
            if (s == null) _slots.Add(s = new Slot { Card = card, Y = double.NaN });
            (s.H, s.Keep) = (h, true);
            order.Add(s);
        }
        _slots.RemoveAll(s => !s.Keep);   // lo borrado se va en el acto, sin despedida: puede ser algo feo
        double y = area, k = still ? 1 : 1 - Math.Exp(-Math.Clamp(dt, 0, .25) * 11);
        for (int i = order.Count - 1; i >= 0; i--) order[i].Target = y -= order[i].H;
        Moving = false;
        double below = area;
        foreach (var s in order)
        {
            if (double.IsNaN(s.Y)) { s.Y = still ? s.Target : Math.Max(below, s.Target); s.Alpha = still ? 1 : 0; }
            s.Y += (s.Target - s.Y) * k;
            s.Alpha += (1 - s.Alpha) * k;
            if (Math.Abs(s.Target - s.Y) < .25) s.Y = s.Target; else Moving = true;
            if (s.Alpha > .996) s.Alpha = 1; else Moving = true;
            below = s.Y + s.H;
        }
    }
}
