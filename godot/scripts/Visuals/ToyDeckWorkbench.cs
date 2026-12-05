using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using AnimeCardsGame.Battle;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

public readonly record struct WorkbenchPoolEntry(
    CardDef Card,
    int? OwnedCount,
    int MaxAllowed);

public readonly record struct WorkbenchDeckTab(
    string Label,
    bool IsActive,
    bool IsValid,
    Action OnSelect);

public readonly record struct WorkbenchActionBtn(
    string Label,
    ToyBtnVariant Variant,
    Action OnClick);

/// <summary>
/// 常规构筑与肉鸽构筑 100% 共用的「二次元潮玩构筑工作台」：
/// - 顶栏：墨黑机能顶盖 + 卡组槽位页签 + 英雄切换（常规） + 保存/返回键帽；
/// - 筛选栏：类型胶囊 + 法力费用直筛胶囊（全费 / 0-1 / 2 / 3 / 4 / 5 / 6+） + 关键词搜索框；
/// - 左栏：暖米白盲盒内衬 4 列卡牌展台（每张卡严格保持 1:1 正方形插画 + 直显 3 行富文本描述）；
/// - 右栏：波普珊瑚粉 + 酸柠黄斜纹机能侧柜（主/额外页签 + 深色法力曲线 + 潮玩圆形费用卡条清单 + 底部工具行）。
/// </summary>
public sealed partial class ToyDeckWorkbench : Control
{
    private readonly CardInspectOverlay _inspectOverlay;
    private readonly bool _showMythicFilter;
    private readonly bool _showOwnedDockTag;

    private Func<IReadOnlyList<WorkbenchDeckTab>> _getDeckTabs = () => Array.Empty<WorkbenchDeckTab>();
    private Func<(string Label, Action OnClick)?> _getHeroSwitcher = () => null;
    private Func<IReadOnlyList<WorkbenchPoolEntry>> _getPoolEntries = () => Array.Empty<WorkbenchPoolEntry>();
    private Func<(IReadOnlyList<string> MainIds, int MainTarget, IReadOnlyList<string> ExtraIds, int ExtraMax, string? StatusSubNote, bool IsValid)> _getCurrentDeck =
        () => (Array.Empty<string>(), 30, Array.Empty<string>(), 10, null, true);
    private Action<CardDef>? _onTryAddCard;
    private Action<CardDef>? _onRemoveCard;
    private IReadOnlyList<WorkbenchActionBtn> _topRightActions = Array.Empty<WorkbenchActionBtn>();
    private IReadOnlyList<WorkbenchActionBtn> _bottomDockActions = Array.Empty<WorkbenchActionBtn>();

    private string _typeFilter = "ALL";
    private int _costFilter = -1; // -1=全费, 1=0-1, 2, 3, 4, 5, 6=6+
    private string _searchQuery = "";
    private bool _editingExtra;

    private HBoxContainer _deckTabsRow = null!;
    private HBoxContainer _heroSlotWrap = null!;
    private Label _toastLabel = null!;
    private HBoxContainer _typeFilterRow = null!;
    private HBoxContainer _costFilterRow = null!;
    private GridContainer _cardGrid = null!;
    private ScrollContainer _poolScroll = null!;
    private Button _mainZoneBtn = null!;
    private Button _extraZoneBtn = null!;
    private Label _deckRuleNoteLbl = null!;
    private ManaCurveChart2D _manaCurve = null!;
    private VBoxContainer _deckListBox = null!;
    private ScrollContainer _deckScroll = null!;

