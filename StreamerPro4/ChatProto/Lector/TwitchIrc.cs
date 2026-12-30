using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StreamerPro4.Chat;

/// <summary>Una línea del chat de Twitch ya separada en etiquetas, orden y texto.</summary>
public sealed record IrcLine(IReadOnlyDictionary<string, string> Tags, string Nick, string Command, IReadOnlyList<string> Args)
{
    public string Tag(string name) => Tags.TryGetValue(name, out var v) ? v : "";
    public string Last => Args.Count > 0 ? Args[^1] : "";
}

public static partial class TwitchIrc
{
    /// <summary>Acepta «ibai», «@Ibai», «twitch.tv/ibai» o el enlace completo. Null si no es un canal.</summary>
    public static string? Channel(string? typed)
    {
        var s = (typed ?? "").Trim();
        var m = Url().Match(s);
        if (m.Success) s = m.Groups[1].Value;
        s = s.TrimStart('@', '#').ToLowerInvariant();
        return Login().IsMatch(s) ? s : null;
    }

    public static IrcLine? Parse(string line)
    {
        var tags = new Dictionary<string, string>();
        int p = 0;
        if (line.StartsWith('@'))
        {
            int end = line.IndexOf(' ');
            if (end < 0) return null;
            foreach (var pair in line[1..end].Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) tags[pair[..eq]] = Unescape(pair[(eq + 1)..]);
            }
            p = end + 1;
        }
        var nick = "";
        if (p < line.Length && line[p] == ':')
        {
            int end = line.IndexOf(' ', p);
            if (end < 0) return null;
            nick = line[(p + 1)..end].Split('!')[0];
            p = end + 1;
        }
        var args = new List<string>();
        while (p < line.Length)
        {
            if (line[p] == ' ') { p++; continue; }
            if (line[p] == ':' && args.Count > 0) { args.Add(line[(p + 1)..]); break; }
            int end = line.IndexOf(' ', p);
            if (end < 0) end = line.Length;
            args.Add(line[p..end]);
            p = end;
        }
        if (args.Count == 0) return null;
        var command = args[0];
        args.RemoveAt(0);
        return new IrcLine(tags, nick, command, args);
    }

    public static ChatMessage? Message(IrcLine l)
    {
        if (l.Command != "PRIVMSG" || l.Args.Count < 2) return null;
        var text = l.Last;
        int offset = 0;
        const string action = "\u0001ACTION ";
        if (text.StartsWith(action, StringComparison.Ordinal))   // «/me saluda»
        {
            offset = action.Length;
            text = text[offset..].TrimEnd('\u0001');
        }
        var name = l.Tag("display-name").Trim();
        if (name.Length == 0) name = l.Nick;
        var at = long.TryParse(l.Tag("tmi-sent-ts"), NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms < 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : DateTime.UtcNow;
        var color = l.Tag("color");
        return new ChatMessage("twitch", l.Tag("id"), l.Tag("user-id"), ChatFilter.Clean(name), ChatFilter.Clean(text),
            Hex().IsMatch(color) ? color : "", at, Emotes(l.Tag("emotes"), text));
    }

    /// <summary>«25:0-4,12-16/1902:6-10». Twitch cuenta letras completas (un emoji = 1) y no cuenta el «/me».</summary>
    static IReadOnlyList<ChatEmote> Emotes(string tag, string text)
    {
        if (tag.Length == 0) return [];
        var at = new List<int>(text.Length + 1);
        for (int i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1) at.Add(i);
        at.Add(text.Length);
        var list = new List<ChatEmote>();
        foreach (var one in tag.Split('/'))
        {
            int colon = one.IndexOf(':');
            if (colon <= 0 || !EmoteId().IsMatch(one[..colon])) continue;
            foreach (var range in one[(colon + 1)..].Split(','))
            {
                var ends = range.Split('-');
                if (ends.Length == 2 && int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int a)
                    && int.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out int b) && a <= b && b < at.Count - 1)
                    list.Add(new ChatEmote(one[..colon], at[a], at[b + 1] - at[a]));
            }
        }
        list.Sort((x, y) => x.Start.CompareTo(y.Start));
        return list;
    }

    static string Unescape(string v)
    {
        if (!v.Contains('\\')) return v;
        var sb = new StringBuilder(v.Length);
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] != '\\') { sb.Append(v[i]); continue; }
            if (++i == v.Length) break;
            sb.Append(v[i] switch { ':' => ';', 's' => ' ', 'r' => '\r', 'n' => '\n', var c => c });
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^(?:https?://)?(?:www\.|m\.)?twitch\.tv/([^/?#\s]+)", RegexOptions.IgnoreCase)] private static partial Regex Url();
    [GeneratedRegex("^[a-z0-9_]{1,25}$")] private static partial Regex Login();
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")] private static partial Regex Hex();
    [GeneratedRegex("^[A-Za-z0-9_]{1,80}$")] private static partial Regex EmoteId();
}
