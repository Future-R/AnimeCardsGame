using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 二次元潮玩风格主菜单入口：
/// 主界面只保留波普珊瑚粉 + 酸柠黄斜纹机能模式舱（单人冒险 / 快速对战 / 局域网对战 / 收藏构筑 / 回放录像）。
/// </summary>
public partial class MainMenu : Control
{
    private string? _capturePath;
    private int _captureFrames = -1;

    public static CardDatabase LoadDatabase() => GameApp.Db;

    public override void _Ready()
    {
        if (HasNode("Title")) GetNode("Title").QueueFree();
        GameApp.ApplyRenderSettingsToViewport(GetViewport());

        BuildMenuUi();

        string? envCap = System.Environment.GetEnvironmentVariable("MENU_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            _captureFrames = 8;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
            GetTree().Quit();
    }

    public override void _Process(double delta)
    {
        if (_captureFrames > 0 && --_captureFrames == 0 && !string.IsNullOrEmpty(_capturePath))
        {
            var img = GetViewport().GetTexture().GetImage();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_capturePath)!);
            img.SavePng(_capturePath);
            GetTree().Quit(0);
        }
    }

    private void BuildMenuUi()
    {
        AddChild(ToyUiKit.CreateScreenChassis());

        // 顶部酸柠黄黑 45° 警示斜纹灯眉
        var topStripe = new ToyUiKit.HazardStripeBar(null, height: 16f);
        topStripe.AnchorRight = 1f;
        topStripe.OffsetBottom = 16f;
        AddChild(topStripe);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        // ================= 珊瑚粉 + 酸柠黄斜纹机能模式选择舱（主界面唯一容器） =================
        var (dockOuter, rightCol) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "决斗模式入口", innerPadX: 26, innerPadY: 24);
        dockOuter.CustomMinimumSize = new Vector2(620f, 600f);
        center.AddChild(dockOuter);

        rightCol.Alignment = BoxContainer.AlignmentMode.Center;
        rightCol.AddThemeConstantOverride("separation", 16);

        string rogueText = GameApp.HasActiveRogueRun ? "⚡ 继续冒险" : "⚡ 单人冒险";
        var rogueBtn = ToyUiKit.MakeKeycapButton(rogueText, ToyBtnVariant.HazardLime, height: 74f, fontSize: 30);
        rogueBtn.Pressed += () =>
        {
            GameApp.PendingRogueBattle = null;
            GetTree().ChangeSceneToFile("res://scenes/Rogue.tscn");
        };
        rightCol.AddChild(rogueBtn);

        var battleBtn = ToyUiKit.MakeKeycapButton("⚔ 快速对战  (1v1 AI)", ToyBtnVariant.PopYellow, height: 62f, fontSize: 25);
        battleBtn.Pressed += () =>
        {
            GameApp.PendingRogueBattle = null;
            GetTree().ChangeSceneToFile("res://scenes/battle/Battle3D.tscn");
        };
        rightCol.AddChild(battleBtn);

        var onlineBtn = ToyUiKit.MakeKeycapButton("🌐 局域网对战  (1v1)", ToyBtnVariant.ElectricCyan, height: 62f, fontSize: 25);
        onlineBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            GetTree().ChangeSceneToFile("res://scenes/Lobby.tscn");
        };
        rightCol.AddChild(onlineBtn);

        var toolRow = new HBoxContainer();
        toolRow.AddThemeConstantOverride("separation", 12);
        rightCol.AddChild(toolRow);

        var deckBtn = ToyUiKit.MakeKeycapButton("📚 收藏与构筑", ToyBtnVariant.CreamNeutral, height: 56f, fontSize: 21);
        deckBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        deckBtn.Pressed += () =>
        {
            GameApp.EditingDeckIndex = GameApp.Save.SelectedDeckIndex;
            GetTree().ChangeSceneToFile("res://scenes/DeckBuilder.tscn");
        };
        toolRow.AddChild(deckBtn);

        var replayBtn = ToyUiKit.MakeKeycapButton("🎬 回放录像", ToyBtnVariant.DarkSlate, height: 56f, fontSize: 21);
        replayBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        replayBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            GetTree().ChangeSceneToFile("res://scenes/ReplayBrowser.tscn");
        };
        toolRow.AddChild(replayBtn);
    }

    public static Button MakePopActionBtn(string text, Color bg, Color fg, Color border, float height = 58f, int fontSize = 25)
    {
        float mobileScale = OS.HasFeature("mobile") ? 1.22f : 1.0f;
        float finalHeight = Mathf.Round(height * mobileScale);
        int finalFontSize = Mathf.RoundToInt(fontSize * (OS.HasFeature("mobile") ? 1.15f : 1.0f));
        int hPad = OS.HasFeature("mobile") ? 22 : 18;
        int vPad = OS.HasFeature("mobile") ? 11 : 8;

        var btn = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0f, finalHeight),
            FocusMode = FocusModeEnum.None,
        };
        btn.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        btn.AddThemeFontSizeOverride("font_size", finalFontSize);
        btn.AddThemeColorOverride("font_color", fg);
        btn.AddThemeColorOverride("font_hover_color", fg);
        btn.AddThemeColorOverride("font_pressed_color", fg);

        var normal = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 5,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ContentMarginLeft = hPad, ContentMarginRight = hPad, ContentMarginTop = vPad, ContentMarginBottom = vPad,
        };
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = bg.Lightened(0.06f);
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", normal);
        return btn;
    }
}