    public ToyDeckWorkbench(
        CardInspectOverlay inspectOverlay,
        bool showMythicFilter = false,
        bool showOwnedDockTag = false)
    {
        _inspectOverlay = inspectOverlay;
        _showMythicFilter = showMythicFilter;
        _showOwnedDockTag = showOwnedDockTag;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void Configure(
        Func<IReadOnlyList<WorkbenchDeckTab>> getDeckTabs,
        Func<(string Label, Action OnClick)?> getHeroSwitcher,
        Func<IReadOnlyList<WorkbenchPoolEntry>> getPoolEntries,
        Func<(IReadOnlyList<string> MainIds, int MainTarget, IReadOnlyList<string> ExtraIds, int ExtraMax, string? StatusSubNote, bool IsValid)> getCurrentDeck,
        Action<CardDef> onTryAddCard,
        Action<CardDef> onRemoveCard,
        IReadOnlyList<WorkbenchActionBtn> topRightActions,
        IReadOnlyList<WorkbenchActionBtn> bottomDockActions)
    {
        _getDeckTabs = getDeckTabs;
        _getHeroSwitcher = getHeroSwitcher;
        _getPoolEntries = getPoolEntries;
        _getCurrentDeck = getCurrentDeck;
        _onTryAddCard = onTryAddCard;
        _onRemoveCard = onRemoveCard;
        _topRightActions = topRightActions;
        _bottomDockActions = bottomDockActions;
    }

    public void SetInitialState(bool extraTab, string typeFilter = "ALL")
    {
        _editingExtra = extraTab;
        _typeFilter = typeFilter;
    }

    public void SetExtraTab(bool extraTab)
    {
        _editingExtra = extraTab;
    }

    public void ShowToast(string message, bool isError = false)
    {
        if (_toastLabel == null) return;
        _toastLabel.Text = message;
        _toastLabel.AddThemeColorOverride("font_color",
            isError ? new Color("FF6B8B") : ToyUiKit.HazardLime);
    }

    public void BuildLayout(float safeInsetX = 0f)
    {
        ClearChildrenImmediate(this);
        AddChild(ToyUiKit.CreateScreenChassis());

        var rootV = new VBoxContainer();
        rootV.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        rootV.AddThemeConstantOverride("separation", 10);
        AddChild(rootV);

        // ================= 1. 顶部墨黑潮玩机能顶栏 =================
        var topBar = new PanelContainer { CustomMinimumSize = new Vector2(0f, 58f) };
        topBar.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = ToyUiKit.HeaderInk,
            BorderColor = ToyUiKit.ComicInk,
            BorderWidthBottom = 4,
            ContentMarginLeft = 20 + safeInsetX,
            ContentMarginRight = 20 + safeInsetX,
            ContentMarginTop = 7,
            ContentMarginBottom = 7,
        });
        rootV.AddChild(topBar);

        var topH = new HBoxContainer();
        topH.AddThemeConstantOverride("separation", 10);
        topBar.AddChild(topH);

        var brandTag = ToyUiKit.MakePillBadge(
            _showOwnedDockTag ? "📚 冒险构筑台" : "📚 卡组工作台",
            ToyUiKit.HazardLime, ToyUiKit.ComicInk, ToyUiKit.ComicInk, fontSize: 17);
        topH.AddChild(brandTag);

        _deckTabsRow = new HBoxContainer();
        _deckTabsRow.AddThemeConstantOverride("separation", 8);
        topH.AddChild(_deckTabsRow);

        _heroSlotWrap = new HBoxContainer();
        topH.AddChild(_heroSlotWrap);

        _toastLabel = ToyUiKit.MakeTitleLabel("", 17, ToyUiKit.HazardLime, HorizontalAlignment.Right);
        _toastLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        topH.AddChild(_toastLabel);

