using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>极简入口菜单：验证卡牌数据加载，并可一键进入 3D 亚克力 LookDev 样张。M3 时扩展对战与收藏入口。</summary>
public partial class MainMenu : Control
{
    public override void _Ready()
    {
        var label = GetNode<Label>("Title");
        try
        {
            var db = LoadDatabase();
            label.Text = $"AnimeCardsGame\n{db.All.Count} 张卡牌 · {db.Heroes.Count} 名英雄";
        }
        catch (System.Exception e)
        {
            label.Text = "数据加载失败";
            GD.PushError(e.ToString());
        }

        var btn = new Button
        {
            Text = "3D 模玩样张 (LookDev)",
            CustomMinimumSize = new Vector2(320f, 64f),
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -160f, OffsetRight = 160f, OffsetTop = 90f, OffsetBottom = 154f,
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontSizeOverride("font_size", 28);
        btn.AddThemeColorOverride("font_color", new Color("222222"));
        var style = new StyleBoxFlat
        {
            BgColor = new Color(1f, 1f, 1f, 0.72f),
            CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16,
            CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
        };
        btn.AddThemeStyleboxOverride("normal", style);
        btn.AddThemeStyleboxOverride("hover", style);
        btn.AddThemeStyleboxOverride("pressed", style);
        btn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/lookdev/LookDev.tscn");
        AddChild(btn);

        label.AddThemeColorOverride("font_color", new Color("222222"));
    }

    /// <summary>从 res://data 读取 JSON。导出时需在导出预设的"非资源文件过滤器"中加入 *.json。</summary>
    public static CardDatabase LoadDatabase()
    {
        const string cardsDir = "res://data/cards";
        var texts = new System.Collections.Generic.List<string>();
        var files = DirAccess.GetFilesAt(cardsDir);
        System.Array.Sort(files, System.StringComparer.Ordinal);
        foreach (var f in files)
        {
            if (!f.EndsWith(".json") || f.EndsWith(".effects.json")) continue;
            texts.Add(FileAccess.GetFileAsString($"{cardsDir}/{f}"));
        }
        return CardDatabase.Load(texts, FileAccess.GetFileAsString("res://data/heroes.json"));
    }
}
