using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnimeCardsGame.Battle;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum Card2DPreset
{
    /// <summary>构筑 / 牌店 / 卡池预览标准潮玩卡（严格 1:1 正方形卡图 + 宝石分隔线 + 卡名 + 3 行富文本描述框 + 类型/攻血）。</summary>
    CollectionTile,
    /// <summary>撕包揭示 / 起手换牌 / 发现 / 奖励弹窗卡（严格 1:1 正方形卡图 + 宝石 + 卡名 + 3 行富文本描述框 + 类型/攻血）。</summary>
    PopupChoice,
    /// <summary>二级遮罩高清放大检视卡（严格 1:1 大号正方形卡图 + 3D 切面水晶 + 卡名 + 完整自适应效果框 + 标签与攻血徽章）。</summary>
    LargeInspect,
}

/// <summary>
/// 全游戏统一的二次元潮玩 2D 卡牌组件（v2）：
/// - 严格锁定 1:1 正方形插画视窗，绝不裁切两侧或拉伸变形；
/// - 所有档位均内置深色凹陷效果框与 BBCode 关键词高亮（直显 3 行效果描述，无需点进详情才能看懂单卡）；
/// - 底部左侧显示类型+种族胶囊，右侧仅对随从/装备绘制剑盾攻血徽章；支持底部卡槽胶囊角标（如「持有 2 · 已放 1/2」）。
/// </summary>
public sealed partial class StyledCard2D : Control
{
    private static readonly Regex RichTokenRegex = new(
        @"【融合】|【继承·[^】]+】|亡语：|陷阱：|(?:登场|弃置|抉择|传承|共鸣)：|协同(?:·[^：\s，。]+)?：|护符\d*：|守护|屏障|突袭|冲锋|潜行|死触|魔免|吸血|回响|重铸",
        RegexOptions.Compiled);

    private readonly Card2DPreset _preset;
    private CardDef _card;
    private int _shownCost;
    private int _baseCost;
    private int? _shownAtk;
    private int? _shownHp;
    private int _countBadge;
    private string? _stampText;
    private string? _bottomDockTag;
    private bool _isSelectedHighlight;
    private string _plainDescText = "";

