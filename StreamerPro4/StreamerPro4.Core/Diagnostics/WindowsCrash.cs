using System.Globalization;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;

namespace StreamerPro4.Core.Diagnostics;

/// <summary>
/// Lo que Windows anotó en su registro de eventos cuando un programa se cerró de golpe: qué archivo falló y con qué código
/// («Application Error»), si se quedó trancado («Application Hang») o la pila de .NET («.NET Runtime»).
/// Aquí solo se interpreta el XML de cada evento; leer el registro le toca a la app.
/// </summary>
public sealed record WindowsCrash(string Kind, DateTime WhenUtc, int Pid, string App, string Module, string ModuleVersion, string ModulePath, string Code, string Offset, string Text)
{
    public const string Crash = "cierre", Hang = "trancada", DotNet = "dotnet";
    public const int MaxText = 4000;

    /// <summary>Los eventos que sirven, entre esas dos horas.</summary>
    public static string Query(DateTime sinceUtc, DateTime untilUtc) =>
        "*[System[Provider[@Name='Application Error' or @Name='Application Hang' or @Name='.NET Runtime'] and " +
        "(EventID=1000 or EventID=1002 or EventID=1023 or EventID=1025 or EventID=1026) and " +
        $"TimeCreated[@SystemTime>='{Iso(sinceUtc)}' and @SystemTime<='{Iso(untilUtc)}']]]";
    static string Iso(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    /// <summary>Un evento, o null si no es de estos o vino raro. Sirve con nombres en los datos (Windows 11) y sin ellos (más viejos: mismo orden).</summary>
    public static WindowsCrash? Parse(string xml)
    {
        try
        {
            var root = XElement.Parse(xml);
            XNamespace ns = root.Name.Namespace;
            var sys = root.Element(ns + "System");
            if (sys == null) return null;
            string provider = (string?)sys.Element(ns + "Provider")?.Attribute("Name") ?? "";
            if (!DateTime.TryParse((string?)sys.Element(ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var when)) return null;
            var d = root.Element(ns + "EventData")?.Elements(ns + "Data").Select(x => x.Value.Trim()).ToList() ?? new();
            string id = sys.Element(ns + "EventID")?.Value.Trim() ?? "";
            string At(int i) => i < d.Count ? d[i] : "";
            switch (provider)
            {
                case "Application Error" when id == "1000" && d.Count >= 9:
                    return new(Crash, when, Hex(At(8)), At(0), At(3), At(4), At(11), At(6), At(7), "");
                case "Application Hang" when id == "1002" && d.Count >= 3:
                    return new(Hang, when, Hex(At(2)), At(0), "", "", "", "", "", "");
                case ".NET Runtime" when (id is "1023" or "1025" or "1026") && d.Count >= 1:
                    int.TryParse((string?)sys.Element(ns + "Execution")?.Attribute("ProcessID"), out int pid);
                    string text = d[0], first = text.Split('\n')[0];
                    int colon = first.IndexOf(':'); // «Application: StreamerPro4.exe»
                    return new(DotNet, when, pid, colon < 0 ? "" : first[(colon + 1)..].Trim(), "", "", "", "", "", text.Length > MaxText ? text[..MaxText] + "…" : text);
            }
        }
        catch (XmlException) { }
        return null;
    }

    static int Hex(string s) =>
        int.TryParse(s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int v) ? v : 0;

    /// <summary>
    /// Los de esa sesión: el mismo programa y el mismo proceso, entre que abrió y <paramref name="untilUtc"/> (Windows reusa los
    /// números de proceso). En orden de hora, el último de cada clase.
    /// </summary>
    public static List<WindowsCrash> Of(SessionInfo session, string exeName, IEnumerable<WindowsCrash> events, DateTime untilUtc) =>
        session.Pid <= 0 ? new() : events
            .Where(e => e.Pid == session.Pid && e.App.Equals(exeName, StringComparison.OrdinalIgnoreCase) && e.WhenUtc >= session.StartedUtc.AddSeconds(-5) && e.WhenUtc <= untilUtc)
            .GroupBy(e => e.Kind).Select(g => g.MaxBy(e => e.WhenUtc)!).OrderBy(e => e.WhenUtc).ToList();

    /// <summary>Una línea para el registro de la app (la app la tacha antes de mandarla).</summary>
    public string Line => Kind switch
    {
        Crash => $"falló {Module} v{ModuleVersion} (código {Code}, lugar {Offset})",
        Hang => "se quedó trancada (no respondía)",
        _ => "error de .NET: " + (Text.Split('\n').FirstOrDefault(l => l.StartsWith("Exception Info:", StringComparison.Ordinal)) ?? Text.Split('\n')[0]).Trim(),
    };

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["tipo"] = Kind, ["cuando"] = WhenUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) };
        void Put(string key, string v) { if (v.Length > 0) o[key] = v; }
        Put("modulo", Module); Put("version_modulo", ModuleVersion.Length > 0 ? "v" + ModuleVersion : ""); // con «v»: si no, el tachador la toma por una IP
        Put("ruta_modulo", ModulePath); Put("codigo", Code); Put("lugar", Offset); Put("detalle", Text);
        return o;
    }
}
