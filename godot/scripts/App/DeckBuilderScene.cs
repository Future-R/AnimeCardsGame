using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.Battle;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 波普风格收藏与卡组编辑器（1:1 纯净方图、卡图外镶嵌式彩色稀有度宝石与种族标签、顶部多维搜索、长按弹出二级卡牌检视遮罩）。
/// </summary>
public partial class DeckBuilderScene : Control
{
    private DeckDefinition _working = null!;
    private string _activeFilter = "ALL";
    private string _searchQuery = "";
    private bool _editingExtra;
    private readonly RulesConfig _rules = new();

    private GridContainer _cardGrid = null!;
    private VBoxContainer _deckListBox = null!;
    private LineEdit _searchInput = null!;
    private Button _clearSearchBtn = null!;
    private Button _heroBtn = null!;
    private Button _deckSlotBtn = null!;
    private Button _mainDeckTab = null!;
    private Button _extraDeckTab = null!;
    private Label _statusToast = null!;
    private Label _detailTitle = null!;
    private Label _detailText = null!;
    private CardInspectOverlay _inspectOverlay = null!;

    private readonly List<(string Key, Button Btn)> _filterBtns = new();
    private string? _capturePath;
    private int _captureFrames = -1;

    public override void _Ready()
    {
        LoadWorkingDeck(GameApp.EditingDeckIndex);
        string? capMode = System.Environment.GetEnvironmentVariable("DECK_CAPTURE_MODE");
        if (capMode == "extra")
        {
            _working.ExtraCardIds = GameApp.Db.All.Where(c => c.IsFusion).SelectMany(c => Enumerable.Repeat(c.Id, 2)).Take(_rules.ExtraDeckSize).ToList();
            _editingExtra = true;
            _activeFilter = "Fusion";
        }
        BuildUi();
        RefreshAll();

        if (capMode == "inspect")
        {
            var sample = GameApp.Db.FindByName("青眼白龙") ?? GameApp.Db.All[0];
            _inspectOverlay.ShowCard(sample);
        }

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
        {
            if (_inspectOverlay.IsOpen) { _inspectOverlay.HideOverlay(); return; }
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        }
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

        _inspectOverlay = new CardInspectOverlay();
        AddChild(_inspectOverlay);

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var rootMargin = new MarginContainer
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            OffsetLeft = 24f + safeX, OffsetTop = 20f, OffsetRight = -(24f + safeX), OffsetBottom = -20f,
        };
        AddChild(rootMargin);

        var mainSplit = new HBoxContainer();
        mainSplit.AddThemeConstantOverride("separation", 20);
        rootMargin.AddChild(mainSplit);

