using System;
using AnimeCardsGame.App;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum ToyBtnVariant
{
    HazardLime,
    PopYellow,
    ElectricCyan,
    CoralDanger,
    DarkSlate,
    CreamNeutral,
}

/// <summary>
/// 全游戏统一的「二次元潮玩（Urban Pop Designer Toy）」2D 视觉组件库：
/// 提供深炭摄影棚底壳、暖米白盲盒内衬展台、珊瑚粉+酸柠黄斜纹机能侧柜、立体键帽按钮、
/// 3D 阶梯货架层板、爆炸折扣贴纸、倾斜橡胶印章、钥匙扣神器挂件、亚克力手办展示盒与补充包槽位。
/// 全部采用程序化矢量绘制，零外部 UI 贴图依赖，任意分辨率锐利无锯齿。
/// </summary>
public static partial class ToyUiKit
{
    // ======================== 核心潮玩色板令牌 ========================
    public static readonly Color ChassisCharcoal = new("161A24");
    public static readonly Color HeaderInk = new("0F131C");
    public static readonly Color StageCream = new("EFECE1");
    public static readonly Color StageCreamWarm = new("E5E1D3");
    public static readonly Color ShelfTop = new("DFDCD0");
    public static readonly Color ShelfLip = new("B5B1A3");
    public static readonly Color DockCoral = new("E84676");
    public static readonly Color DockCyan = new("00B8DC");
    public static readonly Color DockAmber = new("F59E0B");
    public static readonly Color DockInnerDark = new("1B202E");
    public static readonly Color DockCardDark = new("242B3D");
    public static readonly Color HazardLime = new("C8F01A");
    public static readonly Color PopYellow = new("FFD600");
    public static readonly Color ElectricCyan = new("00D8FF");
    public static readonly Color ComicInk = new("11131A");
    public static readonly Color TextOnCream = new("161922");
    public static readonly Color TextMutedOnCream = new("525866");
    public static readonly Color TextMutedOnDark = new("94A3B8");

    // ======================== 1. 全屏摄影棚暗壳背景 ========================

    public static Control CreateScreenChassis()
    {
        var root = new Control
        {
            Name = "ToyScreenChassis",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var bg = new ColorRect
        {
            Color = ChassisCharcoal,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(bg);

        var dots = new HalftoneBackdropControl
        {
            DotColor = new Color(1f, 1f, 1f, 0.045f),
            StripeColor = new Color(0.78f, 0.94f, 0.10f, 0.14f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        dots.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.AddChild(dots);
        return root;
    }

    // ======================== 2. 暖米白盲盒内衬展台 ========================

    public static StyleBoxFlat MakeCreamStageStyle(int radius = 16, int padX = 18, int padY = 14) => new()
    {
        BgColor = StageCream,
        BorderColor = ComicInk,
        BorderWidthLeft = 4,
        BorderWidthRight = 4,
        BorderWidthTop = 4,
        BorderWidthBottom = 6,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ShadowColor = new Color(0f, 0f, 0f, 0.42f),
        ShadowSize = 1,
        ShadowOffset = new Vector2(0f, 4f),
        ContentMarginLeft = padX,
        ContentMarginRight = padX,
        ContentMarginTop = padY,
        ContentMarginBottom = padY,
    };

    public static StyleBoxFlat MakeDarkBayStyle(Color bg, Color border, int radius = 14, int padX = 14, int padY = 12, int borderW = 3) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = borderW,
        BorderWidthRight = borderW,
        BorderWidthTop = borderW,
        BorderWidthBottom = borderW + 2,
        CornerRadiusTopLeft = radius,
        CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius,
        CornerRadiusBottomRight = radius,
        ContentMarginLeft = padX,
        ContentMarginRight = padX,
        ContentMarginTop = padY,
        ContentMarginBottom = padY,
    };

    /// <summary>创建带左上墨黑斜切铭牌（如「精选单卡货架 ///」）与两侧波普半调网点的暖米白主展柜。</summary>
    public static (PanelContainer Panel, VBoxContainer Body) CreateCreamStagePanel(
        string? ribbonTitle = null,
        int padX = 16,
        int padY = 12,
        bool showHalftone = true)
    {
        var panel = new PanelContainer();
        int topPad = string.IsNullOrEmpty(ribbonTitle) ? padY : Math.Max(8, padY - 4);
        var style = MakeCreamStageStyle(16, padX, padY);
        style.ContentMarginTop = topPad;
        panel.AddThemeStyleboxOverride("panel", style);

        if (showHalftone)
        {
            var ht = new StageEdgeHalftoneControl
            {
                DotColor = new Color(0.07f, 0.08f, 0.12f, 0.14f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            panel.AddChild(ht);
        }

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 10);
        panel.AddChild(body);

        if (!string.IsNullOrEmpty(ribbonTitle))
        {
            var ribbonRow = new HBoxContainer();
            ribbonRow.AddThemeConstantOverride("separation", 10);
            ribbonRow.AddChild(new SectionRibbonHeader(ribbonTitle!));
            body.AddChild(ribbonRow);
        }

        return (panel, body);
    }

    // ======================== 3. 珊瑚粉 + 酸柠黄斜纹机能侧柜 ========================

    /// <summary>创建潮玩机能侧柜（外包波普珊瑚粉/青色壳 + 顶部 16px 酸柠黄黑斜纹灯眉 //// + 深炭黑内舱）。</summary>
    public static (PanelContainer Outer, VBoxContainer InnerBody) CreateHazardDockPanel(
        Color? outerColor = null,
        string? headerTitle = null,
        int innerPadX = 12,
        int innerPadY = 12)
    {
        Color shellCol = outerColor ?? DockCoral;
        var outer = new PanelContainer();
        outer.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = shellCol,
            BorderColor = ComicInk,
            BorderWidthLeft = 4,
            BorderWidthRight = 4,
            BorderWidthTop = 4,
            BorderWidthBottom = 6,
            CornerRadiusTopLeft = 18,
            CornerRadiusTopRight = 18,
            CornerRadiusBottomLeft = 18,
            CornerRadiusBottomRight = 18,
            ShadowColor = new Color(0f, 0f, 0f, 0.45f),
            ShadowSize = 1,
            ShadowOffset = new Vector2(0f, 4f),
            ContentMarginLeft = 8,
            ContentMarginRight = 8,
            ContentMarginTop = 0,
            ContentMarginBottom = 8,
        });

        var shellV = new VBoxContainer();
        shellV.AddThemeConstantOverride("separation", 6);
        outer.AddChild(shellV);

        // 顶部酸柠黄 × 墨黑 45° 警示条纹带（支持内嵌左侧标题）
        shellV.AddChild(new HazardStripeBar(headerTitle, height: string.IsNullOrEmpty(headerTitle) ? 16f : 32f));

        var innerBay = new PanelContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        innerBay.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = DockInnerDark,
            BorderColor = ComicInk,
            BorderWidthLeft = 3,
            BorderWidthRight = 3,
            BorderWidthTop = 3,
            BorderWidthBottom = 3,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12,
            CornerRadiusBottomRight = 12,
            ContentMarginLeft = innerPadX,
            ContentMarginRight = innerPadX,
            ContentMarginTop = innerPadY,
            ContentMarginBottom = innerPadY,
        });
        shellV.AddChild(innerBay);

        var body = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        body.AddThemeConstantOverride("separation", 10);
        innerBay.AddChild(body);

        return (outer, body);
    }

