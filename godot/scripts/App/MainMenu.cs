using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 波普风格极简主菜单：选择出战卡组、开始 1v1 对战、进入收藏与组牌、进入 LookDev 样张及全局画质/倍速切换。
/// </summary>
public partial class MainMenu : Control
{
    private Button _deckSelectBtn = null!;
    private Button _qualityBtn = null!;
    private Button _speedBtn = null!;
    private Button _sfxBtn = null!;
    private string? _capturePath;
    private int _captureFrames = -1;

    public static CardDatabase LoadDatabase() => GameApp.Db;

    public override void _Ready()
    {
        // 清理旧占位 Label，采用程序化波普展柜主视觉
        if (HasNode("Title")) GetNode("Title").QueueFree();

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
            OffsetLeft = -350f, OffsetRight = 350f, OffsetTop = -355f, OffsetBottom = 355f,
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
        vbox.AddThemeConstantOverride("separation", 18);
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
        string rogueText = GameApp.HasActiveRogueRun
            ? $"继续肉鸽冒险  (第 {GameApp.ActiveRogueRun!.CurrentFloor}/8 关)"
            : "单人肉鸽冒险  (8 关闯关)";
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

        var deckBtn = MakePopActionBtn("收藏与卡组编辑", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan);
        deckBtn.Pressed += () =>
        {
            GameApp.EditingDeckIndex = GameApp.Save.SelectedDeckIndex;
            GetTree().ChangeSceneToFile("res://scenes/DeckBuilder.tscn");
        };
        vbox.AddChild(deckBtn);

        var lookDevBtn = MakePopActionBtn("3D 波普模玩样张", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamBMagenta);
        lookDevBtn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/lookdev/LookDev.tscn");
        vbox.AddChild(lookDevBtn);

        // 底部设置行：画质 & 动画速度
        var settingsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        settingsRow.AddThemeConstantOverride("separation", 16);
        vbox.AddChild(settingsRow);

        _qualityBtn = MakePopActionBtn("", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 22);
        _qualityBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _qualityBtn.Pressed += CycleQuality;
        settingsRow.AddChild(_qualityBtn);

        _speedBtn = MakePopActionBtn("", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 21);
        _speedBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _speedBtn.Pressed += CycleSpeed;
        settingsRow.AddChild(_speedBtn);

        _sfxBtn = MakePopActionBtn("", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 21);
        _sfxBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _sfxBtn.Pressed += ToggleSfx;
        settingsRow.AddChild(_sfxBtn);

        RefreshLabels();
    }

    private void CycleActiveDeck()
    {
        var save = GameApp.Save;
        save.SelectedDeckIndex = (save.SelectedDeckIndex + 1) % save.Decks.Count;
        GameApp.PersistSave();
        SoundManager.Play(this, SfxId.UiClick);
        RefreshLabels();
    }

    private void CycleQuality()
    {
        var save = GameApp.Save;
        save.Quality = (QualityTier)(((int)save.Quality + 1) % 3);
        GameApp.PersistSave();
        SoundManager.Play(this, SfxId.UiClick);
        RefreshLabels();
    }

    private void CycleSpeed()
    {
        var save = GameApp.Save;
        save.AnimSpeed = save.AnimSpeed switch
        {
            < 1.2f => 1.5f,
            < 1.8f => 2.0f,
            _ => 1.0f,
        };
        GameApp.PersistSave();
        SoundManager.Play(this, SfxId.UiClick);
        RefreshLabels();
    }

    private void ToggleSfx()
    {
        GameApp.Save.SfxMuted = !GameApp.Save.SfxMuted;
        GameApp.PersistSave();
        if (!GameApp.Save.SfxMuted) SoundManager.Play(this, SfxId.UiClick);
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        var deck = GameApp.ActiveDeck;
        var hero = GameApp.Db.GetHero(deck.HeroId);
        _deckSelectBtn.Text = $"出战卡组：{deck.Name} · {hero.Name}  ▸";

        string qName = GameApp.Save.Quality switch
        {
            QualityTier.High => "高",
            QualityTier.Medium => "中",
            _ => "低",
        };
        _qualityBtn.Text = $"画质：{qName}";
        _speedBtn.Text = $"动效：{GameApp.Save.AnimSpeed:0.#}x";
        _sfxBtn.Text = GameApp.Save.SfxMuted ? "音效：关" : "音效：开";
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
