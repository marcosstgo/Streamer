namespace StreamerPro4.Core;

/// <summary>Dónde descansa una letra: centro, ancho, línea, palabra (contando desde la primera del título) y su puesto.</summary>
public readonly record struct TitleLetter(double Cx, double Cy, double W, int Line, int Word, int Index);
public readonly record struct TitleLine(double X0, double X1, double Base, double Cap);
/// <summary>El reloj de la cuenta regresiva: el centro de sus cinco puestos (dos números, los dos puntos y dos números), su caja y de cuánto sale.</summary>
public sealed record TitleClock(double[] X, double Slot, double Y0, double Y1, double Base, int Seconds);
/// <summary>Un puesto del reloj: el número que está (o llega) y el que se va, si hay (-1 = no). El 10 son los dos puntos. Off: corrido de su sitio.</summary>
public readonly record struct TitleDigit(int Now, double NowOff, int Old, double OldOff, double Alpha, double Dy);
/// <summary>Una cinta: giro, centro, desde y hasta dónde llega (a lo largo de ella) y cuánto ha corrido la frase.</summary>
public readonly record struct TitleRibbon(double Rot, double Cy, double From, double To, double Scroll);

/// <summary>Las letras ya acomodadas en el cuadro y lo que ocupan (de la mayúscula de arriba a la base de abajo).</summary>
public sealed record TitlePlan(TitleLetter[] Letters, TitleLine[] Lines, double Size)
{
    public double X0 { get; } = Lines.Length == 0 ? 0 : Lines.Min(l => l.X0);
    public double X1 { get; } = Lines.Length == 0 ? 0 : Lines.Max(l => l.X1);
    public double Y0 { get; } = Lines.Length == 0 ? 0 : Lines[0].Base - Lines[0].Cap;
    public double Y1 { get; } = Lines.Length == 0 ? 0 : Lines[^1].Base;
    /// <summary>Hasta dónde baja la tinta (los rabitos de g, p, q).</summary>
    public double Low { get; init; }
    /// <summary>Hasta dónde sube la tinta (las tildes).</summary>
    public double High { get; init; }
    /// <summary>De aquí para abajo es la línea chiquita.</summary>
    public double SubY { get; init; } = 1e5;
    /// <summary>Cintas: cada cuánto se repite la frase.</summary>
    public double Repeat { get; init; }
    public TitleClock? Clock { get; init; }
}

/// <summary>Cómo se ve una letra en un instante. Blur: 0 nítida, 1 desenfocada. Flash: destello blanco. Under: la copia de atrás.</summary>
public struct TitlePose
{
    public double Dx, Dy, Sx, Sy, Rot, Alpha, Blur, Glow, Flash, Dim, Under;
    /// <summary>Teñida del color del brillo (0..1).</summary>
    public double Tint;
    /// <summary>Enseña otra letra del mismo título en este puesto (su número + 1); 0 = la suya.</summary>
    public int As;
    /// <summary>Fuera de estas alturas no se ve (para las que suben desde detrás de una línea).</summary>
    public double ClipY0, ClipY1;
    public static TitlePose Rest => new() { Sx = 1, Sy = 1, Alpha = 1, Glow = 1, Under = 1, ClipY0 = -1e4, ClipY1 = 1e4 };
}

/// <summary>Cómo se pinta un adorno (el número es el que lee la tarjeta).</summary>
public enum TitleBarLook { Plain, Fade, Stripes, Glass, Shadow }

/// <summary>Un adorno: rectángulo redondeado del segundo color; Fade = se va borrando hacia los lados.</summary>
public readonly record struct TitleBar(double X0, double Y0, double X1, double Y1, double Radius, double Alpha, bool Fade)
{
    /// <summary>Lados inclinados (cuánto se corre en x por cada punto que baja) y si va del color oscuro del estilo.</summary>
    public double Slant { get; init; }
    public bool Dark { get; init; }
    public TitleBarLook Look { get; init; } = Fade ? TitleBarLook.Fade : TitleBarLook.Plain;
    /// <summary>Girado alrededor de su centro; Glint: hacia dónde está el reflejo del vidrio.</summary>
    public double Rot { get; init; }
    public double Glint { get; init; }
}

