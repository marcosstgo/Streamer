using System.Text.Json.Serialization;

namespace StreamerPro4.Core;

/// <summary>Los estilos del anuncio en pantalla.</summary>
public static class AdStyles
{
    public const string Card = "tarjeta", Strip = "franja", Logo = "logo", Qr = "qr";
    public static readonly string[] All = { Card, Strip, Logo, Qr };
    public static string Normalize(string? s) => All.Contains(s) ? s! : Strip;
}

/// <summary>Dónde sale. La franja y el logo solo miran arriba o abajo.</summary>
public static class AdPlaces
{
    public const string TopLeft = "arriba-izq", TopRight = "arriba-der", BottomLeft = "abajo-izq", BottomRight = "abajo-der";
    public static readonly string[] All = { TopLeft, TopRight, BottomLeft, BottomRight };
    public static string Normalize(string? s) => All.Contains(s) ? s! : BottomLeft;
    public static bool Top(string s) => s is TopLeft or TopRight;
    public static bool Right(string s) => s is TopRight or BottomRight;
}

/// <summary>Un anuncio: lo que dice y cómo se ve. De fábrica anuncia Streamer Pro.</summary>
public sealed class AdSettings
{
    public const string DefaultName = "Streamer Pro", DefaultText = "Transmite gratis a Twitch y Corillo",
        DefaultLink = "corillo.live/streamer-pro", DefaultQrTitle = "Pruébalo gratis", DefaultAccent = "#FF6A3D", DefaultBack = "#0B1B4F";
    public const int MaxName = 40, MaxText = 80, MaxLink = 200;

    /// <summary>No cambia nunca: por él lo busca la tecla del Stream Deck.</summary>
    public string Id { get; set; } = "";
    public string Style { get; set; } = AdStyles.Strip;
    public string Name { get; set; } = DefaultName;
    public string Text { get; set; } = DefaultText;
    public string Link { get; set; } = DefaultLink;
    public string QrTitle { get; set; } = DefaultQrTitle;
    /// <summary>Imagen del logo; null = el de Streamer Pro.</summary>
    public string? LogoPath { get; set; }
    public string Accent { get; set; } = DefaultAccent;
    public string Back { get; set; } = DefaultBack;
    public string Place { get; set; } = AdPlaces.BottomLeft;
    /// <summary>Segundos en pantalla, con la entrada y la salida.</summary>
    public int Seconds { get; set; } = 8;
    public bool Sound { get; set; } = true;
    /// <summary>Entra en los turnos (el botón y la salida automática). Apagado, solo sale desde su tecla del Stream Deck o al probarlo.</summary>
    public bool InTurn { get; set; } = true;
    /// <summary>Solo para leer los ajustes de cuando había un anuncio nada más; ahora van en <see cref="AdBook"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Auto { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EveryMinutes { get; set; }

    public AdSettings Normalize()
    {
        Style = AdStyles.Normalize(Style);
        Place = AdPlaces.Normalize(Place);
        Name = Clean(Name, MaxName); Text = Clean(Text, MaxText); QrTitle = Clean(QrTitle, MaxName); Link = Clean(Link, MaxLink);
        if (string.IsNullOrWhiteSpace(LogoPath)) LogoPath = null;
        Accent = SourceStyle.TryParseColor(Accent, out _, out _, out _) ? Accent : DefaultAccent;
        Back = SourceStyle.TryParseColor(Back, out _, out _, out _) ? Back : DefaultBack;
        Seconds = Math.Clamp(Seconds, 5, 30);
        return this;
    }

    /// <summary>Con qué nombre sale en las listas (el código QR no enseña el nombre: ahí manda su título).</summary>
    [JsonIgnore] public string Label => (Style == AdStyles.Qr ? new[] { QrTitle, ShownLink(Link) } : new[] { Name, Text, ShownLink(Link) }).FirstOrDefault(s => s.Length > 0) ?? "";

    public AdSettings Copy() => (AdSettings)MemberwiseClone();

