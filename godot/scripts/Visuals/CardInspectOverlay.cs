using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using AnimeCardsGame.Battle;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;
using Godot;
using static Godot.Control;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 炉石/影之诗风格卡图外镶嵌式彩色稀有度宝石控件（纯图形切面与高光，不加文字，放在卡图外分隔线处）。
/// </summary>
public sealed partial class RarityGem2D : Control
{
    public Rarity Rarity { get; set; } = Rarity.Common;

    public RarityGem2D()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(44f, 22f);
    }

    public RarityGem2D(Rarity rarity, Vector2 size)
    {
        Rarity = rarity;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = size;
    }

    public override void _Draw()
    {
        var sz = Size;
        if (sz.X < 4f || sz.Y < 4f) sz = CustomMinimumSize;
        var c = sz * 0.5f;
        float rx = sz.X * 0.44f;
        float ry = sz.Y * 0.44f;

        Color ink = StudioMaterials.InkBlack;
        Color gem = StudioMaterials.GetRarityColor(Rarity);
        Color glint = gem.Lightened(0.48f);
        Color shade = gem.Darkened(0.28f);

        if (Rarity == Rarity.Common)
        {
            // 普通：冷银灰椭圆圆润宝石（外包深墨黑镶边）
            DrawOvalPoly(c, rx * 0.72f, ry * 0.86f, ink);
            DrawOvalPoly(c, rx * 0.54f, ry * 0.62f, new Color("CBD5E1"));
            DrawOvalPoly(c + new Vector2(-rx * 0.12f, -ry * 0.16f), rx * 0.22f, ry * 0.22f, Colors.White);
            return;
        }

        if (Rarity is Rarity.Legendary or Rarity.Mythic)
        {
            // 传说 / 神话：皇家双翼星钻徽记 + 璀璨白金星核
            Vector2[] wingBezel =
            {
                new(c.X - rx, c.Y),
                new(c.X - rx * 0.45f, c.Y - ry * 0.62f),
                new(c.X, c.Y - ry),
                new(c.X + rx * 0.45f, c.Y - ry * 0.62f),
                new(c.X + rx, c.Y),
                new(c.X + rx * 0.45f, c.Y + ry * 0.62f),
                new(c.X, c.Y + ry),
                new(c.X - rx * 0.45f, c.Y + ry * 0.62f),
            };
            DrawColoredPolygon(wingBezel, ink);

            float sx = rx * 0.80f, sy = ry * 0.78f;
            Vector2[] wingFill =
            {
                new(c.X - sx, c.Y),
                new(c.X - sx * 0.42f, c.Y - sy * 0.58f),
                new(c.X, c.Y - sy),
                new(c.X + sx * 0.42f, c.Y - sy * 0.58f),
                new(c.X + sx, c.Y),
                new(c.X + sx * 0.42f, c.Y + sy * 0.58f),
                new(c.X, c.Y + sy),
                new(c.X - sx * 0.42f, c.Y + sy * 0.58f),
            };
            DrawColoredPolygon(wingFill, gem);

            // 上半切面高光 + 中央白芯星芒
            DrawColoredPolygon(new Vector2[]
            {
                new(c.X - sx * 0.72f, c.Y),
                new(c.X, c.Y - sy * 0.88f),
                new(c.X + sx * 0.72f, c.Y),
            }, glint);
            DrawColoredPolygon(new Vector2[]
            {
                new(c.X - sx * 0.26f, c.Y),
                new(c.X, c.Y - sy * 0.46f),
                new(c.X + sx * 0.26f, c.Y),
                new(c.X, c.Y + sy * 0.46f),
            }, Colors.White);
            return;
        }

        if (Rarity == Rarity.Epic)
        {
            // 史诗：六角切面霓虹紫水晶
            Vector2[] hexOuter =
            {
                new(c.X - rx * 0.86f, c.Y),
                new(c.X - rx * 0.42f, c.Y - ry * 0.92f),
                new(c.X + rx * 0.42f, c.Y - ry * 0.92f),
                new(c.X + rx * 0.86f, c.Y),
                new(c.X + rx * 0.42f, c.Y + ry * 0.92f),
                new(c.X - rx * 0.42f, c.Y + ry * 0.92f),
            };
            DrawColoredPolygon(hexOuter, ink);

            float ix = rx * 0.68f, iy = ry * 0.70f;
            Vector2[] hexInner =
            {
                new(c.X - ix * 0.88f, c.Y),
                new(c.X - ix * 0.42f, c.Y - iy),
                new(c.X + ix * 0.42f, c.Y - iy),
                new(c.X + ix * 0.88f, c.Y),
                new(c.X + ix * 0.42f, c.Y + iy),
                new(c.X - ix * 0.42f, c.Y + iy),
            };
            DrawColoredPolygon(hexInner, shade);
            DrawColoredPolygon(new Vector2[]
            {
                new(c.X - ix * 0.72f, c.Y),
                new(c.X - ix * 0.36f, c.Y - iy * 0.86f),
                new(c.X + ix * 0.36f, c.Y - iy * 0.86f),
                new(c.X + ix * 0.72f, c.Y),
            }, gem);
            DrawColoredPolygon(new Vector2[]
            {
                new(c.X - ix * 0.32f, c.Y - iy * 0.12f),
                new(c.X - ix * 0.16f, c.Y - iy * 0.62f),
                new(c.X + ix * 0.22f, c.Y - iy * 0.62f),
                new(c.X + ix * 0.32f, c.Y - iy * 0.12f),
            }, glint);
            return;
        }

        // 稀有：经典电光蓝菱形切面宝石
        DrawColoredPolygon(new Vector2[]
        {
            new(c.X - rx * 0.82f, c.Y),
            new(c.X, c.Y - ry * 0.95f),
            new(c.X + rx * 0.82f, c.Y),
            new(c.X, c.Y + ry * 0.95f),
        }, ink);

        float dx = rx * 0.62f, dy = ry * 0.72f;
        DrawColoredPolygon(new Vector2[]
        {
            new(c.X - dx, c.Y),
            new(c.X, c.Y - dy),
            new(c.X + dx, c.Y),
            new(c.X, c.Y + dy),
        }, gem);
        DrawColoredPolygon(new Vector2[]
        {
            new(c.X - dx * 0.78f, c.Y),
            new(c.X, c.Y - dy * 0.85f),
            new(c.X + dx * 0.78f, c.Y),
        }, glint);
    }

    private void DrawOvalPoly(Vector2 center, float rx, float ry, Color col)
    {
        const int segs = 20;
        var pts = new Vector2[segs];
        for (int i = 0; i < segs; i++)
        {
            float a = i * Mathf.Tau / segs;
            pts[i] = center + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
        }
        DrawColoredPolygon(pts, col);
    }
}