    // ======================== 4. 立体潮玩键帽按钮与胶囊标签 ========================

    public static Button MakeKeycapButton(
        string text,
        ToyBtnVariant variant = ToyBtnVariant.PopYellow,
        float height = 48f,
        int fontSize = 20,
        Color? customBg = null,
        Color? customFg = null,
        Color? customBorder = null)
    {
        (Color bg, Color fg, Color bd) = variant switch
        {
            ToyBtnVariant.HazardLime => (HazardLime, ComicInk, ComicInk),
            ToyBtnVariant.PopYellow => (PopYellow, ComicInk, ComicInk),
            ToyBtnVariant.ElectricCyan => (ElectricCyan, ComicInk, ComicInk),
            ToyBtnVariant.CoralDanger => (new Color("EF4444"), Colors.White, ComicInk),
            ToyBtnVariant.DarkSlate => (new Color("242C3E"), Colors.White, new Color("475569")),
            ToyBtnVariant.CreamNeutral => (new Color("FAF8F2"), ComicInk, ComicInk),
            _ => (PopYellow, ComicInk, ComicInk),
        };
        if (customBg.HasValue) bg = customBg.Value;
        if (customFg.HasValue) fg = customFg.Value;
        if (customBorder.HasValue) bd = customBorder.Value;

        return MainMenu.MakePopActionBtn(text, bg, fg, bd, height: height, fontSize: fontSize);
    }

    public static Button MakeFilterPill(string text, bool active, float height = 38f, int fontSize = 17, Color? activeColor = null)
    {
        Color actCol = activeColor ?? ElectricCyan;
        Color bg = active ? actCol : new Color("22293A");
        Color fg = active ? ComicInk : new Color("E2E8F0");
        Color bd = active ? ComicInk : new Color("3B4762");

        var btn = new Button
        {
            Text = text,
            CustomMinimumSize = new Vector2(0f, height),
            FocusMode = Control.FocusModeEnum.None,
        };
        btn.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        btn.AddThemeFontSizeOverride("font_size", fontSize);
        btn.AddThemeColorOverride("font_color", fg);
        btn.AddThemeColorOverride("font_hover_color", fg);
        btn.AddThemeColorOverride("font_pressed_color", fg);

        var st = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = bd,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = active ? 4 : 3,
            CornerRadiusTopLeft = 10,
            CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10,
            CornerRadiusBottomRight = 10,
            ContentMarginLeft = 13,
            ContentMarginRight = 13,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        var hover = (StyleBoxFlat)st.Duplicate();
        hover.BgColor = bg.Lightened(0.08f);
        btn.AddThemeStyleboxOverride("normal", st);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", st);
        return btn;
    }

