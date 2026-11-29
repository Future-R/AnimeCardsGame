using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.Battle;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum Card2DPreset
{
    /// <summary>构筑网格紧凑收藏卡（严格 1:1 正方形卡图 + 宝石分隔线 + 卡名 + 标签/攻血，不堆长文本）。</summary>
    CollectionTile,
    /// <summary>起手换牌 / 发现 / 抉择 / 拼点 / 墓地 / 融合弹窗卡（严格 1:1 正方形卡图 + 宝石 + 卡名 + 简述 + 攻血）。</summary>
    PopupChoice,
    /// <summary>二级遮罩高清放大检视卡（严格 1:1 大号正方形卡图 + 宝石 + 卡名 + 完整效果框 + 标签与攻血徽章）。</summary>
    LargeInspect,
}

/// <summary>
/// 统一高精致度 2D 卡牌组件：
/// 采用矢量切面双层边框、严格锁定的 1:1 正方形插画视窗、切面法力水晶、卡图外稀有度宝石分隔线与剑盾攻血徽章。
/// </summary>
public sealed partial class StyledCard2D : Control
{
    private readonly Card2DPreset _preset;
    private CardDef _card;
    private int _shownCost;
    private int _baseCost;
    private int? _shownAtk;
    private int? _shownHp;
    private int _countBadge;
    private string? _stampText;
    private bool _isSelectedHighlight;

    private Control _artClip = null!;
    private TextureRect _artTex = null!;
    private RarityGem2D _gem = null!;
    private SubViewportContainer? _gem3DViewWrap;
    private Node3D? _gem3DRoot;
    private DirectionalLight3D? _gemKeyLight;
    private DirectionalLight3D? _gemRimLight;
    private float _gemLightTime;
    private Label _nameLabel = null!;
    private Control? _descClip;
    private Label? _descLabel;
    private ForegroundOverlay _fgOverlay = null!;

    // 计算后的精确几何布局缓存（供 _Draw 与子节点同步使用）
    private Rect2 _artRect;
    private float _dividerY;
    private Rect2 _descRect;
    private Rect2 _footerRect;

    public StyledCard2D(
        CardDef card,
        Card2DPreset preset,
        int? overrideCost = null,
        int? overrideAtk = null,
        int? overrideHp = null,
        int countBadge = 0,
        string? stampText = null,
        bool isSelectedHighlight = false)
    {
        _card = card;
        _preset = preset;
        _baseCost = card.Cost;
        _shownCost = overrideCost ?? card.Cost;
        _shownAtk = overrideAtk ?? (card.Type == CardType.Minion && !card.IsFusion ? card.Attack
            : card.IsEquipment ? card.Attack : null);
        _shownHp = overrideHp ?? (card.Type == CardType.Minion && !card.IsFusion ? card.Health
            : card.IsEquipment ? card.Durability : null);
        _countBadge = countBadge;
        _stampText = stampText;
        _isSelectedHighlight = isSelectedHighlight;

        CustomMinimumSize = preset switch
        {
            Card2DPreset.CollectionTile => new Vector2(226f, 320f),
            Card2DPreset.PopupChoice => new Vector2(244f, 368f),
            _ => new Vector2(388f, 576f),
        };
        MouseFilter = MouseFilterEnum.Pass;

        BuildChildren();
        UpdateCardContent(card, overrideCost, overrideAtk, overrideHp, countBadge, stampText, isSelectedHighlight);
    }

    public void UpdateCardContent(
        CardDef card,
        int? overrideCost = null,
        int? overrideAtk = null,
        int? overrideHp = null,
        int countBadge = 0,
        string? stampText = null,
        bool isSelectedHighlight = false,
        IReadOnlyList<string>? extraEffectLines = null)
    {
        _card = card;
        _baseCost = card.Cost;
        _shownCost = overrideCost ?? card.Cost;
        _shownAtk = overrideAtk ?? (card.Type == CardType.Minion && !card.IsFusion ? card.Attack
            : card.IsEquipment ? card.Attack : null);
        _shownHp = overrideHp ?? (card.Type == CardType.Minion && !card.IsFusion ? card.Health
            : card.IsEquipment ? card.Durability : null);
        _countBadge = countBadge;
        _stampText = stampText;
        _isSelectedHighlight = isSelectedHighlight;

        _artTex.Texture = AcrylicActors.LoadCardArt(card.Art);
        _gem.Rarity = card.Rarity;
        _gem.QueueRedraw();
        Refresh3DGemModel(card.Rarity);

        _nameLabel.Text = card.Name;
        _nameLabel.AddThemeColorOverride("font_color",
            card.Rarity == Rarity.Mythic ? new Color("FDA4AF")
            : card.Rarity == Rarity.Legendary ? new Color("FDE68A")
            : new Color("F8FAFC"));

        if (_descLabel != null)
        {
            var lines = new List<string>();
            if (card.IsFusion)
                lines.Add($"【融合】{card.FormatFusionRecipe()}");
            if (!string.IsNullOrWhiteSpace(card.Text))
                lines.Add(card.Text);
            if (extraEffectLines != null)
            {
                foreach (string line in extraEffectLines)
                    if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
            }
            if (lines.Count == 0 && _preset == Card2DPreset.LargeInspect)
                lines.Add("无特殊效果。");
            _descLabel.Text = string.Join("\n", lines);
        }

        LayoutSubElements();
        QueueRedraw();
        _fgOverlay?.QueueRedraw();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
        {
            LayoutSubElements();
            QueueRedraw();
            _fgOverlay?.QueueRedraw();
        }
    }