/// <summary>
/// 二级卡牌放大检视遮罩层（供构筑界面与决斗界面共用）：
/// 左侧展示高清大号亚克力卡面、卡图外稀有度宝石、标签与完整文本；
/// 右侧按炉石风格将卡牌包含的每个关键词独立分框说明。
/// </summary>
public sealed partial class CardInspectOverlay : CanvasLayer
{
    public const float HoldThresholdSeconds = 0.34f;

    private ColorRect _backdrop = null!;
    private Control _cardSlot = null!;
    private StyledCard2D? _inspectCardView;
    private Button _topCloseBtn = null!;
    private Control _stage = null!;
    private ScrollContainer _keywordScroll = null!;
    private Control _kwColumnWrap = null!;
    private VBoxContainer _kwListBox = null!;
    private float _inspectHeight = 576f;
    private Vector2 _layoutViewportSize;

    // 通用 2D 控件长按检测状态 + 防止弹出遮罩吞掉松手事件导致 ScrollContainer 卡在拖拽滚动模式
    private Control? _watchingControl;
    private Action? _pendingHoldAction;
    private Vector2 _watchPressPos;
    private float _watchTimer;
    private bool _watchTriggered;
    private bool _awaitingTriggerRelease;
    private bool _backdropPressedToClose;
    private readonly List<(ScrollContainer Sc, int V, int H)> _frozenScrolls = new();
    private readonly List<(Control Control, MouseFilterEnum Filter)> _suspendedMouseFilters = new();