    private Control _artClip = null!;
    private TextureRect _artTex = null!;
    private RarityGem2D _gem = null!;
    private SubViewportContainer? _gem3DViewWrap;
    private Node3D? _gem3DRoot;
    private DirectionalLight3D? _gemKeyLight;
    private DirectionalLight3D? _gemRimLight;
    private float _gemLightTime;
    private Label _nameLabel = null!;
    private Control _descClip = null!;
    private RichTextLabel _descRichLabel = null!;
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
        bool isSelectedHighlight = false,
        string? bottomDockTag = null)
    {
        _card = card;
        _preset = preset;
        _bottomDockTag = bottomDockTag;

        float dockExtra = string.IsNullOrEmpty(bottomDockTag) ? 0f : 16f;
        CustomMinimumSize = preset switch
        {
            Card2DPreset.CollectionTile => new Vector2(248f, 382f + dockExtra),
            Card2DPreset.PopupChoice => new Vector2(254f, 390f + dockExtra),
            _ => new Vector2(388f, 576f),
        };
        MouseFilter = MouseFilterEnum.Pass;

        BuildChildren();
        UpdateCardContent(card, overrideCost, overrideAtk, overrideHp, countBadge, stampText, isSelectedHighlight, null, bottomDockTag);
    }

    public void UpdateCardContent(
        CardDef card,
        int? overrideCost = null,
        int? overrideAtk = null,
        int? overrideHp = null,
        int countBadge = 0,
        string? stampText = null,
        bool isSelectedHighlight = false,
        IReadOnlyList<string>? extraEffectLines = null,
        string? bottomDockTag = null)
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
        if (bottomDockTag != null)
            _bottomDockTag = bottomDockTag;

        _artTex.Texture = AcrylicActors.LoadCardArt(card.Art);
        _artTex.Modulate = stampText == "已售罄"
            ? new Color(0.56f, 0.58f, 0.65f, 0.88f)
            : Colors.White;

        _gem.Rarity = card.Rarity;
        _gem.QueueRedraw();
        Refresh3DGemModel(card.Rarity);

        _nameLabel.Text = card.Name;
        _nameLabel.AddThemeColorOverride("font_color",
            card.Rarity == Rarity.Mythic ? new Color("FDA4AF")
            : card.Rarity == Rarity.Legendary ? new Color("FDE68A")
            : new Color("F8FAFC"));

        var lines = new List<string>();
        if (card.IsFusion)
            lines.Add($"【融合】{card.FormatFusionRecipe()}");
        if (!string.IsNullOrWhiteSpace(card.Text))
            lines.Add(card.Text.Trim());
        if (extraEffectLines != null)
        {
            foreach (string line in extraEffectLines)
                if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.Trim());
        }

        if (lines.Count == 0 && _preset == Card2DPreset.LargeInspect)
        {
            _plainDescText = "无特殊效果。";
            _descRichLabel.Text = "[center][color=#64748B]无特殊效果。[/color][/center]";
        }
        else
        {
            _plainDescText = string.Join("\n", lines);
            _descRichLabel.Text = "[center]" + FormatCardRichText(_plainDescText) + "[/center]";
        }

        LayoutSubElements();
        QueueRedraw();
        _fgOverlay?.QueueRedraw();
    }

    public static string FormatCardRichText(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return "";
        const string lbSentinel = "\uE000";
        string safe = plainText.Replace("[", lbSentinel);
        string highlighted = RichTokenRegex.Replace(safe, m =>
        {
            string tok = m.Value;
            string hex = tok == "【融合】" ? "#38BDF8"
                : (tok.StartsWith("【继承", StringComparison.Ordinal) || tok == "亡语：") ? "#C084FC"
                : tok == "陷阱：" ? "#F472B6"
                : "#FBBF24";
            return $"[color={hex}][b]{tok}[/b][/color]";
        });
        return highlighted.Replace(lbSentinel, "[lb]");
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
            Card2DPreset.PopupChoice => 18,
            _ => 17,
        });
        AddChild(_nameLabel);

        // 纯手工坐标裁剪容器（全部档位均包含深色凹陷效果框与富文本直读）
        _descClip = new Control
        {
            ClipContents = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(_descClip);

        _descRichLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollActive = false,
            FitContent = false,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _descRichLabel.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        _descRichLabel.AddThemeFontOverride("bold_font", AcrylicActors.HeavyFont);
        _descRichLabel.AddThemeColorOverride("default_color", new Color("E2E8F0"));
        _descRichLabel.AddThemeConstantOverride("line_separation", _preset == Card2DPreset.LargeInspect ? 2 : 1);
        int initFs = _preset == Card2DPreset.LargeInspect ? 19 : 13;
        _descRichLabel.AddThemeFontSizeOverride("normal_font_size", initFs);
        _descRichLabel.AddThemeFontSizeOverride("bold_font_size", initFs);
        _descClip.AddChild(_descRichLabel);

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
            Card2DPreset.PopupChoice => new Vector2(38f, 17f),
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
        if (string.IsNullOrEmpty(_plainDescText))
            return Math.Max(576f, fixedParts + 96f);

        var font = ThemeDB.FallbackFont;
        float innerW = width - pad * 2f - 28f;
        const TextServer.LineBreakFlag cjkBreak =
            TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.GraphemeBound;
        Vector2 textSz = font.GetMultilineStringSize(_plainDescText, HorizontalAlignment.Left, innerW, 19, brkFlags: cjkBreak);
        float neededBoxH = Mathf.Max(96f, textSz.Y + 38f);
        return Mathf.Clamp(Mathf.Ceil(fixedParts + neededBoxH), 576f, 756f);
    }

    private void LayoutSubElements()
    {
        var sz = Size;
        if (sz.X < 20f || sz.Y < 20f) sz = CustomMinimumSize;

        float pad = _preset == Card2DPreset.LargeInspect ? 20f : 12f;
        float botPad = _preset == Card2DPreset.LargeInspect ? 18f : 10f;
        float dockReserve = (_preset != Card2DPreset.LargeInspect && !string.IsNullOrEmpty(_bottomDockTag)) ? 16f : 0f;

        float footerH = _preset switch
        {
            Card2DPreset.LargeInspect => 44f,
            Card2DPreset.PopupChoice => 26f,
            _ => 25f,
        };
        float titleH = _preset switch
        {
            Card2DPreset.LargeInspect => 34f,
            Card2DPreset.PopupChoice => 23f,
            _ => 22f,
        };
        float gemToNameOffset = _preset == Card2DPreset.LargeInspect ? 22f : 14f;
        float minDescH = _preset == Card2DPreset.LargeInspect ? 92f : 58f;

        // 严格 1:1 正方形插画边长：吃满内宽（若外层容器压扁高度则按比例同步缩为正方，绝不长方形拉伸！）
        float maxArtByW = sz.X - pad * 2f;
        float nonArtVertical = pad + gemToNameOffset + titleH + 3f + minDescH + 5f + footerH + botPad + dockReserve;
        float maxArtByH = sz.Y - nonArtVertical;
        float artSide = _preset == Card2DPreset.LargeInspect
            ? Mathf.Floor(maxArtByW)
            : Mathf.Max(64f, Mathf.Floor(Mathf.Min(maxArtByW, maxArtByH)));
        float artX = Mathf.Floor((sz.X - artSide) * 0.5f);
        float artY = pad;

        _artRect = new Rect2(artX, artY, artSide, artSide);
        _artClip.Position = _artRect.Position;
        _artClip.Size = _artRect.Size;

        _dividerY = _artRect.End.Y + (_preset == Card2DPreset.LargeInspect ? 11f : 7f);
        var gemSz = _gem.CustomMinimumSize;
        _gem.Position = new Vector2((sz.X - gemSz.X) * 0.5f, _dividerY - gemSz.Y * 0.5f);
        _gem.Size = gemSz;
        if (_gem3DViewWrap != null)
        {
            _gem3DViewWrap.Position = _gem.Position;
            _gem3DViewWrap.Size = gemSz;
        }

        float nameY = _artRect.End.Y + gemToNameOffset;
        _nameLabel.Position = new Vector2(pad, nameY);
        _nameLabel.Size = new Vector2(sz.X - pad * 2f, titleH);

        float bottomY = sz.Y - botPad - dockReserve - footerH;
        _footerRect = new Rect2(pad, bottomY, sz.X - pad * 2f, footerH);

        float descTop = nameY + titleH + 3f;
        float descH = Mathf.Max(0f, bottomY - descTop - 5f);
        _descRect = new Rect2(pad, descTop, sz.X - pad * 2f, descH);

        float padX = _preset == Card2DPreset.LargeInspect ? 13f : 7f;
        float padY = _preset == Card2DPreset.LargeInspect ? 7f : 3f;
        Vector2 innerSz = new(Mathf.Max(10f, _descRect.Size.X - padX * 2f), Mathf.Max(10f, _descRect.Size.Y - padY * 2f));
        _descClip.Position = _descRect.Position + new Vector2(padX, padY);
        _descClip.Size = innerSz;

        float yOffset = 0f;
        if (!string.IsNullOrEmpty(_plainDescText))
        {
            var font = ThemeDB.FallbackFont;
            const TextServer.LineBreakFlag cjkBreak =
                TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.GraphemeBound;
            // 长文本允许继续缩小，尽量避免卡面描述被裁掉
            int[] candidates = _preset == Card2DPreset.LargeInspect
                ? new[] { 19, 17, 15, 14, 13, 12 }
                : new[] { 14, 13, 12, 11 };
            int chosenFont = candidates[^1];
            Vector2 measured = Vector2.Zero;
            foreach (int fs in candidates)
            {
                chosenFont = fs;
                measured = font.GetMultilineStringSize(_plainDescText, HorizontalAlignment.Left, Math.Max(20f, innerSz.X - 4f), fs, brkFlags: cjkBreak);
                if (measured.Y + 4f <= innerSz.Y)
                    break;
            }
            _descRichLabel.AddThemeFontSizeOverride("normal_font_size", chosenFont);
            _descRichLabel.AddThemeFontSizeOverride("bold_font_size", chosenFont);

            if (measured.Y < innerSz.Y - 6f)
                yOffset = Mathf.Max(0f, Mathf.Floor((innerSz.Y - measured.Y) * 0.38f));
        }

        _descRichLabel.Position = new Vector2(0f, yOffset);
        _descRichLabel.Size = new Vector2(innerSz.X, Mathf.Max(innerSz.Y, innerSz.Y - yOffset + 4f));
    }

    public override void _Draw()
    {
        var sz = Size;
        if (sz.X < 20f || sz.Y < 20f) sz = CustomMinimumSize;

        Color rarityCol = StudioMaterials.GetRarityColor(_card.Rarity);
        bool soldStamp = _stampText == "已售罄";
        Color frameBright = _isSelectedHighlight
            ? ToyUiKit.PopYellow
            : (soldStamp ? new Color("64748B") : (_stampText != null ? StudioMaterials.PopRed : rarityCol.Lightened(0.20f)));
        Color frameDeep = _isSelectedHighlight
            ? new Color("D97706")
            : (soldStamp ? new Color("334155") : (_stampText != null ? new Color("9F1239") : rarityCol.Darkened(0.26f)));

        float radius = _preset == Card2DPreset.LargeInspect ? 18f : 14f;
        float outerTrim = _preset == Card2DPreset.LargeInspect ? 5.5f : (_card.Rarity == Rarity.Common ? 3.5f : 4.4f);

        // 1. 潮玩漫画硬朗落影（在暖米白底衬与深色舱内均极具实体切面厚度感）
        DrawRoundedBox(new Rect2(3f, 5f, sz.X - 1f, sz.Y - 1f), radius + 1f, new Color(0f, 0f, 0f, 0.45f));

        // 2. 外层深墨黑漫画勾边 + 金属切面渐变稀有度外框
        DrawRoundedBox(new Rect2(0f, 0f, sz.X, sz.Y), radius, ToyUiKit.ComicInk);
        DrawVerticalGradientRoundedBox(new Rect2(2f, 2f, sz.X - 4f, sz.Y - 4f), radius - 1.5f, frameBright, frameDeep);

        // 3. 内层深曜石卡身底板
        Rect2 bodyRect = new(outerTrim, outerTrim, sz.X - outerTrim * 2f, sz.Y - outerTrim * 2f);
        Color bodyTop = _card.Rarity switch
        {
            Rarity.Mythic => new Color("2B0E1E"),
            Rarity.Legendary => new Color("211B10"),
            Rarity.Epic => new Color("1C1228"),
            Rarity.Rare => new Color("101C30"),
            _ => new Color("151B29"),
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
            DrawCenteredText(_card.Rarity == Rarity.Mythic ? "神话" : _card.Name, ac, _preset == Card2DPreset.LargeInspect ? 34 : 20, rarityCol.Lightened(0.42f));
        }

        // 5. 卡图外稀有度宝石两侧渐隐金属细线
        float lineHalfSpan = _artRect.Size.X * 0.46f;
        float gemGapHalf = _gem.CustomMinimumSize.X * 0.56f;
        float centerX = sz.X * 0.5f;
        Color divCol = rarityCol with { A = 0.55f };
        if (lineHalfSpan > gemGapHalf + 6f)
        {
            DrawLine(new Vector2(centerX - lineHalfSpan, _dividerY), new Vector2(centerX - gemGapHalf, _dividerY), divCol, 1.6f, antialiased: true);
            DrawLine(new Vector2(centerX + gemGapHalf, _dividerY), new Vector2(centerX + lineHalfSpan, _dividerY), divCol, 1.6f, antialiased: true);
        }

        // 6. 全档位统一的深色凹陷效果文本框（保证 3 行效果描述与金色关键词一目了然）
        if (_descRect.Size.Y > 10f)
        {
            float descRad = _preset == Card2DPreset.LargeInspect ? 10f : 7f;
            DrawRoundedBox(_descRect, descRad, new Color(0.05f, 0.07f, 0.13f, 0.94f));
            DrawRoundedStroke(_descRect, descRad, new Color(0.24f, 0.33f, 0.50f, 0.72f), 1.1f);
        }

        // 7. 底部栏：左侧类型+种族精致胶囊标签 + 右侧剑盾攻血徽章
        DrawFooterBar();

        // 8. 可选底缘卡槽状态胶囊（如肉鸽构筑「持有 2 · 已放 1/2」或开包「折算 +20 DP」）
        if (_preset != Card2DPreset.LargeInspect && !string.IsNullOrEmpty(_bottomDockTag))
        {
            var font = AcrylicActors.HeavyFont;
            Vector2 ts = font.GetStringSize(_bottomDockTag!, HorizontalAlignment.Left, -1f, 12);
            float pillW = Mathf.Clamp(ts.X + 20f, 84f, sz.X - 18f);
            Rect2 dockRect = new((sz.X - pillW) * 0.5f, sz.Y - 21f, pillW, 18f);
            DrawRoundedBox(dockRect.Grow(1.2f), 8f, ToyUiKit.ComicInk);
            DrawRoundedBox(dockRect, 7f, _isSelectedHighlight ? new Color("29230D") : new Color("161E2E"));
            DrawRoundedStroke(dockRect, 7f, _isSelectedHighlight ? ToyUiKit.PopYellow : new Color("475569"), 1.1f);
            DrawCenteredText(_bottomDockTag!, dockRect.GetCenter(), 12,
                _isSelectedHighlight ? ToyUiKit.PopYellow : new Color("CBD5E1"), outline: false);
        }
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

        // 左上角切面八角法力水晶徽章
        bool showCost = _card.Type != CardType.Hero && (!_card.Id.EndsWith("_HP", StringComparison.Ordinal) || _shownCost > 0);
        if (showCost)
        {
            float crystalR = _preset switch
            {
                Card2DPreset.LargeInspect => 25f,
                Card2DPreset.PopupChoice => 18.5f,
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
            DrawRoundedBoxOn(canvas, cRect.Grow(1.8f), pillH * 0.45f, ToyUiKit.ComicInk);
            DrawVerticalGradientRoundedBoxOn(canvas, cRect, pillH * 0.42f, new Color("FDE047"), new Color("EAB308"));
            DrawCenteredTextOn(canvas, $"×{_countBadge}", cRect.GetCenter(), _preset == Card2DPreset.LargeInspect ? 17 : 14, ToyUiKit.ComicInk, outline: false);
        }

        // 潮玩倾斜橡胶印章覆盖条（如「已售罄」「↻ 换掉」）
        if (!string.IsNullOrEmpty(_stampText))
        {
            Vector2 ac = _artRect.GetCenter();
            canvas.DrawSetTransform(ac, Mathf.DegToRad(-13f), Vector2.One);
            float stampW = Mathf.Min(_artRect.Size.X - 22f, 152f);
            float stampH = _preset == Card2DPreset.PopupChoice ? 36f : 32f;
            Rect2 band = new(-stampW * 0.5f, -stampH * 0.5f, stampW, stampH);
            canvas.DrawRect(band.Grow(3f), new Color(0.05f, 0.06f, 0.10f, 0.94f), filled: true);
            canvas.DrawRect(band, new Color(0.90f, 0.14f, 0.28f, 0.95f), filled: false, width: 3.0f);
            canvas.DrawRect(band.Grow(-3f), new Color(0.90f, 0.14f, 0.28f, 0.30f), filled: true);
            DrawCenteredTextOn(canvas, _stampText!, Vector2.Zero, 18, new Color("FFE4E6"));
            canvas.DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
        }
    }

    private void DrawFooterBar()
    {
        float yMid = _footerRect.GetCenter().Y;
        float pillH = _preset switch
        {
            Card2DPreset.LargeInspect => 32f,
            Card2DPreset.PopupChoice => 24f,
            _ => 23f,
        };
        int tagFont = _preset == Card2DPreset.LargeInspect ? 15 : 12;

        bool hasStats = _shownAtk.HasValue && _shownHp.HasValue;
        float statW = _preset switch
        {
            Card2DPreset.LargeInspect => 66f,
            Card2DPreset.PopupChoice => 48f,
            _ => 45f,
        };
        float statGap = _preset == Card2DPreset.LargeInspect ? 8f : 4f;
        float leftLimitX = hasStats
            ? _footerRect.End.X - (statW * 2f + statGap + 6f)
            : _footerRect.End.X;

        // 左侧类型 + 种族胶囊标签（绝不为非装备法术画 - / - 空框）
        var tags = new List<(string Txt, Color Bg, Color Border, Color Fg)>();
        string kindTxt = _card.Type == CardType.Hero ? "英雄"
            : _card.Id.EndsWith("_HP", StringComparison.Ordinal) ? "技能"
            : _card.Type == CardType.Minion ? (_card.IsFusion ? "融合" : "随从")
            : _card.SpellKind switch
            {
                SpellKind.Trap => "陷阱",
                SpellKind.Amulet => $"护符·{_card.Durability}",
                SpellKind.Equipment => "装备",
                _ => "法术",
            };
        tags.Add((kindTxt, new Color("172033"), new Color("334155"), new Color("CBD5E1")));

        if (_card.Tribes.Count > 0)
        {
            string tribeTxt = string.Join("·", _card.Tribes.Select(BattleScene.FormatTribeZh));
            tags.Add((tribeTxt, new Color("0E253E"), new Color("0284C7"), new Color("7DD3FC")));
        }

        var font = AcrylicActors.HeavyFont;
        float curX = _footerRect.Position.X;
        foreach (var (txt, bg, border, fg) in tags)
        {
            float textW = font.GetStringSize(txt, HorizontalAlignment.Left, -1f, tagFont).X;
            float w = Mathf.Max(pillH * 1.45f, textW + 13f);
            if (curX + w > leftLimitX && curX > _footerRect.Position.X)
                break;
            w = Mathf.Min(w, Math.Max(28f, leftLimitX - curX));
            Rect2 tr = new(curX, yMid - pillH * 0.5f, w, pillH);
            DrawRoundedBox(tr, pillH * 0.45f, bg);
            DrawRoundedStroke(tr, pillH * 0.45f, border, 1.2f);
            DrawCenteredText(txt, tr.GetCenter(), tagFont, fg, outline: false);
            curX += w + 4f;
        }

        // 右侧随从攻击力 & 生命值（或装备攻击力 & 电光青耐久护盾）徽章
        if (hasStats)
        {
            int statFont = _preset switch
            {
                Card2DPreset.LargeInspect => 19,
                Card2DPreset.PopupChoice => 15,
                _ => 15,
            };
            Rect2 hpRect = new(_footerRect.End.X - statW, yMid - pillH * 0.5f, statW, pillH);
            Rect2 atkRect = new(hpRect.Position.X - statGap - statW, yMid - pillH * 0.5f, statW, pillH);

            DrawStatCrest(atkRect, new Color("FBBF24"), new Color("D97706"), isAttack: true, _shownAtk!.Value.ToString(), statFont, ToyUiKit.ComicInk, outline: false);
            if (_card.IsEquipment)
                DrawStatCrest(hpRect, new Color("67E8F9"), new Color("0891B2"), isAttack: false, _shownHp!.Value.ToString(), statFont, Colors.White, outline: true);
            else
                DrawStatCrest(hpRect, new Color("FB7185"), new Color("E11D48"), isAttack: false, _shownHp!.Value.ToString(), statFont, Colors.White, outline: true);
        }
    }

    private void DrawStatCrest(Rect2 r, Color topCol, Color botCol, bool isAttack, string numTxt, int fontSize, Color textCol, bool outline)
    {
        float rad = r.Size.Y * 0.46f;
        DrawRoundedBox(r.Grow(1.5f), rad + 1f, ToyUiKit.ComicInk);
        DrawVerticalGradientRoundedBox(r, rad, topCol, botCol);
        DrawRoundedStroke(new Rect2(r.Position.X + 1f, r.Position.Y + 1f, r.Size.X - 2f, r.Size.Y - 2f),
            rad - 1f, new Color(1f, 1f, 1f, 0.28f), 1.0f);

        Vector2 iconC = new(r.Position.X + r.Size.Y * 0.46f, r.GetCenter().Y);
        float ir = r.Size.Y * 0.22f;
        Color iconCol = isAttack ? new Color(0.07f, 0.09f, 0.13f, 0.85f) : new Color(1f, 1f, 1f, 0.92f);
        if (isAttack)
        {
            DrawColoredPolygon(new Vector2[]
            {
                iconC + new Vector2(+ir * 0.95f, -ir * 1.10f),
                iconC + new Vector2(+ir * 0.45f, -ir * 0.15f),
                iconC + new Vector2(-ir * 0.18f, +ir * 0.48f),
                iconC + new Vector2(-ir * 0.56f, +ir * 0.10f),
                iconC + new Vector2(+ir * 0.08f, -ir * 0.54f),
            }, iconCol);
            DrawLine(iconC + new Vector2(-ir * 0.72f, -ir * 0.12f), iconC + new Vector2(+ir * 0.08f, +ir * 0.68f), iconCol, 2.2f, antialiased: true);
            DrawLine(iconC + new Vector2(-ir * 0.36f, +ir * 0.28f), iconC + new Vector2(-ir * 0.88f, +ir * 0.80f), iconCol, 2.4f, antialiased: true);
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

        Vector2 numCenter = new(r.Position.X + r.Size.Y * 0.72f + (r.Size.X - r.Size.Y * 0.72f) * 0.5f - 1.5f, r.GetCenter().Y);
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
        canvas.DrawColoredPolygon(outer, ToyUiKit.ComicInk);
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
            canvas.DrawStringOutline(font, pos, text, HorizontalAlignment.Left, -1f, fontSize, 5, ToyUiKit.ComicInk);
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