/// <summary>Lo que cambia para todo el título: el adorno, la franja de brillo (su x, o NaN), el temblor y la fase de la ola.</summary>
public readonly record struct TitleScene(TitleBar? Bar, double Shine, double ShakeX, double ShakeY, double Phase)
{
    /// <summary>Adornos que van por delante de las letras.</summary>
    public TitleBar? Front { get; init; }
    public TitleBar? Front2 { get; init; }
    /// <summary>Las letras se ven solo hasta esta x (WipeX), con la orilla suave e inclinada, y encendida cerca de ella.</summary>
    public double WipeX { get; init; } = 1e5;
    public double WipeSoft { get; init; } = 2;
    public double WipeSlant { get; init; }
    public double EdgeWidth { get; init; } = 1;
    public double Edge { get; init; }
    /// <summary>Falla digital: qué parte de las franjas se corre (0..1), cuál es el sorteo y cuánto se separan los colores.</summary>
    public double Glitch { get; init; }
    public double GlitchSeed { get; init; }
    public double Split { get; init; }
    public TitleScene() : this(null, double.NaN, 0, 0, 0) { }
}

/// <summary>
/// La entrada de cada estilo y lo que sigue haciendo después. Solo cuentas: corre en el hilo de gráficos, sin reservar memoria.
/// Los tiempos son segundos desde que el título aparece.
/// </summary>
public static class TitleMotion
{
    static double C(double v) => Math.Clamp(v, 0, 1);
    static double Out(double v) => 1 - Math.Pow(1 - C(v), 3);
    static double Out5(double v) => 1 - Math.Pow(1 - C(v), 5);
    static double Smooth(double v) { v = C(v); return v * v * (3 - 2 * v); }
    static double Bounce(double v) { v = C(v) - 1; return 1 + 2.4 * v * v * v + 1.4 * v * v; }
    static double Rnd(double i, double k = 0) { double v = Math.Sin(i * 127.1 + k * 311.7) * 43758.5453; return v - Math.Floor(v); }
    /// <summary>El paso entre letras: el del estilo, pero en un texto largo la entrada no se hace eterna.</summary>
    static double Step(double step, int n, double most = 1.1) => Math.Min(step, most / Math.Max(1, n));

    const double ShineEvery = 9;
    /// <summary>Cuándo pasa la primera franja de brillo y lo que tarda (0 = ese estilo no lleva).</summary>
    static (double At, double Takes) Shine(int style) => Titles.Styles[style].Id switch { Titles.Elegant => (1.6, 1.3), Titles.Cinema => (1.6, 1.6), Titles.Gold => (1.5, 1.2), _ => (0, 0) };

    /// <summary>Un segundo en que la entrada ya terminó y no pasa ningún brillo: así se ve el título estático.</summary>
    public const double Still = 5;

    /// <summary>¿En ese segundo ya no se mueve nada? Entonces no hace falta volver a dibujarlo.</summary>
    public static bool Quiet(int style, double t)
    {
        switch (Titles.Styles[style].Id)
        {
            case Titles.Modern: case Titles.Impact: case Titles.Code: case Titles.Arcade: return t > 3.2;
            case Titles.Block: return t > 1.4;
            case Titles.Signature: case Titles.Scanner: return t > 2.3;
            case Titles.Elegant: case Titles.Cinema: case Titles.Gold:
                var (at, takes) = Shine(style);
                return t > 3.6 && (t - at) % ShineEvery > takes;
            case Titles.Neon: return t > 1.5 && (t % 7 is < 3 or > 3.45);           // hasta que falla una letra
            case Titles.Gamer: return t > 1 && GlitchAt(t) <= 0;                      // hasta la próxima falla
            case Titles.Glass: return t > 2.4 && (t < 6 || (t - 6) % 9 > GlintTakes); // hasta que el reflejo da otra vuelta
            case Titles.Spin: return t > 2.6 && (t < 6 || (t - 6) % 8 > 1.9);         // hasta la próxima vuelta
            default: return false; // siguen vivos: ola, vaivén, cursor
        }
    }

