using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamerPro4.Chat;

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
        if (string.IsNullOrWhiteSpace(m.Text)) return false;
        if (HideBots && (m.Bot || Bots.Contains(m.User))) return false;
        if (HideCommands && m.Text[0] == '!') return false;
        if (HideLinks && Link().IsMatch(m.Text)) return false;
        return _words.Count == 0 || !(HasWord(m.Text) || HasWord(m.User));
    }

    bool HasWord(string text)
    {
        foreach (var piece in Splitter().Split(text))
            if (piece.Length > 0 && _words.Contains(Fold(piece))) return true;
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

    /// <summary>Quita lo que rompe la pantalla: controles, texto al revés y montones de acentos encima. Conserva las posiciones
    /// de las caritas porque cambia cada carácter malo por un espacio.</summary>
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        int marks = 0;
        foreach (var c in text)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            marks = cat is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark ? marks + 1 : 0;
            bool bad = cat is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u200B' or '\u2060' or '\u034F' or '\u00AD' or '\uFEFF' or '\uDB40' || marks > 2
                || (sb.Length > 0 && c is >= '\uDC00' and <= '\uDFFF' && text[sb.Length - 1] == '\uDB40');   // invisibles que añaden algunos programas de chat
            sb.Append(bad ? ' ' : c);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"[\s.,;:¡¿?""'()\[\]{}<>/\\|*_~\-]+")] private static partial Regex Splitter();
    [GeneratedRegex(@"https?://|www\.|\b[a-z0-9-]+\.(com|net|org|tv|gg|live|io|co|me|ly|xyz|link|shop|ru|app|info|online|site|store|to|cc)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Link();
}