    public static LineEdit MakeSearchInput(string placeholder, Action<string> onChanged, float height = 40f, int fontSize = 17)
    {
        var input = new LineEdit
        {
            PlaceholderText = placeholder,
            CustomMinimumSize = new Vector2(220f, height),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClearButtonEnabled = true,
        };
        input.AddThemeFontSizeOverride("font_size", fontSize);
        input.AddThemeColorOverride("font_color", Colors.White);
        input.AddThemeColorOverride("font_placeholder_color", new Color("94A3B8"));
        input.AddThemeColorOverride("caret_color", ElectricCyan);

        var normal = new StyleBoxFlat
        {
            BgColor = new Color("1D2333"),
            BorderColor = new Color("475569"),
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 3,
            CornerRadiusTopLeft = 12,
            CornerRadiusTopRight = 12,
            CornerRadiusBottomLeft = 12,
            CornerRadiusBottomRight = 12,
            ContentMarginLeft = 14,
            ContentMarginRight = 12,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        };
        var focus = (StyleBoxFlat)normal.Duplicate();
        focus.BorderColor = ElectricCyan;
        input.AddThemeStyleboxOverride("normal", normal);
        input.AddThemeStyleboxOverride("focus", focus);
        input.TextChanged += txt => onChanged(txt?.Trim() ?? "");
        return input;
    }