    /// <summary>La falla: fuerte al entrar y un golpecito cada seis segundos.</summary>
    static double GlitchAt(double t)
    {
        double hit = t < 2 ? 1 : Math.Abs((t - 2.5 + 3) % 6 - 3) / .14;
        return t < .15 ? 0 : C(1 - (t - .15) / .75) + .7 * C(1 - hit);
    }
    const double GlintTakes = 2.6, GlintRest = -2.2;

    // ------------------------------------------------------------------ la cuenta regresiva

    /// <summary>Lo que tarda en entrar; ahí empieza a contar. Turn: lo que tarda en caer un número.</summary>
    const double CountFrom = 1, Turn = .38;

    /// <summary>El segundo que se dibuja: los números solo se mueven al principio de cada segundo, y al llegar a cero ya no.</summary>
    static double CountFrame(TitlePlan p, double t)
    {
        if (p.Clock is not { } c) return Still;
        double u = t - CountFrom, sec = Math.Floor(u);
        return sec >= c.Seconds && u >= c.Seconds + Turn ? CountFrom + c.Seconds + .6 : u - sec >= Turn ? CountFrom + sec + .6 : t;
    }
    /// <summary>Sin animación también cuenta: de un número al otro, sin moverse.</summary>
    public static double StillFrame(TitlePlan p, double t) => p.Clock is { } c ? CountFrom + Math.Min(c.Seconds, Math.Floor(t)) + .6 : Still;

    /// <summary>Lo que falta en ese instante, de 1 a 0 (la línea de abajo).</summary>
    public static double CountLeft(TitleClock c, double t)
    {
        double u = Math.Max(0, t - CountFrom), sec = Math.Min(c.Seconds, Math.Floor(u));
        return C((c.Seconds - sec + (sec == 0 ? 0 : 1 - Out5((u - sec) / Turn))) / Math.Max(1, c.Seconds));
    }
    /// <summary>Cuánto ha entrado el reloj (0..1).</summary>
    public static double CountIn(double t, bool still) => still ? 1 : Out5((t - .2) / .7);

    public static TitleDigit Digit(TitleClock c, int slot, double t, bool still)
    {
        double q = still ? 1 : Out5((t - .25 - slot * .05) / .5), u = Math.Max(0, t - CountFrom), sec = Math.Min(c.Seconds, Math.Floor(u));
        int left = c.Seconds - (int)sec, now = Place(left, slot), old = sec == 0 ? now : Place(left + 1, slot);
        double k = Out5((u - sec) / Turn), h = c.Y1 - c.Y0;
        return now == old || k >= 1 || still ? new(now, 0, -1, 0, q, (1 - q) * 60) : new(now, -h * (1 - k), old, h * k, q, (1 - q) * 60);
    }
    static int Place(int seconds, int slot) => slot switch { 0 => seconds / 600 % 10, 1 => seconds / 60 % 10, 2 => 10, 3 => seconds % 60 / 10, _ => seconds % 10 };

    // ------------------------------------------------------------------ las cintas

    /// <summary>De la que va atrás a la del frente. Cruzan todo el cuadro, y la frase corre en sentidos contrarios.</summary>
    public static TitleRibbon Ribbon(int which, double t, bool still)
    {
        const double Half = 1100;
        double k = still ? 1 : Out5((t - (which == 0 ? .15 : .35)) / .9), reach = -Half + 2 * Half * k, run = still ? 0 : t;
        return which == 0 ? new(.085, Titles.Height / 2 + 62, -Half, reach, run * 150) : new(-.10, Titles.Height / 2 - 62, -reach, Half, -run * 190);
    }