    private void BuildChildren()
    {
        // 使用 ClipContents 容器严格裁剪出 1:1 正方形插画窗口
        _artClip = new Control
        {
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_artClip);

        _artTex = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _artClip.AddChild(_artTex);

        _nameLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _nameLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _nameLabel.AddThemeFontSizeOverride("font_size", _preset switch
        {
            Card2DPreset.LargeInspect => 25,
            Card2DPreset.PopupChoice => 19,
            _ => 18,
        });
        AddChild(_nameLabel);

        if (_preset is Card2DPreset.PopupChoice or Card2DPreset.LargeInspect)
        {
            // 纯手工坐标裁剪容器（绝不使用 PanelContainer，彻底根除 Container 异步回写 Size 导致文本框掉出卡底的 Bug！）
            _descClip = new Control
            {
                ClipContents = true,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            AddChild(_descClip);

            _descLabel = new Label
            {
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                HorizontalAlignment = _preset == Card2DPreset.PopupChoice ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            if (_preset == Card2DPreset.PopupChoice)
                _descLabel.MaxLinesVisible = 3;
            _descLabel.AddThemeFontSizeOverride("font_size", _preset == Card2DPreset.LargeInspect ? 19 : 13);
            _descLabel.AddThemeColorOverride("font_color", new Color("E2E8F0"));
            _descClip.AddChild(_descLabel);
        }

        // 前景绘制层（绘制 1:1 画框内衬线、法力水晶与角标），置于稀有度宝石下方，保证宝石图层永远在边框之上！
        _fgOverlay = new ForegroundOverlay(this)
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_fgOverlay);

        Vector2 gemSz = _preset switch
        {
            Card2DPreset.LargeInspect => new Vector2(76f, 40f),
            Card2DPreset.PopupChoice => new Vector2(40f, 18f),
            _ => new Vector2(36f, 16f),
        };
        _gem = new RarityGem2D(_card.Rarity, gemSz)
        {
            Size = gemSz,
            Visible = _preset != Card2DPreset.LargeInspect,
        };
        AddChild(_gem);

        if (_preset == Card2DPreset.LargeInspect)
        {
            // 大号检视卡镶嵌静止不动的 3D 多面体切割水晶，通过流动双光源产生真实的切面折光闪烁
            _gem3DViewWrap = new SubViewportContainer
            {
                CustomMinimumSize = gemSz,
                Size = gemSz,
                Stretch = true,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            var svp = new SubViewport
            {
                Size = new Vector2I(152, 80),
                TransparentBg = true,
                OwnWorld3D = true,
                Msaa3D = Viewport.Msaa.Msaa4X,
                RenderTargetUpdateMode = SubViewport.UpdateMode.WhenVisible,
            };
            var cam = new Camera3D
            {
                Projection = Camera3D.ProjectionType.Perspective,
                Fov = 26f,
                Position = new Vector3(0f, -0.17f, 0.72f),
                RotationDegrees = new Vector3(13f, 0f, 0f),
                Current = true,
            };
            svp.AddChild(cam);
            _gemKeyLight = new DirectionalLight3D
            {
                RotationDegrees = new Vector3(-36f, -32f, 0f),
                LightEnergy = 1.65f,
                LightColor = new Color(1.0f, 0.99f, 0.96f),
            };
            svp.AddChild(_gemKeyLight);
            _gemRimLight = new DirectionalLight3D
            {
                RotationDegrees = new Vector3(26f, 45f, 0f),
                LightEnergy = 0.85f,
                LightColor = new Color(0.75f, 0.92f, 1.0f),
            };
            svp.AddChild(_gemRimLight);
            _gem3DRoot = new Node3D();
            svp.AddChild(_gem3DRoot);
            _gem3DViewWrap.AddChild(svp);
            AddChild(_gem3DViewWrap);
            SetProcess(true);
        }
    }

    /// <summary>根据大号检视卡当前文本行数，在锁定 1:1 正方形卡图尺寸的前提下动态计算理想卡高。</summary>
    public float ComputeIdealInspectHeight(float width = 388f)
    {
        const float pad = 20f, gemGap = 18f, titleH = 34f, footerH = 44f;
        float artSide = Mathf.Floor(width - pad * 2f); // 固定 348x348 1:1 正方形插画
        float fixedParts = pad * 2f + artSide + gemGap + titleH + footerH + 18f;
        if (_descLabel == null || string.IsNullOrEmpty(_descLabel.Text))
            return Math.Max(576f, fixedParts + 96f);

        var font = ThemeDB.FallbackFont;
        float innerW = width - pad * 2f - 28f;
        const TextServer.LineBreakFlag cjkBreak =
            TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.GraphemeBound;
        Vector2 textSz = font.GetMultilineStringSize(_descLabel.Text, HorizontalAlignment.Left, innerW, 19, brkFlags: cjkBreak);
        float neededBoxH = Mathf.Max(96f, textSz.Y + 38f);
        return Mathf.Clamp(Mathf.Ceil(fixedParts + neededBoxH), 576f, 756f);
    }

    private void LayoutSubElements()
    {
        var sz = Size;
        if (sz.X < 20f || sz.Y < 20f) sz = CustomMinimumSize;

        float pad = _preset switch
        {
            Card2DPreset.LargeInspect => 20f,
            Card2DPreset.PopupChoice => 14f,
            _ => 13f,
        };
        float footerH = _preset switch
        {
            Card2DPreset.LargeInspect => 44f,
            Card2DPreset.PopupChoice => 34f,
            _ => 30f,
        };
        float titleH = _preset switch
        {
            Card2DPreset.LargeInspect => 34f,
            Card2DPreset.PopupChoice => 26f,
            _ => 25f,
        };
        float gemGap = _preset == Card2DPreset.LargeInspect ? 18f : 13f;
        float minDescH = _preset switch
        {
            Card2DPreset.LargeInspect => 92f,
            Card2DPreset.PopupChoice => 48f,
            _ => 0f,
        };

        // 严格 1:1 正方形插画边长：LargeInspect 固定吃满内宽（348x348），其余档位双向约束取正方
        float maxArtByW = sz.X - pad * 2f;
        float maxArtByH = sz.Y - pad * 2f - gemGap - titleH - minDescH - footerH - 12f;
        float artSide = _preset == Card2DPreset.LargeInspect
            ? Mathf.Floor(maxArtByW)
            : Mathf.Max(64f, Mathf.Floor(Mathf.Min(maxArtByW, maxArtByH)));
        float artX = Mathf.Floor((sz.X - artSide) * 0.5f);
        float artY = pad;

        _artRect = new Rect2(artX, artY, artSide, artSide);
        _artClip.Position = _artRect.Position;
        _artClip.Size = _artRect.Size;

        _dividerY = _artRect.End.Y + gemGap * 0.62f;
        var gemSz = _gem.CustomMinimumSize;
        _gem.Position = new Vector2((sz.X - gemSz.X) * 0.5f, _dividerY - gemSz.Y * 0.5f);
        _gem.Size = gemSz;
        if (_gem3DViewWrap != null)
        {
            _gem3DViewWrap.Position = _gem.Position;
            _gem3DViewWrap.Size = gemSz;
        }

        float nameY = _dividerY + (_preset == Card2DPreset.LargeInspect ? 11f : gemSz.Y * 0.42f + 2f);
        _nameLabel.Position = new Vector2(pad, nameY);
        _nameLabel.Size = new Vector2(sz.X - pad * 2f, titleH);

        float bottomY = sz.Y - pad - footerH;
        _footerRect = new Rect2(pad, bottomY, sz.X - pad * 2f, footerH);

        float descTop = nameY + titleH + 4f;
        float descH = Mathf.Max(0f, bottomY - descTop - 8f);
        _descRect = new Rect2(pad, descTop, sz.X - pad * 2f, descH);

        if (_descClip != null && _descLabel != null)
        {
            float padX = _preset == Card2DPreset.LargeInspect ? 13f : 2f;
            float padY = _preset == Card2DPreset.LargeInspect ? 7f : 0f;
            Vector2 innerSz = new(Mathf.Max(10f, _descRect.Size.X - padX * 2f), Mathf.Max(10f, _descRect.Size.Y - padY * 2f));
            _descClip.Position = _descRect.Position + new Vector2(padX, padY);
            _descClip.Size = innerSz;

            if (_preset == Card2DPreset.LargeInspect && !string.IsNullOrEmpty(_descLabel.Text))
            {
                // 超长继承效果文本自适应缩字，按中文逐字折行精确测量，绝不遮挡底部标签或裁切末行文字
                var font = ThemeDB.FallbackFont;
                const TextServer.LineBreakFlag cjkBreak =
                    TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.GraphemeBound;
                int chosenFont = 19;
                int[] candidates = { 19, 17, 15, 14, 13 };
                foreach (int fs in candidates)
                {
                    chosenFont = fs;
                    if (font.GetMultilineStringSize(_descLabel.Text, HorizontalAlignment.Left, innerSz.X, fs, brkFlags: cjkBreak).Y <= innerSz.Y - 4f)
                        break;
                }
                _descLabel.AddThemeFontSizeOverride("font_size", chosenFont);
            }

            _descLabel.Position = Vector2.Zero;
            _descLabel.Size = innerSz;
        }
    }

    public override void _Draw()
    {
        var sz = Size;
        if (sz.X < 20f || sz.Y < 20f) sz = CustomMinimumSize;

        Color rarityCol = StudioMaterials.GetRarityColor(_card.Rarity);
        Color frameBright = _isSelectedHighlight
            ? StudioMaterials.PopYellow
            : (_stampText != null ? StudioMaterials.PopRed : rarityCol.Lightened(0.18f));
        Color frameDeep = _isSelectedHighlight
            ? new Color("D97706")
            : (_stampText != null ? new Color("9F1239") : rarityCol.Darkened(0.26f));

        float radius = _preset == Card2DPreset.LargeInspect ? 18f : 13f;
        float outerTrim = _preset == Card2DPreset.LargeInspect ? 5.5f : (_card.Rarity == Rarity.Common ? 3.2f : 4.2f);

        // 1. 柔和投影
        DrawRoundedBox(new Rect2(3f, 6f, sz.X - 2f, sz.Y - 2f), radius + 2f, new Color(0f, 0f, 0f, 0.42f));

        // 2. 外层深墨轮廓线 + 金属切面渐变稀有度外框
        DrawRoundedBox(new Rect2(0f, 0f, sz.X, sz.Y), radius, new Color("090D16"));
        DrawVerticalGradientRoundedBox(new Rect2(1.5f, 1.5f, sz.X - 3f, sz.Y - 3f), radius - 1f, frameBright, frameDeep);

        // 3. 内层深曜石卡身底板（带细腻微渐变与内描边，摆脱死黑扁平感）
        Rect2 bodyRect = new(outerTrim, outerTrim, sz.X - outerTrim * 2f, sz.Y - outerTrim * 2f);
        Color bodyTop = _card.Rarity switch
        {
            Rarity.Mythic => new Color("2B0E1E"),
            Rarity.Legendary => new Color("1E1910"),
            Rarity.Epic => new Color("1B1226"),
            Rarity.Rare => new Color("101B2D"),
            _ => new Color("131926"),
        };
        Color bodyBot = new("0B0F19");
        DrawVerticalGradientRoundedBox(bodyRect, Math.Max(6f, radius - outerTrim), bodyTop, bodyBot);
        DrawRoundedStroke(new Rect2(bodyRect.Position.X + 1f, bodyRect.Position.Y + 1f, bodyRect.Size.X - 2f, bodyRect.Size.Y - 2f),
            Math.Max(5f, radius - outerTrim - 1f), new Color(1f, 1f, 1f, 0.08f), 1.0f);

        // 4. 严格 1:1 正方形卡图凹槽暗底（若暂无卡图如神话牌占位，绘制华丽神徽底板）
        Rect2 matRect = _artRect.Grow(2.5f);
        DrawRect(matRect, new Color("070A12"), filled: true);
        if (_artTex.Texture == null)
        {
            Color phTop = _card.Rarity == Rarity.Mythic ? new Color("4A1230") : new Color("1E293B");
            Color phBot = _card.Rarity == Rarity.Mythic ? new Color("16091A") : new Color("0F172A");
            DrawVerticalGradientRoundedBox(_artRect, 4f, phTop, phBot);
            var ac = _artRect.GetCenter();
            float ar = _artRect.Size.X * 0.28f;
            DrawColoredPolygon(new Vector2[]
            {
                ac + new Vector2(0f, -ar), ac + new Vector2(ar * 0.72f, 0f),
                ac + new Vector2(0f, +ar), ac + new Vector2(-ar * 0.72f, 0f),
            }, rarityCol with { A = 0.36f });
            DrawCenteredText(_card.Rarity == Rarity.Mythic ? "神话" : _card.Name, ac, _preset == Card2DPreset.LargeInspect ? 34 : 22, rarityCol.Lightened(0.42f));
        }

        // 5. 卡图外稀有度宝石两侧渐隐金属细线
        float lineHalfSpan = _artRect.Size.X * 0.46f;
        float gemGapHalf = _gem.CustomMinimumSize.X * 0.56f;
        float centerX = sz.X * 0.5f;
        Color divCol = rarityCol with { A = 0.52f };
        if (lineHalfSpan > gemGapHalf + 6f)
        {
            DrawLine(new Vector2(centerX - lineHalfSpan, _dividerY), new Vector2(centerX - gemGapHalf, _dividerY), divCol, 1.6f, antialiased: true);
            DrawLine(new Vector2(centerX + gemGapHalf, _dividerY), new Vector2(centerX + lineHalfSpan, _dividerY), divCol, 1.6f, antialiased: true);
        }

        // 6. 大号检视卡的矢量效果文本框（严格绘制在 _descRect 内，永不溢出或遮挡底部栏）
        if (_preset == Card2DPreset.LargeInspect && _descRect.Size.Y > 8f)
        {
            DrawRoundedBox(_descRect, 10f, new Color(0.06f, 0.09f, 0.16f, 0.92f));
            DrawRoundedStroke(_descRect, 10f, new Color(0.26f, 0.35f, 0.52f, 0.80f), 1.2f);
        }

        // 7. 底部栏：左侧种族/类型精致胶囊标签 + 右侧剑盾攻血徽章
        DrawFooterBar();
    }

    private void DrawForegroundOnArt(Control canvas)
    {
        Color rarityCol = StudioMaterials.GetRarityColor(_card.Rarity);
        Rect2 matRect = _artRect.Grow(1.5f);
        Color innerRimCol = _card.Rarity == Rarity.Common
            ? new Color(0.62f, 0.68f, 0.78f, 0.78f)
            : rarityCol.Lerp(Colors.White, 0.25f) with { A = 0.92f };
        canvas.DrawRect(matRect, innerRimCol, filled: false, width: 1.8f);
        DrawCornerTicksOn(canvas, matRect, innerRimCol, _preset == Card2DPreset.LargeInspect ? 10f : 7f);

        // 左上角切面八角法力水晶徽章（清晰浮于卡图左上角之上）
        bool showCost = _card.Type != CardType.Hero && (!_card.Id.EndsWith("_HP", StringComparison.Ordinal) || _shownCost > 0);
        if (showCost)
        {
            float crystalR = _preset switch
            {
                Card2DPreset.LargeInspect => 25f,
                Card2DPreset.PopupChoice => 19.5f,
                _ => 17.5f,
            };
            Vector2 cPos = _artRect.Position + new Vector2(crystalR * 0.88f, crystalR * 0.88f);
            Color cMain = _shownCost < _baseCost
                ? new Color("059669")
                : _shownCost > _baseCost ? new Color("DC2626") : new Color("0284C7");
            Color cTop = _shownCost < _baseCost
                ? new Color("34D399")
                : _shownCost > _baseCost ? new Color("F87171") : new Color("38BDF8");
            DrawFacetedCrystalOn(canvas, cPos, crystalR, cTop, cMain);
            DrawCenteredTextOn(canvas, _shownCost.ToString(), cPos, _preset == Card2DPreset.LargeInspect ? 25 : 18, Colors.White);
        }

        // 右上角编入卡组张数角标（×1 / ×2）
        if (_countBadge > 0)
        {
            float pillW = _preset == Card2DPreset.LargeInspect ? 54f : 42f;
            float pillH = _preset == Card2DPreset.LargeInspect ? 28f : 23f;
            Rect2 cRect = new(_artRect.End.X - pillW - 5f, _artRect.Position.Y + 5f, pillW, pillH);
            DrawRoundedBoxOn(canvas, cRect.Grow(1.8f), pillH * 0.45f, new Color("090D16"));
            DrawVerticalGradientRoundedBoxOn(canvas, cRect, pillH * 0.42f, new Color("FDE047"), new Color("EAB308"));
            DrawCenteredTextOn(canvas, $"×{_countBadge}", cRect.GetCenter(), _preset == Card2DPreset.LargeInspect ? 17 : 14, StudioMaterials.InkBlack, outline: false);
        }

        // 起手换牌 / 揭示 醒目斜章覆盖条（如「↻ 换掉」）
        if (!string.IsNullOrEmpty(_stampText))
        {
            float bandH = _preset == Card2DPreset.PopupChoice ? 36f : 30f;
            Rect2 band = new(_artRect.Position.X + 10f, _artRect.GetCenter().Y - bandH * 0.5f, _artRect.Size.X - 20f, bandH);
            DrawRoundedBoxOn(canvas, band.Grow(2.2f), 9f, new Color(0.04f, 0.06f, 0.10f, 0.94f));
            DrawRoundedBoxOn(canvas, band, 8f, new Color(0.88f, 0.11f, 0.28f, 0.94f));
            DrawCenteredTextOn(canvas, _stampText!, band.GetCenter(), 18, Colors.White);
        }
    }

    private void DrawFooterBar()
    {
        float yMid = _footerRect.GetCenter().Y;
        float pillH = _preset switch
        {
            Card2DPreset.LargeInspect => 32f,
            Card2DPreset.PopupChoice => 26f,
            _ => 24f,
        };
        int tagFont = _preset == Card2DPreset.LargeInspect ? 15 : 13;

        // 左侧类型/种族标签（卡图外）
        var tags = new List<(string Txt, Color Bg, Color Border, Color Fg)>();
        if (_preset == Card2DPreset.LargeInspect)
        {
            string kindTxt = _card.Type == CardType.Hero ? "英雄"
                : _card.Id.EndsWith("_HP", StringComparison.Ordinal) ? "技能"
                : _card.Type == CardType.Minion ? (_card.IsFusion ? "融合" : "随从")
                : _card.SpellKind switch { SpellKind.Trap => "陷阱", SpellKind.Amulet => $"护符·{_card.Durability}", SpellKind.Equipment => "装备", _ => "法术" };
            tags.Add((kindTxt, new Color("172033"), new Color("334155"), new Color("CBD5E1")));
        }

        if (_card.Tribes.Count > 0)
        {
            string tribeTxt = string.Join("·", _card.Tribes.Select(BattleScene.FormatTribeZh));
            tags.Add((tribeTxt, new Color("0E253E"), new Color("0284C7"), new Color("7DD3FC")));
        }
        else if (_preset != Card2DPreset.LargeInspect)
        {
            string fallbackTag = _card.IsFusion ? "融合"
                : _card.Type == CardType.Minion ? ""
                : _card.SpellKind switch { SpellKind.Trap => "陷阱", SpellKind.Amulet => $"护符{_card.Durability}", SpellKind.Equipment => $"装备{_card.Durability}", _ => "法术" };
            if (fallbackTag.Length > 0)
                tags.Add((fallbackTag, new Color("172033"), new Color("334155"), new Color("94A3B8")));
        }

        float curX = _footerRect.Position.X;
        foreach (var (txt, bg, border, fg) in tags)
        {
            float w = Mathf.Max(pillH * 1.6f, txt.Length * (tagFont + 2f) + 18f);
            Rect2 tr = new(curX, yMid - pillH * 0.5f, w, pillH);
            DrawRoundedBox(tr, pillH * 0.45f, bg);
            DrawRoundedStroke(tr, pillH * 0.45f, border, 1.2f);
            DrawCenteredText(txt, tr.GetCenter(), tagFont, fg, outline: false);
            curX += w + 6f;
        }

        // 右侧随从攻击力 & 生命值徽章（起手换牌、构筑、检视全部清晰展示！）
        if (_shownAtk.HasValue && _shownHp.HasValue)
        {
            float statW = _preset switch
            {
                Card2DPreset.LargeInspect => 66f,
                Card2DPreset.PopupChoice => 52f,
                _ => 46f,
            };
            int statFont = _preset switch
            {
                Card2DPreset.LargeInspect => 19,
                Card2DPreset.PopupChoice => 16,
                _ => 15,
            };
            float gap = _preset == Card2DPreset.LargeInspect ? 8f : 5f;
            Rect2 hpRect = new(_footerRect.End.X - statW, yMid - pillH * 0.5f, statW, pillH);
            Rect2 atkRect = new(hpRect.Position.X - gap - statW, yMid - pillH * 0.5f, statW, pillH);

            // 攻击力徽章：琥珀金渐变 + 左侧剑芒几何小标
            DrawStatCrest(atkRect, new Color("FBBF24"), new Color("D97706"), isAttack: true, _shownAtk.Value.ToString(), statFont, StudioMaterials.InkBlack, outline: false);
            // 生命/耐久徽章：随从为绯红宝石；装备耐久使用电光青，避免与生命混淆
            if (_card.IsEquipment)
                DrawStatCrest(hpRect, new Color("67E8F9"), new Color("0891B2"), isAttack: false, _shownHp.Value.ToString(), statFont, Colors.White, outline: true);
            else
                DrawStatCrest(hpRect, new Color("FB7185"), new Color("E11D48"), isAttack: false, _shownHp.Value.ToString(), statFont, Colors.White, outline: true);
        }
    }

    private void DrawStatCrest(Rect2 r, Color topCol, Color botCol, bool isAttack, string numTxt, int fontSize, Color textCol, bool outline)
    {
        float rad = r.Size.Y * 0.46f;
        DrawRoundedBox(r.Grow(1.5f), rad + 1f, new Color("090D16"));
        DrawVerticalGradientRoundedBox(r, rad, topCol, botCol);
        DrawRoundedStroke(new Rect2(r.Position.X + 1f, r.Position.Y + 1f, r.Size.X - 2f, r.Size.Y - 2f),
            rad - 1f, new Color(1f, 1f, 1f, 0.28f), 1.0f);

        // 左侧微缩矢量图标（剑菱 / 心盾），避免不同平台 Emoji 字体缺失或偏位
        Vector2 iconC = new(r.Position.X + r.Size.Y * 0.46f, r.GetCenter().Y);
        float ir = r.Size.Y * 0.22f;
        Color iconCol = isAttack ? new Color(0.07f, 0.09f, 0.13f, 0.85f) : new Color(1f, 1f, 1f, 0.92f);
        if (isAttack)
        {
            // 清晰利落的斜置短剑矢量徽标（剑尖 + 剑身 + 护手 + 剑柄）
            DrawColoredPolygon(new Vector2[]
            {
                iconC + new Vector2(+ir * 0.95f, -ir * 1.10f),
                iconC + new Vector2(+ir * 0.45f, -ir * 0.15f),
                iconC + new Vector2(-ir * 0.18f, +ir * 0.48f),
                iconC + new Vector2(-ir * 0.56f, +ir * 0.10f),
                iconC + new Vector2(+ir * 0.08f, -ir * 0.54f),
            }, iconCol);
            DrawLine(iconC + new Vector2(-ir * 0.72f, -ir * 0.12f), iconC + new Vector2(+ir * 0.08f, +ir * 0.68f), iconCol, 2.4f, antialiased: true);
            DrawLine(iconC + new Vector2(-ir * 0.36f, +ir * 0.28f), iconC + new Vector2(-ir * 0.88f, +ir * 0.80f), iconCol, 2.6f, antialiased: true);
        }
        else
        {
            DrawColoredPolygon(new Vector2[]
            {
                iconC + new Vector2(0f, -ir * 0.55f),
                iconC + new Vector2(+ir * 0.62f, -ir * 1.05f),
                iconC + new Vector2(+ir * 1.10f, -ir * 0.25f),
                iconC + new Vector2(0f, +ir * 1.15f),
                iconC + new Vector2(-ir * 1.10f, -ir * 0.25f),
                iconC + new Vector2(-ir * 0.62f, -ir * 1.05f),
            }, iconCol);
        }

        Vector2 numCenter = new(r.Position.X + r.Size.Y * 0.72f + (r.Size.X - r.Size.Y * 0.72f) * 0.5f - 2f, r.GetCenter().Y);
        DrawCenteredText(numTxt, numCenter, fontSize, textCol, outline);
    }

    private static void DrawFacetedCrystalOn(Control canvas, Vector2 center, float r, Color topCol, Color botCol)
    {
        const int sides = 8;
        var shadow = new Vector2[sides];
        var outer = new Vector2[sides];
        var inner = new Vector2[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = -Mathf.Pi * 0.5f + i * Mathf.Tau / sides + Mathf.Pi / sides;
            Vector2 dir = new(Mathf.Cos(a), Mathf.Sin(a));
            shadow[i] = center + new Vector2(1.5f, 2.5f) + dir * (r + 3.0f);
            outer[i] = center + dir * (r + 2.6f);
            inner[i] = center + dir * r;
        }
        canvas.DrawColoredPolygon(shadow, new Color(0f, 0f, 0f, 0.45f));
        canvas.DrawColoredPolygon(outer, new Color("090D16"));
        canvas.DrawColoredPolygon(inner, botCol);

        canvas.DrawColoredPolygon(new Vector2[]
        {
            inner[5], inner[6], inner[7], inner[0], inner[1], center,
        }, topCol);

        var rim = new Vector2[sides + 1];
        for (int i = 0; i < sides; i++) rim[i] = center + (inner[i] - center) * 0.84f;
        rim[sides] = rim[0];
        canvas.DrawPolyline(rim, new Color(1f, 1f, 1f, 0.42f), 1.3f, antialiased: true);
    }

    private static void DrawCornerTicksOn(Control canvas, Rect2 r, Color col, float len)
    {
        canvas.DrawLine(r.Position, r.Position + new Vector2(len, 0f), col, 2.2f);
        canvas.DrawLine(r.Position, r.Position + new Vector2(0f, len), col, 2.2f);

        Vector2 tr = new(r.End.X, r.Position.Y);
        canvas.DrawLine(tr, tr + new Vector2(-len, 0f), col, 2.2f);
        canvas.DrawLine(tr, tr + new Vector2(0f, len), col, 2.2f);

        Vector2 bl = new(r.Position.X, r.End.Y);
        canvas.DrawLine(bl, bl + new Vector2(len, 0f), col, 2.2f);
        canvas.DrawLine(bl, bl + new Vector2(0f, -len), col, 2.2f);

        canvas.DrawLine(r.End, r.End + new Vector2(-len, 0f), col, 2.2f);
        canvas.DrawLine(r.End, r.End + new Vector2(0f, -len), col, 2.2f);
    }

    private void DrawCenteredText(string text, Vector2 center, int fontSize, Color col, bool outline = true) =>
        DrawCenteredTextOn(this, text, center, fontSize, col, outline);

    private static void DrawCenteredTextOn(Control canvas, string text, Vector2 center, int fontSize, Color col, bool outline = true)
    {
        var font = AcrylicActors.HeavyFont;
        Vector2 ts = font.GetStringSize(text, HorizontalAlignment.Center, -1f, fontSize);
        float ascent = font.GetAscent(fontSize);
        float descent = font.GetDescent(fontSize);
        Vector2 pos = new(center.X - ts.X * 0.5f, center.Y + (ascent - descent) * 0.5f - 1f);
        if (outline)
            canvas.DrawStringOutline(font, pos, text, HorizontalAlignment.Left, -1f, fontSize, 5, new Color("090D16"));
        canvas.DrawString(font, pos, text, HorizontalAlignment.Left, -1f, fontSize, col);
    }

    private void DrawRoundedBox(Rect2 rect, float radius, Color col) =>
        DrawRoundedBoxOn(this, rect, radius, col);

    private static void DrawRoundedBoxOn(Control canvas, Rect2 rect, float radius, Color col)
    {
        var pts = BuildRoundedRectPoints(rect, radius);
        canvas.DrawColoredPolygon(pts, col);
    }

    private void DrawVerticalGradientRoundedBox(Rect2 rect, float radius, Color topCol, Color botCol) =>
        DrawVerticalGradientRoundedBoxOn(this, rect, radius, topCol, botCol);

    private static void DrawVerticalGradientRoundedBoxOn(Control canvas, Rect2 rect, float radius, Color topCol, Color botCol)
    {
        var pts = BuildRoundedRectPoints(rect, radius);
        var cols = new Color[pts.Length];
        float minY = rect.Position.Y;
        float h = Mathf.Max(1f, rect.Size.Y);
        for (int i = 0; i < pts.Length; i++)
        {
            float t = Mathf.Clamp((pts[i].Y - minY) / h, 0f, 1f);
            cols[i] = topCol.Lerp(botCol, t);
        }
        canvas.DrawPolygon(pts, cols);
    }

    public override void _Process(double delta)
    {
        if (_gem3DRoot != null && IsVisibleInTree())
        {
            // 保持宝石本身完全静止，仅令虚拟主光与轮廓光沿切面流转扫光，凸显立体水晶质感
            _gemLightTime += (float)delta;
            if (_gemKeyLight != null)
            {
                _gemKeyLight.RotationDegrees = new Vector3(
                    -32f + Mathf.Sin(_gemLightTime * 1.15f) * 18f,
                    Mathf.Sin(_gemLightTime * 1.45f) * 68f,
                    0f);
            }
            if (_gemRimLight != null)
            {
                _gemRimLight.RotationDegrees = new Vector3(
                    24f + Mathf.Cos(_gemLightTime * 1.05f) * 14f,
                    -Mathf.Sin(_gemLightTime * 1.35f) * 72f + 22f,
                    0f);
            }
        }
    }

    private void Refresh3DGemModel(Rarity rarity)
    {
        if (_gem3DRoot == null) return;
        for (int i = _gem3DRoot.GetChildCount() - 1; i >= 0; i--)
        {
            var c = _gem3DRoot.GetChild(i);
            _gem3DRoot.RemoveChild(c);
            c.QueueFree();
        }
        _gem3DRoot.AddChild(AcrylicActors.CreateRarityCrystalNode3D(rarity, scale: 1.05f));
    }

    private sealed partial class ForegroundOverlay : Control
    {
        private readonly StyledCard2D _owner;
        public ForegroundOverlay(StyledCard2D owner) => _owner = owner;
        public override void _Draw() => _owner.DrawForegroundOnArt(this);
    }

    private void DrawRoundedStroke(Rect2 rect, float radius, Color col, float width)
    {
        var pts = BuildRoundedRectPoints(rect, radius);
        var closed = new Vector2[pts.Length + 1];
        Array.Copy(pts, closed, pts.Length);
        closed[pts.Length] = pts[0];
        DrawPolyline(closed, col, width, antialiased: true);
    }

    private static Vector2[] BuildRoundedRectPoints(Rect2 r, float rad, int segsPerCorner = 5)
    {
        rad = Mathf.Clamp(rad, 1f, Mathf.Min(r.Size.X, r.Size.Y) * 0.48f);
        Vector2[] centers =
        {
            new(r.End.X - rad, r.Position.Y + rad),
            new(r.End.X - rad, r.End.Y - rad),
            new(r.Position.X + rad, r.End.Y - rad),
            new(r.Position.X + rad, r.Position.Y + rad),
        };
        float[] startAngles = { -Mathf.Pi * 0.5f, 0f, Mathf.Pi * 0.5f, Mathf.Pi };
        var pts = new Vector2[segsPerCorner * 4];
        int idx = 0;
        for (int c = 0; c < 4; c++)
        {
            for (int s = 0; s < segsPerCorner; s++)
            {
                float t = (float)s / (segsPerCorner - 1);
                float a = startAngles[c] + t * (Mathf.Pi * 0.5f);
                pts[idx++] = centers[c] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad;
            }
        }
        return pts;
    }
}
