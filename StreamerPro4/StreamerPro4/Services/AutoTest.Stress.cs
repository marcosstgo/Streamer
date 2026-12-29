using System.Diagnostics;
using System.IO;
using StreamerPro4.Core;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// --solo-repetir: lo que hacía la app cuando se cerró sola en GitHub (29-dic-2026): poner y quitar cámaras con su
    /// estilo mientras graba y la música cambia de pista, una y otra vez durante --seconds. Si la app llega al final, pasó.
    /// </summary>
    async Task CheckRepeat()
    {
        var rnd = new Random(Environment.ProcessId);
        var t = Stopwatch.StartNew();
        int rounds = 0;
        var music = _vm.MusicChannels.FirstOrDefault()?.Music;
        music?.TogglePause();
        // Grabando: el codificador de video y el de audio trabajan como en vivo, sin salir a ningún canal.
        _vm.Settings.RecordFolder = Path.Combine(_o.OutDir, "grabaciones");
        await _vm.ToggleRecordAsync();
        if (!_vm.RecordingOn) _failures.Add("repetir: no grabó: " + (_vm.Banner ?? "?"));
        while (t.Elapsed.TotalSeconds < _o.Seconds)
        {
            var dshow = new SourceConfig { Kind = SourceKind.Camera, Name = "Cámara (dshow)" }; // sin aparato: no prende ninguna
            CameraDefaults.Apply(dshow, 1280, 720);
            var video = new SourceConfig
            {
                Kind = SourceKind.Media, Name = "Cámara de repetir",
                Settings = { ["local_file"] = Path.GetFullPath(_o.CameraVideoPath ?? _o.VideoPath ?? ""), ["looping"] = "true" },
            };
            CameraDefaults.Apply(video, 1280, 720);
            _vm.AddSource(dshow);
            await Task.Delay(rnd.Next(0, 700));
            _vm.AddSource(video);
            await Task.Delay(rnd.Next(0, 300));
            _vm.RemoveSource(Find(dshow.Id)!);
            await Task.Delay(rnd.Next(0, 700));
            _vm.RemoveSource(Find(video.Id)!);
            await Task.Delay(rnd.Next(0, 100));
            rounds++;
            if (rounds % 20 == 0) { await _vm.ToggleRecordAsync(); await Task.Delay(500); await _vm.ToggleRecordAsync(); }
        }
        bool recording = _vm.RecordingOn;
        if (!recording) _failures.Add("repetir: la grabación se paró sola");
        else await _vm.ToggleRecordAsync();
        _result["repetir"] = new { vueltas = rounds, grabando = recording, pistas = music?.TracksStarted ?? 0 };
        if (rounds < 5) _failures.Add($"repetir: solo {rounds} vueltas");
    }
}