        // ================= 左侧：筛选 + 搜索栏 + 卡牌收藏网格 + 选中详情条 =================
        var leftCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.45f };
        leftCol.AddThemeConstantOverride("separation", 14);
        mainSplit.AddChild(leftCol);

        var filterBar = new HBoxContainer();
        filterBar.AddThemeConstantOverride("separation", 10);
        leftCol.AddChild(filterBar);

        (string Key, string Label)[] filters =
        {
            ("ALL", "全部"), ("Minion", "随从"), ("Spell", "法术"), ("Fusion", "融合"),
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

        _searchInput = new LineEdit
        {
            PlaceholderText = "搜索名称 / 效果描述 / 标签（如：龙、魔法使、守护）...",
            CustomMinimumSize = new Vector2(360f, 46f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClearButtonEnabled = false,
        };
        _searchInput.AddThemeFontSizeOverride("font_size", 20);
        _searchInput.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        _searchInput.AddThemeColorOverride("font_placeholder_color", new Color("64748B"));
        _searchInput.AddThemeColorOverride("caret_color", StudioMaterials.InkBlack);
        var searchStyle = new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderColor = StudioMaterials.InkBlack,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 6, ContentMarginBottom = 6,
        };
        var searchFocus = (StyleBoxFlat)searchStyle.Duplicate();
        searchFocus.BorderColor = StudioMaterials.RarityRare;
        _searchInput.AddThemeStyleboxOverride("normal", searchStyle);
        _searchInput.AddThemeStyleboxOverride("focus", searchFocus);
        _searchInput.TextChanged += newText =>
        {
            _searchQuery = newText?.Trim() ?? "";
            _clearSearchBtn.Visible = _searchQuery.Length > 0;
            RefreshCollectionGrid();
        };
        filterBar.AddChild(_searchInput);

        _clearSearchBtn = MainMenu.MakePopActionBtn("清空", new Color("FEE2E2"), StudioMaterials.InkBlack, StudioMaterials.PopRed, height: 46f, fontSize: 19);
        _clearSearchBtn.Visible = false;
        _clearSearchBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _searchInput.Text = "";
            _searchQuery = "";
            _clearSearchBtn.Visible = false;
            RefreshCollectionGrid();
        };
        filterBar.AddChild(_clearSearchBtn);

        _statusToast = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _statusToast.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _statusToast.AddThemeFontSizeOverride("font_size", 20);
        _statusToast.AddThemeColorOverride("font_color", StudioMaterials.TeamBMagenta);
        filterBar.AddChild(_statusToast);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftCol.AddChild(scroll);

        _cardGrid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _cardGrid.AddThemeConstantOverride("h_separation", 14);
        _cardGrid.AddThemeConstantOverride("v_separation", 14);
        scroll.AddChild(_cardGrid);

        var detailPanel = new PanelContainer { CustomMinimumSize = new Vector2(0f, 92f) };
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
            var starters = GameApp.LoadStarterDecks();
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
        Color rarityCol = StudioMaterials.GetRarityColor(card.Rarity);
        Color cardBg = card.Rarity switch
        {
            Rarity.Legendary => new Color("221B0A"),
            Rarity.Epic => new Color("211029"),
            Rarity.Rare => new Color("0E1E30"),
            _ => StudioMaterials.InkBlack,
        };
        int borderW = card.Rarity == Rarity.Common ? 4 : 6;

        var tile = new PanelContainer { CustomMinimumSize = new Vector2(246f, 336f), MouseFilter = MouseFilterEnum.Pass };
        tile.AddThemeStyleboxOverride("panel", MakeBoxStyle(cardBg, rarityCol, 14, pad: 8, borderWidth: borderW));

        var vbox = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 4);
        tile.AddChild(vbox);

        // 1:1 纯净正方形卡图容器（卡图上不再压稀有度文字或标签，仅保留左上费用与右上携带数）
        var artHolder = new Control { CustomMinimumSize = new Vector2(226f, 218f), MouseFilter = MouseFilterEnum.Ignore };
        vbox.AddChild(artHolder);

        var texRect = new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(card.Art),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        artHolder.AddChild(texRect);

        var costPill = MakeBadgeLabel(card.Cost.ToString(), StudioMaterials.PopBlue, Colors.White, 42f, height: 34f, fontSize: 21);
        costPill.Position = new Vector2(6f, 6f);
        artHolder.AddChild(costPill);

        if (countInDeck > 0)
        {
            var cntPill = MakeBadgeLabel($"×{countInDeck}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, 48f, height: 34f, fontSize: 20);
            cntPill.Position = new Vector2(172f, 6f);
            artHolder.AddChild(cntPill);
        }

        // 卡图外第 1 层：炉石/影之诗式中央镶嵌彩色稀有度宝石分隔线
        var gemRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        gemRow.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(gemRow);

        gemRow.AddChild(new ColorRect { Color = new Color("334155"), CustomMinimumSize = new Vector2(72f, 2f), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });
        gemRow.AddChild(new RarityGem2D(card.Rarity, new Vector2(44f, 18f)));
        gemRow.AddChild(new ColorRect { Color = new Color("334155"), CustomMinimumSize = new Vector2(72f, 2f), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });

        // 卡图外第 2 层：卡牌名称
        var nameLbl = new Label
        {
            Text = card.Name,
            ClipText = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        nameLbl.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        nameLbl.AddThemeFontSizeOverride("font_size", 19);
        nameLbl.AddThemeColorOverride("font_color", card.Rarity == Rarity.Legendary ? StudioMaterials.PopYellow : Colors.White);
        vbox.AddChild(nameLbl);

        // 卡图外第 3 层：左侧种族/子类型标签 + 右侧随从攻血
        var metaFooter = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, CustomMinimumSize = new Vector2(0f, 30f), MouseFilter = MouseFilterEnum.Ignore };
        metaFooter.AddThemeConstantOverride("separation", 6);
        vbox.AddChild(metaFooter);

        string outsideTag = card.Tribes.Count > 0
            ? string.Join("·", card.Tribes.Select(BattleScene.FormatTribeZh))
            : card.IsFusion ? "融合"
            : card.Type == CardType.Minion ? ""
            : card.SpellKind == SpellKind.Trap ? "陷阱"
            : card.SpellKind == SpellKind.Amulet ? $"护符{card.Durability}"
            : "法术";
        if (outsideTag.Length > 0)
        {
            Color tagBg = card.Tribes.Count > 0 ? new Color("172A45") : new Color("1E293B");
            Color tagFg = card.Tribes.Count > 0 ? new Color("7DD3FC") : new Color("CBD5E1");
            float tagW = Math.Max(58f, outsideTag.Length * 20f + 18f);
            metaFooter.AddChild(MakeBadgeLabel(outsideTag, tagBg, tagFg, tagW, height: 28f, fontSize: 16));
        }

        metaFooter.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore });

        if (card.Type == CardType.Minion && !card.IsFusion)
        {
            metaFooter.AddChild(MakeBadgeLabel($"{card.Attack}/{card.Health}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, 64f, height: 28f, fontSize: 18));
        }

        // 透明交互层：短按加牌，长按（或右键）弹出二级卡牌检视遮罩
        var clickOverlay = new Control
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Pass,
        };
        clickOverlay.MouseEntered += () => ShowCardDetail(card);
        _inspectOverlay.BindCardControl(clickOverlay, () => card, onShortClick: () =>
        {
            ShowCardDetail(card);
            TryAddCard(card);
        });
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
            // 卡组清单仅保留稀有度边框颜色与底色，不再附加冗余稀有度文字或标签后缀
            Color rCol = StudioMaterials.GetRarityColor(card.Rarity);
            Color rowBg = card.Rarity switch
            {
                Rarity.Legendary => new Color("FFFBEB"),
                Rarity.Epic => new Color("FDF4FF"),
                Rarity.Rare => new Color("F0F9FF"),
                _ => new Color("F8FAFC"),
            };
            var rowBtn = MainMenu.MakePopActionBtn(
                $"[{card.Cost}]  {card.Name}" + (count > 1 ? $"  ×{count}" : ""),
                rowBg,
                StudioMaterials.InkBlack,
                rCol,
                height: 42f,
                fontSize: 20);
            rowBtn.Alignment = HorizontalAlignment.Left;
            rowBtn.MouseEntered += () => ShowCardDetail(card);
            _inspectOverlay.BindCardControl(rowBtn, () => card, onShortClick: () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                visibleCards.Remove(card.Id);
                RefreshDeckList();
                RefreshCollectionGrid();
            });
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
        var metaParts = new List<string>
        {
            $"{card.Cost}费",
            BattleScene.FormatRarityZh(card.Rarity),
            card.Type == CardType.Minion
                ? (card.IsFusion ? "融合随从" : "随从")
                : card.SpellKind switch { SpellKind.Trap => "陷阱", SpellKind.Amulet => "护符", _ => "法术" },
        };
        if (card.Tribes.Count > 0)
            metaParts.Add(string.Join("/", card.Tribes.Select(BattleScene.FormatTribeZh)));
        if (card.Type == CardType.Minion && !card.IsFusion)
            metaParts.Add($"{card.Attack}/{card.Health}");

        _detailTitle.Text = $"{card.Name}  （{string.Join(" · ", metaParts)}）  · 长按卡牌可放大检视";
        _detailTitle.AddThemeColorOverride("font_color",
            card.Rarity == Rarity.Common ? Colors.White : StudioMaterials.GetRarityColor(card.Rarity));

        _detailText.Text = card.IsFusion
            ? $"【融合条件】{card.FormatFusionRecipe()}" + (card.Text.Length > 0 ? $"\n{card.Text}" : "")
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

    private bool MatchesFilter(CardDef c)
    {
        bool catOk = _activeFilter switch
        {
            "Minion" => c.Type == CardType.Minion,
            "Spell" => c.Type == CardType.Spell,
            "Fusion" => c.IsFusion,
            _ => true,
        };
        if (!catOk) return false;
        if (string.IsNullOrWhiteSpace(_searchQuery)) return true;

        string q = _searchQuery;
        if (c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.Text.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.IsFusion && c.FormatFusionRecipe().Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.Tribes.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase)
            || BattleScene.FormatTribeZh(t).Contains(q, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (BattleScene.FormatRarityZh(c.Rarity).Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.SpellKind == SpellKind.Trap && "陷阱".Contains(q, StringComparison.Ordinal)) return true;
        if (c.SpellKind == SpellKind.Amulet && "护符".Contains(q, StringComparison.Ordinal)) return true;
        return false;
    }

    private static StyleBoxFlat MakeBoxStyle(Color bg, Color border, int radius, int pad = 16, int borderWidth = 4) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderWidth, BorderWidthRight = borderWidth, BorderWidthTop = borderWidth, BorderWidthBottom = borderWidth,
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
