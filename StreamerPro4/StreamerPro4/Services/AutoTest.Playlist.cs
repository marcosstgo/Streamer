using System.IO;
using System.Text.Json;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

/// <summary>
/// Lista de videos (--video-list con tres videos de 3 s): se agrega en una escena aparte con el mismo camino que la
/// ventana; abre en pausa; con ▶ pasa sola al siguiente (media_ended); ⏭ y ⏮; la lista da la vuelta con los botones y
/// sola; la caja (plantilla) y el elemento de la escena no cambian al cambiar de archivo; trae 🎧 y el consejo.
/// La deja en pausa en el segundo video para ver que vuelve ahí al reabrir.
/// </summary>
public sealed partial class AutoTest
{
    public const string ReopenPlaylistFile = "reabrir-lista.json";
    public const string PlaylistName = "Lista de prueba";

    async Task CheckVideoPlaylist()
    {
        if (string.IsNullOrEmpty(_o.VideoListDir)) return;
        var r = new Dictionary<string, object>();
        _result["lista_videos"] = r;
        string dir = Path.GetFullPath(_o.VideoListDir);
        var first = _vm.SelectedScene;

        // La ventana «Agregar video» con la carpeta escogida (captura).
        var w = new Windows.MusicWindow(video: true) { Owner = _window };
        w.Show();
        w.Left = 60; w.Top = 60;
        w.UseFolder(dir);
        w.Activate();
        await Task.Delay(2000);
        Shot(w, "14b-agregar-lista-videos.png");
        w.Close();

        _vm.AddScene();
        await Task.Delay(500);
        var cfg = new SourceConfig
        {
            Kind = SourceKind.Media, Name = PlaylistName,
            Settings =
            {
                [VideoKeys.Playlist] = "true", [MusicKeys.Folder] = dir, [MusicKeys.Recursive] = "false", ["label"] = dir,
                [MusicKeys.Shuffle] = "false", [MusicKeys.Repeat] = "true", [VideoKeys.GapMs] = "0",
            },
        };
        // El consejo de 🎧 es de una sola vez y ya lo gastó la cámara de prueba (un video): se anota y se reinicia para verlo aquí.
        r["consejo_ya_mostrado_antes"] = _vm.Settings.MonitorHintShown;
        _vm.Settings.MonitorHintShown = false;
        _vm.AddSource(cfg);
        r["consejo_anotado"] = _vm.Store.LoadSettings().MonitorHintShown;
        await Task.Delay(1000);
        var src = _vm.VideoPlaylists.FirstOrDefault(s => s.Config.Id == cfg.Id);
        var p = src?.Player;
        var ch = _vm.ChannelFor(cfg.Id);
        if (src?.Obs == null || p == null || ch == null) { _failures.Add("lista de videos: no se creó la fuente o su tarjeta"); return; }
        r["videos"] = p.Count;
        bool pausedOnAdd = !p.IsPlaying && p.CurrentFile == null;
        r["en_pausa_al_agregar"] = pausedOnAdd;
        r["tarjeta_con_botones"] = ch.HasPlayer;
        r["consejo_escuchar"] = ch.ShowMonitorHint;
        r["escuchar_de_fabrica"] = ch.Monitor;
        if (p.Count != 3) _failures.Add($"lista de videos: encontró {p.Count} videos (esperaba 3; el .txt no cuenta)");
        if (!pausedOnAdd) _failures.Add("lista de videos: empezó a tocar sola al agregarla");
        if (!ch.HasPlayer) _failures.Add("lista de videos: la tarjeta no trae anterior / pausa / siguiente");
        if (ch.Monitor) _failures.Add("lista de videos: 🎧 vino prendido");
        if (!ch.ShowMonitorHint) _failures.Add("lista de videos: no salió el consejo «¿Quieres escucharlo?»");

        // En una esquina: la caja no debe cambiar al pasar al video verde (640×360).
        _vm.ApplyTemplate(src, LayoutTemplate.TopRight);
        p.TogglePause(); // ▶
        await Task.Delay(1500);
        var item = src.Item;
        var box0 = _vm.VisibleRect(src);
        var t0 = src.Config.Transform;
        // Pasa sola al segundo (media_ended) en ~3 s.
        int ended0 = p.EndedAdvances;
        for (int i = 0; i < 60 && p.EndedAdvances == ended0; i++) await Task.Delay(100);
        r["avanzo_solo_a"] = p.CurrentIndex;
        if (p.EndedAdvances == ended0 || p.CurrentIndex != 1) _failures.Add($"lista de videos: no pasó sola al segundo video (va por {p.CurrentIndex})");
        for (int i = 0; i < 20 && (src.Obs.BaseWidth != 640); i++) await Task.Delay(100);
        await Task.Delay(1300); // el reloj de 1 s reacomoda con el tamaño nuevo
        var box1 = _vm.VisibleRect(src);
        bool sameBox = Math.Abs(box0.X - box1.X) < 1 && Math.Abs(box0.Y - box1.Y) < 1 && Math.Abs(box0.W - box1.W) < 1 && Math.Abs(box0.H - box1.H) < 1;
        var t1 = src.Config.Transform;
        r["misma_caja"] = sameBox && ReferenceEquals(item, src.Item) && t0 != null && t1 != null && Math.Abs(t0.X - t1.X) < 1e-9 && Math.Abs(t0.W - t1.W) < 1e-9;
        r["caja"] = $"{box0.X:0},{box0.Y:0} {box0.W:0}x{box0.H:0} → {box1.X:0},{box1.Y:0} {box1.W:0}x{box1.H:0} ({src.Obs.BaseWidth}x{src.Obs.BaseHeight})";
        if (!(bool)r["misma_caja"]) _failures.Add($"lista de videos: la caja cambió al cambiar de video ({r["caja"]})");

        // Captura de la tarjeta con ▶ (tocando el verde).
        var sv = (System.Windows.Controls.ScrollViewer)_window.FindName("MezcladorScroll");
        if (sv.Content is System.Windows.Controls.ItemsControl ic && ic.ItemContainerGenerator.ContainerFromItem(ch) is FrameworkElement fe) fe.BringIntoView();
        await Task.Delay(600);
        Shot("14-lista-videos.png");

        // ⏭ al tercero, ⏭ da la vuelta al primero, ⏮ vuelve al tercero.
        p.Next(); await Task.Delay(400);
        r["siguiente"] = p.CurrentIndex;
        int wraps0 = p.Wraps;
        p.Next(); await Task.Delay(400);
        r["siguiente_otra_vez"] = p.CurrentIndex;
        r["vueltas_botones"] = p.Wraps - wraps0;
        p.Previous(); await Task.Delay(400);
        r["anterior"] = p.CurrentIndex;
        if ((int)r["siguiente"] != 2 || (int)r["siguiente_otra_vez"] != 0 || p.Wraps - wraps0 != 1) _failures.Add($"lista de videos: ⏭ fue a {r["siguiente"]} y luego a {r["siguiente_otra_vez"]} (esperaba 2 y 0, dando la vuelta)");
        if ((int)r["anterior"] != 2) _failures.Add($"lista de videos: ⏮ fue a {r["anterior"]} (esperaba 2)");

        // Del último pasa sola al primero (repetir la lista).
        int wraps1 = p.Wraps;
        for (int i = 0; i < 70 && p.Wraps == wraps1; i++) await Task.Delay(100);
        r["vuelta_sola"] = p.Wraps > wraps1 && p.CurrentIndex == 0;
        if (!(bool)r["vuelta_sola"]) _failures.Add($"lista de videos: del último no volvió solo al primero (va por {p.CurrentIndex})");
        r["medidor"] = ch.Meter?.Updates ?? 0;
        AppLog.Info($"Autotest lista de videos: {p.Count} videos; solo → {r["avanzo_solo_a"]}; ⏭ {r["siguiente"]} → {r["siguiente_otra_vez"]}; ⏮ {r["anterior"]}; vuelta sola {r["vuelta_sola"]}; caja {r["caja"]}");

        // Dejarla en pausa en el segundo y guardarla para el reabrir.
        p.Next(); await Task.Delay(300);
        if (!p.IsPaused) p.TogglePause();
        await Task.Delay(300);
        var saved = _vm.Store.LoadScenes()?.Scenes.SelectMany(s => s.Sources).FirstOrDefault(s => s.Id == cfg.Id);
        r["guardado"] = saved == null ? "no" : $"carpeta {saved.Settings.GetValueOrDefault(MusicKeys.Folder)}, video {saved.Settings.GetValueOrDefault(MusicKeys.Track)}, pausa {saved.Settings.GetValueOrDefault(VideoKeys.GapMs)}";
        if (saved == null || saved.Settings.GetValueOrDefault(MusicKeys.Track) != "1") _failures.Add($"lista de videos: escenas.json no tiene el video actual ({r["guardado"]})");
        File.WriteAllText(Path.Combine(_o.OutDir, ReopenPlaylistFile), JsonSerializer.Serialize(new { id = cfg.Id, indice = p.CurrentIndex, archivo = p.CurrentFile ?? "", carpeta = dir }));

        if (first != null) _vm.SelectedScene = first;
        await Task.Delay(500);
    }
}