        foreach (var act in _topRightActions)
        {
            var actCopy = act;
            var btn = ToyUiKit.MakeKeycapButton(actCopy.Label, actCopy.Variant, height: 42f, fontSize: 18);
            btn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                actCopy.OnClick();
            };
            topH.AddChild(btn);
        }

        // ================= 2. 主体双栏区域（筛选条 + 左暖白展台 + 右珊瑚斜纹机能柜） =================
        var bodyMargin = new MarginContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        bodyMargin.AddThemeConstantOverride("margin_left", (int)(18f + safeInsetX));
        bodyMargin.AddThemeConstantOverride("margin_right", (int)(18f + safeInsetX));
        bodyMargin.AddThemeConstantOverride("margin_top", 2);
        bodyMargin.AddThemeConstantOverride("margin_bottom", 14);
        rootV.AddChild(bodyMargin);

        var mainSplit = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        mainSplit.AddThemeConstantOverride("separation", 16);
        bodyMargin.AddChild(mainSplit);

        // ---------- 左栏：筛选条 + 暖米白 4 列卡牌展台 ----------
        var leftCol = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 2.45f,
        };
        leftCol.AddThemeConstantOverride("separation", 10);
        mainSplit.AddChild(leftCol);

        var filterBar = new HBoxContainer();
        filterBar.AddThemeConstantOverride("separation", 8);
        leftCol.AddChild(filterBar);

        _typeFilterRow = new HBoxContainer();
        _typeFilterRow.AddThemeConstantOverride("separation", 6);
        filterBar.AddChild(_typeFilterRow);

        var sepDot = ToyUiKit.MakeTitleLabel("｜", 18, new Color("475569"));
        filterBar.AddChild(sepDot);

        _costFilterRow = new HBoxContainer();
        _costFilterRow.AddThemeConstantOverride("separation", 5);
        filterBar.AddChild(_costFilterRow);

        var searchInput = ToyUiKit.MakeSearchInput("🔍 搜索名称 / 效果 / 种族 / 关键词...", q =>
        {
            _searchQuery = q;
            RefreshPoolGrid();
        }, height: 38f, fontSize: 16);
        filterBar.AddChild(searchInput);

        var (creamPanel, creamBody) = ToyUiKit.CreateCreamStagePanel(null, padX: 14, padY: 12, showHalftone: true);
        creamPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        creamPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftCol.AddChild(creamPanel);

        _poolScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        creamBody.AddChild(_poolScroll);

        var centerGridHost = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        _poolScroll.AddChild(centerGridHost);

        _cardGrid = new GridContainer
        {
            Columns = 4,
        };
        _cardGrid.AddThemeConstantOverride("h_separation", 16);
        _cardGrid.AddThemeConstantOverride("v_separation", 16);
        centerGridHost.AddChild(_cardGrid);

        // ---------- 右栏：珊瑚粉 + 酸柠黄警示斜纹机能侧柜 ----------
        var (dockOuter, dockBody) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "出战卡组舱", innerPadX: 12, innerPadY: 10);
        dockOuter.CustomMinimumSize = new Vector2(464f, 0f);
        dockOuter.SizeFlagsVertical = SizeFlags.ExpandFill;
        mainSplit.AddChild(dockOuter);

        var zoneRow = new HBoxContainer();
        zoneRow.AddThemeConstantOverride("separation", 8);
        dockBody.AddChild(zoneRow);

        _mainZoneBtn = ToyUiKit.MakeFilterPill("主卡组", active: true, height: 40f, fontSize: 17, activeColor: ToyUiKit.PopYellow);
        _mainZoneBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _mainZoneBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _editingExtra = false;
            RefreshDeckPanel();
        };
        zoneRow.AddChild(_mainZoneBtn);

        _extraZoneBtn = ToyUiKit.MakeFilterPill("额外卡组", active: false, height: 40f, fontSize: 17, activeColor: ToyUiKit.ElectricCyan);
        _extraZoneBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _extraZoneBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _editingExtra = true;
            RefreshDeckPanel();
        };
        zoneRow.AddChild(_extraZoneBtn);

        _deckRuleNoteLbl = ToyUiKit.MakeBodyLabel("", 14, ToyUiKit.HazardLime, HorizontalAlignment.Center);
        _deckRuleNoteLbl.Visible = false;
        dockBody.AddChild(_deckRuleNoteLbl);

        _manaCurve = new ManaCurveChart2D(darkTheme: true);
        dockBody.AddChild(_manaCurve);

        _deckScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        dockBody.AddChild(_deckScroll);

        _deckListBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        _deckListBox.AddThemeConstantOverride("separation", 6);
        _deckScroll.AddChild(_deckListBox);

        if (_bottomDockActions.Count > 0)
        {
            var botRow = new HBoxContainer();
            botRow.AddThemeConstantOverride("separation", 8);
            dockBody.AddChild(botRow);

            foreach (var act in _bottomDockActions)
            {
                var actCopy = act;
                var btn = ToyUiKit.MakeKeycapButton(actCopy.Label, actCopy.Variant, height: 40f, fontSize: 16);
                btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                btn.Pressed += () =>
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    actCopy.OnClick();
                };
                botRow.AddChild(btn);
            }
        }
    }

    public void RefreshAll()
    {
        RefreshHeaderTabs();
        RefreshFilterButtons();
        RefreshPoolGrid();
        RefreshDeckPanel();
    }

    public void RefreshHeaderTabs()
    {
        ClearChildrenImmediate(_deckTabsRow);
        foreach (var tab in _getDeckTabs())
        {
            var tabCopy = tab;
            Color actCol = tabCopy.IsValid ? ToyUiKit.PopYellow : new Color("FBBF24");
            var pill = ToyUiKit.MakeFilterPill(tabCopy.Label, tabCopy.IsActive, height: 38f, fontSize: 16, activeColor: actCol);
            pill.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                tabCopy.OnSelect();
            };
            _deckTabsRow.AddChild(pill);
        }

        ClearChildrenImmediate(_heroSlotWrap);
        var heroSw = _getHeroSwitcher();
        if (heroSw.HasValue)
        {
            var hs = heroSw.Value;
            var hBtn = ToyUiKit.MakeFilterPill(hs.Label, active: false, height: 38f, fontSize: 16);
            hBtn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                hs.OnClick();
            };
            _heroSlotWrap.AddChild(hBtn);
        }
    }

    private void RefreshFilterButtons()
    {
        ClearChildrenImmediate(_typeFilterRow);
        var types = new List<(string Key, string Label)>
        {
            ("ALL", "全部"),
            ("Minion", "随从"),
            ("Spell", "法术/后援"),
            ("Fusion", "融合"),
        };
        if (_showMythicFilter)
            types.Add(("Mythic", "神话"));

        foreach (var (key, label) in types)
        {
            string k = key;
            var btn = ToyUiKit.MakeFilterPill(label, _typeFilter == k, height: 38f, fontSize: 16, activeColor: ToyUiKit.ElectricCyan);
            btn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _typeFilter = k;
                RefreshFilterButtons();
                RefreshPoolGrid();
            };
            _typeFilterRow.AddChild(btn);
        }

        ClearChildrenImmediate(_costFilterRow);
        (int Bucket, string Label)[] costs =
        {
            (-1, "全费"),
            (1, "0-1"),
            (2, "2"),
            (3, "3"),
            (4, "4"),
            (5, "5"),
            (6, "6+"),
        };
        foreach (var (bucket, label) in costs)
        {
            int b = bucket;
            var btn = ToyUiKit.MakeFilterPill(label, _costFilter == b, height: 36f, fontSize: 15, activeColor: ToyUiKit.PopYellow);
            btn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _costFilter = (_costFilter == b && b != -1) ? -1 : b;
                RefreshFilterButtons();
                RefreshPoolGrid();
            };
            _costFilterRow.AddChild(btn);
        }
    }

    public void RefreshPoolGrid()
    {
        int keepScroll = _poolScroll?.ScrollVertical ?? 0;
        ClearChildrenImmediate(_cardGrid);

        var (mainIds, _, extraIds, _, _, _) = _getCurrentDeck();
        var usedMap = mainIds.Concat(extraIds)
            .GroupBy(id => id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        float cardW = 288f;
        float cardH = _showOwnedDockTag ? 438f : 422f;

        foreach (var entry in _getPoolEntries())
        {
            var card = entry.Card;
            if (!MatchesFilter(card)) continue;

            usedMap.TryGetValue(card.Id, out int used);
            string? dockTag = _showOwnedDockTag && entry.OwnedCount.HasValue
                ? $"持有 {entry.OwnedCount.Value} · 已放 {used}/{entry.MaxAllowed}"
                : null;

            var tile = new StyledCard2D(
                card,
                Card2DPreset.CollectionTile,
                countBadge: used,
                isSelectedHighlight: used > 0,
                bottomDockTag: dockTag)
            {
                CustomMinimumSize = new Vector2(cardW, cardH),
            };

            CardDef captured = card;
            _inspectOverlay.BindCardControl(tile, () => captured, onShortClick: () =>
            {
                _onTryAddCard?.Invoke(captured);
            });
            _cardGrid.AddChild(tile);
        }

        RestoreScrollLater(_poolScroll, keepScroll);
    }

    public void RefreshDeckPanel()
    {
        int keepScroll = _deckScroll?.ScrollVertical ?? 0;
        var (mainIds, mainTarget, extraIds, extraMax, statusNote, isValid) = _getCurrentDeck();

        string validTick = mainIds.Count == mainTarget && isValid ? " ✓" : "";
        StyleZonePill(_mainZoneBtn, $"主卡组 {mainIds.Count}/{mainTarget}{validTick}", !_editingExtra, ToyUiKit.PopYellow);
        StyleZonePill(_extraZoneBtn, $"额外 {extraIds.Count}/{extraMax}", _editingExtra, ToyUiKit.ElectricCyan);

        if (!string.IsNullOrEmpty(statusNote))
        {
            _deckRuleNoteLbl.Text = statusNote!;
            _deckRuleNoteLbl.Visible = true;
        }
        else
        {
            _deckRuleNoteLbl.Visible = false;
        }

        _manaCurve.SetCosts(mainIds.Where(id => GameApp.Db.TryGet(id, out _)).Select(id => GameApp.Db.Get(id).Cost));

        ClearChildrenImmediate(_deckListBox);
        var visibleIds = _editingExtra ? extraIds : mainIds;
        var grouped = visibleIds
            .Where(id => GameApp.Db.TryGet(id, out _))
            .GroupBy(id => id, StringComparer.Ordinal)
            .Select(g => (Card: GameApp.Db.Get(g.Key), Count: g.Count()))
            .OrderBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal);

        foreach (var (card, count) in grouped)
        {
            CardDef cap = card;
            var bar = new ToyDeckEntryBar(cap, count);
            _inspectOverlay.BindCardControl(bar, () => cap, onShortClick: () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _onRemoveCard?.Invoke(cap);
            });
            _deckListBox.AddChild(bar);
        }

        RestoreScrollLater(_deckScroll, keepScroll);
    }

    private static void StyleZonePill(Button btn, string text, bool active, Color activeCol)
    {
        btn.Text = text;
        Color bg = active ? activeCol : new Color("232B3E");
        Color fg = active ? ToyUiKit.ComicInk : new Color("CBD5E1");
        Color bd = active ? ToyUiKit.ComicInk : new Color("3B4762");
        btn.AddThemeColorOverride("font_color", fg);
        btn.AddThemeColorOverride("font_hover_color", fg);
        btn.AddThemeColorOverride("font_pressed_color", fg);
        var st = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = bd,
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = active ? 4 : 2,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4,
        };
        btn.AddThemeStyleboxOverride("normal", st);
        btn.AddThemeStyleboxOverride("hover", st);
        btn.AddThemeStyleboxOverride("pressed", st);
    }

    private bool MatchesFilter(CardDef c)
    {
        bool catOk = _typeFilter switch
        {
            "Minion" => c.Type == CardType.Minion && !c.IsFusion,
            "Spell" => c.Type == CardType.Spell && !c.IsLandmark,
            "Fusion" => c.IsFusion || c.IsLandmark,
            "Mythic" => c.Rarity == Rarity.Mythic,
            _ => true,
        };
        if (!catOk) return false;

        if (_costFilter != -1)
        {
            bool costOk = _costFilter switch
            {
                1 => c.Cost <= 1,
                6 => c.Cost >= 6,
                _ => c.Cost == _costFilter,
            };
            if (!costOk) return false;
        }

        if (string.IsNullOrWhiteSpace(_searchQuery)) return true;

        string q = _searchQuery;
        if (c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if ((c.Text ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.IsFusion && c.FormatFusionRecipe().Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.Tribes.Any(t => t.Contains(q, StringComparison.OrdinalIgnoreCase)
            || BattleScene.FormatTribeZh(t).Contains(q, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (BattleScene.FormatRarityZh(c.Rarity).Contains(q, StringComparison.OrdinalIgnoreCase)) return true;
        if (c.SpellKind == SpellKind.Trap && "陷阱".Contains(q, StringComparison.Ordinal)) return true;
        if (c.SpellKind == SpellKind.Amulet && "护符".Contains(q, StringComparison.Ordinal)) return true;
        if (c.SpellKind == SpellKind.Equipment && "装备".Contains(q, StringComparison.Ordinal)) return true;
        if (c.SpellKind == SpellKind.Landmark && "地标".Contains(q, StringComparison.Ordinal)) return true;
        return false;
    }

    private static void RestoreScrollLater(ScrollContainer? sc, int value)
    {
        if (sc == null) return;
        Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(sc)) sc.ScrollVertical = value;
        }).CallDeferred();
    }

    private static void ClearChildrenImmediate(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    /// <summary>
    /// 潮玩机能侧柜内的紧凑单卡横条：
    /// 左侧蓝色圆形法力晶球 + 稀有度色边 + 卡名 + 右侧黄色数量胶囊 ×N + 悬停移除提示。
    /// </summary>
    private sealed partial class ToyDeckEntryBar : Button
    {
        private readonly CardDef _card;
        private readonly int _count;

        public ToyDeckEntryBar(CardDef card, int count)
        {
            _card = card;
            _count = count;
            Flat = true;
            CustomMinimumSize = new Vector2(0f, 42f);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            FocusMode = FocusModeEnum.None;
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 40f) return;
            bool hov = IsHovered();
            Color rCol = StudioMaterials.GetRarityColor(_card.Rarity);

            Rect2 box = new(1f, 1f, sz.X - 2f, sz.Y - 2f);
            DrawStyleBox(new StyleBoxFlat
            {
                BgColor = hov ? new Color("312338") : new Color("242C40"),
                BorderColor = hov ? ToyUiKit.DockCoral : new Color("384562"),
                BorderWidthLeft = 5,
                BorderWidthRight = 2,
                BorderWidthTop = 2,
                BorderWidthBottom = 3,
                CornerRadiusTopLeft = 10,
                CornerRadiusTopRight = 10,
                CornerRadiusBottomLeft = 10,
                CornerRadiusBottomRight = 10,
            }, box);

            // 左侧稀有度能量竖条
            DrawRect(new Rect2(2.5f, 5f, 3.5f, sz.Y - 10f), rCol, filled: true);

            // 左侧圆形法力水晶徽章
            Vector2 cCenter = new(26f, sz.Y * 0.5f);
            DrawCircle(cCenter, 13.5f, ToyUiKit.ComicInk);
            DrawCircle(cCenter, 11.5f, _card.IsFusion ? new Color("7C3AED") : new Color("0284C7"));
            DrawArc(cCenter, 10.5f, -Mathf.Pi * 0.85f, -Mathf.Pi * 0.15f, 10, new Color(1f, 1f, 1f, 0.45f), 1.6f, antialiased: true);

            var font = AcrylicActors.HeavyFont;
            string costStr = _card.Cost.ToString();
            Vector2 cs = font.GetStringSize(costStr, HorizontalAlignment.Left, -1f, 15);
            float asc15 = font.GetAscent(15), desc15 = font.GetDescent(15);
            DrawStringOutline(font, new Vector2(cCenter.X - cs.X * 0.5f, cCenter.Y + (asc15 - desc15) * 0.5f - 1f),
                costStr, HorizontalAlignment.Left, -1f, 15, 4, ToyUiKit.ComicInk);
            DrawString(font, new Vector2(cCenter.X - cs.X * 0.5f, cCenter.Y + (asc15 - desc15) * 0.5f - 1f),
                costStr, HorizontalAlignment.Left, -1f, 15, Colors.White);

            // 右侧数量徽章 ×N + 移除小圆钮
            float rightCursor = sz.X - 10f;
            Vector2 minusC = new(rightCursor - 11f, sz.Y * 0.5f);
            DrawCircle(minusC, 10f, hov ? new Color("EF4444") : new Color("192030"));
            DrawLine(minusC + new Vector2(-4.5f, 0f), minusC + new Vector2(+4.5f, 0f), Colors.White, 2.2f);
            rightCursor -= 28f;

            if (_count > 1)
            {
                Rect2 cntPill = new(rightCursor - 36f, sz.Y * 0.5f - 11f, 34f, 22f);
                DrawStyleBox(new StyleBoxFlat
                {
                    BgColor = ToyUiKit.PopYellow,
                    BorderColor = ToyUiKit.ComicInk,
                    BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                    CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
                }, cntPill);
                string cntTxt = $"×{_count}";
                Vector2 cts = font.GetStringSize(cntTxt, HorizontalAlignment.Left, -1f, 13);
                float a13 = font.GetAscent(13), d13 = font.GetDescent(13);
                DrawString(font, new Vector2(cntPill.GetCenter().X - cts.X * 0.5f, cntPill.GetCenter().Y + (a13 - d13) * 0.5f - 1f),
                    cntTxt, HorizontalAlignment.Left, -1f, 13, ToyUiKit.ComicInk);
                rightCursor -= 42f;
            }

            // 中部卡牌名称
            Color nameCol = _card.Rarity == Rarity.Mythic ? new Color("FDA4AF")
                : _card.Rarity == Rarity.Legendary ? new Color("FDE68A")
                : Colors.White;
            float nameX = 46f;
            float maxNameW = Math.Max(40f, rightCursor - nameX - 4f);
            float asc16 = font.GetAscent(16), desc16 = font.GetDescent(16);
            DrawString(font, new Vector2(nameX, sz.Y * 0.5f + (asc16 - desc16) * 0.5f - 1f),
                _card.Name, HorizontalAlignment.Left, maxNameW, 16, nameCol);
        }
    }
}
