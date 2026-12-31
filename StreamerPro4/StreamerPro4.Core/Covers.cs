namespace StreamerPro4.Core;

/// <summary>La «Portada con chat»: una escena completa hecha con las mismas fuentes de siempre, para cambiarle lo que sea.</summary>
public static class Covers
{
    public static SceneConfig Build(string name, SourceConfig chat, SourceConfig bar, int minutes, string welcome, string starting,
        string backName, string titleName, string countName, string chatName, string barName)
    {
        static SourceTransform At(double x, double y, double w, double h) => new() { X = x / 1920, Y = y / 1080, W = w / 1920, H = h / 1080 };
        var p = AnimatedBackgrounds.Palettes[0];
        var back = new SourceConfig { Kind = SourceKind.Color, Name = backName };
        AnimatedBackgrounds.Set(back, AnimatedBackgrounds.SignalClear, p.A, p.B, p.C, 1);
        var hello = new SourceConfig { Kind = SourceKind.Image, Name = titleName, Transform = At(780, 110, 1070, 1070 / 3.0) };
        Titles.Set(hello, Titles.Signature, welcome, "pacifico");
        var count = new SourceConfig { Kind = SourceKind.Image, Name = countName, Transform = At(780, 480, 1070, 1070 / 3.0) };
        Titles.Set(count, Titles.Countdown, starting, minutes: minutes);
        var talk = new SourceConfig { Kind = SourceKind.Image, Name = chatName, Transform = ChatPanel.Spot() };
        ChatPanel.Copy(chat, talk);
        var scene = new SceneConfig { Name = name };
        scene.Sources.Add(hello);
        scene.Sources.Add(count);
        scene.Sources.Add(talk);
        if (InfoBar.Of(bar).Any(i => i.Value != ""))
        {
            var info = new SourceConfig { Kind = SourceKind.Image, Name = barName, Transform = InfoBar.Spot() };
            InfoBar.Copy(bar, info);
            scene.Sources.Add(info);
        }
        scene.Sources.Add(back);
        return scene;
    }
}
