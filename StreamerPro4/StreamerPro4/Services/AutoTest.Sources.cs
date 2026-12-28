using System.IO;
using System.Reflection;
using System.Windows;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// En qué formato sale cada fuente (medido en los dos lienzos, no solo en la lista), que el sonido no se pierda al
    /// dejarla solo en el vertical, y arrastrar para cambiar el orden.
    /// </summary>
    async Task CheckSourceCanvases()
    {
        var r = new Dictionary<string, object>();
        _result["fuentes_por_formato"] = r;
        var keep = _vm.Format;
        _window.SelectFormat(OutputFormat.Both);
        await Task.Delay(1000);

        static SourceConfig Paint(string name, string abgr) => new() { Kind = SourceKind.Color, Name = name, Settings = { ["color"] = abgr } };
        static bool Red((int R, int G, int B) c) => c.R > 200 && c.G < 60 && c.B < 60;
        static bool Green((int R, int G, int B) c) => c.G > 200 && c.R < 60 && c.B < 60;
        async Task<((int R, int G, int B) H, (int R, int G, int B) V)> Look()
        {
            await Task.Delay(350);
            var h = CanvasShot.Grab(_vm.Engine!); var v = CanvasShot.Grab(_vm.VerticalObsCanvas!);
            return (h?.At(h.W * 0.5, h.H * 0.5) ?? (0, 0, 0), v?.At(v.W * 0.5, v.H * 0.86) ?? (0, 0, 0)); // abajo: donde entra lo grande
        }
        async Task Expect(string what, bool inH, bool inV)
        {
            var (h, v) = await Look();
            r[what] = $"horizontal {h.R},{h.G},{h.B} · vertical {v.R},{v.G},{v.B}";
            if (Red(h) != inH || Red(v) != inV) _failures.Add($"fuentes: {what}: se esperaba horizontal={inH} vertical={inV}, salió {r[what]}");
        }
        SourceVM Last() => _vm.Sources[0];

        try
        {
            // Agregar: los tres botones
            _vm.AddSource(Paint("Rojo V", "4278190335"), to: AddTarget.Vertical);
            await Expect("solo_vertical", false, true);
            var red = Last();
            _vm.RemoveSource(red);
            _vm.AddSource(Paint("Rojo H", "4278190335"), to: AddTarget.Horizontal);
            await Expect("solo_horizontal", true, false);
            _vm.RemoveSource(Last());
            _vm.AddSource(Paint("Rojo", "4278190335"), to: AddTarget.Both);
            await Expect("los_dos", true, true);
            red = Last();

            // Iconitos y ojo
            red.InHorizontal = false; await Expect("quitar_horizontal", false, true);
            red.InVertical = false; await Expect("quitar_los_dos", false, false);
            if (red.Visible) _failures.Add("fuentes: sin salir en ninguno, el ojo dice que se ve");
            red.Visible = true; await Expect("ojo_la_devuelve_donde_estaba", false, true);
            red.InHorizontal = true; await Expect("volver_horizontal", true, true);

            // Orden: el verde encima, se arrastra el rojo arriba de todo y después debajo del verde
            _vm.AddSource(Paint("Verde", "4278255360"), to: AddTarget.Both);
            var green = Last();
            var (h0, v0) = await Look();
            Drop(red, 0);
            await Expect("arrastrar_arriba", true, true);
            r["raya_escondida"] = _window.RayaSoltar.Visibility.ToString();
            Drop(red, 2);
            var (h1, v1) = await Look();
            r["orden"] = $"verde {h0} {v0} → {h1} {v1}; lista {string.Join(" · ", _vm.Sources.Select(s => s.Name))}";
            if (!Green(h0) || !Green(v0) || !Green(h1) || !Green(v1) || _vm.Sources.IndexOf(red) != 1) _failures.Add("fuentes: arrastrar no cambió el orden: " + r["orden"]);
            // Hasta abajo, y las flechas siguen igual
            Drop(red, _vm.Sources.Count);
            if (_vm.Sources[^1] != red) _failures.Add("fuentes: arrastrar hasta abajo no la dejó de última");
            _vm.MoveSource(red, -1);
            if (_vm.Sources.IndexOf(red) != _vm.Sources.Count - 2) _failures.Add("fuentes: la flecha no la subió un puesto");
            _vm.RemoveSource(green);
            _vm.RemoveSource(red);

            // Lo grande, pedido en los dos: chico en el vertical, no escondido
            if (_o.VideoPath is { } file)
            {
                _vm.AddSource(new SourceConfig { Kind = SourceKind.Media, Name = "Capa grande", Muted = true, Settings = { ["local_file"] = Path.GetFullPath(file), ["looping"] = "true" } }, to: AddTarget.Both);
                await Task.Delay(1200);
                var big = Last();
                var box = _vm.VerticalVisibleRect(big);
                r["grande"] = $"{box.W:0}x{box.H:0} en {box.X:0},{box.Y:0}, visible {big.InVertical}";
                if (!big.InVertical || !big.InHorizontal || box.W * box.H > 0.2 * 1080 * 1920) _failures.Add("fuentes: lo grande en «Los dos» no entró chico en el vertical: " + r["grande"]);
                Shot("95-fuentes-por-formato.png");
                _vm.RemoveSource(big);
            }

            // El menú con «Sale en»
            _vm.AddTo = AddTarget.Vertical;
            _window.OpenSourceMenu();
            await Task.Delay(700);
            if (_vm.AddTo != AddTarget.Both) _failures.Add("fuentes: el menú no abre en «Los dos»");
            ShotPopup(_window.SourceMenu, "95b-menu-sale-en.png");
            // Tocar los botones de verdad cambia a dónde entra, y el menú sigue abierto.
            var picks = Radios(_window.MenuFuentes).ToList();
            var got = new List<AddTarget>();
            foreach (var b in picks) { b.IsChecked = true; got.Add(_vm.AddTo); }
            r["botones_sale_en"] = string.Join(", ", got);
            if (!got.SequenceEqual(new[] { AddTarget.Both, AddTarget.Horizontal, AddTarget.Vertical }) || !_window.MenuFuentes.IsOpen) _failures.Add("fuentes: los botones de «Sale en» no hacen caso: " + r["botones_sale_en"]);
            _window.MenuFuentes.IsOpen = false;

            // El sonido: el video solo en el vertical se sigue oyendo; apagado entero, no
            var video = _vm.Sources.FirstOrDefault(s => s.Name == AutoTestNames.Video);
            if (video?.Obs?.HasAudio == true)
            {
                var before = await MeasureVideoAudio("los_dos_formatos", r);
                if (before.Rms > -60)
                {
                    video.InHorizontal = false;
                    var only = await MeasureVideoAudio("solo_vertical", r);
                    r["audio"] = $"los dos {before.Rms} dB, solo vertical {only.Rms} dB";
                    if (Math.Abs(only.Rms - before.Rms) > 3) _failures.Add("fuentes: al dejar el video solo en el vertical cambió el sonido: " + r["audio"]);
                    var hOnly = CanvasShot.Grab(_vm.Engine!);
                    Shot("95c-video-solo-vertical.png");
                    video.InHorizontal = true;
                    await Task.Delay(400);
                    var back = CanvasShot.Grab(_vm.Engine!);
                    if (hOnly is { } a && back is { } b && Math.Abs(a.Luma(0, 0, a.W, a.H) - b.Luma(0, 0, b.W, b.H)) < 3) _failures.Add("fuentes: el video no salió del horizontal o no volvió");
                }
                else r["audio"] = "el video de prueba no trae sonido";
            }

            // Un solo formato: vuelve el ojo de siempre, y lo de «solo vertical» no sale en el horizontal
            _vm.AddSource(Paint("Rojo V2", "4278190335"), to: AddTarget.Vertical);
            red = Last();
            _window.SelectFormat(OutputFormat.Horizontal);
            await Task.Delay(700);
            var hc = CanvasShot.Grab(_vm.Engine!);
            bool shows = hc != null && Red(hc.At(hc.W * 0.5, hc.H * 0.5));
            r["solo_horizontal_formato"] = $"sale {shows}, ojo {red.Visible}";
            if (shows || red.Visible) _failures.Add("fuentes: lo de «solo vertical» salió en el formato Horizontal");
            _vm.RemoveSource(red);
        
            // Audio: el nombre sigue al aparato escogido, y lo que la persona escribe no se toca.
            var aw = new Windows.AddSourceWindow(_vm.Engine!, SourceKind.AudioOutput) { Owner = _window };
            aw.Show();
            for (int i = 0; i < 20 && aw.Opciones.Items.Count == 0; i++) await Task.Delay(250);
            if (aw.Opciones.Items.Count > 1)
            {
                aw.Opciones.SelectedItem = aw.Opciones.Items.Cast<Windows.AddSourceWindow.Option>().FirstOrDefault(o => o.Value == "default");
                if (aw.Opciones.SelectedItem != null && aw.Nombre.Text != L.T("s.tipo.audiooutput")) _failures.Add("fuentes: el audio predeterminado tomó el nombre " + aw.Nombre.Text);
                aw.Opciones.SelectedIndex = aw.Opciones.Items.Count - 1;
                string picked = ((Windows.AddSourceWindow.Option)aw.Opciones.SelectedItem).Title, named = aw.Nombre.Text;
                aw.Nombre.Text = "Mi audio";
                aw.Opciones.SelectedIndex = 1;
                r["nombre_audio"] = $"{picked} → {named}; escrito a mano: {aw.Nombre.Text}";
                if (named != AudioNames.Short(picked) || aw.Nombre.Text != "Mi audio") _failures.Add("fuentes: el nombre del audio no siguió al aparato: " + r["nombre_audio"]);
                var old = new SourceConfig { Kind = SourceKind.AudioOutput, Name = "Audio del sistema", Muted = true, Settings = { ["device_id"] = ((Windows.AddSourceWindow.Option)aw.Opciones.SelectedItem).Value, ["label"] = "SteelSeries Sonar - Stream (SteelSeries Sonar Virtual Audio Device)" } };
                _vm.AddSource(old);
                await Task.Delay(500);
                var row = _vm.Mixer.FirstOrDefault(c => c.Config == old);
                if (row?.DeviceLine != "SteelSeries Sonar - Stream") _failures.Add("fuentes: el mezclador no dice el aparato");
                Shot("95d-mezclador-aparato.png");
                if (row != null) _vm.RemoveAudio(row);
            }
            aw.Close();
        }
        catch (Exception ex) { AppLog.Error("Autotest fuentes", ex); _failures.Add("fuentes: excepción: " + ex.Message); }
        finally { _window.SelectFormat(keep); await Task.Delay(600); }

        static IEnumerable<System.Windows.Controls.RadioButton> Radios(DependencyObject o)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
                if (c is System.Windows.Controls.RadioButton b) yield return b;
                foreach (var inner in Radios(c)) yield return inner;
            }
        }

        // Pasa por los mismos manejadores que el ratón: DragOver (la raya) y Drop en la altura de ese hueco.
        void Drop(SourceVM s, int gap)
        {
            var list = _window.ListaFuentes;
            list.UpdateLayout();
            double y = 0;
            for (double t = 0; t <= list.ActualHeight; t += 2) if (MainWindow.GapAt(list, t).Gap == gap) { y = t + 1; break; }
            foreach (var ev in new[] { DragDrop.DragOverEvent, DragDrop.DropEvent })
            {
                var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0]
                    .Invoke(new object[] { new DataObject(typeof(SourceVM), s), DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, list, new Point(40, y) });
                args.RoutedEvent = ev;
                list.RaiseEvent(args);
                if (ev == DragDrop.DragOverEvent && _window.RayaSoltar.Visibility != Visibility.Visible) _failures.Add("fuentes: al arrastrar no salió la raya");
            }
        }
    }
}
