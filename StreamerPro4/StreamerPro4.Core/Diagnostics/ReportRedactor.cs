using System.Text.RegularExpressions;

namespace StreamerPro4.Core.Diagnostics;

/// <summary>
/// Tacha lo privado de un informe de diagnóstico ANTES de que salga de la PC (y el servidor lo vuelve a pasar por lo
/// mismo, por si acaso). Dos capas:
///   1. Las claves conocidas, tal cual (las de cada plataforma descifradas, tokens guardados): «***».
///   2. Patrones, para lo que no conocemos: claves de Twitch/YouTube/Kick/Facebook, «?secret=», tokens, webhooks,
///      «Bearer …», cadenas al azar largas, correos, IP, el usuario de Windows, el nombre del equipo y rutas personales.
/// Más vale tachar de más que de menos: el informe es para ver qué falló, no para ver la clave de nadie.
/// </summary>
public sealed class ReportRedactor
{
    public const string Mask = "***";
    public const string UserMask = "<usuario>";
    public const string MachineMask = "<equipo>";

    readonly string[] _secrets;
    readonly Regex? _user;
    readonly Regex? _machine;

    /// <param name="secrets">Claves conocidas (vacías y de menos de 4 letras se ignoran).</param>
    /// <param name="userName">Usuario de Windows (Environment.UserName).</param>
    /// <param name="machineName">Nombre del equipo (Environment.MachineName).</param>
    public ReportRedactor(IEnumerable<string?>? secrets = null, string? userName = null, string? machineName = null)
    {
        var list = new List<string>();
        foreach (var s in secrets ?? Array.Empty<string?>())
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            string t = s.Trim();
            if (t.Length < 4) continue;
            list.Add(t);
            // Como va en una URL («?secret=» escapado) y en JSON (con «\» escapadas).
            list.Add(Uri.EscapeDataString(t));
            list.Add(t.Replace("\\", "\\\\"));
        }
        _secrets = list.Distinct(StringComparer.Ordinal).OrderByDescending(s => s.Length).ToArray();
        _user = NameRegex(userName);
        _machine = NameRegex(machineName);
    }

    static Regex? NameRegex(string? name)
    {
        name = name?.Trim();
        // Nombres de 1–2 letras darían falsos positivos por todos lados; esos se cubren con la regla de rutas.
        if (string.IsNullOrEmpty(name) || name.Length < 3) return null;
        return new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    const RegexOptions O = RegexOptions.CultureInvariant | RegexOptions.Compiled;
    const RegexOptions OI = O | RegexOptions.IgnoreCase;
    const string UrlStop = @"[^\s""'<>\\]";

    // ---- claves de las plataformas (el formato que dan en su panel)

    /// <summary>Twitch: live_123456789_AbCdEf…</summary>
    static readonly Regex Twitch = new(@"\blive_[A-Za-z0-9_]{6,}", O);
    /// <summary>Kick (IVS): sk_us-west-2_AbCd…</summary>
    static readonly Regex Kick = new(@"\bsk_[A-Za-z0-9][A-Za-z0-9_\-]{10,}", O);
    /// <summary>YouTube: abcd-efgh-ijkl-mnop-qrst (5 grupos de 4).</summary>
    static readonly Regex YouTube = new(@"(?<![A-Za-z0-9\-])[A-Za-z0-9]{4}(?:-[A-Za-z0-9]{4}){4}(?![A-Za-z0-9\-])", O);
    /// <summary>Facebook: FB-1234567890-0-Ab…</summary>
    static readonly Regex Facebook = new(@"\bFB-[0-9]+-[0-9]+-[A-Za-z0-9_\-]+", O);
    /// <summary>JWT (eyJ….….…).</summary>
    static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_\-]{5,}\.[A-Za-z0-9_\-]{5,}\.[A-Za-z0-9_\-]{5,}", O);
    /// <summary>Token de bot de Discord (tres partes con puntos).</summary>
    static readonly Regex DiscordToken = new(@"\b[MNO][A-Za-z0-9_\-]{23,}\.[A-Za-z0-9_\-]{6}\.[A-Za-z0-9_\-]{27,}", O);

    // ---- URLs

    /// <summary>Parámetros con secreto: ?secret= (Corillo), key, token, streamid/passphrase (SRT)…</summary>
    static readonly Regex QuerySecret = new(
        @"([?&;](?:secret|key|streamkey|stream_key|token|access_token|refresh_token|id_token|auth|authorization|password|passwd|pass|pwd|sig|signature|apikey|api_key|client_secret|code|streamid|passphrase|clave)=)" + @"[^&\s""'<>#]*",
        OI);
    /// <summary>Webhooks (Discord, Slack y cualquier …/webhooks/…): lo que va después es la llave.</summary>
    static readonly Regex Webhook = new(@"(https?://" + UrlStop + @"*?/(?:api/webhooks|webhooks?|hooks|services)/)" + UrlStop + "+", OI);
    /// <summary>
    /// RTMP/SRT con la clave en la ruta (rtmp://servidor/app/CLAVE). En corillo.live lo que va ahí es el canal (público):
    /// se deja; la clave de Corillo va en «?secret=» y esa la tacha <see cref="QuerySecret"/>.
    /// </summary>
    static readonly Regex StreamUrl = new(@"\b((?:rtmps?|rtmpt|srt|rist)://([^/\s""'<>]+)/[^/\s""'<>?]+/)([^\s""'<>?,;)]+)", OI);
    /// <summary>usuario:contraseña@ en una URL.</summary>
    static readonly Regex UrlUserInfo = new(@"\b([a-z][a-z0-9+.\-]*://)[^/\s@""'<>]+@", OI);

    // ---- textos con «nombre: valor»

    static readonly Regex Bearer = new(@"\b(bearer[ \t]+[A-Za-z0-9\-._~+/]{8,}=*|basic[ \t]+[A-Za-z0-9+/]{16,}=*)", OI);
    static readonly Regex KeyValue = new(
        @"(""?\b(?:password|passwd|contrase(?:ñ|n)a|secret|secreto|token|access_token|api[_\-]?key|stream[_\-]?key|clave(?:\s+de\s+transmisi(?:ó|o)n)?|protected_?keys?|authorization|x-api-key|webhook(?:_?url)?)""?[ \t]*[:=][ \t]*)(""[^""\r\n]*""|'[^'\r\n]*'|[^\s,;}&""']+)",
        OI);

    // ---- cadenas al azar (tokens que no tienen formato conocido, p. ej. el del control del Stream Deck)

    static readonly Regex LongToken = new(@"(?<![A-Za-z0-9_\-])[A-Za-z0-9_\-]{20,}={0,2}(?![A-Za-z0-9_\-=])", O);

    // ---- personas

    static readonly Regex Email = new(@"\b[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}\b", O);
    static readonly Regex IPv4 = new(@"(?<![\d.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?![\d.]*\d)", O);
    static readonly Regex IPv6 = new(@"(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}(?![0-9A-Fa-f:])|(?<![0-9A-Fa-f:])(?:[0-9A-Fa-f]{1,4}:){1,6}:(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,5})?(?![0-9A-Fa-f:])", O);
    /// <summary>C:\Users\nombre\…, C:/Users/nombre/…, \\?\C:\Users\nombre, C:%5CUsers%5Cnombre (también Usuarios).</summary>
    static readonly Regex UserPath = new(@"(\b[A-Za-z]:(?:\\{1,2}|/|%5C|%2F)(?:Users|Usuarios|Documents and Settings)(?:\\{1,2}|/|%5C|%2F))((?:[^\\/:*?""<>|\r\n%]|%20)+)", OI);
    /// <summary>/home/nombre y /Users/nombre (por si un registro viene de Linux o Mac).</summary>
    static readonly Regex UnixHome = new(@"(?<![A-Za-z:])(/(?:home|Users)/)([^/\s""'<>]+)", O);
    /// <summary>\\SERVIDOR\carpeta (red de la casa).</summary>
    static readonly Regex Unc = new(@"(?<![A-Za-z0-9])\\\\(?!\?\\|\.\\)[^\\\s""'<>]+\\[^\\\s""'<>]+", O);

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";

        // 1. Claves conocidas, tal cual.
        foreach (var s in _secrets)
            if (text.Contains(s, StringComparison.Ordinal)) text = text.Replace(s, Mask, StringComparison.Ordinal);

        // 2. URLs y claves con formato.
        text = Webhook.Replace(text, "$1" + Mask);
        text = UrlUserInfo.Replace(text, "$1" + Mask + "@");
        text = QuerySecret.Replace(text, "$1" + Mask);
        text = StreamUrl.Replace(text, m =>
        {
            string host = m.Groups[2].Value.Split(':')[0];
            bool corillo = host.Equals("corillo.live", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".corillo.live", StringComparison.OrdinalIgnoreCase);
            return corillo || m.Groups[3].Value == Mask ? m.Value : m.Groups[1].Value + Mask;
        });
        text = Twitch.Replace(text, "live_" + Mask);
        text = Kick.Replace(text, "sk_" + Mask);
        text = Facebook.Replace(text, "FB-" + Mask);
        text = YouTube.Replace(text, Mask);
        text = Jwt.Replace(text, Mask);
        text = DiscordToken.Replace(text, Mask);
        text = Bearer.Replace(text, m => m.Value.Split(' ', '\t')[0] + " " + Mask);
        text = KeyValue.Replace(text, m =>
        {
            string v = m.Groups[2].Value;
            if (v == Mask || v == "\"" + Mask + "\"") return m.Value;
            string bare = v.Trim('"', '\'');
            // Valores que no son claves (los de los registros de la app: «clave: vacía», «token: no»).
            if (IsHarmlessValue(bare)) return m.Value;
            // «clave» es palabra de todos los días en español («plataformas con clave: corillo»): ahí solo se tacha
            // lo que parece una clave (números, mayúsculas, signos o largo).
            if (m.Groups[1].Value.Contains("clave", StringComparison.OrdinalIgnoreCase) && !LooksSecretish(bare)) return m.Value;
            return m.Groups[1].Value + (v.StartsWith('"') ? "\"" + Mask + "\"" : v.StartsWith('\'') ? "'" + Mask + "'" : Mask);
        });
        text = LongToken.Replace(text, m => LooksRandom(m.Value) ? Mask : m.Value);

        // 3. La persona: usuario, equipo, rutas, correos, IP.
        text = UserPath.Replace(text, m => m.Groups[1].Value + UserMask);
        text = UnixHome.Replace(text, m => m.Groups[1].Value + UserMask);
        text = Unc.Replace(text, @"\\<red>\<carpeta>");
        if (_user != null) text = _user.Replace(text, UserMask);
        if (_machine != null) text = _machine.Replace(text, MachineMask);
        text = Email.Replace(text, "<correo>");
        text = IPv4.Replace(text, m => KeepIPv4(m, text) ? m.Value : "IP-oculta");
        text = IPv6.Replace(text, m => m.Value.Contains("::") && m.Value.Length < 6 ? m.Value : "IP-oculta");
        return text;
    }

    static readonly string[] Harmless =
    {
        "", "***", "<usuario>", "no", "si", "sí", "yes", "true", "false", "null", "none", "ninguna", "ninguno", "vacía", "vacia",
        "empty", "missing", "falta", "ok", "cifrada", "guardada", "nueva", "(vacía)", "(sin", "sin", "bearer", "basic",
    };

    static bool LooksSecretish(string v) =>
        v.Length >= 16 || v.Any(c => char.IsDigit(c) || char.IsUpper(c) || !char.IsLetter(c));

    static bool IsHarmlessValue(string v) => v.Length <= 3 || Harmless.Contains(v.ToLowerInvariant());

    /// <summary>
    /// ¿Parece una clave al azar? Dos medidas sobre las letras y números (los «-» y «_» separan palabras y no cuentan):
    ///   - cuántas veces cambia el tipo (mayúscula, minúscula, número) de una a la siguiente: en una clave al azar en
    ///     base64 ~62 % de los pasos; en «sp4-ci-50665070069_v» o «is_clear_on_media_end» muy pocas;
    ///   - cuánto se puede leer como palabras (GetDefaultAudioEndpoint, D3D11CreateDevice…): en los nombres de funciones
    ///     de los registros de OBS, 83 % o más; en una clave al azar, casi nunca.
    /// Medido con 40 000 claves al azar de 32 letras: se tachan 99.6 %. Es la última capa: las claves conocidas y las de
    /// formato conocido ya se taparon antes. Lo que es solo hexadecimal (SHA-256, identificadores, GUID) se deja.
    /// </summary>
    internal static bool LooksRandom(string s)
    {
        string core = s.TrimEnd('=');
        if (core.All(c => char.IsAsciiHexDigit(c) || c == '-' || c == '_')) return false;
        var alnum = new string(core.Where(char.IsAsciiLetterOrDigit).ToArray());
        if (alnum.Length < 20) return false;
        static int Kind(char c) => char.IsAsciiLetterUpper(c) ? 0 : char.IsAsciiLetterLower(c) ? 1 : 2;
        int switches = 0;
        for (int i = 1; i < alnum.Length; i++) if (Kind(alnum[i]) != Kind(alnum[i - 1])) switches++;
        if (switches < 0.3 * (alnum.Length - 1)) return false;
        int wordy = 0;
        foreach (Match w in Words.Matches(alnum)) if (w.Length >= 3) wordy += w.Length;
        return wordy < 0.8 * alnum.Length;
    }

    static readonly Regex Words = new(@"[A-Z]?[a-z]{2,}|[A-Z]{2,}(?![a-z])|[0-9]{2,}", O);

    /// <summary>127.0.0.1 y 0.0.0.0 se dejan (no son de nadie); también lo que no es una IP (octeto &gt; 255) o es una versión.</summary>
    static bool KeepIPv4(Match m, string text)
    {
        for (int g = 1; g <= 4; g++)
            if (!int.TryParse(m.Groups[g].Value, out int n) || n > 255) return true;
        if (m.Value is "127.0.0.1" or "0.0.0.0" or "255.255.255.255") return true;
        int from = Math.Max(0, m.Index - 24);
        string before = text.Substring(from, m.Index - from).ToLowerInvariant();
        return before.Contains("versi") || before.Contains("driver") || before.Contains("build") || before.EndsWith('v');
    }
}
