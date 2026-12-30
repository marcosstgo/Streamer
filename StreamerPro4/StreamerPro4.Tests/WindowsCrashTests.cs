using Xunit;
using StreamerPro4.Core.Diagnostics;

namespace StreamerPro4.Tests;

/// <summary>Eventos con la forma real de Windows (11, con nombres; más viejo, sin ellos).</summary>
public class WindowsCrashTests
{
    const string Ns = "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='";
    static string Ev(string provider, int id, string when, int pid, params (string Name, string Value)[] data) =>
        $"{Ns}{provider}'/><EventID>{id}</EventID><TimeCreated SystemTime='{when}'/><Execution ProcessID='{pid}' ThreadID='0'/><Channel>Application</Channel></System><EventData>"
        + string.Concat(data.Select(d => d.Name.Length > 0 ? $"<Data Name='{d.Name}'>{d.Value}</Data>" : $"<Data>{d.Value}</Data>")) + "</EventData></Event>";
    static string Fail(bool names, string pid, string app = "StreamerPro4.exe", string when = "2026-12-18T04:35:51.1234567Z")
    {
        var d = new[] { ("AppName", app), ("AppVersion", "4.0.0.0"), ("AppTimeStamp", "6b05556a"), ("ModuleName", "obs.dll"), ("ModuleVersion", "33.0.3.0"), ("ModuleTimeStamp", "6af2eb50"),
            ("ExceptionCode", "c0000005"), ("FaultingOffset", "000000000000540e"), ("ProcessId", pid), ("ProcessCreationTime", "0x1dd8eab3eceb7d4"),
            ("AppPath", @"C:\StreamerPro4\StreamerPro4.exe"), ("ModulePath", @"C:\Users\Pepe Rivera\sp\obs.dll") };
        return Ev("Application Error", 1000, when, 54152, names ? d : d.Select(x => ("", x.Item2)).ToArray());
    }
    static readonly DateTime Until = new(2026, 12, 18, 5, 0, 0, DateTimeKind.Utc);
    static readonly SessionInfo Session = new(0x191C, new DateTime(2026, 12, 18, 4, 0, 0, DateTimeKind.Utc), "4.0.0-beta.5");

    [Theory]
    [InlineData(true, "0x191c")]
    [InlineData(false, "191c")]
    public void Dice_que_archivo_fallo(bool names, string pid)
    {
        var c = WindowsCrash.Parse(Fail(names, pid))!;
        Assert.Equal((WindowsCrash.Crash, 0x191C, "obs.dll", "33.0.3.0", "c0000005", "000000000000540e"), (c.Kind, c.Pid, c.Module, c.ModuleVersion, c.Code, c.Offset));
        Assert.Equal(new DateTime(2026, 12, 18, 4, 35, 51), c.WhenUtc, TimeSpan.FromSeconds(1));
        Assert.Contains("obs.dll", c.Line);
        Assert.Single(WindowsCrash.Of(Session, "streamerpro4.exe", new[] { c }, Until));
    }

    [Fact]
    public void Solo_cuenta_el_mismo_programa_proceso_y_hora()
    {
        WindowsCrash P(string xml) => WindowsCrash.Parse(xml)!;
        Assert.Empty(WindowsCrash.Of(Session, "StreamerPro4.exe", new[]
        {
            P(Fail(true, "0x191d")), P(Fail(true, "0x191c", "otro.exe")), P(Fail(true, "0x191c", when: "2026-12-18T03:00:00Z")),
            P(Fail(true, "0x191c", when: "2026-12-18T06:00:00Z")), // el mismo número, de otra sesión más tarde
        }, Until));
        Assert.Empty(WindowsCrash.Of(Session with { Pid = 0 }, "StreamerPro4.exe", new[] { P(Fail(true, "zz")) }, Until));
        string q = WindowsCrash.Query(Session.StartedUtc, Until);
        Assert.Contains(">='2026-12-18T04:00:00.000Z' and @SystemTime<='2026-12-18T05:00:00.000Z'", q);
        // Dos de la misma clase: queda el último.
        var last = Assert.Single(WindowsCrash.Of(Session, "StreamerPro4.exe", new[] { P(Fail(true, "0x191c", when: "2026-12-18T04:50:00Z")), P(Fail(true, "0x191c")) }, Until));
        Assert.Equal(50, last.WhenUtc.Minute);
    }

    [Fact]
    public void La_pila_de_dotnet_y_la_tranca()
    {
        string text = "Application: StreamerPro4.exe\nCoreCLR Version: 8.0.3426.52217\nException Info: System.AccessViolationException: Attempted to read\nStack:\n   at Native.obs_source_set_muted(IntPtr, Boolean)" + new string('x', 9000);
        var net = WindowsCrash.Parse(Ev(".NET Runtime", 1026, "2026-12-18T04:35:50Z", 0x191C, ("", text)))!;
        var hang = WindowsCrash.Parse(Ev("Application Hang", 1002, "2026-12-18T04:35:52Z", 9, ("AppName", "StreamerPro4.exe"), ("AppVersion", "4.0.0.0"), ("ProcessId", "0x191c")))!;
        Assert.Contains("AccessViolationException", net.Line);
        Assert.True(net.Text.Length <= WindowsCrash.MaxText + 1);
        Assert.Equal(new[] { WindowsCrash.DotNet, WindowsCrash.Crash, WindowsCrash.Hang },
            WindowsCrash.Of(Session, "StreamerPro4.exe", new[] { hang, WindowsCrash.Parse(Fail(true, "0x191c"))!, net }, Until).Select(c => c.Kind));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Event/>")]
    [InlineData("no es xml")]
    [InlineData("<Event><System><Provider Name='Application Error'/><EventID>1005</EventID><TimeCreated SystemTime='2026-12-18T04:35:51Z'/></System><EventData><Data>a</Data><Data/><Data/><Data/><Data/><Data/><Data/><Data/><Data/></EventData></Event>")]
    public void Lo_raro_se_ignora(string xml) => Assert.Null(WindowsCrash.Parse(xml));

    [Fact]
    public void En_el_informe_va_lo_util_y_se_tacha_el_usuario()
    {
        var json = WindowsCrash.Parse(Fail(true, "0x191c"))!.ToJson();
        DiagnosticReport.RedactAll(json, new ReportRedactor(null, "Pepe Rivera", "PC-DE-PEPE"));
        string s = DiagnosticReport.ToJson(json);
        foreach (var x in new[] { "obs.dll", "v33.0.3.0", "c0000005", "000000000000540e" }) Assert.Contains(x, s);
        Assert.DoesNotContain("Pepe", s);
        Assert.Contains("obs.dll v33.0.3.0", new ReportRedactor().Redact(WindowsCrash.Parse(Fail(true, "0x191c"))!.Line)); // no es una IP
    }
}
