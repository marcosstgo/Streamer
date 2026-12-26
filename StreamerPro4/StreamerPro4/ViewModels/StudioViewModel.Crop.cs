using StreamerPro4.Core;
using StreamerPro4.Obs;
using StreamerPro4.Services;

namespace StreamerPro4.ViewModels;

/// <summary>
/// «Recorte del juego»: el mapa (o la vida, las balas…) como un recuadro aparte en el vertical. Es una fuente más de la
/// escena, pero no captura: dibuja un pedazo de otra que ya está (ObsMirror.CreateCrop). En el horizontal nunca sale.
/// </summary>
public sealed partial class StudioViewModel
{
    /// <summary>Las fuentes de la escena de donde se puede sacar un pedazo.</summary>
    public List<SourceVM> CropTargets() =>
        SelectedScene?.Sources.Where(s => s.Obs != null && GameCrop.CanCrop(s.Config)).ToList() ?? new();

    /// <summary>De dónde se saca de fábrica: la fuente escogida si sirve (y no es la cámara); si no, el juego del vertical.</summary>
    public SourceVM? DefaultCropTarget()
    {
        if (SelectedScene is not { } sc) return null;
        var targets = CropTargets();
        var cam = VerticalMath.FindCamera(sc.Config.Sources);
        if (SelectedSource is { } sel && targets.Contains(sel) && sel.Config != cam) return sel;
        var game = VerticalMath.FindGame(sc.Config.Sources, cam);
        return targets.FirstOrDefault(s => s.Config == game) ?? targets.FirstOrDefault();
    }

    public SourceVM? CropTargetOf(SourceVM crop) => SelectedScene?.Sources.FirstOrDefault(s => s.Config.Id == GameCrop.TargetOf(crop.Config));

    /// <summary>Una foto de la fuente sin la forma ni el borde del horizontal, para escoger el pedazo.</summary>
    public (int W, int H, byte[] Rgba, double Aspect)? SnapshotForCrop(SourceVM s)
    {
        if (Engine == null || s.Obs == null) return null;
        var (w, h) = SourceSize(s);
        if (w <= 0 || h <= 0) return null;
        var bypass = _style.TryGetValue(s.Config.Id, out var f) ? new[] { f } : Array.Empty<ObsFilter>();
        return Engine.GrabSource(s.Obs, 1280, bypass) is { } g ? (g.W, g.H, g.Rgba, (double)w / h) : null;
    }

    ObsSource? CreateCrop(SceneVM scene, SourceConfig c)
    {
        var target = scene.Sources.FirstOrDefault(s => s.Config.Id == GameCrop.TargetOf(c) && !GameCrop.Is(s.Config));
        if (target?.Obs == null) return null;
        var src = ObsMirror.CreateCrop(Engine!, target.Obs, SourceFactory.InternalName(c), Area(GameCrop.RegionOf(c)));
        AppLog.Info($"Recorte «{c.Name}» de «{target.Config.Name}»: {(src == null ? "NO creado" : $"{src.BaseWidth}×{src.BaseHeight}")}");
        return src;
    }

    static CropArea Area(CropRegion r) => new(r.X, r.Y, r.W, r.H);

    static List<SourceVM> CropsOf(SceneVM scene, string id) =>
        scene.Sources.Where(s => GameCrop.Is(s.Config) && GameCrop.TargetOf(s.Config) == id).ToList();

    /// <summary>(Re)crea los recortes de una escena cuya fuente ya está lista, cada uno en su sitio del orden.</summary>
    void CreateCrops(SceneVM scene, IEnumerable<SourceVM> crops)
    {
        // De abajo hacia arriba: cada uno entra encima y se baja a su lugar (0 = fondo).
        foreach (var c in crops.OrderByDescending(scene.Sources.IndexOf))
        {
            CreateInScene(scene, c);
            c.Item?.SetOrderPosition(scene.Sources.Count - 1 - scene.Sources.IndexOf(c));
        }
    }

    /// <summary>Pone un pedazo de <paramref name="target"/> en el vertical.</summary>
    public SourceVM? AddGameCrop(SourceVM target, CropRegion region, string shape, double sourceAspect)
    {
        if (Engine == null || SelectedScene is not { } sc || !GameCrop.CanCrop(target.Config)) return null;
        int n = sc.Sources.Count(s => GameCrop.Is(s.Config));
        var cfg = new SourceConfig { Kind = SourceKind.Crop, Name = L.T("s.recorte.nombre") + (n == 0 ? "" : $" {n + 1}") };
        GameCrop.Set(cfg, target.Config.Id, region, shape, sourceAspect);
        AddSource(cfg);
        if (VerticalCanvasExists) ActiveCanvas = CanvasKind.Vertical;
        return sc.Sources.FirstOrDefault(s => s.Config == cfg);
    }

    /// <summary>Cambia el pedazo, la forma o la fuente de un recorte que ya está puesto (se queda donde estaba).</summary>
    public void UpdateGameCrop(SourceVM crop, SourceVM target, CropRegion region, string shape, double sourceAspect)
    {
        if (Engine == null || SelectedScene is not { } sc || !GameCrop.Is(crop.Config) || !GameCrop.CanCrop(target.Config)) return;
        bool sameTarget = GameCrop.TargetOf(crop.Config) == target.Config.Id && crop.Obs != null;
        string oldShape = GameCrop.ShapeOf(crop.Config);
        GameCrop.Set(crop.Config, target.Config.Id, region, shape, sourceAspect);
        if (sc.Config.Vertical?.Get(crop.Config.Id) is { } v)
        {
            v.Transform = VerticalMath.Reaspect(VerticalMath.RegionPx(v), GameCrop.AspectOf(crop.Config));
            if (shape != oldShape) v.Style = VerticalMath.CropStyle(shape);
        }
        if (sameTarget)
        {
            ObsMirror.SetArea(crop.Obs!, Area(GameCrop.RegionOf(crop.Config)));
            ApplyVLayout(crop);
            LayoutChanged?.Invoke();
        }
        else
        {
            DisposeSource(crop);
            CreateCrops(sc, new[] { crop });
            VerticalSourcesChanged(sc);
        }
        crop.RefreshDetail();
        Save();
        AppLog.Info($"Recorte «{crop.Config.Name}»: otro pedazo de «{target.Config.Name}» ({shape})");
    }
}
