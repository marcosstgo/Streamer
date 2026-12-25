namespace StreamerPro4.Core.Control;

/// <summary>
/// TERMINAR desde el comando sp4 con dos toques, como el botón (hallazgo de DeepSeek en #25: con un solo comando se
/// saltaba la confirmación, y una tecla de AutoHotkey podía cortar el stream). El primer «sp4 terminar» recibe de SP4
/// un código que vale unos segundos y se guarda aquí; solo otro «sp4 terminar» antes de que venza lo manda. El
/// archivo va en la carpeta temporal del usuario (en Windows es de ese usuario) y se borra al usarlo.
/// </summary>
public sealed class StopConfirmFile
{
    readonly string _path;

    public StopConfirmFile(int port, string? directory = null) =>
        _path = Path.Combine(directory ?? Path.GetTempPath(), $"sp4-terminar-{port}.txt");

    public void Save(string code, DateTimeOffset until)
    {
        try { File.WriteAllText(_path, $"{code}\n{until.ToUnixTimeMilliseconds()}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>El código del primer toque si todavía vale (y lo borra: es de un solo uso); si no, null.</summary>
    public string? Take(DateTimeOffset now)
    {
        try
        {
            if (!File.Exists(_path)) return null;
            string[] lines = File.ReadAllLines(_path);
            File.Delete(_path);
            if (lines.Length < 2 || !long.TryParse(lines[1], out long ms)) return null;
            return now.ToUnixTimeMilliseconds() < ms && lines[0].Length > 0 ? lines[0] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