    public bool IsOpen => _backdrop != null && _backdrop.Visible;

    public override void _Ready()
    {
        Layer = 25;
        BuildUi();
    }

    public override void _Process(double delta)
    {
        if (IsOpen && GetViewport().GetVisibleRect().Size != _layoutViewportSize)
            LayoutInspection();

        if (_awaitingTriggerRelease)
        {
            // 长按尚未松手期间锁定外层 ScrollContainer 滚动偏移，防止手指微动带动底层列表滚动
            for (int i = 0; i < _frozenScrolls.Count; i++)
            {
                var (sc, v, h) = _frozenScrolls[i];
                if (IsInstanceValid(sc))
                {
                    sc.ScrollVertical = v;
                    sc.ScrollHorizontal = h;
                }
            }
        }

        if (_watchingControl != null && !_watchTriggered)
        {
            if (!IsInstanceValid(_watchingControl) || !_watchingControl.IsVisibleInTree())
            {
                CancelWatch();
                return;
            }
            _watchTimer += (float)delta;
            if (_watchTimer >= HoldThresholdSeconds)
            {
                _watchTriggered = true;
                SnapshotAncestorScrolls(_watchingControl);
                _awaitingTriggerRelease = true;
                var act = _pendingHoldAction;
                act?.Invoke();
                // 关键修复：在长按手指尚未松开时保持遮罩 MouseFilter = Ignore，
                // 让随后的真实松手事件正常送达底层 ScrollContainer 结束其拖拽状态，彻底消除“松手后跟手滚动”Bug！
                if (_backdrop != null)
                {
                    SuspendMouseFilters(_backdrop);
                }
            }
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsOpen) return;

        if (_awaitingTriggerRelease)
        {
            if (@event is InputEventMouseMotion or InputEventScreenDrag)
            {
                GetViewport().SetInputAsHandled();
                return;
            }
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }
                || @event is InputEventScreenTouch { Pressed: false })
            {
                // 不调用 SetInputAsHandled：放行该次松手事件给底层 ScrollContainer 正常收尾，下一帧再接管遮罩点击
                Callable.From(FinishTriggerRelease).CallDeferred();
                return;
            }
        }

        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            HideOverlay();
            GetViewport().SetInputAsHandled();
        }
    }

    private void SnapshotAncestorScrolls(Control? ctrl)
    {
        _frozenScrolls.Clear();
        for (Node? n = ctrl; n != null; n = n.GetParent())
        {
            if (n is ScrollContainer sc)
                _frozenScrolls.Add((sc, sc.ScrollVertical, sc.ScrollHorizontal));
        }
    }

    private void FinishTriggerRelease()
    {
        for (int i = 0; i < _frozenScrolls.Count; i++)
        {
            var (sc, v, h) = _frozenScrolls[i];
            if (IsInstanceValid(sc))
            {
                // 强制触发 Godot 4 ScrollContainer::_cancel_drag()，清除 emulate_touch_from_mouse 残留的拖拽状态
                sc.Visible = false;
                sc.Visible = true;
                sc.ScrollVertical = v;
                sc.ScrollHorizontal = h;
            }
        }
        _frozenScrolls.Clear();
        _awaitingTriggerRelease = false;
        RestoreMouseFilters();
    }

    private void SuspendMouseFilters(Node node)
    {
        if (node is Control control)
        {
            _suspendedMouseFilters.Add((control, control.MouseFilter));
            control.MouseFilter = MouseFilterEnum.Ignore;
        }
        foreach (Node child in node.GetChildren()) SuspendMouseFilters(child);
    }

    private void RestoreMouseFilters()
    {
        foreach (var (control, filter) in _suspendedMouseFilters)
            if (IsInstanceValid(control)) control.MouseFilter = filter;
        _suspendedMouseFilters.Clear();
    }

    /// <summary>
    /// 为任意 2D 卡牌按钮/条目绑定「短按执行原操作 + 长按（或右键）弹出二级卡牌检视遮罩」。
    /// 长按触发后会自动拦截紧随其后的松手点击，绝不误触加减牌或换牌。
    /// </summary>
    public void BindCardControl(Control target, Func<CardDef?> cardProvider, Action? onShortClick = null)
    {
        target.MouseFilter = MouseFilterEnum.Pass;
        bool suppressRelease = false;
        target.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
            {
                var c = cardProvider();
                if (c != null)
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    ShowCard(c);
                    target.AcceptEvent();
                }
                return;
            }

            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                if (mb.Pressed)
                {
                    suppressRelease = false;
                    _watchingControl = target;
                    _watchPressPos = mb.GlobalPosition;
                    _watchTimer = 0f;
                    _watchTriggered = false;
                    _pendingHoldAction = () =>
                    {
                        var c = cardProvider();
                        if (c == null) return;
                        suppressRelease = true;
                        SoundManager.Play(this, SfxId.CardSelect);
                        ShowCard(c);
                    };
                }
                else
                {
                    bool wasTriggered = _watchTriggered || suppressRelease;
                    CancelWatch();
                    if (wasTriggered)
                    {
                        suppressRelease = false;
                        target.AcceptEvent();
                    }
                    else if (onShortClick != null && new Rect2(Vector2.Zero, target.Size).HasPoint(mb.Position))
                    {
                        onShortClick();
                        target.AcceptEvent();
                    }
                }
            }
            else if (ev is InputEventMouseMotion mm && _watchingControl == target && !_watchTriggered)
            {
                if (mm.GlobalPosition.DistanceTo(_watchPressPos) > 16f)
                    CancelWatch();
            }
        };
    }

    private void CancelWatch()
    {
        _watchingControl = null;
        _pendingHoldAction = null;
        _watchTimer = 0f;
        _watchTriggered = false;
    }

    public void HideOverlay()
    {
        RestoreMouseFilters();
        _awaitingTriggerRelease = false;
        _backdropPressedToClose = false;
        _frozenScrolls.Clear();
        if (_backdrop != null)
        {
            _backdrop.Visible = false;
            _backdrop.MouseFilter = MouseFilterEnum.Stop;
        }
    }

    public void ShowCard(CardDef card, GameState? state = null, GameEngine? engine = null, Entity? entity = null)
    {
        if (card.Id.StartsWith("DECK_", StringComparison.Ordinal)
            || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
            || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
            || card.Id == "HIDDEN")
            return;

        int shownCost = entity != null && state != null && engine != null ? engine.GetCost(state, entity) : card.Cost;
        bool showStats = card.Type == CardType.Minion && (!card.IsFusion || entity != null);
        int? shownAtk = showStats ? (entity != null && state != null && engine != null ? engine.GetAttack(state, entity) : card.Attack) : null;
        int? shownHp = showStats ? (entity != null && state != null && engine != null ? engine.GetHealth(state, entity) : card.Health) : null;

        var inheritedLines = new List<string>();
        if (entity != null && engine != null)
        {
            foreach (string inhId in entity.InheritedCardIds)
            {
                var inh = engine.GetCardDef(inhId);
                if (!string.IsNullOrWhiteSpace(inh.Text))
                    inheritedLines.Add($"【继承·{inh.Name}】{inh.Text}");
            }
        }

        if (_inspectCardView == null)
        {
            _inspectCardView = new StyledCard2D(card, Card2DPreset.LargeInspect, shownCost, shownAtk, shownHp)
            {
                MouseFilter = MouseFilterEnum.Ignore,
            };
            _cardSlot.AddChild(_inspectCardView);
        }
        _inspectCardView.UpdateCardContent(card, shownCost, shownAtk, shownHp, extraEffectLines: inheritedLines);
        _inspectHeight = _inspectCardView.ComputeIdealInspectHeight(388f);
        _cardSlot.CustomMinimumSize = new Vector2(388f, _inspectHeight);
        _cardSlot.Size = new Vector2(388f, _inspectHeight);
        _inspectCardView.Size = new Vector2(388f, _inspectHeight);
        _inspectCardView.UpdateCardContent(card, shownCost, shownAtk, shownHp, extraEffectLines: inheritedLines);

        // 右侧炉石式独立关键词分框说明
        var kwBoxes = CollectKeywordCallouts(card, state, engine, entity);
        ClearChildren(_kwListBox);
        _kwColumnWrap.Visible = kwBoxes.Count > 0;
        foreach (var (kwTitle, kwDesc, kwColor) in kwBoxes)
            _kwListBox.AddChild(CreateKeywordCalloutBox(kwTitle, kwDesc, kwColor));
        _keywordScroll.ScrollVertical = 0;

        if (!_awaitingTriggerRelease)
        {
            _backdrop.MouseFilter = MouseFilterEnum.Stop;
            _cardSlot.MouseFilter = MouseFilterEnum.Stop;
        }
        _backdrop.Visible = true;
        LayoutInspection();
    }

    private void LayoutInspection()
    {
        _layoutViewportSize = GetViewport().GetVisibleRect().Size;
        Vector2 available = new(Math.Max(1f, _layoutViewportSize.X - 48f), Math.Max(1f, _layoutViewportSize.Y - 192f));
        Vector2 stageSize = new(_kwColumnWrap.Visible ? 756f : 388f, _inspectHeight);
        float scale = Math.Min(1f, Math.Min(available.X / stageSize.X, available.Y / stageSize.Y));
        // 普通 Control 隔离内容最小尺寸；长说明只能在右栏滚动，不能撑大全屏居中容器。
        _stage.Size = stageSize;
        _stage.Scale = Vector2.One * scale;
        _stage.Position = (_layoutViewportSize - stageSize * scale) * 0.5f;
        _cardSlot.Position = Vector2.Zero;
        _keywordScroll.Position = new Vector2(416f, 0f);
        _keywordScroll.Size = new Vector2(340f, _inspectHeight);
    }

    private void BuildUi()
    {
        _backdrop = new ColorRect
        {
            Color = new Color(0.03f, 0.05f, 0.10f, 0.86f),
            AnchorRight = 1f,
            AnchorBottom = 1f,
            Visible = false,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _backdrop.GuiInput += ev =>
        {
            // 按下记录意图，松开时再真正隐藏遮罩，彻底避免 emulate_touch_from_mouse 把关闭点击的松手/微移漏给底层 ScrollContainer
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
            {
                if (mb.Pressed)
                {
                    _backdropPressedToClose = true;
                }
                else if (_backdropPressedToClose)
                {
                    _backdropPressedToClose = false;
                    SoundManager.Play(this, SfxId.UiClick);
                    HideOverlay();
                }
                _backdrop.AcceptEvent();
            }
            else if (ev is InputEventScreenTouch or InputEventScreenDrag)
            {
                _backdrop.AcceptEvent();
            }
        };
        AddChild(_backdrop);

        _topCloseBtn = MainMenu.MakePopActionBtn("✕ 关闭", StudioMaterials.InkBlack, Colors.White, StudioMaterials.PopYellow, height: 50f, fontSize: 22);
        _topCloseBtn.AnchorLeft = 1f; _topCloseBtn.AnchorRight = 1f;
        _topCloseBtn.OffsetLeft = -168f; _topCloseBtn.OffsetTop = 24f; _topCloseBtn.OffsetRight = -28f; _topCloseBtn.OffsetBottom = 74f;
        _topCloseBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); HideOverlay(); };
        _backdrop.AddChild(_topCloseBtn);

        _stage = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _backdrop.AddChild(_stage);

        // ==================== 左侧：严格 1:1 正方形插画的高精收藏检视卡 ====================
        _cardSlot = new Control
        {
            CustomMinimumSize = new Vector2(388f, 576f),
            MouseFilter = MouseFilterEnum.Stop, // 拦截卡面上的点击，防止点到卡面时关闭遮罩
        };
        _stage.AddChild(_cardSlot);

        // ==================== 右侧：炉石式独立分框关键词说明栏 ====================
        _keywordScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            MouseFilter = MouseFilterEnum.Stop,
        };
        _stage.AddChild(_keywordScroll);
        _kwListBox = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _kwListBox.AddThemeConstantOverride("separation", 12);
        _kwColumnWrap = _keywordScroll;
        _keywordScroll.AddChild(_kwListBox);
    }

    private static List<(string Title, string Desc, Color Accent)> CollectKeywordCallouts(
        CardDef card, GameState? state, GameEngine? engine, Entity? entity)
    {
        var list = new List<(string Title, string Desc, Color Accent)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string key, string title, string desc, Color accent)
        {
            if (seen.Add(key)) list.Add((title, desc, accent));
        }

        string allText = card.Text;
        bool hasInheritedSpellDmg = false;
        if (entity != null && engine != null)
        {
            foreach (string inhId in entity.InheritedCardIds)
            {
                var inhDef = engine.GetCardDef(inhId);
                allText += "\n" + inhDef.Text;
                if (inhDef.SpellDamage is > 0) hasInheritedSpellDmg = true;
            }
        }

        bool HasKw(Keyword kw) => entity != null && state != null && engine != null
            ? engine.HasKeyword(state, entity, kw.ToFlag())
            : card.Keywords.Contains(kw);

        bool HasTrig(CardGame.Core.Effects.Trigger tr) => card.Effects.Any(e => e.Trigger.Contains(tr));

        if (card.IsFusion)
            Add("Fusion", "融合", "存放在额外卡组；消耗法力与场上指定友方随从融合召唤，完整继承全部素材的攻击力、生命值、关键词与效果。", StudioMaterials.TeamACyan);
        if (card.SpellKind == SpellKind.Trap)
            Add("Trap", "陷阱", "盖放在后援槽中（设置的回合不能发动），当对手满足触发条件时自动翻开生效。", StudioMaterials.TeamBMagenta);
        if (card.SpellKind == SpellKind.Amulet)
            Add("Amulet", $"护符{card.Durability}", "回合开始时失去1耐久。失去全部耐久后自身破坏。", StudioMaterials.TeamACyan);
        if (card.IsEquipment)
            Add("Equipment", $"装备 {card.Attack}-{card.Durability}",
                "可由英雄或随从装备。英雄装备后可以攻击，每次攻击失去1耐久；随从装备后获得等量攻击与生命，且不损耗耐久。装备对象离场时装备消灭。装备攻击伤害不受法术伤害影响。",
                StudioMaterials.TeamACyan);
        if (card.Synergy != null)
            Add("Synergy", $"协同{(string.IsNullOrEmpty(card.Synergy.RequireTribe) ? "" : $"·{BattleScene.FormatTribeZh(card.Synergy.RequireTribe)}")}",
                "场上的协同随从可作为后援附着到友方随从上。宿主被消灭时，后援先代替消灭；你的回合可以取消协同使其变回随从。后援不视为随从。",
                new Color("34D399"));

        if (HasTrig(CardGame.Core.Effects.Trigger.ChooseOne) || allText.Contains("抉择", StringComparison.Ordinal))
            Add("ChooseOne", "抉择", "从手牌或额外卡组进入战场时触发，选择一个选项。", new Color("FBBF24"));
        if (HasTrig(CardGame.Core.Effects.Trigger.Battlecry) || allText.Contains("登场", StringComparison.Ordinal))
            Add("Battlecry", "登场", "从手牌或额外卡组进入战场时触发。", new Color("FBBF24"));
        if (HasTrig(CardGame.Core.Effects.Trigger.Deathrattle) || allText.Contains("亡语", StringComparison.Ordinal))
            Add("Deathrattle", "亡语", "该随从从战场进入墓地时触发。", new Color("C084FC"));

        if (HasKw(Keyword.Taunt) || allText.Contains("守护", StringComparison.Ordinal))
            Add("Taunt", "守护", "角色必须优先攻击具有守护的敌人。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.DivineShield) || allText.Contains("屏障", StringComparison.Ordinal))
            Add("DivineShield", "屏障", "免疫下一次伤害。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.Rush) || allText.Contains("突袭", StringComparison.Ordinal))
            Add("Rush", "突袭", "召唤的回合可以攻击随从。", StudioMaterials.PopGreen);
        if (HasKw(Keyword.Charge) || allText.Contains("冲锋", StringComparison.Ordinal))
            Add("Charge", "冲锋", "召唤的回合可以攻击。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.Stealth) || allText.Contains("潜行", StringComparison.Ordinal))
            Add("Stealth", "潜行", "无法被对手选为攻击和效果对象。该随从攻击后失去潜行。", new Color("C4B5FD"));
        if (HasKw(Keyword.Spellproof) || allText.Contains("魔免", StringComparison.Ordinal))
            Add("Spellproof", "魔免", "无法成为法术和英雄技能的目标。", new Color("38BDF8"));
        if (HasKw(Keyword.Deathtouch) || allText.Contains("死触", StringComparison.Ordinal) || allText.Contains("剧毒", StringComparison.Ordinal))
            Add("Deathtouch", "死触", "对随从造成伤害后，将其消灭。", new Color("34D399"));
        if (HasKw(Keyword.Lifesteal) || allText.Contains("系命", StringComparison.Ordinal) || allText.Contains("汲取", StringComparison.Ordinal))
        {
            string lsTitle = allText.Contains("汲取", StringComparison.Ordinal) && !allText.Contains("系命", StringComparison.Ordinal) ? "汲取" : "系命";
            Add("Lifesteal", lsTitle, "造成伤害后，己方英雄恢复等量的生命。", new Color("A855F7"));
        }

        int maxAtk = entity != null && state != null && engine != null
            ? engine.GetMaxAttacks(state, entity)
            : Math.Max(HasKw(Keyword.Windfury) ? 2 : 1, card.MultiStrike ?? 1);
        if (maxAtk > 1)
            Add("MultiStrike", $"{maxAtk}连击", $"每回合可以攻击{maxAtk}次。", new Color("FB923C"));
        else if (allText.Contains("连击", StringComparison.Ordinal))
            Add("MultiStrike", "X连击", "每回合可以攻击X次。", new Color("FB923C"));

        if (HasKw(Keyword.Tradeable) || allText.Contains("可交易", StringComparison.Ordinal))
            Add("Tradeable", "可交易", "可消耗 1 点法力将此牌洗入牌库，并抽 1 张牌。", StudioMaterials.TeamACyan);
        if (HasKw(Keyword.Echo) || allText.Contains("回响", StringComparison.Ordinal))
            Add("Echo", "回响", "打出后将1张复制置入手牌，该复制的法力消耗无法低于1，回合结束时消失。", StudioMaterials.TeamACyan);
        if (HasKw(Keyword.Immune) || allText.Contains("免疫伤害", StringComparison.Ordinal))
            Add("Immune", "免疫", "不会受到任何伤害。", StudioMaterials.PopYellow);

        if (card.Burst is { } b)
            Add("Burst", $"爆裂 {b}", $"当你剩余法力达到 {b} 点时，可改为消耗 {b} 点法力打出并触发额外爆裂效果。", StudioMaterials.PopYellow);
        if (card.Overload is { } o)
            Add("Overload", $"过载 {o}", $"打出后，下个回合开始时锁定你 {o} 点法力水晶。", StudioMaterials.PopRed);
        if (card.SpellDamage is > 0 || hasInheritedSpellDmg || allText.Contains("法术伤害", StringComparison.Ordinal))
            Add("SpellDamage", "法术伤害", "法术造成的伤害。", StudioMaterials.TeamACyan);

        if (allText.Contains("进化", StringComparison.Ordinal))
            Add("Evolve", "进化", "获取一项随机强化。", StudioMaterials.PopYellow);
        if (allText.Contains("元素链", StringComparison.Ordinal))
            Add("ElementalChain", "元素链", "若你上回合使用过元素牌则触发。", new Color("38BDF8"));
        if (allText.Contains("拼点", StringComparison.Ordinal))
            Add("Joust", "拼点", "随机揭示双方牌库中各一张牌。", StudioMaterials.PopYellow);
        if (card.FreezeOnDamage || allText.Contains("冻结", StringComparison.Ordinal) || (entity?.IsFrozen == true))
            Add("Freeze", "冻结", "无法攻击，自己的回合结束时消除。", StudioMaterials.IceCyan);
        if (allText.Contains("发现", StringComparison.Ordinal))
            Add("Discover", "发现", "从最多 3 张符合条件的候选牌中选择 1 张。", StudioMaterials.TeamACyan);

        return list;
    }

    private static Control CreateKeywordCalloutBox(string title, string desc, Color accent)
    {
        var box = new PanelContainer
        {
            MouseFilter = MouseFilterEnum.Stop,
        };
        box.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("141C2E"),
            BorderColor = accent,
            BorderWidthLeft = 5, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 3,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ContentMarginLeft = 14, ContentMarginRight = 14, ContentMarginTop = 10, ContentMarginBottom = 10,
            ShadowColor = new Color(0f, 0f, 0f, 0.42f),
            ShadowSize = 10,
        });

        var v = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        v.AddThemeConstantOverride("separation", 4);
        box.AddChild(v);

        var tLbl = new Label { Text = $"◆ {title}", AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore };
        tLbl.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        tLbl.AddThemeFontSizeOverride("font_size", 21);
        tLbl.AddThemeColorOverride("font_color", accent);
        v.AddChild(tLbl);

        var bLbl = new Label
        {
            Text = desc,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        bLbl.AddThemeFontSizeOverride("font_size", 18);
        bLbl.AddThemeColorOverride("font_color", new Color("E2E8F0"));
        v.AddChild(bLbl);

        return box;
    }

    private static Control CreateMiniTag(string text, Color bg, Color fg)
    {
        var p = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        p.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = new Color("334155"),
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 3, ContentMarginBottom = 3,
        });
        var l = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", 17);
        l.AddThemeColorOverride("font_color", fg);
        p.AddChild(l);
        return p;
    }

    private static StyleBoxFlat MakePillStyle(Color bg, Color border, int radius, int borderW = 3) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderW, BorderWidthRight = borderW, BorderWidthTop = borderW, BorderWidthBottom = borderW,
        CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius, CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        ContentMarginLeft = 8, ContentMarginRight = 8, ContentMarginTop = 4, ContentMarginBottom = 4,
    };

    private static void ClearChildren(Node parent)
    {
        for (int i = parent.GetChildCount() - 1; i >= 0; i--)
        {
            var c = parent.GetChild(i);
            parent.RemoveChild(c);
            c.QueueFree();
        }
    }
}