    static string Clean(string? s, int max)
    {
        s = string.Join(" ", (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= max ? s : s[..max].TrimEnd();
    }

    /// <summary>El enlace como se lee en pantalla: sin «https://», sin «www.» y sin «/» al final.</summary>
    public static string ShownLink(string link)
    {
        foreach (var p in new[] { "https://", "http://" })
            if (link.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { link = link[p.Length..]; break; }
        if (link.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) link = link[4..];
        return link.TrimEnd('/');
    }

    /// <summary>El enlace como va en el código QR (con «https://» si no lo trae). "" si no hay.</summary>
    public static string FullLink(string link) =>
        link.Length == 0 ? "" : link.Contains("://") || link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || link.StartsWith("tel:", StringComparison.OrdinalIgnoreCase) ? link : "https://" + link;

    /// <summary>¿Hay con qué hacer este estilo? El código QR necesita un enlace; los demás, un nombre o un texto.</summary>
    public bool CanShow(string style) => style switch
    {
        AdStyles.Qr => Link.Length > 0 && QrCode.Encode(FullLink(Link)) != null,
        AdStyles.Logo => Name.Length > 0,
        AdStyles.Card => Name.Length > 0 || Text.Length > 0,
        _ => Name.Length > 0 || Text.Length > 0 || Link.Length > 0,
    };
}

/// <summary>Los anuncios guardados y cuándo salen solos. Siempre hay por lo menos uno.</summary>
public sealed class AdBook
{
    public const int Max = 10;
    public List<AdSettings> Items { get; set; } = new();
    /// <summary>Que salgan solos, por turnos, mientras se transmite.</summary>
    public bool Auto { get; set; }
    public int EveryMinutes { get; set; } = 15;

    public AdBook Normalize()
    {
        Items = (Items ?? new()).Where(a => a != null).Take(Max).ToList();
        if (Items.Count == 0) Items.Add(new());
        var ids = new HashSet<string>();
        foreach (var a in Items)
        {
            a.Normalize();
            if (string.IsNullOrWhiteSpace(a.Id) || !ids.Add(a.Id)) ids.Add(a.Id = NewId());
            a.Auto = null; a.EveryMinutes = null;
        }
        EveryMinutes = Math.Clamp(EveryMinutes, 1, 120);
        return this;
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    public AdBook Copy() => new() { Items = Items.Select(a => a.Copy()).ToList(), Auto = Auto, EveryMinutes = EveryMinutes };

    /// <summary>El de los ajustes de cuando había uno solo.</summary>
    public static AdBook From(AdSettings old) => new() { Items = { old }, Auto = old.Auto ?? false, EveryMinutes = old.EveryMinutes ?? 15 };

    public AdSettings? Find(string? id) => Items.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// A cuál le toca después de <paramref name="lastId"/>: el siguiente que esté en los turnos y tenga con qué salir, y vuelta a
    /// empezar. null si no hay ninguno.
    /// </summary>
    public AdSettings? Next(string? lastId)
    {
        int last = Items.FindIndex(a => a.Id == lastId);
        for (int i = 1; i <= Items.Count; i++)
            if (Items[(last + i) % Items.Count] is { InTurn: true } a && a.CanShow(a.Style)) return a;
        return null;
    }
}

/// <summary>Los pedazos con que se arma el anuncio. Cada uno es una imagen ya dibujada; la animación solo los mueve.</summary>
public enum AdPiece { Logo, Back, Name, Text, Link, Line, Edge, Shine, Pill, Dot, DotAccent, Play, Qr, QrHelp }

/// <summary>Un pedazo en un instante: dónde va (píxeles del lienzo), cuánto se ve y hasta dónde se recorta.</summary>
public readonly record struct AdDraw(AdPiece Piece, double X, double Y, double W, double H, double Alpha, double ClipX0, double ClipY0, double ClipX1, double ClipY1);

/// <summary>
/// La animación de los cuatro estilos, sin libobs ni WPF: dado el instante, dice qué pedazo va dónde. Medidas en «u» (un
/// 1080avo del lado corto), así sale igual en 720p, 1080p, 1440p y en el vertical. La usan el dibujo de libobs y la vista
/// previa de la ventana.
/// </summary>
public sealed class AdLayout
{
    public const int MaxDraws = 16;
    public string Style { get; }
    public int W { get; }
    public int H { get; }
    public double U { get; }
    public double Seconds { get; }
    public bool Portrait => H > W;
    readonly bool _top, _right, _brand;
    readonly (double W, double H)[] _size = new (double, double)[Enum.GetValues<AdPiece>().Length]; // en u

    public AdLayout(string style, string place, int w, int h, double seconds, bool brandLogo)
    {
        Style = style; W = w; H = h; U = Math.Min(w, h) / 1080.0; Seconds = seconds;
        _top = AdPlaces.Top(place); _right = AdPlaces.Right(place); _brand = brandLogo;
    }

    /// <summary>Tamaño de un pedazo en u (0 = no lo hay).</summary>
    public void SetSize(AdPiece p, double w, double h) => _size[(int)p] = (w, h);
    public (double W, double H) Size(AdPiece p) => _size[(int)p];
    bool Has(AdPiece p) => _size[(int)p].W > 0;
    double Wu => W / U;
    double Hu => H / U;

    // ---- medidas que necesita quien dibuja los pedazos

    public double StripHeight => Portrait ? 230 : 139;
    /// <summary>Lo más ancho que puede ser un texto (u). El de la franja depende de lo que ocupen el nombre y el enlace.</summary>
    public double MaxText(AdPiece p) => Style switch
    {
        AdStyles.Strip when Portrait => Wu - 270,
        AdStyles.Strip => p switch { AdPiece.Name => 460, AdPiece.Link => 500, _ => Math.Max(0, StripTextRoom.X1 - StripTextRoom.X0) },
        AdStyles.Logo => Portrait ? 560 : 800,
        AdStyles.Qr => Portrait ? 620 : 700,
        _ => Portrait ? 720 : 800,
    };
    /// <summary>El hueco del texto en la franja horizontal: entre el nombre y el botón del enlace.</summary>
    (double X0, double X1) StripTextRoom => (176 + Size(AdPiece.Name).W + 50, Has(AdPiece.Link) ? Wu - 60 - PillWidth - 50 : Wu - 60);
    public double PillWidth => Size(AdPiece.Link).W + 60;
    /// <summary>El fondo de la tarjeta, del nombre junto al logo y del código QR: del ancho de su texto.</summary>
    public double BackWidth => Style switch
    {
        AdStyles.Strip => Wu,
        AdStyles.Logo => Size(AdPiece.Name).W + 86 + 60,
        AdStyles.Qr => 254 + Widest(AdPiece.Name, AdPiece.QrHelp, AdPiece.Link) + 40,
        _ => 140 + Math.Max(240, Widest(AdPiece.Name, AdPiece.Text)) + 32,
    };
    public double BackHeight => Style switch { AdStyles.Strip => StripHeight, AdStyles.Logo => 120, AdStyles.Qr => 248, _ => 136 };
    double Widest(params AdPiece[] ps) => ps.Max(p => Size(p).W);

    /// <summary>La esquina de arriba a la izquierda de una caja (u), dejando libres los bordes que tapan los botones del celular.</summary>
    (double X, double Y) At(double w, double h)
    {
        double y = _top ? (Portrait ? 0.1 * Hu : 174) : Hu - h - (Portrait ? 0.2 * Hu : 174);
        return (_right ? Wu - 60 - w : 60, y);
    }

    // ---- la animación

    static double K(double t, double t0, double d) => Math.Clamp((t - t0) / d, 0, 1);
    static double Out(double k) => 1 - Math.Pow(1 - k, 4);
    static double In(double k) => k * k * k;
    static double Pop(double k) => k <= 0 ? 0 : 1 + 2.4 * Math.Pow(k - 1, 3) + 1.4 * Math.Pow(k - 1, 2);

    ref struct Pen
    {
        readonly Span<AdDraw> _to; readonly double _u;
        public int Count;
        public Pen(Span<AdDraw> to, double u) { _to = to; _u = u; Count = 0; }
        public void Draw(AdPiece p, (double W, double H) size, double x, double y, double scale = 1, double alpha = 1, (double X0, double Y0, double X1, double Y1)? clip = null)
        {
            if (size.W <= 0 || scale <= 0.001 || alpha <= 0.001 || Count >= _to.Length) return;
            var c = clip ?? (-1e6, -1e6, 1e6, 1e6);
            if (c.Item3 <= c.Item1 || c.Item4 <= c.Item2) return;
            double w = size.W * scale, h = size.H * scale;
            _to[Count++] = new AdDraw(p, (x + (size.W - w) / 2) * _u, (y + (size.H - h) / 2) * _u, w * _u, h * _u, Math.Min(1, alpha),
                c.Item1 * _u, c.Item2 * _u, c.Item3 * _u, c.Item4 * _u);
        }
    }

    /// <summary>Lo que se dibuja en el segundo <paramref name="t"/>, de atrás para adelante. Devuelve cuántos.</summary>
    public int Build(double t, Span<AdDraw> to)
    {
        var pen = new Pen(to, U);
        if (t < 0 || t >= Seconds) return 0;
        double end = Seconds - 0.75; // empieza la salida
        switch (Style)
        {
            case AdStyles.Card: Card(ref pen, t, end); break;
            case AdStyles.Logo: LogoIn(ref pen, t, end); break;
            case AdStyles.Qr: Qr(ref pen, t, end); break;
            default: Strip(ref pen, t, end); break;
        }
        return pen.Count;
    }

    void Card(ref Pen g, double t, double end)
    {
        var back = Size(AdPiece.Back);
        var (x, y) = At(back.W, back.H);
        double k = Out(K(t, .55, .6)) * (1 - In(K(t, end, .4))), pop = Pop(K(t, .1, .5)) * (1 - In(K(t, end + .35, .3)));
        if (k > 0)
        {
            // Se abre desde el logo: el lado izquierdo quieto y el derecho corriendo, los dos con sus esquinas redondas.
            double w = back.H + (back.W - back.H) * k, half = back.H / 2;
            g.Draw(AdPiece.Back, back, x, y, clip: (x, y, x + half, y + back.H));
            g.Draw(AdPiece.Back, back, x - (back.W - w), y, clip: (x + half, y, x + w, y + back.H));
            var c = (x + 120, y, x + w - 14, y + back.H);
            double a = Out(K(t, .8, .5));
            bool both = Has(AdPiece.Name) && Has(AdPiece.Text);
            g.Draw(AdPiece.Name, Size(AdPiece.Name), x + 140, y + (both ? 20 : 38) + 26 * (1 - a), alpha: a, clip: c);
            a = Out(K(t, .95, .5));
            g.Draw(AdPiece.Text, Size(AdPiece.Text), x + 142, y + (both ? 80 : 50) + 22 * (1 - a), alpha: a, clip: c);
            // La raya que se acaba dice cuánto le queda.
            var line = Size(AdPiece.Line);
            double left = 1 - K(t, 1.3, Math.Max(0.1, end - 1.3));
            g.Draw(AdPiece.Line, line, x + 140, y + 122, alpha: Out(K(t, 1.1, .4)), clip: (x + 140, y, Math.Min(x + 140 + line.W * left, x + w - 14), y + back.H));
        }
        g.Draw(AdPiece.Logo, Size(AdPiece.Logo), x + 16, y + 16, pop);
    }

    void Strip(ref Pen g, double t, double end)
    {
        double h = StripHeight, y = _top ? (Portrait ? 0.1 * Hu : 0) : Portrait ? Hu * 0.8 - h : Hu - h;
        double open = Out(K(t, .1, .75)), close = In(K(t, end + .15, .55)), x0 = Wu * close, x1 = Wu * open;
        if (x1 <= x0) return;
        var c = (x0, y, x1, y + h);
        g.Draw(AdPiece.Back, Size(AdPiece.Back), 0, y, clip: c);
        var edge = Size(AdPiece.Edge);
        if (open < 1) g.Draw(AdPiece.Edge, edge, x1 - edge.W, y);
        if (close > 0) g.Draw(AdPiece.Edge, edge, x0, y);
        var shine = Size(AdPiece.Shine);
        double s = K((t - 1.7) % 6, 0, 1.1);
        if (t > 1.7 && s is > 0 and < 1) g.Draw(AdPiece.Shine, shine, -shine.W + (Wu + shine.W) * s, y, clip: c);
        double a;
        if (Portrait)
        {
            g.Draw(AdPiece.Logo, Size(AdPiece.Logo), 50, y + 45, Pop(K(t, .35, .5)), clip: c);
            Span<AdPiece> rows = stackalloc[] { AdPiece.Name, AdPiece.Text, AdPiece.Link };
            double all = 0, at, t0 = .5;
            foreach (var p in rows) all += Size(p).H;
            at = y + (h - all) / 2;
            foreach (var p in rows)
            {
                a = Out(K(t, t0, .6));
                g.Draw(p, Size(p), 220 - 50 * (1 - a), at, alpha: a, clip: c);
                at += Size(p).H; t0 += .15;
            }
            return;
        }
        g.Draw(AdPiece.Logo, Size(AdPiece.Logo), 60, y + 23.5, Pop(K(t, .35, .5)), clip: c);
        void Row(ref Pen pen, AdPiece p, double x, double t0)
        {
            double k = Out(K(t, t0, .6));
            pen.Draw(p, Size(p), x - 50 * (1 - k), y + (h - Size(p).H) / 2, alpha: k, clip: c);
        }
        Row(ref g, AdPiece.Name, 176, .5);
        var room = StripTextRoom;
        double tw = Size(AdPiece.Text).W;
        if (tw > 0 && tw <= room.X1 - room.X0 + 1) Row(ref g, AdPiece.Text, Math.Clamp((Wu - tw) / 2, room.X0, Math.Max(room.X0, room.X1 - tw)), .65);
        if (!Has(AdPiece.Link)) return;
        var pill = Size(AdPiece.Pill);
        double px = Wu - 60 - pill.W, py = y + (h - pill.H) / 2, z = Pop(K(t, .85, .5));
        g.Draw(AdPiece.Pill, pill, px, py, z, clip: c);
        var link = Size(AdPiece.Link);
        g.Draw(AdPiece.Link, link, px + (pill.W - link.W) / 2, py + (pill.H - link.H) / 2, z, Math.Min(1, z), c);
    }

    void LogoIn(ref Pen g, double t, double end)
    {
        double cy = _top ? (Portrait ? 0.16 * Hu : 290) : Hu - (Portrait ? 0.28 * Hu : 290), side = Size(AdPiece.Logo).W;
        double gone = In(K(t, end + .25, .45)), k = Out(K(t, _brand ? 1.15 : .6, .65)) * (1 - In(K(t, end, .4)));
        var back = Size(AdPiece.Back);
        double name = back.W - 60, lx = Wu / 2 - side / 2 - name / 2 * k, ly = cy - side / 2;
        if (k > 0)
        {
            var c = (lx + side / 2, cy - 60, lx + side + name * k, cy + 60);
            g.Draw(AdPiece.Back, back, c.Item3 - back.W, cy - 60, clip: c);
            double a = Out(K(t, _brand ? 1.4 : .85, .5));
            var n = Size(AdPiece.Name);
            g.Draw(AdPiece.Name, n, lx + side + 26 - 30 * (1 - a), cy - n.H / 2, alpha: a, clip: (lx + side, cy - 60, c.Item3 - 20, cy + 60));
        }
        double z = 1 - gone, pulse = 1 + (t > 1.4 ? .05 * Math.Sin((t - 1.4) * 4) : 0);
        g.Draw(AdPiece.Logo, (side, side), lx, ly, Pop(K(t, .1, .45)) * z);
        if (!_brand) return;
        // El de Streamer Pro se arma: los cinco puntos entran volando y el triángulo late.
        ReadOnlySpan<double> at = stackalloc double[] { 186, 136, 118, 256, 186, 376, 325, 376, 325, 136 };
        for (int i = 0; i < 5; i++)
        {
            double q = K(t, .3 + .08 * i, .5), far = 1 + 1.6 * (1 - Out(q)), dx = (at[2 * i] - 256) * side / 512, dy = (at[2 * i + 1] - 256) * side / 512;
            var p = i == 4 ? AdPiece.DotAccent : AdPiece.Dot;
            var d = Size(p);
            if (q > 0) g.Draw(p, d, lx + side / 2 + dx * far * z - d.W / 2, cy + dy * far * z - d.H / 2, Pop(q) * z, Math.Min(1, q * 3));
        }
        g.Draw(AdPiece.Play, Size(AdPiece.Play), lx, ly, Pop(K(t, .75, .4)) * z * pulse);
    }

    void Qr(ref Pen g, double t, double end)
    {
        var back = Size(AdPiece.Back);
        var (x, y) = At(back.W, back.H);
        double open = Pop(K(t, .1, .6)), close = In(K(t, end + .2, .45)), far = back.W + 80;
        double away = far * (open < 1 ? 1 - open : (1 - open) * .25) + far * close;
        x += _right ? away : -away;
        g.Draw(AdPiece.Back, back, x, y);
        double k = Out(K(t, .45, .5));
        g.Draw(AdPiece.Qr, Size(AdPiece.Qr), x + 24, y + 24, .8 + .2 * k, k);
        double all = Size(AdPiece.Name).H + Size(AdPiece.QrHelp).H + Size(AdPiece.Link).H, at = y + (back.H - all) / 2, t0 = .6;
        foreach (var p in stackalloc[] { AdPiece.Name, AdPiece.QrHelp, AdPiece.Link })
        {
            k = Out(K(t, t0, .5));
            g.Draw(p, Size(p), x + 254 + 30 * (1 - k), at, alpha: k);
            at += Size(p).H; t0 += .12;
        }
    }
}
