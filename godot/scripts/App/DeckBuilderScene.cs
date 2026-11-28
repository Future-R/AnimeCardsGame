using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 波普风格收藏与卡组编辑器（1:1 正方形卡图卡片网格、分类筛选、英雄切换、30 张构筑校验、Base64 卡组码复制与导入）。
/// </summary>
public partial class DeckBuilderScene : Control
{
    private DeckDefinition _working = null!;
    private string _activeFilter = "ALL";
    private bool _editingExtra;
    private readonly RulesConfig _rules = new();

    private GridContainer _cardGrid = null!;
    private VBoxContainer _deckListBox = null!;
    private Button _heroBtn = null!;
    private Button _deckSlotBtn = null!;
    private Button _mainDeckTab = null!;
    private Button _extraDeckTab = null!;
    private Label _statusToast = null!;
    private Label _detailTitle = null!;
    private Label _detailText = null!;

    private readonly List<(string Key, Button Btn)> _filterBtns = new();
    private string? _capturePath;
    private int _captureFrames = -1;

    public override void _Ready()
    {
        LoadWorkingDeck(GameApp.EditingDeckIndex);
        if (System.Environment.GetEnvironmentVariable("DECK_CAPTURE_MODE") == "extra")
        {
            _working.ExtraCardIds = GameApp.Db.All.Where(c => c.IsFusion).SelectMany(c => Enumerable.Repeat(c.Id, 3)).Take(_rules.ExtraDeckSize).ToList();
            _editingExtra = true;
            _activeFilter = "Fusion";
        }
        BuildUi();
        RefreshAll();

        string? envCap = System.Environment.GetEnvironmentVariable("DECK_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            _captureFrames = 10;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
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

    private void LoadWorkingDeck(int idx)
    {
        var decks = GameApp.Save.Decks;
        idx = Math.Clamp(idx, 0, decks.Count - 1);
        GameApp.EditingDeckIndex = idx;
        var src = decks[idx];
        _working = new DeckDefinition
        {
            Name = src.Name,
            HeroId = src.HeroId,
            CardIds = new List<string>(src.CardIds),
            ExtraCardIds = new List<string>(src.ExtraCardIds),
        };
    }

    private void BuildUi()
    {
        AddChild(new ColorRect { Color = StudioMaterials.StudioBackdrop, AnchorRight = 1f, AnchorBottom = 1f });

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var rootMargin = new MarginContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            OffsetLeft = 24f + safeX, OffsetTop = 20f, OffsetRight = -(24f + safeX), OffsetBottom = -20f,
        };
        AddChild(rootMargin);

        var mainSplit = new HBoxContainer();
        mainSplit.AddThemeConstantOverride("separation", 20);
        rootMargin.AddChild(mainSplit);

        // ================= 左侧：筛选栏 + 1:1 正方形卡牌收藏网格 + 选中详情条 =================
        var leftCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.45f };
        leftCol.AddThemeConstantOverride("separation", 14);
        mainSplit.AddChild(leftCol);

        var filterBar = new HBoxContainer();
        filterBar.AddThemeConstantOverride("separation", 10);
        leftCol.AddChild(filterBar);

        (string Key, string Label)[] filters =
        {
            ("ALL", "全部"), ("Minion", "随从"), ("Spell", "法术"), ("Fusion", "融合"), ("Dragon", "龙"), ("Spellcaster", "魔法使"),
        };
        _filterBtns.Clear();
        foreach (var (key, text) in filters)
        {
            string k = key;
            var fb = MainMenu.MakePopActionBtn(text, Colors.White, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 22);
            fb.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); _activeFilter = k; RefreshCollectionGrid(); };
            _filterBtns.Add((k, fb));
            filterBar.AddChild(fb);
        }

        _statusToast = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _statusToast.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _statusToast.AddThemeFontSizeOverride("font_size", 22);
        _statusToast.AddThemeColorOverride("font_color", StudioMaterials.TeamBMagenta);
        filterBar.AddChild(_statusToast);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftCol.AddChild(scroll);

        _cardGrid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cardGrid.AddThemeConstantOverride("h_separation", 14);
        _cardGrid.AddThemeConstantOverride("v_separation", 14);
        scroll.AddChild(_cardGrid);

        // 底部详情条（悬停或点击卡牌时查看完整效果描述，保持卡面本身无冗余长文）
        var detailPanel = new PanelContainer { CustomMinimumSize = new Vector2(0f, 88f) };
        detailPanel.AddThemeStyleboxOverride("panel", MakeBoxStyle(StudioMaterials.InkBlack, StudioMaterials.PopYellow, 14));
        leftCol.AddChild(detailPanel);

        var detailBox = new VBoxContainer();
        detailBox.AddThemeConstantOverride("separation", 4);
        detailPanel.AddChild(detailBox);

        _detailTitle = new Label();
        _detailTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _detailTitle.AddThemeFontSizeOverride("font_size", 24);
        _detailTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        detailBox.AddChild(_detailTitle);

        _detailText = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _detailText.AddThemeFontSizeOverride("font_size", 22);
        _detailText.AddThemeColorOverride("font_color", Colors.White);
        detailBox.AddChild(_detailText);

        // ================= 右侧：卡组头信息 + 30 张清单 + 导入/导出/保存 =================
        var rightPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(440f, 0f),
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        rightPanel.AddThemeStyleboxOverride("panel", MakeBoxStyle(Colors.White, StudioMaterials.InkBlack, 18));
        mainSplit.AddChild(rightPanel);

        var rightCol = new VBoxContainer();
        rightCol.AddThemeConstantOverride("separation", 12);
        rightPanel.AddChild(rightCol);

        var topDeckRow = new HBoxContainer();
        topDeckRow.AddThemeConstantOverride("separation", 10);
        rightCol.AddChild(topDeckRow);

        _deckSlotBtn = MainMenu.MakePopActionBtn("", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.TeamACyan, height: 48f, fontSize: 22);
        _deckSlotBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _deckSlotBtn.Pressed += CycleEditingDeck;
        topDeckRow.AddChild(_deckSlotBtn);

        _heroBtn = MainMenu.MakePopActionBtn("", StudioMaterials.InkBlack, StudioMaterials.PopYellow, StudioMaterials.InkBlack, height: 46f, fontSize: 22);
        _heroBtn.Pressed += CycleHero;
        rightCol.AddChild(_heroBtn);

        var deckTabs = new HBoxContainer();
        rightCol.AddChild(deckTabs);
        _mainDeckTab = MainMenu.MakePopActionBtn("", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 24);
        _extraDeckTab = MainMenu.MakePopActionBtn("", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 24);
        _mainDeckTab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _extraDeckTab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mainDeckTab.Pressed += () => { _editingExtra = false; RefreshDeckList(); };
        _extraDeckTab.Pressed += () => { _editingExtra = true; RefreshDeckList(); };
        deckTabs.AddChild(_mainDeckTab);
        deckTabs.AddChild(_extraDeckTab);

        var deckScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightCol.AddChild(deckScroll);

        _deckListBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _deckListBox.AddThemeConstantOverride("separation", 6);
        deckScroll.AddChild(_deckListBox);

        var codeRow = new HBoxContainer();
        codeRow.AddThemeConstantOverride("separation", 10);
        rightCol.AddChild(codeRow);

        var exportBtn = MainMenu.MakePopActionBtn("复制卡组码", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 20);
        exportBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        exportBtn.Pressed += ExportDeckCode;
        codeRow.AddChild(exportBtn);

        var importBtn = MainMenu.MakePopActionBtn("导入剪贴板", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 20);
        importBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        importBtn.Pressed += ImportDeckCode;
        codeRow.AddChild(importBtn);

        var resetBtn = MainMenu.MakePopActionBtn("重置预组", new Color("F3F6FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 20);
        resetBtn.Pressed += () =>
        {
            var starters = DeckCodec.CreateStarterDecks(GameApp.Db);
            var matched = starters.FirstOrDefault(s => s.HeroId == _working.HeroId) ?? starters[0];
            _working = new DeckDefinition
            {
                Name = matched.Name,
                HeroId = matched.HeroId,
                CardIds = new List<string>(matched.CardIds),
                ExtraCardIds = new List<string>(matched.ExtraCardIds),
            };
            ShowStatus($"已载入最新官方预组：{_working.Name}");
            RefreshAll();
        };
        codeRow.AddChild(resetBtn);

        var bottomRow = new HBoxContainer();
        bottomRow.AddThemeConstantOverride("separation", 10);
        rightCol.AddChild(bottomRow);

        var saveBtn = MainMenu.MakePopActionBtn("保存出战", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 54f, fontSize: 24);
        saveBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        saveBtn.Pressed += SaveAndExit;
        bottomRow.AddChild(saveBtn);

        var backBtn = MainMenu.MakePopActionBtn("取消返回", StudioMaterials.InkBlack, Colors.White, StudioMaterials.InkBlack, height: 54f, fontSize: 22);
        backBtn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        bottomRow.AddChild(backBtn);
    }

    private void RefreshAll()
    {
        RefreshCollectionGrid();
        RefreshDeckList();
        var visibleCards = _editingExtra ? _working.ExtraCardIds : _working.CardIds;
        if (visibleCards.Count > 0 && GameApp.Db.TryGet(visibleCards[0], out var first))
            ShowCardDetail(first);
    }

    private void RefreshCollectionGrid()
    {
        foreach (var (key, btn) in _filterBtns)
        {
            bool active = key == _activeFilter;
            Color bg = active ? StudioMaterials.PopYellow : Colors.White;
            var st = new StyleBoxFlat
            {
                BgColor = bg,
                BorderColor = StudioMaterials.InkBlack,
                BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = active ? 5 : 3,
                CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
                ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 8, ContentMarginBottom = 8,
            };
            btn.AddThemeStyleboxOverride("normal", st);
            btn.AddThemeStyleboxOverride("hover", st);
            btn.AddThemeStyleboxOverride("pressed", st);
        }
        foreach (var child in _cardGrid.GetChildren()) child.QueueFree();

        var counts = _working.CardIds.Concat(_working.ExtraCardIds).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var cards = GameApp.Db.All
            .Where(c => c.Collectible && MatchesFilter(c))
            .OrderBy(c => c.Cost)
            .ThenBy(c => c.Id, StringComparer.Ordinal);

        foreach (var card in cards)
        {
            counts.TryGetValue(card.Id, out int inDeck);
            _cardGrid.AddChild(CreatePopCardTile(card, inDeck));
        }
    }

    private Control CreatePopCardTile(CardDef card, int countInDeck)
    {
        Color rarityBorder = card.Rarity switch
        {
            Rarity.Rare => StudioMaterials.TeamACyan,
            Rarity.Epic => StudioMaterials.TeamBMagenta,
            Rarity.Legendary => StudioMaterials.PopYellow,
            _ => StudioMaterials.InkBlack,
        };

        var tile = new PanelContainer { CustomMinimumSize = new Vector2(246f, 294f) };
        tile.AddThemeStyleboxOverride("panel", MakeBoxStyle(StudioMaterials.InkBlack, rarityBorder, 14, pad: 8));

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);
        tile.AddChild(vbox);

        // 1:1 正方形卡图容器
        var artHolder = new Control { CustomMinimumSize = new Vector2(226f, 226f) };
        vbox.AddChild(artHolder);

        var texRect = new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(card.Art),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            AnchorRight = 1f,
            AnchorBottom = 1f,
        };
        artHolder.AddChild(texRect);

        // 左上费用圆章
        var costPill = MakeBadgeLabel(card.Cost.ToString(), StudioMaterials.PopBlue, Colors.White, 44f);
        costPill.Position = new Vector2(6f, 6f);
        artHolder.AddChild(costPill);

        // 右上已携带张数角标
        if (countInDeck > 0)
        {
            var cntPill = MakeBadgeLabel($"×{countInDeck}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, 48f);
            cntPill.Position = new Vector2(172f, 6f);
            artHolder.AddChild(cntPill);
        }

        // 底部名称 + 攻血
        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(footer);

        var nameLbl = new Label
        {
            Text = card.Name,
            ClipText = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
        };
        nameLbl.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        nameLbl.AddThemeFontSizeOverride("font_size", 20);
        nameLbl.AddThemeColorOverride("font_color", Colors.White);
        footer.AddChild(nameLbl);

        if (card.Type == CardType.Minion && !card.IsFusion)
        {
            footer.AddChild(MakeBadgeLabel($"{card.Attack}/{card.Health}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, 66f, height: 32f, fontSize: 19));
        }

        // 整卡点击按钮（透明覆盖层）
        var clickOverlay = new Button
        {
            Flat = true,
            FocusMode = FocusModeEnum.None,
            AnchorRight = 1f,
            AnchorBottom = 1f,
        };
        clickOverlay.MouseEntered += () => ShowCardDetail(card);
        clickOverlay.Pressed += () =>
        {
            ShowCardDetail(card);
            TryAddCard(card);
        };
        tile.AddChild(clickOverlay);
        return tile;
    }

    private void RefreshDeckList()
    {
        foreach (var child in _deckListBox.GetChildren()) child.QueueFree();

        var hero = GameApp.Db.GetHero(_working.HeroId);
        _deckSlotBtn.Text = $"{_working.Name}  ▸";
        _heroBtn.Text = $"英雄：{hero.Name}（{hero.HeroPower.Name}） ▸";
        var visibleCards = _editingExtra ? _working.ExtraCardIds : _working.CardIds;
        _mainDeckTab.Text = $"主卡组 {_working.CardIds.Count}/{_rules.DeckSize}";
        _extraDeckTab.Text = $"额外 {_working.ExtraCardIds.Count}/{_rules.ExtraDeckSize}";
        _mainDeckTab.Modulate = _editingExtra ? new Color("CBD5E8") : Colors.White;
        _extraDeckTab.Modulate = _editingExtra ? Colors.White : new Color("CBD5E8");

        var grouped = visibleCards
            .GroupBy(id => id, StringComparer.Ordinal)
            .Select(g => (Card: GameApp.Db.Get(g.Key), Count: g.Count()))
            .OrderBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal);

        foreach (var (card, count) in grouped)
        {
            var rowBtn = MainMenu.MakePopActionBtn(
                $"[{card.Cost}]  {card.Name}" + (count > 1 ? $"  ×{count}" : ""),
                new Color("F5F7FC"),
                StudioMaterials.InkBlack,
                StudioMaterials.InkBlack,
                height: 42f,
                fontSize: 20);
            rowBtn.Alignment = HorizontalAlignment.Left;
            rowBtn.MouseEntered += () => ShowCardDetail(card);
            rowBtn.Pressed += () =>
            {
                visibleCards.Remove(card.Id);
                RefreshDeckList();
                RefreshCollectionGrid();
            };
            _deckListBox.AddChild(rowBtn);
        }
    }

    private void TryAddCard(CardDef card)
    {
        var target = card.IsFusion ? _working.ExtraCardIds : _working.CardIds;
        int capacity = card.IsFusion ? _rules.ExtraDeckSize : _rules.DeckSize;
        if (target.Count >= capacity)
        {
            ShowStatus(card.IsFusion ? "额外卡组已满" : "主卡组已满");
            return;
        }
        int max = card.Rarity == Rarity.Legendary ? _rules.MaxCopiesLegendary : _rules.MaxCopiesPerCard;
        int cur = target.Count(id => GameApp.Db.Get(id).Name == card.Name);
        if (cur >= max)
        {
            ShowStatus($"「{card.Name}」已达携带上限 ({max} 张)");
            return;
        }
        target.Add(card.Id);
        _editingExtra = card.IsFusion;
        SoundManager.Play(this, SfxId.CardSelect);
        RefreshDeckList();
        RefreshCollectionGrid();
    }

    private void ShowCardDetail(CardDef card)
    {
        string stats = card.Type == CardType.Minion && !card.IsFusion ? $" · {card.Attack}/{card.Health}" : "";
        _detailTitle.Text = $"{card.Name}  （{card.Cost} 费{stats}）";
        _detailText.Text = card.IsFusion
            ? string.Join(" + ", card.FusionMaterials.Select(name => $"[{name}]")) + (card.Text.Length > 0 ? $"\n{card.Text}" : "")
            : string.IsNullOrEmpty(card.Text) ? "无特殊效果。" : card.Text;
    }

    private void CycleEditingDeck()
    {
        int next = (GameApp.EditingDeckIndex + 1) % GameApp.Save.Decks.Count;
        LoadWorkingDeck(next);
        ShowStatus($"已切换编辑：{_working.Name}");
        RefreshAll();
    }

    private void CycleHero()
    {
        var heroes = GameApp.Db.Heroes;
        int cur = 0;
        for (int i = 0; i < heroes.Count; i++)
            if (heroes[i].Id == _working.HeroId) cur = i;
        _working.HeroId = heroes[(cur + 1) % heroes.Count].Id;
        RefreshDeckList();
    }

    private void ExportDeckCode()
    {
        var errs = DeckCodec.ValidateDeck(GameApp.Db, _working);
        if (errs.Count > 0)
        {
            ShowStatus(errs[0]);
            return;
        }
        DisplayServer.ClipboardSet(DeckCodec.Encode(_working));
        ShowStatus("卡组码已复制到剪贴板！");
    }

    private void ImportDeckCode()
    {
        string clip = DisplayServer.ClipboardGet();
        if (!DeckCodec.TryDecode(GameApp.Db, clip, out var imported, out var err) || imported == null)
        {
            ShowStatus(err ?? "导入失败");
            return;
        }
        _working = imported;
        ShowStatus($"已成功导入：{imported.Name}");
        RefreshAll();
    }

    private void SaveAndExit()
    {
        var errs = DeckCodec.ValidateDeck(GameApp.Db, _working);
        if (errs.Count > 0)
        {
            ShowStatus(errs[0]);
            return;
        }
        GameApp.Save.Decks[GameApp.EditingDeckIndex] = _working;
        GameApp.Save.SelectedDeckIndex = GameApp.EditingDeckIndex;
        GameApp.PersistSave();
        GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
    }

    private void ShowStatus(string msg) => _statusToast.Text = msg;

    private bool MatchesFilter(CardDef c) => _activeFilter switch
    {
        "Minion" => c.Type == CardType.Minion,
        "Spell" => c.Type == CardType.Spell,
        "Fusion" => c.IsFusion,
        "Dragon" => c.HasTribe("Dragon"),
        "Spellcaster" => c.HasTribe("Spellcaster"),
        _ => true,
    };

    private static StyleBoxFlat MakeBoxStyle(Color bg, Color border, int radius, int pad = 16) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = 4, BorderWidthRight = 4, BorderWidthTop = 4, BorderWidthBottom = 4,
        CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad, ContentMarginBottom = pad,
    };

    private static PanelContainer MakeBadgeLabel(string text, Color bg, Color fg, float width, float height = 36f, int fontSize = 22)
    {
        var p = new PanelContainer { CustomMinimumSize = new Vector2(width, height), MouseFilter = MouseFilterEnum.Ignore };
        p.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = StudioMaterials.InkBlack,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 3,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
        });
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", fg);
        p.AddChild(l);
        return p;
    }
}
