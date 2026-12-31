using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamerPro4.Core;

/// <summary>Decide qué mensajes pueden salir al aire. Lo dudoso se esconde: es una pantalla pública.</summary>
public sealed partial class ChatFilter
{
    static readonly HashSet<string> Bots = new(StringComparer.OrdinalIgnoreCase)
        { "nightbot", "streamelements", "streamlabs", "moobot", "fossabot", "wizebot", "sery_bot", "soundalerts" };

    readonly HashSet<string> _words;
    public bool HideLinks { get; init; } = true;
    public bool HideCommands { get; init; } = true;
    public bool HideBots { get; init; } = true;

    public ChatFilter(IEnumerable<string>? words = null) =>
        _words = (words ?? []).Select(Fold).Where(w => w.Length > 0).ToHashSet();

    public bool Allows(ChatMessage m)
    {
        var text = Visible(m.Text);
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (HideBots && (m.Bot || Bots.Contains(Visible(m.User)))) return false;
        if (HideCommands && text.AsSpan().TrimStart()[0] == '!') return false;
        if (HideLinks && Links.IsMatch(text)) return false;
        return _words.Count == 0 || !(HasWord(text) || HasWord(Visible(m.User)));
    }

    bool HasWord(string text)
    {
        foreach (var piece in Splitter().Split(text))
        {
            if (piece.Length == 0) continue;
            if (_words.Contains(Fold(piece))) return true;
            // «palabra!!»: ese signo del final no es una «i».
            int from = 0, to = piece.Length;
            while (from < to && !char.IsLetterOrDigit(piece[from])) from++;
            while (to > from && !char.IsLetterOrDigit(piece[to - 1])) to--;
            if (to - from is > 0 and var n && n < piece.Length && _words.Contains(Fold(piece.Substring(from, n)))) return true;
        }
        return false;
    }

    /// <summary>«P4LÁBRAAA» y «palabra» quedan iguales: sin acentos, números por letras y sin letras repetidas.</summary>
    public static string Fold(string word)
    {
        var sb = new StringBuilder(word.Length);
        foreach (var c in word.Normalize(NormalizationForm.FormKD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var l = char.ToLowerInvariant(c) switch
            {
                '0' => 'o', '1' or '!' => 'i', '3' => 'e', '4' or '@' => 'a', '5' or '$' => 's', '7' => 't', var x => x
            };
            if (char.IsLetterOrDigit(l) && (sb.Length == 0 || sb[^1] != l)) sb.Append(l);
        }
        return sb.ToString();
    }

    /// <summary>Lo que se ve, sin caracteres invisibles: es lo que se compara con las palabras y los enlaces.</summary>
    static string Visible(string text)
    {
        if (IsPlain(text)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
            if (r.Value != 0xFFFD && r.Value != 0x200D && !Unseen(r)) sb.Append(r.ToString());
        return sb.ToString();
    }

    /// <summary>Quita lo que rompe la pantalla: controles, invisibles, texto al revés y montones de acentos encima. Cambia cada
    /// carácter malo por un espacio para conservar las posiciones de las caritas.</summary>
    public static string Clean(string text)
    {
        if (IsPlain(text)) return text;
        var sb = new StringBuilder(text.Length);
        int marks = 0;
        for (int i = 0; i < text.Length;)
        {
            bool whole = Rune.TryGetRuneAt(text, i, out var r);
            int size = whole ? r.Utf16SequenceLength : 1;
            var cat = whole ? Rune.GetUnicodeCategory(r) : UnicodeCategory.Surrogate;
            marks = cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark ? marks + 1 : 0;
            // Lo invisible que sí hace falta: la unión y las banderas de los emojis (200D, E0020–E007F).
            bool bad = !whole || marks > 2 || (Unseen(r) && r.Value is not (0x200D or (>= 0xE0020 and <= 0xE007F)));
            if (bad) sb.Append(' ', size); else sb.Append(text, i, size);
            i += size;
        }
        return sb.ToString();
    }

    /// <summary>Ocupa un lugar en el texto pero no se ve. Un solo criterio para el filtro y para la pantalla.</summary>
    static bool Unseen(Rune r) => r.Value is 0x34F or 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800 or (>= 0xE0000 and <= 0xE0FFF)
        || Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    static bool IsPlain(string text) => !text.AsSpan().ContainsAnyExceptInRange(' ', '~');

    [GeneratedRegex(@"[\s.,;:¡¿?""'()\[\]{}<>/\\|*_~\-]+")] private static partial Regex Splitter();
    static readonly Regex Links = new(@"https?://|www\.|\b[a-z0-9-]+\.(com|net|org|tv|gg|live|io|co|me|ly|xyz|link|shop|ru|app|info|online|site|store|to|cc)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
}
