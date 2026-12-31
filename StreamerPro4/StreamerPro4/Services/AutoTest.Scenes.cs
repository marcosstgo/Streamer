using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using StreamerPro4.Core;
using StreamerPro4.ViewModels;
using StreamerPro4.Windows;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Ordenar las escenas arrastrando: el orden cambia (y se guarda), la que está al aire no cambia, y una escena se
    /// escoge al soltar el clic, no al bajarlo. También el doble clic (renombrar) y el aviso «con retraso» junto a los fps.
    /// </summary>
    async Task CheckSceneOrder()
    {
        var r = new Dictionary<string, object>();
        _result["orden_escenas"] = r;
        var keep = _vm.SelectedScene!;
        var added = new List<SceneVM>();
        var order = _vm.Scenes.ToList();
        int changes = 0;
        var mouseAt = new Point(-1, -1);
        var move = (MouseEventHandler)Delegate.CreateDelegate(typeof(MouseEventHandler), _window,
            typeof(MainWindow).GetMethod("ListaEscenas_PreviewMouseMove", BindingFlags.Instance | BindingFlags.NonPublic)!);
        void Count(object? s, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(_vm.SelectedScene)) changes++; }
        var list = _window.ListaEscenas;
        ListBoxItem Item(SceneVM s) { list.ScrollIntoView(s); list.UpdateLayout(); return (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(s); }
        string Names() => string.Join(" · ", _vm.Scenes.Select(s => s.Name));
        void Expect(bool ok, string what) { if (!ok) _failures.Add("orden de escenas: " + what + " (" + Names() + ")"); }

        try
        {
            for (int i = 0; i < 3; i++) { _vm.AddScene(); added.Add(_vm.SelectedScene!); }
            _vm.SelectedScene = keep;
            await Task.Delay(600);
            _vm.PropertyChanged += Count;
            r["antes"] = Names();

            // Otra escena arriba de todo: la del aire sigue siendo la misma
            var last = _vm.Scenes[^1];
            Drag(last, 0);
            Expect(_vm.Scenes[0] == last, "arrastrar arriba no la dejó de primera");
            Expect(_window.RayaEscenas.Visibility != Visibility.Visible, "la raya se quedó puesta");
            // La que está al aire, hasta abajo
            Drag(keep, _vm.Scenes.Count);
            Expect(_vm.Scenes[^1] == keep, "arrastrar hasta abajo no la dejó de última");
            Expect(ReferenceEquals(list.SelectedItem, keep), "la lista perdió la escena escogida");
            // Soltarla donde mismo no hace nada; las flechas siguen igual
            var same = _vm.Scenes[1];
            Drag(same, 1);
            Expect(_vm.Scenes[1] == same, "soltarla donde mismo la movió");
            _vm.MoveScene(keep, -1);
            Expect(_vm.Scenes[^2] == keep, "la flecha no la subió");
            r["despues"] = Names();
            Expect(changes == 0 && _vm.SelectedScene == keep, $"ordenar cambió la escena al aire {changes} veces");
            Expect(_vm.Collection.Scenes.SequenceEqual(_vm.Scenes.Select(s => s.Config)), "lo guardado no tiene el mismo orden");

            // Clic: baja y no cambia; suelta y cambia. Sin el manejador de arrastre: WPF manda movimientos por su cuenta y,
            // con el botón de verdad suelto, contarían como «soltó fuera de la lista».
            list.PreviewMouseMove -= move;
            var other = _vm.Scenes[0];
            Press(Item(other));
            Expect(_vm.SelectedScene == keep, "cambió al bajar el clic");
            Release(Item(other));
            Expect(_vm.SelectedScene == other && ReferenceEquals(list.SelectedItem, other), "no cambió al soltar el clic");
            // Bajar en una y soltar en otra no cambia nada
            Press(Item(keep)); Release(Item(other));
            Expect(_vm.SelectedScene == other, "soltar en otra escena cambió la escena");

            // Doble clic: abre la ventana de renombrar de verdad (se cierra sola). Dos clics seguidos en escenas distintas, no.
            await Task.Delay(700); // que los clics de antes no cuenten
            int renames = 0;
            var closer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            closer.Tick += (_, _) => { foreach (var w in Application.Current.Windows.OfType<PromptWindow>().ToList()) { renames++; w.Close(); } };
            closer.Start();
            try
            {
                for (int i = 0; i < 2; i++) { Press(Item(other)); Release(Item(other)); }
                await Task.Delay(300);
                Expect(renames == 1, $"el doble clic abrió renombrar {renames} veces");
                await Task.Delay(700);
                Press(Item(other)); Release(Item(other)); Press(Item(keep)); Release(Item(keep));
                await Task.Delay(300);
                Expect(renames == 1, "un clic en cada escena abrió renombrar");
                Expect(_vm.SelectedScene == keep, "el segundo clic no escogió la otra escena");
            }
            finally { closer.Stop(); }
            r["renombrar_con_doble_clic"] = renames;

            Line(_vm.Scenes[1], 3);
            await Task.Delay(200);
            Draw(_window.TarjetaEscenas, "96-escenas-arrastrar.png");
            _window.RayaEscenas.Visibility = Visibility.Collapsed;
            r["aviso_retraso_normal"] = _vm.LagText;
            typeof(StudioViewModel).GetProperty(nameof(_vm.LagText))!.SetValue(_vm, L.F("s.stats.retraso", 12.4));
            _window.UpdateLayout();
            Draw((FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(_window.BotonVistaPrevia)), "97-aviso-retraso.png");
            typeof(StudioViewModel).GetProperty(nameof(_vm.LagText))!.SetValue(_vm, ""); // el de verdad vuelve en la próxima medida
        }
        catch (Exception ex) { AppLog.Error("Autotest orden de escenas", ex); _failures.Add("orden de escenas: excepción: " + ex.Message); }
        finally
        {
            list.PreviewMouseMove -= move; list.PreviewMouseMove += move;
            _vm.PropertyChanged -= Count;
            _vm.SelectedScene = keep;
            foreach (var s in added) _vm.RemoveScene(s);
            for (int i = 0; i < order.Count; i++) _vm.MoveSceneTo(order[i], i); // como estaban
            await Task.Delay(300);
        }

        void Press(UIElement on) => Click(on, "Button1Press");
        void Release(UIElement on) => Click(on, "Button1Release");

        // Por la entrada de WPF, como si viniera de Windows. Levantar los eventos a mano engaña: así pasaba una prueba de
        // doble clic que con el ratón no funcionaba (WPF no manda el clic normal si el previo ya se atendió).
        void Click(UIElement on, string action)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            Type T(string name) => typeof(InputManager).Assembly.GetType("System.Windows.Input." + name, throwOnError: true)!;
            var from = PresentationSource.FromVisual(_window)!;
            var at = from.CompositionTarget.TransformToDevice.Transform(on.TranslatePoint(new Point(60, on.RenderSize.Height / 2), (UIElement)from.RootVisual));
            foreach (string a in at == mouseAt ? new[] { action } : new[] { "Activate, AbsoluteMove", action })
            {
                object report = Activator.CreateInstance(T("RawMouseInputReport"), any, null,
                    new[] { InputMode.Foreground, Environment.TickCount, from, Enum.Parse(T("RawMouseActions"), a), (int)at.X, (int)at.Y, 0, IntPtr.Zero }, null)!;
                var e = (InputEventArgs)Activator.CreateInstance(T("InputReportEventArgs"), any, null, new[] { InputManager.Current.PrimaryMouseDevice, report }, null)!;
                e.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", any)!.GetValue(null)!;
                InputManager.Current.ProcessInput(e);
            }
            mouseAt = at;
        }

        void Drag(SceneVM s, int gap) { Line(s, gap); Send(DragDrop.DropEvent, s, gap); }
        void Line(SceneVM s, int gap)
        {
            Send(DragDrop.DragOverEvent, s, gap);
            if (_window.RayaEscenas.Visibility != Visibility.Visible) _failures.Add("orden de escenas: al arrastrar no salió la raya");
        }
        void Send(RoutedEvent ev, SceneVM s, int gap)
        {
            list.UpdateLayout();
            double y = list.ActualHeight;
            for (double t = 0; t <= list.ActualHeight; t += 2) if (MainWindow.GapAt(list, t).Gap == gap) { y = t + 1; break; }
            var args = (DragEventArgs)typeof(DragEventArgs).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0]
                .Invoke(new object[] { new DataObject(typeof(SceneVM), s), DragDropKeyStates.LeftMouseButton, DragDropEffects.Move, list, new Point(40, y) });
            args.RoutedEvent = ev;
            list.RaiseEvent(args);
        }
    }

    // Una parte de la ventana, al doble de tamaño (también sirve en un escritorio que no se ve).
    void Draw(FrameworkElement el, string file)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            var box = new Rect(0, 0, el.ActualWidth, el.ActualHeight);
            dc.DrawRectangle((Brush)_window.FindResource("B.Tarjeta"), null, box);
            dc.DrawRectangle(new VisualBrush(el) { Stretch = Stretch.None }, null, box);
        }
        var bmp = new RenderTargetBitmap((int)(el.ActualWidth * 2), (int)(el.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bmp.Render(v);
        Screenshot.SavePng(bmp, System.IO.Path.Combine(_o.OutDir, file));
    }

    /// <summary>--windows-vc sin el nuestro al lado: la app abre y el aviso ofrece la descarga oficial.</summary>
    async Task<int> CheckVcRuntimeNotice()
    {
        await Task.Delay(500);
        if (_vm.Banner == null || _vm.Banner != _vm.VcRuntimeNotice) _failures.Add($"Visual C++: el aviso dice «{_vm.Banner}»");
        if (!_window.BotonVisualC.IsVisible) _failures.Add("Visual C++: el aviso no enseña el botón de Microsoft");
        else Draw(_window.Aviso, "98-aviso-visual-c.png");
        _result["aviso_visual_c"] = _vm.Banner;
        _vm.Banner = "otro";
        if (_window.BotonVisualC.Visibility == Visibility.Visible) _failures.Add("Visual C++: el botón se quedó en otro aviso");
        return _failures.Count == 0 ? 0 : 2;
    }
}