    public static Label MakeTitleLabel(string text, int fontSize, Color color, HorizontalAlignment align = HorizontalAlignment.Left, bool outline = false)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
        };
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", color);
        if (outline)
        {
            l.AddThemeColorOverride("font_outline_color", ComicInk);
            l.AddThemeConstantOverride("outline_size", 6);
        }
        return l;
    }

    public static Label MakeBodyLabel(string text, int fontSize, Color color, HorizontalAlignment align = HorizontalAlignment.Left, bool wrap = false)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        };
        if (wrap) l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    public static Label MakePillBadge(string text, Color bg, Color fg, Color? border = null, int fontSize = 16)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", fontSize);
        l.AddThemeColorOverride("font_color", fg);
        l.AddThemeStyleboxOverride("normal", new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border ?? ComicInk,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 3,
            CornerRadiusTopLeft = 14,
            CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14,
            CornerRadiusBottomRight = 14,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 4,
            ContentMarginBottom = 4,
        });
        return l;
    }

    // ======================== 5. 钥匙扣神器挂件 & 亚克力手办展示盒 ========================

    /// <summary>顶栏/局内共用的潮玩钥匙扣金属环神器挂件。</summary>
    public static Button CreateRelicKeychainChip(string name, string iconPath, string? tooltip = null)
    {
        var chip = new RelicKeychainButton(name, iconPath)
        {
            TooltipText = tooltip ?? "",
            FocusMode = Control.FocusModeEnum.None,
        };
        return chip;
    }

    /// <summary>潮玩手办透明亚克力发光线框展示盒（用于牌店秘宝货架与偶数关神器发现）。</summary>
    public static PanelContainer CreateRelicDisplayBox(
        string name,
        string description,
        string iconPath,
        string actionText,
        bool canAct,
        bool isCompletedOrSold,
        Action onAction,
        float minWidth = 228f,
        float boxHeight = 92f)
    {
        var card = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(minWidth, 0f),
        };
        card.AddThemeStyleboxOverride("panel", MakeDarkBayStyle(
            new Color("161B28"),
            isCompletedOrSold ? new Color("3B4762") : ComicInk,
            radius: 14, padX: 10, padY: 10, borderW: 3));

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 6);
        card.AddChild(col);

        // 上半：3D 透视发光青色亚克力展示盒 + 神器图标
        var displayCase = new AcrylicShowcaseBox2D(iconPath, dimmed: isCompletedOrSold)
        {
            CustomMinimumSize = new Vector2(0f, boxHeight),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        col.AddChild(displayCase);

        // 中部：神器标题 + 描述
        col.AddChild(MakeTitleLabel(name, 19, isCompletedOrSold ? new Color("94A3B8") : Colors.White, HorizontalAlignment.Center));
        var descLbl = MakeBodyLabel(description, 14, new Color("CBD5E1"), HorizontalAlignment.Center, wrap: true);
        descLbl.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        descLbl.CustomMinimumSize = new Vector2(0f, 40f);
        col.AddChild(descLbl);

        // 底部：购买或装备按钮
        var btn = MakeKeycapButton(
            actionText,
            isCompletedOrSold ? ToyBtnVariant.DarkSlate : (canAct ? ToyBtnVariant.HazardLime : ToyBtnVariant.DarkSlate),
            height: 40f,
            fontSize: 17,
            customFg: isCompletedOrSold || !canAct ? new Color("94A3B8") : ComicInk);
        btn.Disabled = isCompletedOrSold;
        btn.Pressed += onAction;
        col.AddChild(btn);

        return card;
    }

    // ======================== 6. 补充包潮玩货架卡槽 ========================

    public static Control CreateBoosterPackSlot(
        string packName,
        string subText,
        Texture2D? coverTex,
        Color accent,
        string? discountStickerText,
        string actionText,
        bool canAfford,
        bool isSold,
        Action onInspectPool,
        Action? onBuy = null,
        float minWidth = 240f,
        float minHeight = 196f)
    {
        var wrap = new Control
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(minWidth, minHeight),
        };

        var panel = new PanelContainer();
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        panel.AddThemeStyleboxOverride("panel", MakeDarkBayStyle(
            new Color("1C2232"),
            isSold ? new Color("3B4762") : ComicInk,
            radius: 14, padX: 10, padY: 10, borderW: 3));
        wrap.AddChild(panel);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 10);
        panel.AddChild(row);

        // 左侧铝箔补充包立绘（按卡包自然宽高比自适应，点击可直接预览卡池）
        float packH = Math.Max(110f, minHeight - 24f);
        float packW = Mathf.Clamp(packH * 0.68f, 92f, 148f);
        var coverBtn = new TextureButton
        {
            TextureNormal = coverTex,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            CustomMinimumSize = new Vector2(packW, packH),
            TooltipText = "点击预览补充包收录卡池",
            Modulate = isSold ? new Color(0.45f, 0.48f, 0.55f, 0.72f) : Colors.White,
        };
        coverBtn.Pressed += onInspectPool;
        row.AddChild(coverBtn);

        var infoCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        infoCol.AddThemeConstantOverride("separation", 5);
        row.AddChild(infoCol);

        infoCol.AddChild(MakeTitleLabel(packName, 18, Colors.White).WithLabelWrap());
        infoCol.AddChild(MakeBodyLabel(subText, 14, TextMutedOnDark));

        var poolBtn = MakeFilterPill("🔍 卡池", active: false, height: 30f, fontSize: 14);
        poolBtn.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        poolBtn.Pressed += onInspectPool;
        infoCol.AddChild(poolBtn);

        infoCol.AddChild(new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill });

        if (onBuy != null)
        {
            var buyBtn = MakeKeycapButton(
                actionText,
                ToyBtnVariant.ElectricCyan,
                height: 40f,
                fontSize: 17,
                customBg: isSold ? new Color("252C3D") : (canAfford ? accent : new Color("252C3D")),
                customFg: isSold || !canAfford ? new Color("64748B") : ComicInk);
            buyBtn.Disabled = isSold;
            buyBtn.Pressed += onBuy;
            infoCol.AddChild(buyBtn);
        }

        // 锯齿爆炸折扣贴纸（贴于左侧卡包左上角，绝不遮挡右侧包名标题）
        if (!string.IsNullOrEmpty(discountStickerText) && !isSold)
        {
            var sticker = new StarburstStickerControl(discountStickerText!)
            {
                Position = new Vector2(6f, 6f),
                Size = new Vector2(62f, 62f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            wrap.AddChild(sticker);
        }

        // 售罄倾斜橡胶印章
        if (isSold)
        {
            var stamp = new AngledRubberStampControl("已售罄")
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            stamp.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            wrap.AddChild(stamp);
        }

        return wrap;
    }

    private static Label WithLabelWrap(this Label l)
    {
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        l.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        return l;
    }

    // ======================== 7. 统一潮玩二级弹窗外壳 ========================

    public static (PanelContainer Outer, VBoxContainer Body, Button CloseBtn) CreateModalWindow(
        Control backdropHost,
        string title,
        Vector2 halfSize,
        Color? shellAccent = null,
        bool creamBody = false,
        Action? onClose = null)
    {
        var outer = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f,
            AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -halfSize.X, OffsetRight = +halfSize.X,
            OffsetTop = -halfSize.Y, OffsetBottom = +halfSize.Y,
        };
        Color shellCol = shellAccent ?? DockCoral;
        outer.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = shellCol,
            BorderColor = ComicInk,
            BorderWidthLeft = 4, BorderWidthRight = 4, BorderWidthTop = 4, BorderWidthBottom = 6,
            CornerRadiusTopLeft = 20, CornerRadiusTopRight = 20, CornerRadiusBottomLeft = 20, CornerRadiusBottomRight = 20,
            ShadowColor = new Color(0f, 0f, 0f, 0.55f),
            ShadowSize = 2,
            ShadowOffset = new Vector2(0f, 6f),
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 0, ContentMarginBottom = 10,
        });
        backdropHost.AddChild(outer);

        var outerV = new VBoxContainer();
        outerV.AddThemeConstantOverride("separation", 8);
        outer.AddChild(outerV);

        // 顶部警示条纹 + 标题栏
        outerV.AddChild(new HazardStripeBar(null, height: 14f));

        var headBar = new HBoxContainer();
        headBar.AddThemeConstantOverride("separation", 12);
        outerV.AddChild(headBar);

        var titleChip = MakeTitleLabel($"  {title}", 26, Colors.White, outline: true);
        titleChip.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        headBar.AddChild(titleChip);

        var closeBtn = MakeKeycapButton("✕ 关闭", ToyBtnVariant.PopYellow, height: 42f, fontSize: 19);
        if (onClose != null) closeBtn.Pressed += onClose;
        headBar.AddChild(closeBtn);

        var inner = new PanelContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        inner.AddThemeStyleboxOverride("panel", creamBody
            ? MakeCreamStageStyle(14, 16, 14)
            : MakeDarkBayStyle(DockInnerDark, ComicInk, radius: 14, padX: 16, padY: 14, borderW: 3));
        outerV.AddChild(inner);

        var body = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        body.AddThemeConstantOverride("separation", 12);
        inner.AddChild(body);

        return (outer, body, closeBtn);
    }

    // ======================== 程序化矢量装饰自定义控件 ========================

    /// <summary>45° 酸柠黄 × 墨黑平行四边形警示斜纹灯眉。</summary>
    public sealed partial class HazardStripeBar : Control
    {
        private readonly string? _title;

        public HazardStripeBar(string? title = null, float height = 18f)
        {
            _title = title;
            CustomMinimumSize = new Vector2(0f, height);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            ClipContents = true;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 4f || sz.Y < 4f) sz = CustomMinimumSize;
            DrawRect(new Rect2(Vector2.Zero, sz), ComicInk, filled: true);

            const float stripeW = 16f;
            float slant = sz.Y * 0.75f;
            for (float x = -slant - stripeW; x < sz.X + slant + stripeW; x += stripeW * 2f)
            {
                DrawColoredPolygon(new Vector2[]
                {
                    new(x, sz.Y),
                    new(x + slant, 0f),
                    new(x + slant + stripeW, 0f),
                    new(x + stripeW, sz.Y),
                }, HazardLime);
            }

            DrawLine(new Vector2(0f, sz.Y - 1.5f), new Vector2(sz.X, sz.Y - 1.5f), ComicInk, 3f);

            if (!string.IsNullOrEmpty(_title))
            {
                var font = AcrylicActors.HeavyFont;
                Vector2 ts = font.GetStringSize(_title, HorizontalAlignment.Left, -1f, 20);
                float plateW = ts.X + 34f;
                DrawColoredPolygon(new Vector2[]
                {
                    new(0f, 0f),
                    new(plateW + 14f, 0f),
                    new(plateW, sz.Y),
                    new(0f, sz.Y),
                }, ComicInk);
                float ascent = font.GetAscent(20);
                float descent = font.GetDescent(20);
                DrawString(font, new Vector2(14f, sz.Y * 0.5f + (ascent - descent) * 0.5f - 1f),
                    _title, HorizontalAlignment.Left, -1f, 20, Colors.White);
            }
        }
    }

    /// <summary>墨黑斜切分区标题铭牌 + 右侧三道白色速度斜杠（如「精选单卡货架 ///」）。</summary>
    public sealed partial class SectionRibbonHeader : Control
    {
        private readonly string _title;

        public SectionRibbonHeader(string title)
        {
            _title = title;
            var font = AcrylicActors.HeavyFont;
            Vector2 ts = font.GetStringSize(title, HorizontalAlignment.Left, -1f, 19);
            CustomMinimumSize = new Vector2(ts.X + 76f, 32f);
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 10f) sz = CustomMinimumSize;
            float h = sz.Y;
            float bodyW = sz.X - 36f;

            // 主斜切黑标
            DrawColoredPolygon(new Vector2[]
            {
                new(0f, 0f),
                new(bodyW, 0f),
                new(bodyW - 12f, h),
                new(0f, h),
            }, ComicInk);

            // 右侧三道潮玩斜切条 ///
            for (int i = 0; i < 3; i++)
            {
                float sx = bodyW + 6f + i * 10f;
                DrawColoredPolygon(new Vector2[]
                {
                    new(sx, 0f),
                    new(sx + 5.5f, 0f),
                    new(sx - 6.5f, h),
                    new(sx - 12f, h),
                }, ComicInk);
            }

            var font = AcrylicActors.HeavyFont;
            float ascent = font.GetAscent(19);
            float descent = font.GetDescent(19);
            DrawString(font, new Vector2(14f, h * 0.5f + (ascent - descent) * 0.5f - 1f),
                _title, HorizontalAlignment.Left, -1f, 19, Colors.White);
        }
    }

    /// <summary>牌店单卡下方的 3D 阶梯斜面展示层板（左侧嵌黄黑警示条贴纸）。</summary>
    public sealed partial class ShelfLedge3DBar : Control
    {
        public ShelfLedge3DBar(float height = 22f)
        {
            CustomMinimumSize = new Vector2(0f, height);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 40f) return;
            float topH = sz.Y * 0.42f;
            float inset = 18f;

            // 顶斜面
            Vector2[] topPoly =
            {
                new(inset, 0f),
                new(sz.X - inset, 0f),
                new(sz.X, topH),
                new(0f, topH),
            };
            DrawColoredPolygon(topPoly, ShelfTop);

            // 前立面
            Rect2 frontRect = new(0f, topH, sz.X, sz.Y - topH);
            DrawRect(frontRect, ShelfLip, filled: true);

            // 左端酸柠黄黑斜纹贴标
            float stickerW = Math.Min(128f, sz.X * 0.16f);
            Rect2 stRect = new(8f, topH + 1f, stickerW, sz.Y - topH - 2f);
            DrawRect(stRect, ComicInk, filled: true);
            for (float x = stRect.Position.X; x < stRect.End.X - 6f; x += 18f)
            {
                DrawColoredPolygon(new Vector2[]
                {
                    new(x, stRect.End.Y),
                    new(x + 7f, stRect.Position.Y),
                    new(x + 15f, stRect.Position.Y),
                    new(x + 8f, stRect.End.Y),
                }, HazardLime);
            }

            // 漫画粗墨线勾边
            DrawPolyline(new Vector2[]
            {
                new(inset, 0f), new(sz.X - inset, 0f), new(sz.X, topH),
                new(sz.X, sz.Y), new(0f, sz.Y), new(0f, topH), new(inset, 0f),
            }, ComicInk, 2.6f, antialiased: true);
            DrawLine(new Vector2(0f, topH), new Vector2(sz.X, topH), ComicInk, 2.2f);
        }
    }

    /// <summary>12 尖角波普爆炸折扣贴纸（如「限时 5折」）。</summary>
    public sealed partial class StarburstStickerControl : Control
    {
        private readonly string _text;
        public StarburstStickerControl(string text) => _text = text;

        public override void _Draw()
        {
            var c = Size * 0.5f;
            float rOuter = Mathf.Min(Size.X, Size.Y) * 0.48f;
            float rInner = rOuter * 0.74f;
            const int spikes = 12;
            var outerPts = new Vector2[spikes * 2];
            var innerPts = new Vector2[spikes * 2];
            for (int i = 0; i < spikes * 2; i++)
            {
                float a = i * Mathf.Pi / spikes - 0.18f;
                float r = (i % 2 == 0) ? rOuter : rInner;
                Vector2 dir = new(Mathf.Cos(a), Mathf.Sin(a));
                outerPts[i] = c + dir * (r + 2.5f);
                innerPts[i] = c + dir * r;
            }
            DrawColoredPolygon(outerPts, ComicInk);
            DrawColoredPolygon(innerPts, new Color("EF233C"));

            var font = AcrylicActors.HeavyFont;
            string[] parts = _text.Length >= 4 && _text.StartsWith("限时")
                ? new[] { "限时", _text[2..].Trim() }
                : new[] { _text };
            if (parts.Length == 2)
            {
                DrawCenteredLine(font, parts[0], c + new Vector2(0f, -7f), 13, Colors.White);
                DrawCenteredLine(font, parts[1], c + new Vector2(0f, +9f), 15, PopYellow);
            }
            else
            {
                DrawCenteredLine(font, parts[0], c, 15, PopYellow);
            }
        }

        private void DrawCenteredLine(Font font, string s, Vector2 center, int fs, Color col)
        {
            Vector2 ts = font.GetStringSize(s, HorizontalAlignment.Left, -1f, fs);
            float asc = font.GetAscent(fs), desc = font.GetDescent(fs);
            Vector2 p = new(center.X - ts.X * 0.5f, center.Y + (asc - desc) * 0.5f - 1f);
            DrawStringOutline(font, p, s, HorizontalAlignment.Left, -1f, fs, 4, ComicInk);
            DrawString(font, p, s, HorizontalAlignment.Left, -1f, fs, col);
        }
    }

    /// <summary>-15° 倾斜红色橡胶印章（如「已售罄」）。</summary>
    public sealed partial class AngledRubberStampControl : Control
    {
        private readonly string _text;
        public AngledRubberStampControl(string text) => _text = text;

        public override void _Draw()
        {
            var c = Size * 0.5f;
            DrawSetTransform(c, Mathf.DegToRad(-15f), Vector2.One);
            Rect2 box = new(-68f, -21f, 136f, 42f);
            DrawRect(box.Grow(3f), new Color(0.06f, 0.07f, 0.11f, 0.92f), filled: true);
            DrawRect(box, new Color(0.86f, 0.14f, 0.24f, 0.94f), filled: false, width: 3.5f);
            DrawRect(box.Grow(-4f), new Color(0.86f, 0.14f, 0.24f, 0.22f), filled: true);

            var font = AcrylicActors.HeavyFont;
            Vector2 ts = font.GetStringSize(_text, HorizontalAlignment.Left, -1f, 22);
            float asc = font.GetAscent(22), desc = font.GetDescent(22);
            DrawStringOutline(font, new Vector2(-ts.X * 0.5f, (asc - desc) * 0.5f - 1f), _text, HorizontalAlignment.Left, -1f, 22, 5, ComicInk);
            DrawString(font, new Vector2(-ts.X * 0.5f, (asc - desc) * 0.5f - 1f), _text, HorizontalAlignment.Left, -1f, 22, new Color("FF4D6D"));
            DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
        }
    }

    /// <summary>3D 透视青色发光亚克力手办展示盒。</summary>
    private sealed partial class AcrylicShowcaseBox2D : Control
    {
        private readonly Texture2D? _icon;
        private readonly bool _dimmed;

        public AcrylicShowcaseBox2D(string iconPath, bool dimmed)
        {
            _icon = AcrylicActors.LoadCardArt(iconPath);
            _dimmed = dimmed;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 20f || sz.Y < 20f) return;

            Color cyan = _dimmed ? new Color("475569") : new Color("22D3EE");
            Color bgTop = _dimmed ? new Color("161E2C") : new Color("0E3A4C");
            Color bgBot = _dimmed ? new Color("0F141F") : new Color("092230");

            Rect2 outer = new(2f, 2f, sz.X - 4f, sz.Y - 4f);
            DrawColoredPolygon(new Vector2[]
            {
                outer.Position, new(outer.End.X, outer.Position.Y), outer.End, new(outer.Position.X, outer.End.Y)
            }, bgBot);

            float insetX = Mathf.Min(22f, sz.X * 0.11f);
            float insetY = Mathf.Min(15f, sz.Y * 0.17f);
            Rect2 inner = new(outer.Position.X + insetX, outer.Position.Y + insetY,
                outer.Size.X - insetX * 2f, outer.Size.Y - insetY * 2f);

            // 背板微亮青光
            DrawRect(inner, bgTop, filled: true);

            // 透视八条棱线与内外框（还原参考图1的立体亚克力盒质感！）
            Color wire = cyan with { A = _dimmed ? 0.45f : 0.85f };
            DrawRect(outer, wire, filled: false, width: 2.0f);
            DrawRect(inner, cyan with { A = _dimmed ? 0.30f : 0.55f }, filled: false, width: 1.4f);
            DrawLine(outer.Position, inner.Position, wire, 1.5f, antialiased: true);
            DrawLine(new Vector2(outer.End.X, outer.Position.Y), new Vector2(inner.End.X, inner.Position.Y), wire, 1.5f, antialiased: true);
            DrawLine(new Vector2(outer.Position.X, outer.End.Y), new Vector2(inner.Position.X, inner.End.Y), wire, 1.5f, antialiased: true);
            DrawLine(outer.End, inner.End, wire, 1.5f, antialiased: true);

            // 神器图标居中陈列
            Vector2 center = sz * 0.5f;
            if (_icon != null)
            {
                float iconSide = Mathf.Min(sz.Y * 0.74f, sz.X * 0.45f);
                Rect2 dst = new(center.X - iconSide * 0.5f, center.Y - iconSide * 0.5f, iconSide, iconSide);
                DrawTextureRect(_icon, dst, tile: false, modulate: _dimmed ? new Color(0.55f, 0.58f, 0.65f, 0.8f) : Colors.White);
            }
            else
            {
                var font = AcrylicActors.HeavyFont;
                Vector2 ts = font.GetStringSize("✦", HorizontalAlignment.Left, -1f, 36);
                DrawString(font, new Vector2(center.X - ts.X * 0.5f, center.Y + 12f), "✦", HorizontalAlignment.Left, -1f, 36, PopYellow);
            }
        }
    }

    /// <summary>顶栏金属锁扣钥匙扣挂件式神器按钮。</summary>
    private sealed partial class RelicKeychainButton : Button
    {
        private readonly string _relicName;
        private readonly Texture2D? _icon;

        public RelicKeychainButton(string relicName, string iconPath)
        {
            _relicName = relicName;
            _icon = AcrylicActors.LoadCardArt(iconPath);
            Flat = true;
            var font = AcrylicActors.HeavyFont;
            Vector2 ts = font.GetStringSize(relicName, HorizontalAlignment.Left, -1f, 15);
            CustomMinimumSize = new Vector2(ts.X + (_icon != null ? 54f : 38f), 36f);
        }

        public override void _Draw()
        {
            var sz = Size;
            bool hovered = IsHovered();

            // 左侧金属钥匙扣圆环与挂链
            Vector2 ringC = new(10f, sz.Y * 0.5f);
            DrawArc(ringC, 6.5f, 0f, Mathf.Tau, 18, ComicInk, 4.0f, antialiased: true);
            DrawArc(ringC, 6.5f, 0f, Mathf.Tau, 18, new Color("CBD5E1"), 2.0f, antialiased: true);

            // 右侧珐琅铭牌胶囊
            Rect2 pill = new(14f, 3f, sz.X - 16f, sz.Y - 6f);
            float rad = pill.Size.Y * 0.48f;
            DrawStyleBox(new StyleBoxFlat
            {
                BgColor = hovered ? new Color("3A2449") : new Color("261B38"),
                BorderColor = hovered ? ElectricCyan : PopYellow,
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 3,
                CornerRadiusTopLeft = (int)rad, CornerRadiusTopRight = (int)rad,
                CornerRadiusBottomLeft = (int)rad, CornerRadiusBottomRight = (int)rad,
            }, pill);

            float textX = pill.Position.X + 11f;
            if (_icon != null)
            {
                Rect2 ir = new(pill.Position.X + 8f, pill.GetCenter().Y - 9f, 18f, 18f);
                DrawTextureRect(_icon, ir, tile: false);
                textX = ir.End.X + 6f;
            }

            var font = AcrylicActors.HeavyFont;
            float asc = font.GetAscent(15), desc = font.GetDescent(15);
            DrawString(font, new Vector2(textX, pill.GetCenter().Y + (asc - desc) * 0.5f - 1f),
                _relicName, HorizontalAlignment.Left, -1f, 15, PopYellow);
        }
    }

    private sealed partial class HalftoneBackdropControl : Control
    {
        public Color DotColor { get; init; }
        public Color StripeColor { get; init; }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 40f || sz.Y < 40f) return;

            // 左下与右下潮玩荧光装饰斜角纹
            for (int i = 0; i < 4; i++)
            {
                float off = i * 22f;
                DrawColoredPolygon(new Vector2[]
                {
                    new(off, sz.Y),
                    new(off + 12f, sz.Y),
                    new(off + 46f, sz.Y - 56f),
                    new(off + 34f, sz.Y - 56f),
                }, StripeColor);

                float rx = sz.X - 110f + off;
                DrawColoredPolygon(new Vector2[]
                {
                    new(rx, sz.Y),
                    new(rx + 12f, sz.Y),
                    new(rx + 46f, sz.Y - 42f),
                    new(rx + 34f, sz.Y - 42f),
                }, StripeColor);
            }

            // 四角渐隐波普圆点阵
            const float step = 22f;
            for (int gx = 0; gx < 9; gx++)
            {
                for (int gy = 0; gy < 7; gy++)
                {
                    float fade = 1f - (gx * 0.11f + gy * 0.13f);
                    if (fade <= 0.08f) continue;
                    float r = 1.6f + fade * 2.8f;
                    DrawCircle(new Vector2(22f + gx * step, 82f + gy * step), r, DotColor);
                    DrawCircle(new Vector2(sz.X - 22f - gx * step, sz.Y - 22f - gy * step), r, DotColor);
                }
            }
        }
    }

    private sealed partial class StageEdgeHalftoneControl : Control
    {
        public Color DotColor { get; init; }

        public override void _Ready()
        {
            SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        public override void _Draw()
        {
            var sz = Size;
            if (sz.X < 80f || sz.Y < 80f) return;

            // 还原参考图1：暖米白展柜左右边缘的中部半调波普圆点簇
            float cy = sz.Y * 0.52f;
            const float step = 12f;
            for (int ix = 0; ix < 5; ix++)
            {
                for (int iy = -5; iy <= 5; iy++)
                {
                    float dist = Mathf.Sqrt(ix * ix * 1.3f + iy * iy * 0.65f);
                    if (dist > 5.2f) continue;
                    float r = Mathf.Clamp((5.4f - dist) * 0.68f, 1.0f, 3.4f);
                    float yOff = (ix % 2 == 1) ? step * 0.5f : 0f;
                    DrawCircle(new Vector2(10f + ix * step, cy + iy * step + yOff), r, DotColor);
                    DrawCircle(new Vector2(sz.X - 10f - ix * step, cy + iy * step + yOff), r, DotColor);
                }
            }
        }
    }
}
