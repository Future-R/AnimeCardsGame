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

        if (Rarity == Rarity.Legendary)
        {
            // 传说：皇家双翼金钻徽记 + 璀璨白金星核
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
    private PanelContainer _cardPanel = null!;
    private TextureRect _artRect = null!;
    private PanelContainer _costBadge = null!;
    private Label _costLabel = null!;
    private RarityGem2D _rarityGem = null!;
    private Label _nameLabel = null!;
    private Label _effectTextLabel = null!;
    private HBoxContainer _tagsRow = null!;
    private HBoxContainer _statsRow = null!;
    private Label _atkLabel = null!;
    private Label _hpLabel = null!;
    private PanelContainer _atkPill = null!;
    private PanelContainer _hpPill = null!;
    private Control _kwColumnWrap = null!;
    private VBoxContainer _kwListBox = null!;

    // 通用 2D 控件长按检测状态
    private Control? _watchingControl;
    private Action? _pendingHoldAction;
    private Vector2 _watchPressPos;
    private float _watchTimer;
    private bool _watchTriggered;

    public bool IsOpen => _backdrop != null && _backdrop.Visible;

    public override void _Ready()
    {
        Layer = 25;
        BuildUi();
    }

    public override void _Process(double delta)
    {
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
                var act = _pendingHoldAction;
                act?.Invoke();
            }
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (!IsOpen) return;
        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            HideOverlay();
            GetViewport().SetInputAsHandled();
        }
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
        if (_backdrop != null) _backdrop.Visible = false;
    }

    public void ShowCard(CardDef card, GameState? state = null, GameEngine? engine = null, Entity? entity = null)
    {
        if (card.Id.StartsWith("DECK_", StringComparison.Ordinal)
            || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
            || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
            || card.Id == "HIDDEN")
            return;

        Color rarityCol = StudioMaterials.GetRarityColor(card.Rarity);
        Color cardBodyBg = card.Rarity switch
        {
            Rarity.Legendary => new Color("1F190B"),
            Rarity.Epic => new Color("1E1028"),
            Rarity.Rare => new Color("0E1B2E"),
            _ => new Color("131926"),
        };

        _cardPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = cardBodyBg,
            BorderColor = rarityCol,
            BorderWidthLeft = 6, BorderWidthRight = 6, BorderWidthTop = 6, BorderWidthBottom = 8,
            CornerRadiusTopLeft = 22, CornerRadiusTopRight = 22, CornerRadiusBottomLeft = 22, CornerRadiusBottomRight = 22,
            ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 18, ContentMarginBottom = 18,
            ShadowColor = new Color(0f, 0f, 0f, 0.55f),
            ShadowSize = 18,
        });

        _artRect.Texture = AcrylicActors.LoadCardArt(card.Art);

        int shownCost = entity != null && state != null && engine != null ? engine.GetCost(state, entity) : card.Cost;
        Color costBg = shownCost < card.Cost ? StudioMaterials.PopGreen : shownCost > card.Cost ? StudioMaterials.PopRed : StudioMaterials.PopBlue;
        Color costFg = shownCost < card.Cost ? StudioMaterials.InkBlack : Colors.White;
        _costLabel.Text = shownCost.ToString();
        _costLabel.AddThemeColorOverride("font_color", costFg);
        _costBadge.Visible = card.Type != CardType.Hero && (!card.Id.EndsWith("_HP", StringComparison.Ordinal) || card.Cost > 0);
        _costBadge.AddThemeStyleboxOverride("panel", MakePillStyle(costBg, StudioMaterials.InkBlack, 16, borderW: 4));

        _rarityGem.Rarity = card.Rarity;
        _rarityGem.QueueRedraw();

        _nameLabel.Text = card.Name;
        _nameLabel.AddThemeColorOverride("font_color", card.Rarity == Rarity.Legendary ? StudioMaterials.PopYellow : Colors.White);

        // 完整效果文本（含融合条件、局内继承效果）
        var bodyLines = new List<string>();
        if (card.IsFusion)
            bodyLines.Add($"【融合条件】{card.FormatFusionRecipe()}");
        if (!string.IsNullOrWhiteSpace(card.Text))
            bodyLines.Add(card.Text);
        if (entity != null && engine != null)
        {
            foreach (string inhId in entity.InheritedCardIds)
            {
                var inh = engine.GetCardDef(inhId);
                if (!string.IsNullOrWhiteSpace(inh.Text))
                    bodyLines.Add($"【继承·{inh.Name}】{inh.Text}");
            }
        }
        if (bodyLines.Count == 0) bodyLines.Add("无特殊效果。");
        _effectTextLabel.Text = string.Join("\n", bodyLines);

        // 卡图外底部标签栏（类型 + 种族标签）
        ClearChildren(_tagsRow);
        string kindName = card.Type == CardType.Hero ? "英雄"
            : card.Id.EndsWith("_HP", StringComparison.Ordinal) ? "英雄技能"
            : card.Type == CardType.Minion ? (card.IsFusion ? "融合随从" : "随从")
            : card.SpellKind switch { SpellKind.Trap => "陷阱", SpellKind.Amulet => $"护符·耐久{card.Durability}", _ => "法术" };
        _tagsRow.AddChild(CreateMiniTag(kindName, new Color("1E293B"), new Color("E2E8F0")));

        foreach (string t in card.Tribes)
            _tagsRow.AddChild(CreateMiniTag(BattleScene.FormatTribeZh(t), new Color("0F2942"), new Color("7DD3FC")));

        // 随从攻血徽章
        bool showStats = card.Type == CardType.Minion && (!card.IsFusion || entity != null);
        _statsRow.Visible = showStats;
        if (showStats)
        {
            int atk = entity != null && state != null && engine != null ? engine.GetAttack(state, entity) : (card.Attack ?? 0);
            int hp = entity != null && state != null && engine != null ? engine.GetHealth(state, entity) : (card.Health ?? 0);
            _atkLabel.Text = $"⚔ {atk}";
            _hpLabel.Text = $"♥ {hp}";
        }

        // 右侧炉石式独立关键词分框说明
        var kwBoxes = CollectKeywordCallouts(card, state, engine, entity);
        ClearChildren(_kwListBox);
        _kwColumnWrap.Visible = kwBoxes.Count > 0;
        foreach (var (kwTitle, kwDesc, kwColor) in kwBoxes)
            _kwListBox.AddChild(CreateKeywordCalloutBox(kwTitle, kwDesc, kwColor));

        _backdrop.Visible = true;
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
        // 仅在新的按下事件（Pressed == true）点击遮罩空白处时关闭，松开长按手指绝不会误关弹窗！
        _backdrop.GuiInput += ev =>
        {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
            {
                SoundManager.Play(this, SfxId.UiClick);
                HideOverlay();
                _backdrop.AcceptEvent();
            }
        };
        AddChild(_backdrop);

        var topCloseBtn = MainMenu.MakePopActionBtn("✕ 关闭", StudioMaterials.InkBlack, Colors.White, StudioMaterials.PopYellow, height: 50f, fontSize: 22);
        topCloseBtn.AnchorLeft = 1f; topCloseBtn.AnchorRight = 1f;
        topCloseBtn.OffsetLeft = -168f; topCloseBtn.OffsetTop = 24f; topCloseBtn.OffsetRight = -28f; topCloseBtn.OffsetBottom = 74f;
        topCloseBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); HideOverlay(); };
        _backdrop.AddChild(topCloseBtn);

        var centerWrap = new CenterContainer
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _backdrop.AddChild(centerWrap);

        var stageRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        stageRow.AddThemeConstantOverride("separation", 26);
        centerWrap.AddChild(stageRow);

        // ==================== 左侧：大号高清亚克力展示卡 ====================
        _cardPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(396f, 548f),
            MouseFilter = MouseFilterEnum.Stop, // 拦截卡面上的点击，防止点到卡面时关闭遮罩
        };
        stageRow.AddChild(_cardPanel);

        var cardCol = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        cardCol.AddThemeConstantOverride("separation", 8);
        _cardPanel.AddChild(cardCol);

        // 1:1 高清卡图区（仅左上角保留费用章，不遮挡卡图主体）
        var artFrame = new PanelContainer
        {
            CustomMinimumSize = new Vector2(356f, 320f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        artFrame.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = StudioMaterials.InkBlack,
            BorderColor = new Color("334155"),
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ContentMarginLeft = 4, ContentMarginRight = 4, ContentMarginTop = 4, ContentMarginBottom = 4,
        });
        cardCol.AddChild(artFrame);

        var artHolder = new Control { CustomMinimumSize = new Vector2(344f, 312f), MouseFilter = MouseFilterEnum.Ignore };
        artFrame.AddChild(artHolder);

        _artRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        artHolder.AddChild(_artRect);

        _costBadge = new PanelContainer
        {
            CustomMinimumSize = new Vector2(56f, 46f),
            Position = new Vector2(8f, 8f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _costLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _costLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _costLabel.AddThemeFontSizeOverride("font_size", 28);
        _costBadge.AddChild(_costLabel);
        artHolder.AddChild(_costBadge);

        // 卡图外：炉石/影之诗风格中央镶嵌稀有度彩色宝石分隔条
        var gemDivider = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        gemDivider.AddThemeConstantOverride("separation", 10);
        cardCol.AddChild(gemDivider);

        gemDivider.AddChild(new ColorRect { Color = new Color("334155"), CustomMinimumSize = new Vector2(110f, 2f), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });
        _rarityGem = new RarityGem2D(Rarity.Common, new Vector2(54f, 24f));
        gemDivider.AddChild(_rarityGem);
        gemDivider.AddChild(new ColorRect { Color = new Color("334155"), CustomMinimumSize = new Vector2(110f, 2f), SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });

        _nameLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _nameLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _nameLabel.AddThemeFontSizeOverride("font_size", 28);
        cardCol.AddChild(_nameLabel);

        var effectBox = new PanelContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 88f),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        effectBox.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("1A2438"),
            BorderColor = new Color("2E3E5C"),
            BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 8, ContentMarginBottom = 8,
        });
        cardCol.AddChild(effectBox);

        _effectTextLabel = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _effectTextLabel.AddThemeFontSizeOverride("font_size", 20);
        _effectTextLabel.AddThemeColorOverride("font_color", new Color("F1F5F9"));
        effectBox.AddChild(_effectTextLabel);

        // 卡图外底部栏：左侧类型/种族标签，右侧随从攻血
        var bottomBar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        bottomBar.AddThemeConstantOverride("separation", 8);
        cardCol.AddChild(bottomBar);

        _tagsRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        _tagsRow.AddThemeConstantOverride("separation", 6);
        bottomBar.AddChild(_tagsRow);

        _statsRow = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _statsRow.AddThemeConstantOverride("separation", 6);
        bottomBar.AddChild(_statsRow);

        _atkPill = new PanelContainer { CustomMinimumSize = new Vector2(68f, 34f), MouseFilter = MouseFilterEnum.Ignore };
        _atkPill.AddThemeStyleboxOverride("panel", MakePillStyle(StudioMaterials.PopYellow, StudioMaterials.InkBlack, 10, borderW: 3));
        _atkLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        _atkLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _atkLabel.AddThemeFontSizeOverride("font_size", 20);
        _atkLabel.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        _atkPill.AddChild(_atkLabel);
        _statsRow.AddChild(_atkPill);

        _hpPill = new PanelContainer { CustomMinimumSize = new Vector2(68f, 34f), MouseFilter = MouseFilterEnum.Ignore };
        _hpPill.AddThemeStyleboxOverride("panel", MakePillStyle(StudioMaterials.PopRed, StudioMaterials.InkBlack, 10, borderW: 3));
        _hpLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
        _hpLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _hpLabel.AddThemeFontSizeOverride("font_size", 20);
        _hpLabel.AddThemeColorOverride("font_color", Colors.White);
        _hpPill.AddChild(_hpLabel);
        _statsRow.AddChild(_hpPill);

        // ==================== 右侧：炉石式独立分框关键词说明栏 ====================
        _kwListBox = new VBoxContainer
        {
            CustomMinimumSize = new Vector2(340f, 0f),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _kwListBox.AddThemeConstantOverride("separation", 12);
        _kwColumnWrap = _kwListBox;
        stageRow.AddChild(_kwListBox);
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
        if (entity != null && engine != null)
        {
            foreach (string inhId in entity.InheritedCardIds)
                allText += "\n" + engine.GetCardDef(inhId).Text;
        }

        bool HasKw(Keyword kw) => entity != null && state != null && engine != null
            ? engine.HasKeyword(state, entity, kw.ToFlag())
            : card.Keywords.Contains(kw);

        if (card.IsFusion)
            Add("Fusion", "融合", "存放在额外卡组；消耗法力与场上指定友方随从融合召唤，完整继承全部素材的攻击力、生命值、关键词与效果。", StudioMaterials.TeamACyan);
        if (card.SpellKind == SpellKind.Trap)
            Add("Trap", "陷阱", "盖放在后援槽中（设置的回合不能发动），当对手满足触发条件时自动翻开生效。", StudioMaterials.TeamBMagenta);
        if (card.SpellKind == SpellKind.Amulet)
            Add("Amulet", $"护符 {card.Durability}", "放置在后援槽中持续生效；每次触发效果消耗 1 点耐久，耐久归零时送入墓地。", StudioMaterials.TeamACyan);

        if (HasKw(Keyword.Taunt) || allText.Contains("守护", StringComparison.Ordinal))
            Add("Taunt", "守护", "敌方随从必须优先攻击具有守护的随从。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.DivineShield) || allText.Contains("屏障", StringComparison.Ordinal))
            Add("DivineShield", "屏障", "免疫该角色下一次受到的伤害。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.Rush) || allText.Contains("突袭", StringComparison.Ordinal))
            Add("Rush", "突袭", "登场当回合即可攻击敌方随从（但不能攻击敌方英雄）。", StudioMaterials.PopGreen);
        if (HasKw(Keyword.Charge) || allText.Contains("冲锋", StringComparison.Ordinal))
            Add("Charge", "冲锋", "登场当回合即可立即攻击任意敌方目标。", StudioMaterials.PopYellow);
        if (HasKw(Keyword.Stealth) || allText.Contains("潜行", StringComparison.Ordinal))
            Add("Stealth", "潜行", "在本随从造成伤害前，敌方无法将其选为攻击、法术或英雄技能的目标，守护也暂时不生效。", new Color("C4B5FD"));
        if (HasKw(Keyword.Spellproof) || allText.Contains("魔免", StringComparison.Ordinal))
            Add("Spellproof", "魔免", "无法成为法术和英雄技能的目标。", new Color("38BDF8"));
        if (HasKw(Keyword.Deathtouch) || allText.Contains("死触", StringComparison.Ordinal) || allText.Contains("剧毒", StringComparison.Ordinal))
            Add("Deathtouch", "死触", "对任何随从造成伤害后立即将其消灭。", new Color("34D399"));
        if (HasKw(Keyword.Lifesteal) || allText.Contains("汲取", StringComparison.Ordinal) || allText.Contains("系命", StringComparison.Ordinal))
            Add("Lifesteal", "汲取", "本牌造成伤害时，为你的英雄恢复等量生命值。", new Color("A855F7"));

        int maxAtk = entity != null && state != null && engine != null
            ? engine.GetMaxAttacks(state, entity)
            : Math.Max(HasKw(Keyword.Windfury) ? 2 : 1, card.MultiStrike ?? 1);
        if (maxAtk > 1)
            Add("MultiStrike", $"{maxAtk}连击", $"每回合可以攻击 {maxAtk} 次（同时拥有多个连击效果时只取最高值）。", new Color("FB923C"));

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
        if (card.SpellDamage is { } sd)
            Add("SpellDamage", $"法术伤害+{sd}", $"你的伤害型法术和英雄技能额外造成 {sd} 点伤害。", StudioMaterials.TeamACyan);

        if (allText.Contains("进化", StringComparison.Ordinal))
            Add("Evolve", "进化", "转动 11 格强化转盘，获得潜行、死触、+1/+1、+3攻击、+3生命、魔免、守护、2连击、屏障、汲取或突袭之一（转盘期间不计时）。", StudioMaterials.PopYellow);
        if (allText.Contains("元素链", StringComparison.Ordinal))
            Add("ElementalChain", "元素链", "若你在上个自己的回合使用过元素牌，则触发该效果。", new Color("38BDF8"));
        if (allText.Contains("拼点", StringComparison.Ordinal))
            Add("Joust", "拼点", "双方各亮出牌库顶的一张牌并比较法力消耗。", StudioMaterials.PopYellow);
        if (card.FreezeOnDamage || allText.Contains("冻结", StringComparison.Ordinal) || (entity?.IsFrozen == true))
            Add("Freeze", "冻结", "被冻结的角色会失去其下一次攻击机会。", StudioMaterials.IceCyan);
        if (allText.Contains("发现", StringComparison.Ordinal))
            Add("Discover", "发现", "从最多 3 张符合条件的候选牌中选择 1 张。", StudioMaterials.TeamACyan);

        return list;
    }

    private static Control CreateKeywordCalloutBox(string title, string desc, Color accent)
    {
        var box = new PanelContainer
        {
            CustomMinimumSize = new Vector2(330f, 0f),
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

        var tLbl = new Label { Text = $"◆ {title}", MouseFilter = MouseFilterEnum.Ignore };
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
