using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 二次元潮玩风格主菜单入口：
/// 左栏为暖米白盲盒出战卡盒陈列台（展示当前出战英雄 1:1 形象与快速切换/编辑）；
/// 右栏为波普珊瑚粉 + 酸柠黄斜纹机能模式舱（单人冒险 / 快速对战 / 局域网对战 / 收藏构筑 / 回放录像）。
/// </summary>
public partial class MainMenu : Control
{
    private TextureRect _heroArtRect = null!;
    private Label _deckNameLbl = null!;
    private Label _heroMetaLbl = null!;
    private Button _deckSelectBtn = null!;
    private string? _capturePath;
    private int _captureFrames = -1;

    public static CardDatabase LoadDatabase() => GameApp.Db;

    public override void _Ready()
    {
        if (HasNode("Title")) GetNode("Title").QueueFree();
        GameApp.ApplyRenderSettingsToViewport(GetViewport());

        BuildMenuUi();
        RefreshDeckShowcase();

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

        var mainSplit = new HBoxContainer();
        mainSplit.AddThemeConstantOverride("separation", 26);
        center.AddChild(mainSplit);

        // ================= 左栏：暖米白盲盒出战卡盒展柜 =================
        var (stagePanel, leftCol) = ToyUiKit.CreateCreamStagePanel("当前出战卡盒", padX: 28, padY: 22, showHalftone: true);
        stagePanel.CustomMinimumSize = new Vector2(460f, 600f);
        mainSplit.AddChild(stagePanel);

        leftCol.Alignment = BoxContainer.AlignmentMode.Center;
        leftCol.AddThemeConstantOverride("separation", 12);

        var logoTitle = ToyUiKit.MakeTitleLabel("ANIME CARDS", 44, ToyUiKit.ComicInk, HorizontalAlignment.Center);
        leftCol.AddChild(logoTitle);

        var subBadge = ToyUiKit.MakePillBadge("✦ 综漫潮玩决斗台 ✦", ToyUiKit.ComicInk, ToyUiKit.PopYellow, fontSize: 15);
        subBadge.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        leftCol.AddChild(subBadge);

        // 严格 1:1 正方形出战英雄立牌视窗
        var artBox = new PanelContainer
        {
            CustomMinimumSize = new Vector2(228f, 228f),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
        artBox.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, ToyUiKit.ComicInk, radius: 16, padX: 5, padY: 5, borderW: 4));
        _heroArtRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            CustomMinimumSize = new Vector2(218f, 218f),
        };
        artBox.AddChild(_heroArtRect);
        leftCol.AddChild(artBox);

        _deckNameLbl = ToyUiKit.MakeTitleLabel("", 24, ToyUiKit.ComicInk, HorizontalAlignment.Center);
        leftCol.AddChild(_deckNameLbl);

        _heroMetaLbl = ToyUiKit.MakeBodyLabel("", 16, ToyUiKit.TextMutedOnCream, HorizontalAlignment.Center);
        leftCol.AddChild(_heroMetaLbl);

        _deckSelectBtn = ToyUiKit.MakeKeycapButton("切换出战卡组 ▸", ToyBtnVariant.PopYellow, height: 48f, fontSize: 20);
        _deckSelectBtn.Pressed += CycleActiveDeck;
        leftCol.AddChild(_deckSelectBtn);

        // ================= 右栏：珊瑚粉 + 酸柠黄斜纹机能模式选择舱 =================
        var (dockOuter, rightCol) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "决斗模式入口", innerPadX: 24, innerPadY: 22);
        dockOuter.CustomMinimumSize = new Vector2(520f, 600f);
        mainSplit.AddChild(dockOuter);

        rightCol.Alignment = BoxContainer.AlignmentMode.Center;
        rightCol.AddThemeConstantOverride("separation", 16);

        string rogueText = GameApp.HasActiveRogueRun ? "⚡ 继续单人冒险" : "⚡ 单人肉鸽冒险";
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

    private void CycleActiveDeck()
    {
        var save = GameApp.Save;
        save.SelectedDeckIndex = (save.SelectedDeckIndex + 1) % save.Decks.Count;
        GameApp.PersistSave();
        SoundManager.Play(this, SfxId.UiClick);
        RefreshDeckShowcase();
    }

    private void RefreshDeckShowcase()
    {
        var deck = GameApp.ActiveDeck;
        var hero = GameApp.Db.GetHero(deck.HeroId);
        _deckNameLbl.Text = deck.Name;
        _heroMetaLbl.Text = $"英雄：{hero.Name}  ·  主牌 {deck.CardIds.Count} / 额外 {deck.ExtraCardIds.Count}";
        _deckSelectBtn.Text = $"切换卡组（{GameApp.Save.SelectedDeckIndex + 1}/{GameApp.Save.Decks.Count}） ▸";

        var tex = AcrylicActors.LoadCardArt(hero.Art);
        if (tex == null)
        {
            string sig = hero.Id switch
            {
                "H-KAIBA" => "青眼白龙",
                "H-YUGI" => "黑魔术师",
                "H-JOEY" => "真红眼黑龙",
                "H-ANZU" => "圣精灵",
                _ => "青眼白龙",
            };
            var card = GameApp.Db.FindByName(sig);
            if (card != null) tex = AcrylicActors.LoadCardArt(card.Art);
        }
        _heroArtRect.Texture = tex;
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
