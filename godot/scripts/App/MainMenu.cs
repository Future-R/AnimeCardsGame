using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 主菜单入口及出战卡组选择。
/// </summary>
public partial class MainMenu : Control
{
    private Button _deckSelectBtn = null!;
    private string? _capturePath;
    private int _captureFrames = -1;

    public static CardDatabase LoadDatabase() => GameApp.Db;

    public override void _Ready()
    {
        // 清理旧占位 Label，采用程序化波普展柜主视觉
        if (HasNode("Title")) GetNode("Title").QueueFree();
        GameApp.ApplyRenderSettingsToViewport(GetViewport());

        BuildMenuUi();
        RefreshDeckLabel();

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
        // 背景底板
        var bg = new ColorRect
        {
            Color = StudioMaterials.StudioBackdrop,
            AnchorRight = 1f,
            AnchorBottom = 1f,
        };
        AddChild(bg);

        // 左上波普装饰色带
        var topBanner = new Panel
        {
            AnchorRight = 1f,
            OffsetBottom = 14f,
        };
        topBanner.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = StudioMaterials.InkBlack });
        AddChild(topBanner);

        var accentBar = new ColorRect
        {
            Color = StudioMaterials.PopYellow,
            AnchorRight = 1f,
            OffsetTop = 14f,
            OffsetBottom = 22f,
        };
        AddChild(accentBar);

        // 中央主卡片容器
        var card = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -350f, OffsetRight = 350f, OffsetTop = -335f, OffsetBottom = 335f,
        };
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderColor = StudioMaterials.InkBlack,
            BorderWidthLeft = 5, BorderWidthRight = 5, BorderWidthTop = 5, BorderWidthBottom = 5,
            CornerRadiusTopLeft = 24, CornerRadiusTopRight = 24,
            CornerRadiusBottomLeft = 24, CornerRadiusBottomRight = 24,
            ContentMarginLeft = 44, ContentMarginRight = 44, ContentMarginTop = 38, ContentMarginBottom = 38,
        });
        AddChild(card);

        var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 14);
        card.AddChild(vbox);

        var title = new Label
        {
            Text = "ANIME CARDS",
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        title.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        title.AddThemeFontSizeOverride("font_size", 46);
        title.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        vbox.AddChild(title);

        // 当前出战卡组切换胶囊
        _deckSelectBtn = MakePopActionBtn("", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.TeamACyan);
        _deckSelectBtn.Pressed += CycleActiveDeck;
        vbox.AddChild(_deckSelectBtn);

        // 核心入口按钮
        string rogueText = GameApp.HasActiveRogueRun ? "继续冒险" : "单人冒险";
        var rogueBtn = MakePopActionBtn(rogueText, StudioMaterials.TeamBMagenta, Colors.White, StudioMaterials.InkBlack, height: 68f, fontSize: 30);
        rogueBtn.Pressed += () =>
        {
            GameApp.PendingRogueBattle = null;
            GetTree().ChangeSceneToFile("res://scenes/Rogue.tscn");
        };
        vbox.AddChild(rogueBtn);

        var battleBtn = MakePopActionBtn("快速对战  (1v1 AI)", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 62f, fontSize: 28);
        battleBtn.Pressed += () =>
        {
            GameApp.PendingRogueBattle = null;
            GetTree().ChangeSceneToFile("res://scenes/battle/Battle3D.tscn");
        };
        vbox.AddChild(battleBtn);

        var onlineBtn = MakePopActionBtn("局域网对战  (1v1)", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.TeamACyan, height: 62f, fontSize: 28);
        onlineBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            GetTree().ChangeSceneToFile("res://scenes/Lobby.tscn");
        };
        vbox.AddChild(onlineBtn);

        var deckBtn = MakePopActionBtn("收藏与卡组编辑", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan);
        deckBtn.Pressed += () =>
        {
            GameApp.EditingDeckIndex = GameApp.Save.SelectedDeckIndex;
            GetTree().ChangeSceneToFile("res://scenes/DeckBuilder.tscn");
        };
        vbox.AddChild(deckBtn);

        var replayBtn = MakePopActionBtn("回放录像", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamBMagenta);
        replayBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            GetTree().ChangeSceneToFile("res://scenes/ReplayBrowser.tscn");
        };
        vbox.AddChild(replayBtn);
    }

    private void CycleActiveDeck()
    {
        var save = GameApp.Save;
        save.SelectedDeckIndex = (save.SelectedDeckIndex + 1) % save.Decks.Count;
        GameApp.PersistSave();
        SoundManager.Play(this, SfxId.UiClick);
        RefreshDeckLabel();
    }

    private void RefreshDeckLabel()
    {
        var deck = GameApp.ActiveDeck;
        var hero = GameApp.Db.GetHero(deck.HeroId);
        _deckSelectBtn.Text = $"出战卡组：{deck.Name} · {hero.Name}  ▸";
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
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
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