    /// <summary>El segundo que hay que dibujar: mientras se vea igual devuelve siempre el mismo, y así no se vuelve a dibujar.</summary>
    public static double Frame(int style, TitlePlan p, double t)
    {
        if (Quiet(style, t)) return Still;
        if (Titles.Styles[style].Counts) return t > 2.2 ? CountFrame(p, t) : t;
        // Ya escribió todo: solo prende y apaga el cursor.
        if (Titles.Styles[style].Id == Titles.Typewriter && t > (p.Letters.Length == 0 ? 0 : TypedAt(p, p.Letters.Length - 1)) + .4) return t % .9 < .5 ? 9.1 : 9.7;
        return t;
    }

    public static TitleScene Scene(int style, TitlePlan p, double t, bool still = false)
    {
        if (still) t = Still;
        TitleBar? bar = null;
        double shine = double.NaN, sx = 0, sy = 0;
        var (at, takes) = Shine(style);
        if (takes > 0 && !still && t >= at && (t - at) % ShineEvery is var q && q < takes) shine = p.X0 - 300 + (p.X1 - p.X0 + 600) * (q / takes);
        double mid = (p.X0 + p.X1) / 2, u = p.Size;
        // La caja con todas las tildes y rabitos adentro.
        double top = Math.Min(p.Y0 - u * .165, p.High - u * .06), low = Math.Max(p.Y1 + u * .165, p.Low + u * .06);
        switch (Titles.Styles[style].Id)
        {
            case Titles.Block when p.Letters.Length > 0:
            {
                // Una cinta corre de lado a lado y detrás de ella queda la caja con el texto.
                double a = p.X0 - 50, w = p.X1 - p.X0 + 100, ahead = a + w * Out5((t - .15) / .55), behind = a + w * Out5((t - .62) / .6);
                if (t >= Still) behind = ahead;
                return new TitleScene(behind - a > 1 ? new TitleBar(a, top, behind, low, 0, 1, false) { Slant = .06, Dark = true } : null, double.NaN, 0, 0, 0)
                {
                    Front = ahead - behind > 1 ? new TitleBar(behind, top, ahead, low, 0, 1, false) { Slant = .06 } : null, // La orilla del texto se inclina alrededor del medio de las letras y la cinta alrededor del medio de la caja: que caigan en la misma línea.
                    WipeX = still || t > 1.4 ? 1e5 : behind + ((top + low) - (p.Y0 + p.Y1)) / 2 * .06, WipeSlant = .06,
                };
            }
            case Titles.Gamer when p.Letters.Length > 0:
            {
                double w = (mid - p.X0 + u * .19) * Out5((t - .15) / .35), y = Math.Min(Math.Max(p.Y1 + u * .27, p.Low + u * .10), Titles.Height - 20), x0 = Math.Max(4, mid - w), x1 = Math.Min(Titles.Width - 4, mid + w);
                double hit = still ? 0 : GlitchAt(t);
                return new TitleScene(w > 1 ? new TitleBar(x0, y - u * .024, x1, y + u * .024, 0, 1, false) { Look = TitleBarLook.Stripes } : null, double.NaN, 0, 0, 0)
                {
                    Glitch = .75 * Math.Min(1, hit), GlitchSeed = hit > 0 ? Math.Floor(t * 24) % 997 : 0, Split = u * (.019 + .12 * Math.Min(1, hit)),
                };
            }
            case Titles.Glass when p.Letters.Length > 0:
            {
                double k = Out5((t - .15) / .8), dy = 60 * (1 - k), side = Math.Min(90, u * .6), room = Math.Min(60, u * .42);
                if (k <= 0) break;
                double turn = still || t < 6 ? 0 : Smooth((t - 6) % 9 / GlintTakes) * Math.PI * 2;
                double y0 = Math.Max(20, Math.Min(p.Y0, p.High) - room), y1 = Math.Min(Titles.Height - 20, Math.Max(p.Y1, p.Low) + room);
                return new TitleScene(new TitleBar(Math.Max(20, p.X0 - side), Math.Min(y0 + dy, Titles.Height - 40), Math.Min(Titles.Width - 20, p.X1 + side), Math.Min(y1 + dy, Titles.Height - 20), Math.Min(46, (y1 - y0) / 2), k, false) { Look = TitleBarLook.Glass, Dark = true, Glint = GlintRest + turn }, double.NaN, 0, 0, 0);
            }
            case Titles.Signature when !still && t < 2.3:
            {
                double k = Smooth((t - .2) / 1.7), m = .32 * ((p.Y1 - p.Y0) / 2 + u) + 70;
                return new TitleScene(null, double.NaN, 0, 0, 0) { WipeX = p.X0 - m + (p.X1 - p.X0 + 2 * m + 60) * k, WipeSoft = 60, WipeSlant = .32, EdgeWidth = 60, Edge = 1.6 * C((1 - k) * 6) };
            }
            case Titles.Scanner when !still && t < 2.3:
            {
                double k = Smooth((t - .2) / 1.15), x = p.X0 - 50 + (p.X1 - p.X0 + 100) * k, on = C(k * 20) * C((1 - k) * 20);
                return new TitleScene(null, double.NaN, 0, 0, 0)
                {
                    WipeX = k >= 1 ? 1e5 : x, EdgeWidth = 170, Edge = 0,
                    Front = on > 0 ? new TitleBar(x - 38, top, x + 38, low, 0, .6 * on, true) : null, Front2 = on > 0 ? new TitleBar(x - 2.5, top, x + 2.5, low, 2, on, false) : null,
                };
            }
            case Titles.Elegant:
            {
                double w = (p.X1 - p.X0) * .36 * Out5((t - .9) / 1.1), y = Math.Min(Math.Max(p.Y1 + u * .30, p.Low + u * .10), Titles.Height - 14);
                if (w > 1) bar = new TitleBar(mid - w, y - 1.5, mid + w, y + 1.5, 1, 1, true);
                break;
            }
            case Titles.Modern:
            {
                double k = Out5((t - .1) / .7), y = (p.Y0 + p.Y1) / 2, h = (p.Y1 - p.Y0 + u * .42) / 2 * k, x = p.X0 - 52;
                if (k > .01) bar = new TitleBar(x - 6, y - h, x + 6, y + h, 6, 1, false);
                break;
            }
            case Titles.Typewriter when p.Letters.Length > 0:
            {
                int typed = 0;
                while (typed < p.Letters.Length && t >= TypedAt(p, typed)) typed++;
                double done = TypedAt(p, p.Letters.Length - 1);
                if (still || t < .1 || !(t < done + .4 || t % .9 < .5)) break;
                var l = p.Letters[Math.Max(0, typed - 1)];
                double x = typed == 0 ? l.Cx - l.W / 2 : l.Cx + l.W / 2 + u * .10, b = p.Lines[l.Line].Base;
                bar = new TitleBar(x, b - u * .67, x + Math.Max(4, u * .068), b + u * .10, 3, 1, false);
                break;
            }
            case Titles.Impact when !still:
                for (int w = 0; w <= (p.Letters.Length == 0 ? -1 : p.Letters[^1].Word); w++)
                {
                    double hit = t - .2 - w * WordStep(p) - .24;
                    if (hit is >= 0 and < .25) { double a = 13 * (1 - hit / .25) * Math.Sin(hit * 90); sx += a * .6; sy += a; }
                }
                break;
        }
        return new TitleScene(bar, shine, sx, sy, still ? 0 : t);
    }

