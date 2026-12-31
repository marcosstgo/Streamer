using System.IO;
using StreamerPro4.Core;
using StreamerPro4.Obs;

namespace StreamerPro4.Services;

public sealed partial class AutoTest
{
    /// <summary>
    /// Bordes animados, medidos en el lienzo: que el borde y el resplandor se muevan (y quieto no), que la voz lo prenda y lo
    /// apague, que el resplandor no se salga de su margen ni toque la imagen, y cuánto cuestan contra el borde quieto.
    /// </summary>
    async Task CheckAnimatedBorders()
    {
        var r = new Dictionary<string, object>();
        _result["bordes"] = r;
        var eng = _vm.Engine!;
        var (cw, ch) = ObsEngine.Canvas;
        var hidden = _vm.Sources.Where(s => s.Visible && !s.Config.IsAudioOnly).ToList();
        foreach (var s in hidden) s.Visible = false;
        var bg = new SourceConfig { Kind = SourceKind.Color, Name = "Fondo de prueba", Settings = { ["color"] = "4280295456" } }; // #202020
        var gray = new SourceConfig { Kind = SourceKind.Color, Name = "Cámara gris de prueba", Settings = { ["color"] = "4286611584" } }; // #808080
        CameraDefaults.Apply(gray, cw, ch);
        ObsStyleFilter.VoiceForTest = -100;
        int gpuErrors = 0;
        void Line(ObsLogLevel level, string t) { if (level == ObsLogLevel.Error) Interlocked.Increment(ref gpuErrors); }
        ObsEngine.Log += Line;
        try
        {
            _vm.AddSource(bg);
            _vm.AddSource(gray);
            await Task.Delay(1500);
            var cam = Find(gray.Id)!;
            SourceStyle Style(string anim, string shape = StyleShapes.Circle) => new()
                { Shape = shape, Shadow = true, Border = true, BorderWidth = 8, BorderAnim = anim, AnimGlow = 1 };

            // Puntos alrededor: en medio del borde y en medio del resplandor (círculo: es fácil saber dónde caen).
            (List<(int R, int G, int B)> Ring, List<(int R, int G, int B)> Glow, (int R, int G, int B) Center, (int R, int G, int B) Far) Read(CanvasShot s)
            {
                var v = _vm.VisibleRect(cam);
                double rad = v.W / 2, px = 8 * ch / 1080.0;
                List<(int, int, int)> Around(double at) => Enumerable.Range(0, 48).Select(i =>
                    s.At(v.CenterX + at * Math.Cos(i * Math.PI / 24), v.CenterY + at * Math.Sin(i * Math.PI / 24))).ToList();
                return (Around(rad - px / 2), Around(rad + 0.02 * v.W), s.At(v.CenterX, v.CenterY), s.At(v.CenterX, v.Y - 0.45 * v.H));
            }
            static double Diff(List<(int R, int G, int B)> a, List<(int R, int G, int B)> b) =>
                a.Zip(b, (x, y) => (Math.Abs(x.R - y.R) + Math.Abs(x.G - y.G) + Math.Abs(x.B - y.B)) / 3.0).Average();
            static double Light(List<(int R, int G, int B)> a) => a.Average(x => (x.R + x.G + x.B) / 3.0);
            CanvasShot Grab() => CanvasShot.Grab(eng) ?? throw new InvalidOperationException("no se pudo leer el lienzo");

            foreach (var anim in BorderAnims.All)
            {
                ObsStyleFilter.VoiceForTest = -100;
                _vm.SetStyle(cam, Style(anim));
                await Task.Delay(700);
                var a = Read(Grab());
                if (anim == BorderAnims.Voice) ObsStyleFilter.VoiceForTest = -12;
                await Task.Delay(500);
                var shot = Grab();
                var b = Read(shot);
                shot.Save(Path.Combine(_o.OutDir, $"97-borde-{anim}.png"));
                double ring = Diff(a.Ring, b.Ring), glow = Diff(a.Glow, b.Glow);
                // El neón casi siempre está fijo: se espera su bajón (cada 6 s).
                for (int i = 0; anim == BorderAnims.Neon && ring <= 3 && i < 90; i++)
                {
                    await Task.Delay(40);
                    var c = Read(Grab());
                    (ring, glow) = (Diff(a.Ring, c.Ring), Diff(a.Glow, c.Glow));
                }
                r[anim] = new { cambia_borde = Math.Round(ring, 1), cambia_resplandor = Math.Round(glow, 1), luz_resplandor = Math.Round(Light(b.Glow), 1), centro = Rgb(b.Center), lejos = Rgb(b.Far) };
                bool moves = anim != BorderAnims.None;
                if (moves != ring > 3) _failures.Add($"bordes: {anim}: el borde cambió {ring:0.0} (se esperaba {(moves ? "que se moviera" : "quieto")})");
                if (moves && glow < 1.5) _failures.Add($"bordes: {anim}: el resplandor no se mueve ({glow:0.0})");
                if (!moves && glow > 1) _failures.Add($"bordes: quieto: hay resplandor ({glow:0.0})");
                if (Math.Abs(b.Center.R - 128) > 4 || Math.Abs(b.Far.R - 32) > 4) _failures.Add($"bordes: {anim}: tocó la imagen o el fondo ({Rgb(b.Center)} · {Rgb(b.Far)})");
            }
            // Callado, se apaga.
            _vm.SetStyle(cam, Style(BorderAnims.Voice));
            ObsStyleFilter.VoiceForTest = -12; await Task.Delay(500); double loud = Light(Read(Grab()).Glow);
            ObsStyleFilter.VoiceForTest = -100; await Task.Delay(1800); double quiet = Light(Read(Grab()).Glow);
            r["voz_fuerte_y_callado"] = $"{loud:0.0} → {quiet:0.0}";
            if (loud - quiet < 10) _failures.Add($"bordes: la voz no apaga el resplandor ({r["voz_fuerte_y_callado"]})");
            // Las otras formas y colores, para mirarlas.
            ObsStyleFilter.VoiceForTest = -14;
            foreach (var (name, tweak) in new (string, Action<SourceStyle>)[]
            {
                ("aurora-esquinas", s => s.Shape = StyleShapes.Rounded),
                ("aurora-corillo-cuadrada", s => { s.Shape = StyleShapes.Square; s.AuroraColors = AuroraPalettes.Corillo; }),
                ("aurora-streamerpro", s => s.AuroraColors = AuroraPalettes.StreamerPro),
                ("luz-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Light; }),
                ("colores-cuadrada", s => { s.Shape = StyleShapes.Square; s.BorderAnim = BorderAnims.TwoColors; }),
                ("fuego-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Fire; }),
                ("neon-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Neon; s.BorderColor = "#FF4FD8"; }),
                ("arcoiris-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Rainbow; }),
                ("electrico-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Electric; s.BorderColor = "#22D3EE"; }),
                ("combate-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Combat; }),
                ("nocturno-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Night; }),
                ("voz-esquinas", s => { s.Shape = StyleShapes.Rounded; s.BorderAnim = BorderAnims.Voice; }),
            })
            {
                var st = Style(BorderAnims.Aurora);
                tweak(st);
                _vm.SetStyle(cam, st);
                await Task.Delay(700);
                Grab().Save(Path.Combine(_o.OutDir, $"97b-{name}.png"));
            }

            // Una fuente transparente por dentro: el resplandor se queda afuera.
            var clear = new SourceConfig { Kind = SourceKind.Color, Name = "Transparente de prueba", Settings = { ["color"] = "8421504" } }; // alfa 0
            CameraDefaults.Apply(clear, cw, ch);
            cam.Visible = false;
            _vm.AddSource(clear);
            await Task.Delay(500);
            var empty = Find(clear.Id)!;
            var inside = new Dictionary<string, string>();
            foreach (var anim in BorderAnims.All.Skip(1))
            {
                var st = Style(anim); st.Shadow = false;
                _vm.SetStyle(empty, st);
                await Task.Delay(250);
                var v = _vm.VisibleRect(empty);
                var c = Grab().At(v.CenterX + v.W * 0.2, v.CenterY);
                inside[anim] = Rgb(c);
                if (Math.Abs(c.R - 32) + Math.Abs(c.G - 32) + Math.Abs(c.B - 32) > 6) _failures.Add($"bordes: {anim}: pinta por dentro de lo transparente ({Rgb(c)})");
            }
            r["por_dentro_transparente"] = inside;
            _vm.RemoveSource(empty);
            cam.Visible = true;

            // Costo: combate y electricidad (los más pesados) contra el mismo borde quieto, tres rondas.
            var still = new List<double>(); var combat = new List<double>(); var bolts = new List<double>();
            for (int i = 0; i < 3; i++)
            {
                _vm.SetStyle(cam, Style(BorderAnims.None)); await Task.Delay(500); still.Add(await FrameMedianMs(6));
                _vm.SetStyle(cam, Style(BorderAnims.Combat)); await Task.Delay(500); combat.Add(await FrameMedianMs(6));
                _vm.SetStyle(cam, Style(BorderAnims.Electric)); await Task.Delay(500); bolts.Add(await FrameMedianMs(6));
            }
            r["cuadro_ms"] = new { quieto = still, combate = combat, electricidad = bolts };
            if (ObsStyleFilter.EffectFailed) _failures.Add("bordes: el efecto no compiló");

            // El panel, por los controles de verdad.
            _vm.SelectedSource = cam;
            _window.RefreshSourceBar();
            _window.BotonEstilo.IsChecked = true;
            await Task.Delay(600);
            foreach (var anim in BorderAnims.All)
            {
                _window.Animaciones.Children.OfType<System.Windows.Controls.RadioButton>().First(b => (string)b.Tag == anim).IsChecked = true;
                await Task.Delay(250);
                if (cam.Config.Style?.BorderAnim != anim) _failures.Add($"bordes: el botón «{anim}» dejó «{cam.Config.Style?.BorderAnim}»");
                ShotPopup(_window.PanelEstilo.Child, $"98-panel-{anim}.png");
            }
            _window.BotonEstilo.IsChecked = false;
            r["errores_de_la_tarjeta"] = gpuErrors;
            if (gpuErrors > 0) _failures.Add($"bordes: libobs dio {gpuErrors} errores al dibujar");
        }
        finally
        {
            ObsEngine.Log -= Line;
            ObsStyleFilter.VoiceForTest = double.NaN;
            foreach (var id in new[] { gray.Id, bg.Id }) if (Find(id) is { } s) _vm.RemoveSource(s);
            foreach (var s in hidden) s.Visible = true;
        }
    }
}