    /// <summary>Cuándo cae cada tecla: con ritmo disparejo, pero nunca antes que la anterior.</summary>
    internal static double TypedAt(TitlePlan p, int i)
    {
        double step = Step(.095, p.Letters.Length, 3.2);
        return .4 + i * step + Rnd(i, 2) * Math.Min(.05, step * .9);
    }
    static double WordStep(TitlePlan p) => Step(.24, p.Letters.Length == 0 ? 1 : p.Letters[^1].Word + 1, 1.6);

    public static void Poses(int style, TitlePlan p, double t, Span<TitlePose> to, bool still = false)
    {
        int n = p.Letters.Length;
        if (still) t = Still;
        double mid = (p.X0 + p.X1) / 2, u = p.Size;
        for (int i = 0; i < n; i++)
        {
            var l = p.Letters[i];
            var o = TitlePose.Rest;
            switch (still ? "" : Titles.Styles[style].Id)
            {
                case Titles.Elegant:
                {
                    double k = Out((t - .25 - i * Step(.085, n)) / 1.1);
                    o.Dx = (l.Cx - mid) * .16 * (1 - k); o.Dy = 26 * (1 - k); o.Alpha = o.Under = k; o.Blur = C(1.2 * (1 - k));
                    break;
                }
                case Titles.Modern:
                {
                    double k = Out5((t - .45 - i * Step(.026, n)) / .75), hide = u * 1.45;
                    var line = p.Lines[l.Line];
                    o.Dy = (1 - k) * hide; o.ClipY0 = line.Base - line.Cap - u * .40; o.ClipY1 = line.Base + u * .36; if (k <= 0) o.Alpha = 0;
                    if (k >= 1) { o.ClipY0 = -1e4; o.ClipY1 = 1e4; }
                    break;
                }
                case Titles.Neon:
                {
                    double q = t - .25 - Rnd(i, 3) * .7, on = q < 0 ? 0 : q > .5 ? 1 : Rnd(Math.Floor(q * 22), i) > .45 ? 1 : .12;
                    // De vez en cuando una letra falla un momento, como los de verdad.
                    double cycle = Math.Floor(t / 7), f = t - cycle * 7 - 3;
                    if (n > 0 && i == (int)(Rnd(cycle, 9) * n) && f is > 0 and < .4) on = Rnd(Math.Floor(f * 20), cycle + 5) > .5 ? 1 : .15;
                    o.Alpha = o.Glow = on; o.Under = C(t / .3);
                    break;
                }
                case Titles.Cinema:
                {
                    double k = Smooth((t - .2 - Rnd(i) * .9) / .9), e = 1 - .06 * Math.Pow(1 - C(t / 3.5), 2);
                    o.Dx = (l.Cx - mid) * (e - 1); o.Sx = o.Sy = e; o.Alpha = o.Under = k; o.Blur = C(1 - k * 1.1);
                    break;
                }
                case Titles.Cheerful:
                {
                    double v = (t - .25 - i * Step(.06, n)) / .55, k = Bounce(v);
                    o.Dy = (1 - k) * u * .55 + 5 * Math.Sin(t * 3 - i * .55) * C(t - 1.4); o.Sx = o.Sy = Math.Max(.02, k); o.Rot = (1 - k) * -.35;
                    o.Alpha = o.Under = v <= 0 ? 0 : C(v * 4);
                    break;
                }
                case Titles.Impact:
                {
                    double v = (t - .2 - l.Word * WordStep(p)) / .24, k = v < 1 ? Math.Pow(C(v), 3) : 1, e = 1 + 1.5 * (1 - k), after = (v - 1) * .24;
                    double mx = WordMiddle(p, i);
                    o.Dx = (l.Cx - mx) * (e - 1); o.Sx = o.Sy = e; o.Alpha = v <= 0 ? 0 : C(v * 2); o.Under = v >= 1 ? 1 : 0; o.Blur = C(1 - k);
                    if (after > 0) o.Flash = C(1 - after / .4);
                    break;
                }
                case Titles.Wave:
                {
                    double v = (t - .25 - i * Step(.07, n)) / .8, k = Bounce(v);
                    o.Dy = (1 - k) * -u * .5 + u * .043 * Math.Sin(t * 2.6 - i * .7) * C(t - .8); o.Alpha = o.Under = v <= 0 ? 0 : C(v * 3); o.Blur = C(1 - v * 1.6);
                    break;
                }
                case Titles.Spin:
                {
                    double k = Out((t - .25 - i * Step(.09, n)) / 1.0), again = t < 6 ? 0 : Smooth(((t - 6) % 8 - i * Step(.07, n)) / .7);
                    double a = (1 - k) * Math.PI * 1.5 + again * Math.PI * 2, w = Math.Abs(Math.Cos(a));
                    o.Sx = Math.Max(.02, w); o.Sy = 1 + .05 * (1 - w); o.Alpha = o.Under = C(k * 3); o.Dim = .45 * (1 - w);
                    break;
                }
                case Titles.Block:
                    o.Alpha = o.Under = t > .62 ? 1 : 0;
                    break;
                case Titles.Signature: case Titles.Scanner:
                    o.Alpha = o.Under = t > .2 ? 1 : 0; // las descubre la orilla
                    if (Titles.Styles[style].Id == Titles.Scanner) o.Tint = .75 * (1 - C((t - .45 - .9 * C((l.Cx - p.X0) / Math.Max(1, p.X1 - p.X0))) / .8));
                    break;
                case Titles.Gamer:
                    o.Alpha = o.Under = t > .15 ? 1 : 0;
                    break;
                case Titles.Glass:
                {
                    double k = Out((t - .45 - i * Step(.025, n)) / .6);
                    o.Dy = 34 * (1 - k); o.Alpha = o.Under = k; o.Blur = 1 - k;
                    break;
                }
                case Titles.Ribbons:
                    o.Alpha = o.Under = C((t - .15) / .5); // el sitio de cada una lo da su cinta
                    break;
                case Titles.Countdown:
                {
                    double k = Out((t - .2 - i * Step(.02, n)) / .5);
                    o.Dy = 26 * (1 - k); o.Alpha = o.Under = k;
                    break;
                }
                case Titles.Gold:
                {
                    double k = Out((t - .25 - i * Step(.08, n)) / .9);
                    o.Dy = (1 - k) * u * .3; o.Sy = Math.Max(.02, Math.Sin(k * Math.PI / 2)); o.Alpha = o.Under = C(k * 2.5);
                    break;
                }
                case Titles.Arcade:
                {
                    // A saltos, como la máquina: 20 cuadros por segundo y de píxel en píxel (la letra tiene 8 de alto).
                    double v = (Math.Floor(t * 20 + 1e-6) / 20 - .25 - i * Step(.07, n, 1.6)) / .45, fall = Math.Min(u * 1.6, Math.Max(0, p.High - 24));
                    double y = v >= 1.35 ? 0 : v < 1 ? -fall * (1 - C(v)) : -Math.Min(fall, u * .25) * Math.Sin(C((v - 1) / .35) * Math.PI);
                    o.Dy = Math.Ceiling(y / (u / 8)) * (u / 8); o.Alpha = o.Under = v > 0 ? 1 : 0;
                    break;
                }
                case Titles.Code:
                {
                    // Pasan otras letras del mismo título hasta que cae la buena.
                    double at = .75 + i * Step(.045, n, 1.6) + Rnd(i, 2) * .25;
                    if (t < .2 + Rnd(i, 1) * .45) { o.Alpha = o.Under = 0; break; }
                    if (t < at) { o.As = 1 + Math.Min(n - 1, (int)(Rnd(i, Math.Floor(t * 18)) * n)); o.Sx = Math.Min(1, (l.W + u * .12) / Math.Max(1, p.Letters[o.As - 1].W)); o.Tint = 1; o.Alpha = .85; }
                    else o.Flash = C(1 - (t - at) / .35);
                    break;
                }
                case Titles.Typewriter:
                {
                    double q = t - TypedAt(p, i);
                    o.Alpha = o.Under = q >= 0 ? 1 : 0; o.Dy = -5 * C(1 - q / .07); o.Flash = C(1 - q / .18);
                    break;
                }
            }
            to[i] = o;
        }
    }

    static double WordMiddle(TitlePlan p, int i)
    {
        int w = p.Letters[i].Word, a = i, b = i;
        while (a > 0 && p.Letters[a - 1].Word == w) a--;
        while (b < p.Letters.Length - 1 && p.Letters[b + 1].Word == w) b++;
        return (p.Letters[a].Cx + p.Letters[b].Cx) / 2;
    }
}
