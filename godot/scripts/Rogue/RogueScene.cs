using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using AnimeCardsGame.Battle;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Rogue;

/// <summary>
/// 单人肉鸽闯关主场景（8 关随机选敌 + 3D 撕补充包 + 4 套共享收藏卡组构筑 + Tag Force 6 决斗点结算 + 奇偶发现奖励 + 关间牌店 + 元进度结算）。
/// 严格遵循 08_美术与UI规范：深墨高对比波普展台 + 1:1 正方形精致卡片 + PC/Android 双端大触控与长按检视。
/// </summary>
public partial class RogueScene : Control
{
    private Control _topBar = null!;
    private Label _topHeroLbl = null!;
    private Label _topFloorLbl = null!;
    private Label _topAscensionLbl = null!;
    private Label _topDpLbl = null!;
    private HBoxContainer _topRelicRow = null!;
    private Button _topDeckBtn = null!;
    private Button _topBackBtn = null!;
    private Label _toastLbl = null!;
    private float _toastTimer;

    private Control _contentHost = null!;
    private Control _deckOverlay = null!;
    private Control _packPoolOverlay = null!;
    private CardInspectOverlay _inspectOverlay = null!;

    // 3D 开包舞台引用
    private SubViewportContainer? _packViewportWrap;
    private BoosterPack3D? _activePack3D;
    private Control? _packCardsRevealHost;
    private Button? _packActionBtn;
    private Label? _packTitleLbl;
    private Label? _packSubLbl;
    private bool _packDragActive;

    private Vector2 _packDragStart;

    // 肉鸽 4 卡组编辑器内部状态
    private int _editDeckIdx;
    private bool _editExtraTab;
    private string _editFilter = "All";
    private string _editSearch = "";
    private VBoxContainer? _editDeckListBox;
    private GridContainer? _editPoolGrid;
    private ScrollContainer? _editPoolScroll;
    private ScrollContainer? _editDeckScroll;
    private Label? _editDeckStatusLbl;
    private HBoxContainer? _editSlotTabsRow;
    private ManaCurveChart2D? _editManaCurve;

    // 截图自检挂钩
    private string? _capturePath;
    private int _captureFrames = -1;


    private RogueRunController Ctrl => GameApp.Rogue;
    private RogueCatalog Cat => GameApp.RogueCatalog;
    private RunState? Run => GameApp.ActiveRogueRun;

    public override void _Ready()
    {
        BuildShellUi();

        string? envCap = System.Environment.GetEnvironmentVariable("ROGUE_CAPTURE");
        string capMode = System.Environment.GetEnvironmentVariable("ROGUE_CAPTURE_MODE") ?? "";
        if (!string.IsNullOrEmpty(capMode))
        {
            SetupCaptureMode(capMode);
        }
        else if (GameApp.ActiveRogueRun != null)
        {
            RenderCurrentPhase();
        }
        else
        {
            RenderHeroSelection();
        }

        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            _captureFrames = 12;
        }

    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
        {
            if (_inspectOverlay.IsOpen) { _inspectOverlay.HideOverlay(); return; }
            if (_packPoolOverlay.Visible) { _packPoolOverlay.Visible = false; return; }
            if (_deckOverlay.Visible) { CloseRogueDeckOverlay(); return; }
            if (_choosingAscension) { RenderHeroSelection(); return; }
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        }
    }

    public override void _Process(double delta)
    {
        if (_toastTimer > 0f)
        {
            _toastTimer -= (float)delta;
            if (_toastTimer <= 0f) _toastLbl.Visible = false;
        }

        if (_captureFrames > 0 && --_captureFrames == 0 && !string.IsNullOrEmpty(_capturePath))
        {
            var img = GetViewport().GetTexture().GetImage();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_capturePath)!);
            img.SavePng(_capturePath);
            GetTree().Quit(0);
        }
    }

    private void ShowToast(string msg, bool isError = false)
    {
        _toastLbl.Text = msg;
        _toastLbl.AddThemeColorOverride("font_color", isError ? new Color("FDA4AF") : StudioMaterials.PopYellow);
        _toastLbl.Visible = true;
        _toastTimer = 3.0f;
    }

    private void BuildShellUi()
    {
        // 深邃波普展馆背景
        AddChild(new ColorRect { Color = new Color("0E1320"), AnchorRight = 1f, AnchorBottom = 1f });

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var rootVBox = new VBoxContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            OffsetLeft = 22f + safeX, OffsetTop = 14f, OffsetRight = -(22f + safeX), OffsetBottom = -14f,
        };
        rootVBox.AddThemeConstantOverride("separation", 12);
        AddChild(rootVBox);

        // 顶部状态栏
        var topPanel = new PanelContainer { CustomMinimumSize = new Vector2(0f, 64f) };
        topPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(StudioMaterials.InkBlack, new Color("2B3754"), 16, 18, 8));
        rootVBox.AddChild(topPanel);
        _topBar = topPanel;

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 14);
        topPanel.AddChild(topRow);

        _topHeroLbl = MakeHeavyLabel("单人冒险", 24, StudioMaterials.PopYellow);
        topRow.AddChild(_topHeroLbl);

        _topFloorLbl = MakeBadgeLabel("8 关闯关", new Color("1E293B"), StudioMaterials.TeamACyan);
        topRow.AddChild(_topFloorLbl);

        _topAscensionLbl = MakeBadgeLabel("进阶 0", new Color("1E293B"), StudioMaterials.TeamACyan);
        topRow.AddChild(_topAscensionLbl);

        _topDpLbl = MakeBadgeLabel("◆ 0 DP", new Color("2B2108"), StudioMaterials.PopYellow);
        topRow.AddChild(_topDpLbl);

        var relicScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
        };
        topRow.AddChild(relicScroll);
        _topRelicRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
        _topRelicRow.AddThemeConstantOverride("separation", 8);
        relicScroll.AddChild(_topRelicRow);

        _topDeckBtn = MainMenu.MakePopActionBtn("📚 构筑", StudioMaterials.TeamACyan, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 19);
        _topDeckBtn.Pressed += OpenRogueDeckOverlay;
        topRow.AddChild(_topDeckBtn);

        _topBackBtn = MainMenu.MakePopActionBtn("← 主菜单", new Color("1E293B"), Colors.White, new Color("475569"), height: 46f, fontSize: 19);
        _topBackBtn.Pressed += () =>
        {
            if (_choosingAscension)
            {
                RenderHeroSelection();
                return;
            }
            GameApp.SaveRogueRun();
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        topRow.AddChild(_topBackBtn);

        // 主内容区
        _contentHost = new Control { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rootVBox.AddChild(_contentHost);

        // 浮动提示条
        _toastLbl = new Label
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -360f, OffsetRight = 360f, OffsetTop = -56f, OffsetBottom = -16f,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visible = false,
        };
        _toastLbl.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _toastLbl.AddThemeFontSizeOverride("font_size", 22);
        AddChild(_toastLbl);

        // 4 卡组构筑二级浮层
        _deckOverlay = new ColorRect { Color = new Color(0.03f, 0.05f, 0.09f, 0.94f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        AddChild(_deckOverlay);

        // 补充包卡池列表预览浮层
        _packPoolOverlay = new ColorRect { Color = new Color(0.03f, 0.05f, 0.09f, 0.90f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        AddChild(_packPoolOverlay);

        // 全局卡牌放大检视与关键词分框遮罩
        _inspectOverlay = new CardInspectOverlay();
        AddChild(_inspectOverlay);
    }

    private void RefreshTopBar(bool forceHeroSelect = false)
    {
        var run = forceHeroSelect ? null : Run;
        _topBackBtn.Text = _choosingAscension ? "← 英雄选择" : "← 主菜单";
        foreach (var ch in _topRelicRow.GetChildren()) ch.QueueFree();

        if (run == null)
        {
            _topHeroLbl.Text = "英雄选择";
            _topFloorLbl.Visible = false;
            _topAscensionLbl.Visible = false;
            _topDpLbl.Visible = false;
            _topDeckBtn.Visible = false;
            return;
        }

        var hero = GameApp.Db.GetHero(run.HeroId);

        _topHeroLbl.Text = run.HeroHealthBonus > 0 ? $"{hero.Name}（生命上限 +{run.HeroHealthBonus}）" : hero.Name;
        _topFloorLbl.Visible = true;
        _topFloorLbl.Text = $"第 {run.CurrentFloor}/8 关";
        _topAscensionLbl.Visible = true;
        _topAscensionLbl.Text = $"进阶 {run.Ascension}";
        _topDpLbl.Visible = true;
        _topDpLbl.Text = $"◆ {run.DuelPoints} DP";
        _topDeckBtn.Visible = run.Phase is RunPhase.ChooseEnemy or RunPhase.Shop;

        foreach (var rid in run.OwnedRelicIds)
        {
            var rel = Cat.TryGetRelic(rid);
            if (rel == null) continue;
            var chip = new Button
            {
                Text = rel.Name,
                TooltipText = $"{rel.Name}\n{rel.Description}",
                FocusMode = FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0f, 38f),
                ExpandIcon = true,
            };
            var relIcon = AcrylicActors.LoadCardArt(rel.Icon);
            if (relIcon != null)
            {
                chip.Icon = relIcon;
                chip.AddThemeConstantOverride("icon_max_width", 22);
            }
            else
            {
                chip.Text = $"✦ {rel.Name}";
            }
            chip.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
            chip.AddThemeFontSizeOverride("font_size", 16);
            chip.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
            chip.AddThemeStyleboxOverride("normal", MakeDarkPanelStyle(new Color("1E1B3A"), StudioMaterials.PopYellow, 10, 10, 4));
            chip.AddThemeStyleboxOverride("hover", MakeDarkPanelStyle(new Color("2C2654"), StudioMaterials.TeamACyan, 10, 10, 4));
            chip.Pressed += () => ShowToast($"✦ 神器【{rel.Name}】：{rel.Description}");
            _topRelicRow.AddChild(chip);
        }
    }

    private void ClearContent()
    {
        _activePack3D = null;
        _packViewportWrap = null;
        foreach (var ch in _contentHost.GetChildren()) ch.QueueFree();
    }

    private void RenderCurrentPhase()
    {
        _choosingAscension = false;
        RefreshTopBar();
        var run = Run;
        if (run == null) { RenderHeroSelection(); return; }

        switch (run.Phase)
        {
            case RunPhase.OpeningInitialPacks:
            case RunPhase.OpeningRewardPacks:
            case RunPhase.OpeningShopPack:
                RenderPackOpeningStage();
                break;
            case RunPhase.ChooseEnemy:
            case RunPhase.InBattle:
                RenderFloorMapAndEnemies();
                break;
            case RunPhase.BattleReward:
                RenderBattleRewardView();
                break;
            case RunPhase.Shop:
                RenderShopView();
                break;
            case RunPhase.Victory:
            case RunPhase.Defeat:
                RenderRunEndView(run.Phase == RunPhase.Victory);
                break;
        }
    }

    // ======================== 1. 英雄选择页 ========================

    private void RenderHeroSelection()
    {
        _choosingAscension = false;
        ClearContent();
        RefreshTopBar(forceHeroSelect: true);

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 24);
        _contentHost.AddChild(vbox);

        var title = MakeHeavyLabel("选择出战决斗者", 36, Colors.White, HorizontalAlignment.Center);
        vbox.AddChild(title);

        // 只允许「可作为出战英雄」的角色进入冒险；衍生物英雄（如凯露）只能靠卡牌效果变身获得
        var heroCfgs = Cat.HeroConfigs.Where(c => GameApp.Db.Heroes.Any(h => h.Id == c.HeroId && h.Selectable)).ToList();

        // 英雄卡横向排布：4 名及以上时缩窄单卡宽度，并用横向滚动兜底，避免超出 1920 画布被裁掉
        bool compact = heroCfgs.Count >= 4;
        float cardW = compact ? 420f : 540f;
        float cardH = compact ? 600f : 570f;

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, cardH + 24f),
        };
        vbox.AddChild(scroll);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", compact ? 16 : 24);
        scroll.AddChild(row);

        foreach (var hCfg in heroCfgs)
        {
            var hero = GameApp.Db.GetHero(hCfg.HeroId);
            var pack = Cat.GetPack(hCfg.StarterPackId);
            Color accent = Color.FromHtml(pack.AccentColor);

            var panel = new PanelContainer { CustomMinimumSize = new Vector2(cardW, cardH) };
            panel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("151C2E"), accent, 20, 22, 22));
            row.AddChild(panel);

            var col = new VBoxContainer();
            col.AddThemeConstantOverride("separation", 12);
            panel.AddChild(col);

            // 顶部头像 + 名称 + 角色包标签
            var headRow = new HBoxContainer();
            headRow.AddThemeConstantOverride("separation", 16);
            col.AddChild(headRow);

            var avatarWrap = new PanelContainer { CustomMinimumSize = new Vector2(128f, 128f) };
            avatarWrap.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(StudioMaterials.InkBlack, accent, 16, 4, 4));
            var avatarImg = new TextureRect
            {
                Texture = LoadHeroPortrait(hero),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                CustomMinimumSize = new Vector2(120f, 120f),
            };
            avatarWrap.AddChild(avatarImg);
            headRow.AddChild(avatarWrap);

            var titleCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            titleCol.AddThemeConstantOverride("separation", 6);
            titleCol.AddChild(MakeHeavyLabel(hero.Name, 30, Colors.White));
            string shortPackName = pack.Name.EndsWith("角色包", StringComparison.Ordinal)
                ? pack.Name[..^3]
                : pack.Name;
            titleCol.AddChild(MakeBadgeLabel(shortPackName, new Color("0E1726"), accent));
            headRow.AddChild(titleCol);

            // 冒险技能箱
            var advBox = new PanelContainer();
            advBox.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("1E1B3A"), StudioMaterials.PopYellow, 14, 14, 10));
            var advCol = new VBoxContainer();
            advCol.AddThemeConstantOverride("separation", 4);
            advCol.AddChild(MakeHeavyLabel($"★ 冒险技能 · {hCfg.AdventureSkillName}", 20, StudioMaterials.PopYellow));
            advCol.AddChild(MakeBodyLabel(hCfg.AdventureSkillDesc, 17, new Color("E2E8F0"), wrap: true));
            advBox.AddChild(advCol);
            col.AddChild(advBox);

            // 决斗技能箱
            var duelBox = new PanelContainer();
            duelBox.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("101E32"), StudioMaterials.TeamACyan, 14, 14, 10));
            var duelCol = new VBoxContainer();
            duelCol.AddThemeConstantOverride("separation", 4);
            string costStr = hero.HeroPower.Passive ? "被动" : $"{hero.HeroPower.Cost} 费";
            duelCol.AddChild(MakeHeavyLabel($"⚡ 决斗技能 · {hero.HeroPower.Name} ({costStr})", 19, StudioMaterials.TeamACyan));
            duelCol.AddChild(MakeBodyLabel(hero.HeroPower.Text, 16, new Color("CBD5E1"), wrap: true));
            duelBox.AddChild(duelCol);
            col.AddChild(duelBox);

            // 角色包封面与卡池预览入口
            var packBox = new PanelContainer();
            packBox.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("0E1422"), new Color("334155"), 14, 14, 10));
            var packRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            packRow.AddThemeConstantOverride("separation", 18);
            var packImg = new TextureRect
            {
                Texture = BoosterPack3D.LoadCoverTexture(pack.CoverArt),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(54f, 104f),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
            };
            packRow.AddChild(packImg);
            var capturedPack = pack;
            var inspectPoolBtn = MainMenu.MakePopActionBtn("查看卡池", new Color("1E293B"), StudioMaterials.TeamACyan, StudioMaterials.TeamACyan, height: 42f, fontSize: 17);
            inspectPoolBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            inspectPoolBtn.Pressed += () => ShowPackPoolOverlay(capturedPack);
            packRow.AddChild(inspectPoolBtn);
            packBox.AddChild(packRow);
            col.AddChild(packBox);

            col.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

            var startBtn = MainMenu.MakePopActionBtn($"选择 {hero.Name}", accent, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 56f, fontSize: 23);
            startBtn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                RenderAscensionSelection(hCfg, hero, accent);
            };
            col.AddChild(startBtn);
        }
    }

    // ======================== 2. 3D 补充包撕包与开包展示 ========================

    private void RenderPackOpeningStage()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;

        // 如果上一包还没确认领走，直接展示 5 张开包结果
        if (run.LastOpenedPack != null)
        {
            RenderOpenedCardsShowcase(run.LastOpenedPack);
            return;
        }

        if (run.PendingPackIds.Count == 0)
        {
            Ctrl.FinishCurrentPackReveal(run);
            GameApp.SaveRogueRun();
            RenderCurrentPhase();
            return;
        }

        var nextPack = Cat.GetPack(run.PendingPackIds[0]);
        Color accent = Color.FromHtml(nextPack.AccentColor);
        string kindName = nextPack.Kind switch
        {
            BoosterPackKind.Character => "角色补充包",
            BoosterPackKind.Enemy => "敌人战利品包",
            _ => "牌店精选补充包",
        };

        var root = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        root.AddThemeConstantOverride("separation", 12);
        _contentHost.AddChild(root);

        _packTitleLbl = MakeHeavyLabel(nextPack.Name, 34, Colors.White, HorizontalAlignment.Center);
        root.AddChild(_packTitleLbl);

        _packSubLbl = MakeBodyLabel($"剩余待开启：{run.PendingPackIds.Count} 包", 19, accent.Lightened(0.25f), HorizontalAlignment.Center);
        root.AddChild(_packSubLbl);

        // 中央 3D 铝箔补充包展台（SubViewport 4x MSAA + 三点柔光棚）
        var stageWrap = new Control
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(900f, 560f),
        };
        root.AddChild(stageWrap);

        _packViewportWrap = new SubViewportContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            Stretch = true,
            MouseFilter = MouseFilterEnum.Stop,
        };
        stageWrap.AddChild(_packViewportWrap);

        var svp = new SubViewport
        {
            Size = new Vector2I(1280, 620),
            TransparentBg = true,
            OwnWorld3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        GameApp.ApplyRenderSettingsToViewport(svp);
        _packViewportWrap.AddChild(svp);

        // 摄影棚环境与三点高光照明：二次元保色模式下使用 Linear 色调映射，保留补充包浓郁发色与金属铝箔高光
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.05f, 0.08f, 0.14f, 0f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color("DCE8FF"),
            AmbientLightEnergy = StudioMaterials.UseAnimeShader ? 0.50f : 0.65f,
            TonemapMode = StudioMaterials.UseAnimeShader
                ? Godot.Environment.ToneMapper.Linear
                : Godot.Environment.ToneMapper.Filmic,
        };
        svp.AddChild(new WorldEnvironment { Environment = env });

        svp.AddChild(new Camera3D
        {
            Projection = Camera3D.ProjectionType.Perspective,
            Fov = 34f,
            Position = new Vector3(0f, 0.05f, 6.1f),
            Current = true,
        });
        bool animePack = StudioMaterials.UseAnimeShader;
        svp.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-26f, -34f, 0f),
            LightEnergy = animePack ? 0.92f : 1.65f,
            LightColor = new Color("FFFDF6"),
        });
        svp.AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(18f, 48f, 0f),
            LightEnergy = animePack ? 0.34f : 0.90f,
            LightColor = accent.Lightened(0.35f),
        });
        svp.AddChild(new OmniLight3D
        {
            Position = animePack ? new Vector3(1.6f, 1.8f, 2.6f) : new Vector3(0f, -1.6f, 2.8f),
            LightColor = animePack ? new Color("FFF5D6") : StudioMaterials.PopYellow,
            LightEnergy = animePack ? 0.26f : 0.75f,
            OmniRange = 9f,
        });

        _activePack3D = BoosterPack3D.Create(nextPack.CoverArt, accent);
        _activePack3D.RipAnimationCompleted += OnPack3DRipFinished;
        svp.AddChild(_activePack3D);

        // 交互：悬停追光摇摆；点击或横向划过即可撕开 3D 补充包！
        _packViewportWrap.GuiInput += (ev) =>
        {
            if (_activePack3D == null || _activePack3D.IsRipping) return;
            if (ev is InputEventMouseMotion mm)
            {
                var sz = _packViewportWrap.Size;
                if (sz.X > 10f && sz.Y > 10f)
                {
                    Vector2 norm = (mm.Position / sz) * 2f - Vector2.One;
                    _activePack3D.SetHoverTilt(norm);
                }
                if (_packDragActive && mm.Position.DistanceTo(_packDragStart) > 48f)
                {
                    _packDragActive = false;
                    StartRipCurrentPack();
                }
            }
            else if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    _packDragActive = true;
                    _packDragStart = mb.Position;
                }
                else if (_packDragActive)
                {
                    _packDragActive = false;
                    StartRipCurrentPack();
                }
            }
        };

        var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddThemeConstantOverride("separation", 18);
        root.AddChild(btnRow);

        _packActionBtn = MainMenu.MakePopActionBtn("⚡ 撕开补充包", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 60f, fontSize: 26);
        _packActionBtn.CustomMinimumSize = new Vector2(300f, 60f);
        _packActionBtn.Pressed += StartRipCurrentPack;
        btnRow.AddChild(_packActionBtn);

        if (run.PendingPackIds.Count > 1)
        {
            var openAllBtn = MainMenu.MakePopActionBtn($"一键全部开启 ({run.PendingPackIds.Count} 包)", new Color("1E293B"), Colors.White, accent, height: 60f, fontSize: 21);
            openAllBtn.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                PackOpenResult? last = null;
                while (run.PendingPackIds.Count > 0)
                    last = Ctrl.OpenNextPendingPack(run);
                GameApp.SaveRogueRun();
                if (last != null) RenderOpenedCardsShowcase(last);
                else RenderCurrentPhase();
            };
            btnRow.AddChild(openAllBtn);
        }
    }

    private void StartRipCurrentPack()
    {
        if (_activePack3D == null || _activePack3D.IsRipping) return;
        SoundManager.Play(this, SfxId.SpellCast, pitchScale: 1.15f);
        if (_packActionBtn != null) _packActionBtn.Disabled = true;
        _activePack3D.TriggerRip();
    }

    private void OnPack3DRipFinished()
    {
        var run = Run;
        if (run == null) return;
        var res = Ctrl.OpenNextPendingPack(run);
        GameApp.SaveRogueRun();
        RefreshTopBar();
        RenderOpenedCardsShowcase(res);
    }

    private void RenderOpenedCardsShowcase(PackOpenResult res)
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 20);
        _contentHost.AddChild(vbox);

        vbox.AddChild(MakeHeavyLabel("开包收获", 34, StudioMaterials.PopYellow, HorizontalAlignment.Center));

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 18);
        vbox.AddChild(row);
        _packCardsRevealHost = row;

        // 一张一张揭示：彼此只隔 0.1s 起步（不等上一张翻完），单张翻开 0.2s；
        // 史诗抖 0.4s 后翻，传说抖 0.9s 后翻（前 0.4s 与史诗同节奏）
        float revealCursor = 0.12f;
        float revealEnd = 0.12f;
        for (int i = 0; i < res.Pulls.Count; i++)
        {
            var pull = res.Pulls[i];
            var card = GameApp.Db.Get(pull.CardId);

            var cardCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            cardCol.AddThemeConstantOverride("separation", 8);
            row.AddChild(cardCol);

            var shakeHost = new Control { CustomMinimumSize = new Vector2(262f, 392f) };
            cardCol.AddChild(shakeHost);
            var fx = new Control { Size = new Vector2(262f, 392f) };
            shakeHost.AddChild(fx);

            // 稀有度光效：稀有淡蓝 / 史诗紫 / 传说橙（多层阴影叠加成辉光）
            Color rarityCol = StudioMaterials.GetRarityColor(card.Rarity);
            var glows = new List<Panel>();
            if (card.Rarity != Rarity.Common)
            {
                bool topTier = card.Rarity is Rarity.Legendary or Rarity.Mythic;
                bool epic = card.Rarity == Rarity.Epic;
                int[] spreads = topTier ? new[] { 12, 26, 44 } : epic ? new[] { 10, 22 } : new[] { 8, 16 };
                float[] alphas = topTier ? new[] { 0.58f, 0.36f, 0.20f }
                    : epic ? new[] { 0.50f, 0.28f }
                    : new[] { 0.34f, 0.18f };
                for (int g = 0; g < spreads.Length; g++)
                    glows.Add(MakePackGlow(rarityCol, spreads[g], spreads[g] + 4f, alphas[Math.Min(g, alphas.Length - 1)]));
                for (int g = glows.Count - 1; g >= 0; g--)
                {
                    glows[g].Visible = false;
                    fx.AddChild(glows[g]);
                }
            }

            // 卡背保持中性色，避免翻开前就泄露稀有度
            var back = new Panel { Position = Vector2.Zero, Size = new Vector2(262f, 392f) };
            back.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("0C1424"), new Color("3B4A66"), 18, 0, 0));
            var qMark = MakeHeavyLabel("?", 104, new Color("3B4A66"), HorizontalAlignment.Center);
            qMark.SetAnchorsPreset(LayoutPreset.FullRect);
            qMark.VerticalAlignment = VerticalAlignment.Center;
            qMark.MouseFilter = MouseFilterEnum.Ignore;
            back.AddChild(qMark);
            fx.AddChild(back);

            string? stamp = pull.ConvertedToDp ? $"+{pull.DustDp} DP" : null;
            var cardView = new StyledCard2D(card, Card2DPreset.PopupChoice, stampText: stamp, isSelectedHighlight: card.Rarity is Rarity.Legendary or Rarity.Epic or Rarity.Mythic)
            {
                CustomMinimumSize = new Vector2(262f, 392f),
                Position = Vector2.Zero,
                Size = new Vector2(262f, 392f),
                PivotOffset = new Vector2(131f, 196f),
                Visible = false,
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(cardView, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            fx.AddChild(cardView);

            int owned = Ctrl.GetOwnedCount(run, card.Id);
            string tag = pull.ConvertedToDp ? $"满编折算 +{pull.DustDp} DP" : $"收藏持有 ×{owned}";
            var tagBadge = MakeBadgeLabel(tag, new Color("161E31"), StudioMaterials.GetRarityColor(card.Rarity));
            tagBadge.Visible = false;
            cardCol.AddChild(tagBadge);

            float shakeDur = card.Rarity switch
            {
                Rarity.Legendary or Rarity.Mythic => 0.9f,
                Rarity.Epic => 0.4f,
                _ => 0f,
            };

            SchedulePackCardReveal(fx, glows, back, cardView, tagBadge, revealCursor, shakeDur, card.Rarity);
            revealEnd = Math.Max(revealEnd, revealCursor + shakeDur + 0.20f);
            revealCursor += 0.10f;
        }

        string btnTxt = run.PendingPackIds.Count > 0
            ? $"收下并开启下一包 (剩余 {run.PendingPackIds.Count} 包)"
            : run.Phase == RunPhase.OpeningInitialPacks
                ? "完成开包 · 进入第 1 关地图"
                : run.Phase == RunPhase.OpeningShopPack
                    ? "收下并返回牌店"
                    : run.CurrentFloor >= RunState.TotalFloors ? "收下 · 查看通关结算" : "收下 · 进入中场牌店";

        var contBtn = MainMenu.MakePopActionBtn(btnTxt, StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 62f, fontSize: 25);
        contBtn.CustomMinimumSize = new Vector2(420f, 62f);
        contBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        contBtn.Modulate = new Color(1f, 1f, 1f, 0f);
        contBtn.MouseFilter = MouseFilterEnum.Ignore;
        contBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            Ctrl.FinishCurrentPackReveal(run);
            if (run.Phase == RunPhase.Victory)
            {
                Ctrl.RecordRunToMeta(run, GameApp.RogueMeta, victory: true);
                GameApp.SaveRogueMeta();
                GameApp.ClearRogueRun();
                GameApp.ActiveRogueRun = run; // 保留本页显示通关总结
            }
            else
            {
                GameApp.SaveRogueRun();
            }
            RenderCurrentPhase();
        };
        vbox.AddChild(contBtn);

        // 全部揭示完再放行「收下」按钮
        var btnTw = contBtn.CreateTween();
        btnTw.TweenInterval(revealEnd + 0.15f);
        btnTw.TweenCallback(Callable.From(() =>
        {
            contBtn.MouseFilter = MouseFilterEnum.Stop;
            var fade = contBtn.CreateTween();
            fade.TweenProperty(contBtn, "modulate:a", 1f, 0.18f);
        }));
    }

    /// <summary>开包稀有度辉光层：用 StyleBoxFlat 的外阴影模拟 bloom，越外层越大越淡。</summary>
    private static Panel MakePackGlow(Color color, int shadowSize, float pad, float alpha)
    {
        var glow = new Panel
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(-pad, -pad),
            Size = new Vector2(262f + pad * 2f, 392f + pad * 2f),
            Modulate = new Color(1f, 1f, 1f, alpha),
        };
        glow.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(color.R, color.G, color.B, 0.04f),
            ShadowColor = new Color(color.R, color.G, color.B, 0.65f),
            ShadowSize = shadowSize,
            CornerRadiusTopLeft = 26,
            CornerRadiusTopRight = 26,
            CornerRadiusBottomLeft = 26,
            CornerRadiusBottomRight = 26,
        });
        return glow;
    }

    /// <summary>单张卡的揭示：抖动蓄势 → 翻开 → 光效脉动。startAt 为相对现在的延迟。</summary>
    private void SchedulePackCardReveal(Control fx, List<Panel> glows, Panel back, StyledCard2D view, Control badge, float startAt, float shakeDur, Rarity rarity)
    {
        // 绑定到 fx：页面 ClearContent 释放节点时 tween 自动销毁，绝不留下孤儿 tween
        var tw = fx.CreateTween();
        tw.TweenInterval(startAt);

        if (glows.Count > 0)
        {
            tw.TweenCallback(Callable.From(() =>
            {
                foreach (var g in glows) g.Visible = true;
            }));
        }

        int steps = (int)(shakeDur / 0.03f);
        for (int i = 0; i < steps; i++)
        {
            float t = (i + 1f) / steps;
            float amp = 1.4f + 10f * t * t; // 振幅随时间平方增长，越抖越狠
            var off = new Vector2(Mathf.Sin(i * 2.3f) * amp, Mathf.Cos(i * 3.1f) * amp * 0.55f);
            tw.SetParallel(true);
            tw.TweenProperty(fx, "position", off, 0.028f);
            if (glows.Count > 0)
                tw.TweenProperty(glows[0], "modulate:a", 0.25f + 0.75f * t, 0.05f);
            tw.SetParallel(false);
        }
        if (steps > 0)
            tw.TweenProperty(fx, "position", Vector2.Zero, 0.04f);

        tw.TweenCallback(Callable.From(() =>
        {
            back.Visible = false;
            view.Visible = true;
            view.Scale = new Vector2(0.06f, 1f);
            SoundManager.Play(this, rarity switch
            {
                Rarity.Legendary or Rarity.Mythic => SfxId.Victory,
                Rarity.Epic => SfxId.SpellCast,
                Rarity.Rare => SfxId.CardSelect,
                _ => SfxId.CardSelect,
            }, pitchScale: rarity switch
            {
                Rarity.Rare => 1.3f,
                _ => 1f,
            });
        }));
        tw.TweenProperty(view, "scale", Vector2.One, 0.20f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() =>
        {
            badge.Visible = true;
            if (glows.Count > 0)
            {
                // 无限循环 tween 必须绑定在光效节点自身：否则节点被释放后 tween 仍在跑，
                // 目标失效会让时长坍缩为 0，Godot 会在单帧内判定「Infinite loop」并卡死主线程。
                var pulse = glows[0].CreateTween().SetLoops();
                pulse.TweenProperty(glows[0], "modulate:a", 1f, 0.6f);
                pulse.TweenProperty(glows[0], "modulate:a", 0.5f, 0.6f);
            }
        }));
    }

    // ======================== 3. 8 关地图与选敌页 ========================

    private void RenderFloorMapAndEnemies()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        int floor = run.CurrentFloor;
        var node = run.Floors[floor - 1];

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        vbox.AddThemeConstantOverride("separation", 16);
        _contentHost.AddChild(vbox);

        // 顶部 8 关横向地图路线条
        var mapPanel = new PanelContainer();
        mapPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), new Color("2B3754"), 16, 16, 12));
        vbox.AddChild(mapPanel);

        var mapRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        mapRow.AddThemeConstantOverride("separation", 10);
        mapPanel.AddChild(mapRow);

        for (int f = 1; f <= RunState.TotalFloors; f++)
        {
            var fn = run.Floors[f - 1];
            bool isCur = f == floor;
            bool isBoss = f == RunState.TotalFloors;
            Color bg = fn.Cleared ? new Color("0E3A2F") : isCur ? new Color("3A2807") : new Color("182135");
            Color bd = fn.Cleared ? StudioMaterials.PopGreen : isCur ? StudioMaterials.PopYellow : isBoss ? StudioMaterials.TeamBMagenta : new Color("334155");

            var stepBox = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0f, 46f) };
            stepBox.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(bg, bd, 12, 8, 6));
            var sc = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            string icon = fn.Cleared ? "✓" : isBoss ? "👑" : isCur ? "⚔" : "●";
            sc.AddChild(MakeHeavyLabel($"{icon} 第 {f} 关", 18, isCur ? StudioMaterials.PopYellow : Colors.White, HorizontalAlignment.Center));
            stepBox.AddChild(sc);
            mapRow.AddChild(stepBox);
        }

        // 关卡说明标题
        string pickHint = node.CandidateEnemyIds.Count == 1
            ? (floor == RunState.TotalFloors ? "最终决战！迎战第 8 关终极 BOSS" : "第 1 关试炼开始 · 迎战首位对手")
            : $"第 {floor} 关 · 从两名随机对手中选择一名迎战";
        vbox.AddChild(MakeHeavyLabel(pickHint, 28, Colors.White, HorizontalAlignment.Center));

        // 敌人选择卡片（1 名或 2 名二选一）
        var enemyRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsVertical = SizeFlags.ExpandFill };
        enemyRow.AddThemeConstantOverride("separation", 30);
        vbox.AddChild(enemyRow);

        var activeDeck = run.Decks[Math.Clamp(run.ActiveDeckIndex, 0, run.Decks.Count - 1)];
        var deckErrors = Ctrl.ValidateRogueDeck(run, activeDeck);

        foreach (var eid in node.CandidateEnemyIds)
        {
            var en = Cat.GetEnemy(eid);
            var enPack = !string.IsNullOrEmpty(en.EnemyPackId) ? Cat.TryGetPack(en.EnemyPackId) : null;
            var hpDef = en.HeroPower ?? GameApp.Db.GetHero(en.HeroId).HeroPower;
            Color cardBorder = floor == RunState.TotalFloors ? StudioMaterials.PopYellow : StudioMaterials.TeamBMagenta;

            var cardPanel = new PanelContainer { CustomMinimumSize = new Vector2(560f, 520f) };
            cardPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("151C2E"), cardBorder, 20, 22, 20));
            enemyRow.AddChild(cardPanel);

            var ec = new VBoxContainer();
            ec.AddThemeConstantOverride("separation", 12);
            cardPanel.AddChild(ec);

            // 敌方头像 + 名称 + 生命
            var topE = new HBoxContainer();
            topE.AddThemeConstantOverride("separation", 18);
            ec.AddChild(topE);

            var portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(142f, 142f) };
            portraitFrame.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(StudioMaterials.InkBlack, cardBorder, 16, 4, 4));
            var portrait = new TextureRect
            {
                Texture = AcrylicActors.LoadCardArt(!string.IsNullOrEmpty(en.AvatarArt) ? en.AvatarArt : GameApp.Db.GetHero(en.HeroId).Art),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                CustomMinimumSize = new Vector2(134f, 134f),
            };
            portraitFrame.AddChild(portrait);
            topE.AddChild(portraitFrame);

            var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            infoCol.AddThemeConstantOverride("separation", 8);
            infoCol.AddChild(MakeHeavyLabel(en.Name, 30, Colors.White));
            if (!string.IsNullOrEmpty(en.Title))
                infoCol.AddChild(MakeBodyLabel(en.Title, 17, new Color("94A3B8")));

            var statRow = new HBoxContainer();
            statRow.AddThemeConstantOverride("separation", 10);
            int enemyHealth = en.HeroHealth + RogueAscension.GetEnemyHealthBonus(run.Ascension, floor);
            statRow.AddChild(MakeBadgeLabel($"♥ 生命 {enemyHealth}", new Color("3B1020"), new Color("FDA4AF")));
            statRow.AddChild(MakeBadgeLabel($"牌库 {en.Deck.Count} 张", new Color("15243A"), StudioMaterials.TeamACyan));
            infoCol.AddChild(statRow);
            topE.AddChild(infoCol);

            // 敌方决斗技能
            var skillPanel = new PanelContainer();
            skillPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("10192A"), StudioMaterials.TeamACyan, 12, 14, 10));
            var skCol = new VBoxContainer();
            skCol.AddThemeConstantOverride("separation", 4);
            string skCost = hpDef.Passive ? "被动" : $"{hpDef.Cost} 费";
            skCol.AddChild(MakeHeavyLabel($"决斗技能：{hpDef.Name} ({skCost})", 19, StudioMaterials.TeamACyan));
            skCol.AddChild(MakeBodyLabel(hpDef.Text, 16, new Color("E2E8F0"), wrap: true));
            skillPanel.AddChild(skCol);
            ec.AddChild(skillPanel);

            // 特殊规则与掉落敌人包
            if (en.SpecialRules.Count > 0)
            {
                var srPanel = new PanelContainer();
                srPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("2D1528"), StudioMaterials.TeamBMagenta, 12, 14, 8));
                var srText = string.Join("\n", en.SpecialRules.Select(r => $"★ {r.Description}"));
                srPanel.AddChild(MakeBodyLabel(srText, 16, new Color("FBCFE8"), wrap: true));
                ec.AddChild(srPanel);
            }

            if (enPack != null)
            {
                var dropPanel = new PanelContainer();
                dropPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("0E1525"), new Color("334155"), 12, 14, 10));
                var dRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
                dRow.AddThemeConstantOverride("separation", 12);
                dRow.AddChild(new TextureRect
                {
                    Texture = BoosterPack3D.LoadCoverTexture(enPack.CoverArt),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(44f, 88f),
                    SizeFlagsVertical = SizeFlags.ShrinkCenter,
                });
                var dCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
                dCol.AddThemeConstantOverride("separation", 6);
                dCol.AddChild(MakeHeavyLabel(enPack.Name, 18, StudioMaterials.PopYellow));
                var capEnPack = enPack;
                var poolBtn = MainMenu.MakePopActionBtn("查看卡池", new Color("1E293B"), StudioMaterials.TeamACyan, StudioMaterials.TeamACyan, height: 34f, fontSize: 15);
                poolBtn.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
                poolBtn.Pressed += () => ShowPackPoolOverlay(capEnPack);
                dCol.AddChild(poolBtn);
                dRow.AddChild(dCol);
                dropPanel.AddChild(dRow);
                ec.AddChild(dropPanel);
            }

            ec.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

            string targetEnemyId = eid;
            var fightBtn = MainMenu.MakePopActionBtn(
                deckErrors.Count == 0 ? "迎战" : "⚠ 先补齐出战卡组",
                deckErrors.Count == 0 ? StudioMaterials.PopYellow : new Color("334155"),
                deckErrors.Count == 0 ? StudioMaterials.InkBlack : new Color("CBD5E1"),
                StudioMaterials.InkBlack, height: 58f, fontSize: 24);
            fightBtn.Pressed += () =>
            {
                var curDeck = run.Decks[Math.Clamp(run.ActiveDeckIndex, 0, run.Decks.Count - 1)];
                var errs = Ctrl.ValidateRogueDeck(run, curDeck);
                if (errs.Count > 0)
                {
                    ShowToast(errs[0], isError: true);
                    OpenRogueDeckOverlay();
                    return;
                }
                SoundManager.Play(this, SfxId.UiClick);
                var battle = Ctrl.CreateBattleForEnemy(run, targetEnemyId);
                GameApp.SaveRogueRun();
                GameApp.PendingRogueBattle = battle;
                GetTree().ChangeSceneToFile("res://scenes/battle/Battle3D.tscn");
            };
            ec.AddChild(fightBtn);
        }

        // 底部出战卡组快速切换条（4 套卡组共享收藏）
        var deckBar = new PanelContainer();
        deckBar.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), deckErrors.Count == 0 ? StudioMaterials.PopGreen : StudioMaterials.PopRed, 14, 16, 10));
        vbox.AddChild(deckBar);

        var dbRow = new HBoxContainer();
        dbRow.AddThemeConstantOverride("separation", 10);
        deckBar.AddChild(dbRow);

        dbRow.AddChild(MakeHeavyLabel("出战卡组：", 19, Colors.White));
        int reqSz = RunState.GetRequiredDeckSize(floor);
        for (int i = 0; i < run.Decks.Count; i++)
        {
            int idx = i;
            var d = run.Decks[i];
            bool selected = i == run.ActiveDeckIndex;
            bool ok = Ctrl.ValidateRogueDeck(run, d).Count == 0;
            var b = MainMenu.MakePopActionBtn(
                $"{d.Name} ({d.CardIds.Count}/{reqSz})",
                selected ? StudioMaterials.PopYellow : new Color("1E293B"),
                selected ? StudioMaterials.InkBlack : (ok ? Colors.White : new Color("94A3B8")),
                selected ? StudioMaterials.InkBlack : (ok ? StudioMaterials.PopGreen : new Color("475569")),
                height: 44f, fontSize: 17);
            b.Pressed += () =>
            {
                run.ActiveDeckIndex = idx;
                GameApp.SaveRogueRun();
                RenderFloorMapAndEnemies();
            };
            dbRow.AddChild(b);
        }

        dbRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        if (deckErrors.Count > 0)
        {
            var autoBtn = MainMenu.MakePopActionBtn($"✨ 一键补齐至 {reqSz} 张", StudioMaterials.PopGreen, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 18);
            autoBtn.Pressed += () =>
            {
                Ctrl.AutoCompleteDeck(run, run.ActiveDeckIndex);
                GameApp.SaveRogueRun();
                ShowToast($"已智能补齐「{run.Decks[run.ActiveDeckIndex].Name}」至 {reqSz} 张！");
                RenderFloorMapAndEnemies();
            };
            dbRow.AddChild(autoBtn);
        }

        var editBtn = MainMenu.MakePopActionBtn("✏ 编辑卡组", StudioMaterials.TeamACyan, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 18);
        editBtn.Pressed += OpenRogueDeckOverlay;
        dbRow.AddChild(editBtn);

    }

    // ======================== 4. 肉鸽 4 套共享收藏卡组构筑器 ========================

    private void OpenRogueDeckOverlay()
    {
        if (Run == null) return;
        _editDeckIdx = Math.Clamp(Run.ActiveDeckIndex, 0, Run.Decks.Count - 1);
        _editExtraTab = false;
        _editFilter = "All";
        _editSearch = "";
        RebuildRogueDeckOverlay();
        _deckOverlay.Visible = true;
    }

    private void CloseRogueDeckOverlay()
    {
        _deckOverlay.Visible = false;
        GameApp.SaveRogueRun();
        RenderCurrentPhase();
    }

    private void RebuildRogueDeckOverlay()
    {
        foreach (var ch in _deckOverlay.GetChildren()) ch.QueueFree();
        var run = Run!;

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var margin = new MarginContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            OffsetLeft = 24f + safeX, OffsetTop = 18f, OffsetRight = -(24f + safeX), OffsetBottom = -18f,
        };
        _deckOverlay.AddChild(margin);

        var rootV = new VBoxContainer();
        rootV.AddThemeConstantOverride("separation", 12);
        margin.AddChild(rootV);

        // 顶部 4 卡组页签 + 操作栏
        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 10);
        rootV.AddChild(topRow);

        _editSlotTabsRow = new HBoxContainer();
        _editSlotTabsRow.AddThemeConstantOverride("separation", 8);
        topRow.AddChild(_editSlotTabsRow);

        topRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        int reqSz = RunState.GetRequiredDeckSize(run.CurrentFloor);
        var autoBtn = MainMenu.MakePopActionBtn($"✨ 一键智能补齐 ({reqSz}张)", StudioMaterials.PopGreen, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 18);
        autoBtn.Pressed += () =>
        {
            Ctrl.AutoCompleteDeck(run, _editDeckIdx);
            RefreshRogueDeckOverlayData();
        };
        topRow.AddChild(autoBtn);

        var clearBtn = MainMenu.MakePopActionBtn("清空本套", new Color("2B1520"), new Color("FDA4AF"), StudioMaterials.PopRed, height: 46f, fontSize: 18);
        clearBtn.Pressed += () =>
        {
            run.Decks[_editDeckIdx].CardIds.Clear();
            run.Decks[_editDeckIdx].ExtraCardIds.Clear();
            RefreshRogueDeckOverlayData();
        };
        topRow.AddChild(clearBtn);

        var doneBtn = MainMenu.MakePopActionBtn("✓ 保存并返回", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 20);
        doneBtn.Pressed += () =>
        {
            run.ActiveDeckIndex = _editDeckIdx;
            CloseRogueDeckOverlay();
        };
        topRow.AddChild(doneBtn);

        // 左右分栏：左侧冒险收藏，右侧当前卡组清单
        var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        split.AddThemeConstantOverride("separation", 16);
        rootV.AddChild(split);

        // 左栏：筛选 + 收藏卡池网格
        var leftCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 2.4f };
        leftCol.AddThemeConstantOverride("separation", 10);
        split.AddChild(leftCol);

        var filterRow = new HBoxContainer();
        filterRow.AddThemeConstantOverride("separation", 8);
        leftCol.AddChild(filterRow);

        foreach (var (key, lbl) in new[] { ("All", "全部收藏"), ("Minion", "随从"), ("Spell", "法术/装备"), ("Fusion", "融合(额外)"), ("Mythic", "神话牌") })
        {
            string fk = key;
            var fb = MainMenu.MakePopActionBtn(lbl, new Color("1E293B"), Colors.White, new Color("475569"), height: 42f, fontSize: 17);
            fb.Pressed += () => { _editFilter = fk; RefreshRogueDeckOverlayData(); };
            filterRow.AddChild(fb);
        }

        var search = new LineEdit
        {
            PlaceholderText = "🔍 搜索收藏卡名 / 描述 / 种族...",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(220f, 42f),
        };
        search.AddThemeFontSizeOverride("font_size", 17);
        search.TextChanged += (txt) => { _editSearch = txt.Trim(); RefreshRogueDeckOverlayData(); };
        filterRow.AddChild(search);

        var poolScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        leftCol.AddChild(poolScroll);
        _editPoolScroll = poolScroll;

        _editPoolGrid = new GridContainer { Columns = 5, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _editPoolGrid.AddThemeConstantOverride("h_separation", 12);
        _editPoolGrid.AddThemeConstantOverride("v_separation", 12);
        poolScroll.AddChild(_editPoolGrid);

        // 右栏：当前卡组清单
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.0f };
        rightPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), StudioMaterials.TeamACyan, 16, 14, 14));
        split.AddChild(rightPanel);

        var rightV = new VBoxContainer();
        rightV.AddThemeConstantOverride("separation", 10);
        rightPanel.AddChild(rightV);

        _editDeckStatusLbl = MakeHeavyLabel("", 20, StudioMaterials.PopYellow);
        rightV.AddChild(_editDeckStatusLbl);

        var zoneRow = new HBoxContainer();
        zoneRow.AddThemeConstantOverride("separation", 8);
        var mainTab = MainMenu.MakePopActionBtn("主卡组", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 40f, fontSize: 17);
        mainTab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mainTab.Pressed += () => { _editExtraTab = false; RefreshRogueDeckOverlayData(); };
        var extraTab = MainMenu.MakePopActionBtn("额外卡组 (融合)", new Color("1E293B"), Colors.White, StudioMaterials.TeamBMagenta, height: 40f, fontSize: 17);
        extraTab.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        extraTab.Pressed += () => { _editExtraTab = true; RefreshRogueDeckOverlayData(); };
        zoneRow.AddChild(mainTab);
        zoneRow.AddChild(extraTab);
        rightV.AddChild(zoneRow);

        // 主卡组法力曲线（不统计额外卡组）
        _editManaCurve = new ManaCurveChart2D(darkTheme: true);
        rightV.AddChild(_editManaCurve);

        var deckScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rightV.AddChild(deckScroll);
        _editDeckScroll = deckScroll;
        _editDeckListBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _editDeckListBox.AddThemeConstantOverride("separation", 6);
        deckScroll.AddChild(_editDeckListBox);

        RefreshRogueDeckOverlayData();
    }

    private void RefreshRogueDeckOverlayData()
    {
        // 重建列表会重置 ScrollContainer，先记下当前滚动位置，重建完再还原（否则加减一张牌就跳回顶部/旧位置）
        int keepPoolScroll = _editPoolScroll?.ScrollVertical ?? 0;
        int keepDeckScroll = _editDeckScroll?.ScrollVertical ?? 0;

        var run = Run!;
        var deck = run.Decks[_editDeckIdx];
        int reqSz = RunState.GetRequiredDeckSize(run.CurrentFloor);

        // 更新顶部 4 套槽位标签
        ClearNodesImmediate(_editSlotTabsRow!);
        for (int i = 0; i < run.Decks.Count; i++)
        {
            int idx = i;
            var d = run.Decks[i];
            bool active = idx == _editDeckIdx;
            var btn = MainMenu.MakePopActionBtn(
                $"{d.Name} ({d.CardIds.Count}/{reqSz})",
                active ? StudioMaterials.PopYellow : new Color("1E293B"),
                active ? StudioMaterials.InkBlack : Colors.White,
                active ? StudioMaterials.InkBlack : new Color("475569"),
                height: 46f, fontSize: 18);
            btn.Pressed += () => { _editDeckIdx = idx; RefreshRogueDeckOverlayData(); };
            _editSlotTabsRow!.AddChild(btn);
        }

        // 状态与扩容提示
        var errs = Ctrl.ValidateRogueDeck(run, deck);
        string expandNote = Ctrl.HasRelic(run, RelicEffectKind.ExtraDeckCopy) ? " · ✦扩容生效(+1)" : "";
        _editDeckStatusLbl!.Text = errs.Count == 0
            ? $"✓ 主 {deck.CardIds.Count}/{reqSz} · 额 {deck.ExtraCardIds.Count}/10{expandNote}"
            : $"⚠ 主 {deck.CardIds.Count}/{reqSz} · 额 {deck.ExtraCardIds.Count}/10{expandNote}";
        _editDeckStatusLbl.AddThemeColorOverride("font_color", errs.Count == 0 ? StudioMaterials.PopGreen : StudioMaterials.PopYellow);
        _editManaCurve?.SetCosts(deck.CardIds.Select(id => GameApp.Db.Get(id).Cost));

        // 刷新收藏网格
        ClearNodesImmediate(_editPoolGrid!);
        var inDeckCounts = deck.CardIds.Concat(deck.ExtraCardIds).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        var ownedCards = run.Collection
            .Where(kv => kv.Value > 0 && GameApp.Db.TryGet(kv.Key, out _))
            .Select(kv => (Card: GameApp.Db.Get(kv.Key), Owned: kv.Value))
            .Where(x =>
            {
                var c = x.Card;
                if (_editFilter == "Minion" && (c.Type != CardType.Minion || c.IsFusion)) return false;
                if (_editFilter == "Spell" && c.Type != CardType.Spell) return false;
                if (_editFilter == "Fusion" && !c.IsFusion) return false;
                if (_editFilter == "Mythic" && c.Rarity != Rarity.Mythic) return false;
                if (!string.IsNullOrEmpty(_editSearch))
                {
                    bool hit = c.Name.Contains(_editSearch, StringComparison.OrdinalIgnoreCase)
                        || (c.Text ?? "").Contains(_editSearch, StringComparison.OrdinalIgnoreCase)
                        || c.Tribes.Any(t => BattleScene.FormatTribeZh(t).Contains(_editSearch, StringComparison.OrdinalIgnoreCase));
                    if (!hit) return false;
                }
                return true;
            })
            .OrderByDescending(x => x.Card.Rarity == Rarity.Mythic ? 1 : 0)
            .ThenBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal);

        foreach (var (card, owned) in ownedCards)
        {
            inDeckCounts.TryGetValue(card.Id, out int used);
            int maxAllowed = Math.Min(owned, Ctrl.GetRuleMaxCopies(run, card));

            var tileWrap = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            tileWrap.AddThemeConstantOverride("separation", 4);
            var view = new StyledCard2D(card, Card2DPreset.CollectionTile, countBadge: used, isSelectedHighlight: used > 0)
            {
                CustomMinimumSize = new Vector2(214f, 304f),
            };
            CardDef capturedCard = card;
            _inspectOverlay.BindCardControl(view, () => capturedCard, onShortClick: () => TryAddCardToRogueDeck(capturedCard));
            tileWrap.AddChild(view);

            var subLbl = MakeBodyLabel($"持有 {owned} · 已放 {used}/{maxAllowed}", 13, used > 0 ? StudioMaterials.PopYellow : new Color("94A3B8"), HorizontalAlignment.Center);
            tileWrap.AddChild(subLbl);
            _editPoolGrid!.AddChild(tileWrap);
        }

        // 刷新右侧当前卡组清单
        ClearNodesImmediate(_editDeckListBox!);
        var listIds = _editExtraTab ? deck.ExtraCardIds : deck.CardIds;
        var grouped = listIds.GroupBy(id => id, StringComparer.Ordinal)
            .Select(g => (Card: GameApp.Db.Get(g.Key), Count: g.Count()))
            .OrderBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal);

        foreach (var (card, cnt) in grouped)
        {
            Color rCol = StudioMaterials.GetRarityColor(card.Rarity);
            var rowBtn = new Button
            {
                Text = $"[{card.Cost}]  {card.Name}" + (cnt > 1 ? $"  ×{cnt}" : ""),
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0f, 42f),
                FocusMode = FocusModeEnum.None,
            };
            rowBtn.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
            rowBtn.AddThemeFontSizeOverride("font_size", 17);
            rowBtn.AddThemeColorOverride("font_color", Colors.White);
            rowBtn.AddThemeStyleboxOverride("normal", MakeDarkPanelStyle(new Color("1B2438"), rCol, 10, 12, 6));
            rowBtn.AddThemeStyleboxOverride("hover", MakeDarkPanelStyle(new Color("2B1A2B"), StudioMaterials.PopRed, 10, 12, 6));
            CardDef cap = card;
            _inspectOverlay.BindCardControl(rowBtn, () => cap, onShortClick: () =>
            {
                var targetList = cap.IsFusion ? deck.ExtraCardIds : deck.CardIds;
                int idx = targetList.LastIndexOf(cap.Id);
                if (idx >= 0) targetList.RemoveAt(idx);
                RefreshRogueDeckOverlayData();
            });
            _editDeckListBox!.AddChild(rowBtn);
        }

        // 重建后还原滚动位置（延后一帧，等容器按新内容重排完成）
        Callable.From(() =>
        {
            if (_editPoolScroll != null && GodotObject.IsInstanceValid(_editPoolScroll))
                _editPoolScroll.ScrollVertical = keepPoolScroll;
            if (_editDeckScroll != null && GodotObject.IsInstanceValid(_editDeckScroll))
                _editDeckScroll.ScrollVertical = keepDeckScroll;
        }).CallDeferred();
    }

    /// <summary>立即摘除并释放子节点：避免 QueueFree 延迟删除造成的「新旧内容同时存在」一帧抖动。</summary>
    private static void ClearNodesImmediate(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    private void TryAddCardToRogueDeck(CardDef card)
    {
        var run = Run!;
        var deck = run.Decks[_editDeckIdx];
        var zone = card.IsFusion ? deck.ExtraCardIds : deck.CardIds;
        int zoneCap = card.IsFusion ? 10 : RunState.GetRequiredDeckSize(run.CurrentFloor);
        if (zone.Count >= zoneCap)
        {
            ShowToast(card.IsFusion ? "额外卡组已达 10 张上限" : $"第 {run.CurrentFloor} 关主卡组已满 {zoneCap} 张", isError: true);
            return;
        }
        int owned = Ctrl.GetOwnedCount(run, card.Id);
        int curById = zone.Count(id => id == card.Id);
        int curByName = zone.Count(id => GameApp.Db.Get(id).Name == card.Name);
        int maxAllowed = Math.Min(owned, Ctrl.GetRuleMaxCopies(run, card));
        if (curById >= owned || curByName >= maxAllowed)
        {
            ShowToast($"「{card.Name}」已达可携带上限 ({maxAllowed} 张)", isError: true);
            return;
        }
        zone.Add(card.Id);
        SoundManager.Play(this, SfxId.UiClick);
        RefreshRogueDeckOverlayData();
    }

    // ======================== 5. 战后奖励页（DP 明细 + 奇数神话/偶数神器发现） ========================

    private void RenderBattleRewardView()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        var rew = run.PendingReward;
        if (rew == null) { RenderCurrentPhase(); return; }

        var split = new HBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        split.AddThemeConstantOverride("separation", 22);
        _contentHost.AddChild(split);

        // 左侧：Tag Force 6 风格决斗点评分板
        var leftPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.0f };
        leftPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), StudioMaterials.PopYellow, 20, 20, 18));
        split.AddChild(leftPanel);

        var lv = new VBoxContainer();
        lv.AddThemeConstantOverride("separation", 10);
        leftPanel.AddChild(lv);

        lv.AddChild(MakeHeavyLabel($"🏆 第 {rew.Floor} 关胜利！", 32, StudioMaterials.PopYellow));
        lv.AddChild(MakeBodyLabel($"击败对手：{rew.EnemyName}", 18, new Color("CBD5E1")));
        lv.AddChild(new HSeparator());
        lv.AddChild(MakeHeavyLabel("决斗表现评分 · DUEL POINTS", 20, StudioMaterials.TeamACyan));

        foreach (var item in rew.DpReport.Items)
        {
            var r = new HBoxContainer();
            r.AddChild(MakeBodyLabel(item.Label, 17, Colors.White));
            r.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            r.AddChild(MakeHeavyLabel($"{item.Amount:+#;-#;0} DP", 18, StudioMaterials.PopYellow));
            lv.AddChild(r);
        }

        lv.AddChild(new HSeparator());
        var totalRow = new HBoxContainer();
        totalRow.AddChild(MakeHeavyLabel("本战合计获得", 22, Colors.White));
        totalRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        totalRow.AddChild(MakeHeavyLabel($"+{rew.DpReport.TotalDp} DP", 28, StudioMaterials.PopYellow));
        lv.AddChild(totalRow);

        if (rew.StolenCardIds.Count > 0)
        {
            var stolenNames = string.Join("、", rew.StolenCardIds.Select(id => GameApp.Db.Get(id).Name));
            lv.AddChild(MakeBadgeLabel($"★ 神·强夺收入收藏：{stolenNames}", new Color("311026"), StudioMaterials.RarityMythic));
        }

        // 选奖励前先摸清家底：直接从结算页进构筑（关闭后回到本页，奖励还没选定）
        var deckPeekBtn = MainMenu.MakePopActionBtn("📚 查看 / 调整卡组", new Color("1E293B"), Colors.White, StudioMaterials.TeamACyan, height: 50f, fontSize: 20);
        deckPeekBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            OpenRogueDeckOverlay();
        };
        lv.AddChild(deckPeekBtn);

        lv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        // 右侧：发现神话牌 / 发现神器
        var rightPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.9f };
        rightPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("151C2E"), rew.IsMythicOffer ? StudioMaterials.RarityMythic : StudioMaterials.TeamACyan, 20, 22, 20));
        split.AddChild(rightPanel);

        var rv = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        rv.AddThemeConstantOverride("separation", 18);
        rightPanel.AddChild(rv);

        string offerTitle = rew.IsMythicOffer
            ? $"发现 1 张神话牌（{rew.OfferIds.Count} 选 1）"
            : $"发现 1 件神器（{rew.OfferIds.Count} 选 1）";
        rv.AddChild(MakeHeavyLabel(offerTitle, 30, rew.IsMythicOffer ? new Color("FDA4AF") : StudioMaterials.PopYellow, HorizontalAlignment.Center));

        var offersRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        offersRow.AddThemeConstantOverride("separation", 18);
        rv.AddChild(offersRow);

        if (rew.OfferIds.Count == 0)
        {
            var skipBtn = MainMenu.MakePopActionBtn("继续", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f, fontSize: 24);
            skipBtn.Pressed += () =>
            {
                Ctrl.ClaimBattleDiscovery(run, "", GameApp.RogueMeta);
                GameApp.SaveRogueRun();
                RenderCurrentPhase();
            };
            offersRow.AddChild(skipBtn);
        }
        else if (rew.IsMythicOffer)
        {
            foreach (var cid in rew.OfferIds)
            {
                var card = GameApp.Db.Get(cid);
                string pickId = cid;
                CardDef capCard = card;

                var cardView = new StyledCard2D(card, Card2DPreset.PopupChoice, isSelectedHighlight: true)
                {
                    CustomMinimumSize = new Vector2(246f, 404f),
                };
                cardView.MouseEntered += () => cardView.Modulate = new Color(1.08f, 1.08f, 1.08f);
                cardView.MouseExited += () => cardView.Modulate = Colors.White;
                _inspectOverlay.BindCardControl(cardView, () => capCard, onShortClick: () =>
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    Ctrl.ClaimBattleDiscovery(run, pickId, GameApp.RogueMeta);
                    GameApp.SaveRogueMeta();
                    GameApp.SaveRogueRun();
                    RenderCurrentPhase();
                });
                offersRow.AddChild(cardView);
            }
        }
        else
        {
            foreach (var rid in rew.OfferIds)
            {
                var rel = Cat.GetRelic(rid);
                var relPanel = new PanelContainer { CustomMinimumSize = new Vector2(275f, 340f) };
                relPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("1B1836"), StudioMaterials.PopYellow, 18, 18, 18));

                var rc = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                rc.AddThemeConstantOverride("separation", 14);
                rc.AddChild(MakeRelicIcon(rel.Icon, 110f));
                rc.AddChild(MakeHeavyLabel(rel.Name, 26, Colors.White, HorizontalAlignment.Center));
                var desc = MakeBodyLabel(rel.Description, 18, new Color("E2E8F0"), HorizontalAlignment.Center, wrap: true);
                desc.SizeFlagsVertical = SizeFlags.ExpandFill;
                rc.AddChild(desc);

                string pickId = rid;
                var pickBtn = MainMenu.MakePopActionBtn("装备此神器", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 20);
                pickBtn.Pressed += () =>
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    Ctrl.ClaimBattleDiscovery(run, pickId, GameApp.RogueMeta);
                    GameApp.SaveRogueMeta();
                    GameApp.SaveRogueRun();
                    RenderCurrentPhase();
                };
                rc.AddChild(pickBtn);
                relPanel.AddChild(rc);
                offersRow.AddChild(relPanel);
            }
        }
    }

    // ======================== 6. 中场牌店（5 单卡 + 3 卡包 + 3 神器 + 刷新） ========================

    private void RenderShopView()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        if (run.CurrentShop == null) Ctrl.GenerateShopForCurrentFloor(run);
        var shop = run.CurrentShop!;
        var hCfg = Cat.GetHeroConfig(run.HeroId);

        var rootV = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        rootV.AddThemeConstantOverride("separation", 12);
        _contentHost.AddChild(rootV);

        // 顶部牌店横幅与按钮
        var bannerRow = new HBoxContainer();
        bannerRow.AddThemeConstantOverride("separation", 14);
        rootV.AddChild(bannerRow);

        bannerRow.AddChild(MakeHeavyLabel("决斗者牌店", 28, StudioMaterials.PopYellow));
        if (hCfg.ShopDiscountPct > 0)
            bannerRow.AddChild(MakeBadgeLabel($"{(100 - hCfg.ShopDiscountPct) / 10} 折", new Color("2B2108"), StudioMaterials.PopYellow));
        if (shop.SaleOffPct > 0)
            bannerRow.AddChild(MakeBadgeLabel($"开业酬宾 {(100 - shop.SaleOffPct) / 10} 折", new Color("3B1020"), StudioMaterials.PopRed));
        bannerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        int refreshCost = Ctrl.GetShopRefreshCost(run);
        string refreshTxt = refreshCost == 0
            ? $"🔄 刷新货架 (免费 ×{shop.FreeRefreshesRemaining})"
            : $"🔄 刷新货架 ({refreshCost} DP)";
        var refreshBtn = MainMenu.MakePopActionBtn(refreshTxt, new Color("1E293B"), StudioMaterials.TeamACyan, StudioMaterials.TeamACyan, height: 48f, fontSize: 19);
        refreshBtn.Pressed += () =>
        {
            if (Ctrl.TryRefreshShop(run, out var err))
            {
                SoundManager.Play(this, SfxId.UiClick);
                GameApp.SaveRogueRun();
                RenderShopView();
            }
            else ShowToast(err ?? "无法刷新", isError: true);
        };
        bannerRow.AddChild(refreshBtn);

        var nextFloorBtn = MainMenu.MakePopActionBtn($"前往第 {run.CurrentFloor + 1} 关 ➡", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f, fontSize: 21);
        nextFloorBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            Ctrl.LeaveShopToNextFloor(run);
            GameApp.SaveRogueRun();
            RenderCurrentPhase();
        };
        bannerRow.AddChild(nextFloorBtn);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rootV.AddChild(scroll);
        var bodyV = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        bodyV.AddThemeConstantOverride("separation", 14);
        scroll.AddChild(bodyV);

        // 分区 1：5 张随机单卡货架
        var cardsPanel = new PanelContainer();
        cardsPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), new Color("2E3B59"), 16, 16, 12));
        bodyV.AddChild(cardsPanel);
        var cv = new VBoxContainer();
        cv.AddThemeConstantOverride("separation", 10);
        cardsPanel.AddChild(cv);
        cv.AddChild(MakeHeavyLabel("精选单卡货架", 20, StudioMaterials.TeamACyan));

        var cardShelf = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        cardShelf.AddThemeConstantOverride("separation", 18);
        cv.AddChild(cardShelf);

        for (int i = 0; i < shop.Cards.Count; i++)
        {
            int idx = i;
            var offer = shop.Cards[i];
            var card = GameApp.Db.Get(offer.CardId);

            var col = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            col.AddThemeConstantOverride("separation", 6);
            var view = new StyledCard2D(card, Card2DPreset.CollectionTile, stampText: offer.Sold ? "已售罄" : null)
            {
                CustomMinimumSize = new Vector2(216f, 306f),
                Modulate = offer.Sold ? new Color(0.55f, 0.55f, 0.55f, 0.7f) : Colors.White,
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            col.AddChild(view);

            bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
            string pTxt = offer.Sold ? "已购买" : (offer.FinalPrice < offer.BasePrice ? $"◆ {offer.FinalPrice} DP (折)" : $"◆ {offer.FinalPrice} DP");
            var buyBtn = MainMenu.MakePopActionBtn(pTxt, afford ? StudioMaterials.PopYellow : new Color("1E293B"), afford ? StudioMaterials.InkBlack : new Color("64748B"), StudioMaterials.InkBlack, height: 42f, fontSize: 17);
            buyBtn.Disabled = offer.Sold;
            buyBtn.Pressed += () =>
            {
                if (Ctrl.TryBuyShopCard(run, idx, out var err))
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    GameApp.SaveRogueRun();
                    ShowToast($"已购入「{card.Name}」！可在构筑界面加入卡组。");
                    RenderShopView();
                }
                else ShowToast(err ?? "购买失败", isError: true);
            };
            col.AddChild(buyBtn);
            cardShelf.AddChild(col);
        }

        // 下方双栏：3 包补充包 + 至多 2 件未拥有神器
        var lowerRow = new HBoxContainer();
        lowerRow.AddThemeConstantOverride("separation", 16);
        bodyV.AddChild(lowerRow);

        // 分区 2：3 包不重复补充包（最左侧限时 5 折）
        var packsPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        packsPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), StudioMaterials.TeamACyan, 16, 16, 12));
        lowerRow.AddChild(packsPanel);
        var pv = new VBoxContainer();
        pv.AddThemeConstantOverride("separation", 10);
        packsPanel.AddChild(pv);
        pv.AddChild(MakeHeavyLabel("补充包货架", 20, StudioMaterials.TeamACyan));

        var packRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        packRow.AddThemeConstantOverride("separation", 14);
        pv.AddChild(packRow);

        for (int i = 0; i < shop.Packs.Count; i++)
        {
            int idx = i;
            var offer = shop.Packs[i];
            var pDef = Cat.GetPack(offer.PackId);
            Color acc = Color.FromHtml(pDef.AccentColor);

            var pCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(276f, 240f) };
            pCard.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("182236"), offer.Sold ? new Color("334155") : acc, 14, 12, 10));

            var prow = new HBoxContainer();
            prow.AddThemeConstantOverride("separation", 12);
            pCard.AddChild(prow);

            var capPack = pDef;
            var cover = new TextureButton
            {
                TextureNormal = BoosterPack3D.LoadCoverTexture(pDef.CoverArt),
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(112f, 214f),
                TooltipText = "点击查看卡池",
                Modulate = offer.Sold ? new Color(0.45f, 0.45f, 0.45f, 0.6f) : Colors.White,
            };
            cover.Pressed += () => ShowPackPoolOverlay(capPack);
            prow.AddChild(cover);

            var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            info.AddThemeConstantOverride("separation", 6);
            prow.AddChild(info);
            info.AddChild(MakeHeavyLabel(pDef.Name, 21, Colors.White, HorizontalAlignment.Left, wrap: true));
            // 牌店售卖的包不再重复标注“牌店包”；只有角色包/敌人包这类区分信息才展示
            string kindZh = pDef.Kind switch
            {
                BoosterPackKind.Character => " · 角色包",
                BoosterPackKind.Enemy => " · 敌人包",
                _ => "",
            };
            info.AddChild(MakeBodyLabel($"{pDef.CardsPerPack} 张 / 包{kindZh}", 15, new Color("94A3B8")));
            if (offer.HalfPrice && !offer.Sold)
            {
                var halfBadge = MakeBadgeLabel("限时 5 折", new Color("3B1020"), StudioMaterials.PopRed);
                var badgeRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
                badgeRow.AddChild(halfBadge);
                info.AddChild(badgeRow);
            }
            else if (shop.SaleOffPct > 0 && !offer.Sold && offer.FinalPrice < offer.BasePrice)
            {
                var saleBadge = MakeBadgeLabel($"{(100 - shop.SaleOffPct) / 10} 折", new Color("3B1020"), StudioMaterials.PopRed);
                var badgeRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Begin };
                badgeRow.AddChild(saleBadge);
                info.AddChild(badgeRow);
            }
            info.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

            bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
            var buyBtn = MainMenu.MakePopActionBtn(offer.Sold ? "已售罄" : $"◆ {offer.FinalPrice} DP", afford ? acc : new Color("1E293B"), afford ? StudioMaterials.InkBlack : new Color("64748B"), StudioMaterials.InkBlack, height: 50f, fontSize: 19);
            buyBtn.Disabled = offer.Sold;
            buyBtn.Pressed += () =>
            {
                if (Ctrl.TryBuyShopPack(run, idx, out var err))
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    GameApp.SaveRogueRun();
                    RenderCurrentPhase();
                }
                else ShowToast(err ?? "购买失败", isError: true);
            };
            info.AddChild(buyBtn);

            // 点击卡片空白区域也可查看卡池（购买按钮会拦截点击）
            pCard.GuiInput += ev =>
            {
                if (ev is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                    ShowPackPoolOverlay(capPack);
            };
            packRow.AddChild(pCard);
        }

        // 分区 3：神器货架
        var relicsPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        relicsPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("131A2B"), StudioMaterials.PopYellow, 16, 16, 12));
        lowerRow.AddChild(relicsPanel);
        var rv = new VBoxContainer();
        rv.AddThemeConstantOverride("separation", 10);
        relicsPanel.AddChild(rv);
        rv.AddChild(MakeHeavyLabel("秘宝神器货架", 20, StudioMaterials.PopYellow));

        var relRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        relRow.AddThemeConstantOverride("separation", 12);
        rv.AddChild(relRow);

        if (shop.Relics.Count == 0)
        {
            rv.AddChild(MakeBodyLabel("你已集齐全部神器！", 18, StudioMaterials.PopGreen, HorizontalAlignment.Center));
        }
        else
        {
            for (int i = 0; i < shop.Relics.Count; i++)
            {
                int idx = i;
                var offer = shop.Relics[i];
                var rDef = Cat.GetRelic(offer.RelicId);

                var rCard = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(210f, 250f) };
                rCard.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("1D1A38"), offer.Sold ? new Color("334155") : StudioMaterials.PopYellow, 14, 12, 12));
                var rc = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                rc.AddThemeConstantOverride("separation", 8);

                rc.AddChild(MakeRelicIcon(rDef.Icon, 96f));
                rc.AddChild(MakeHeavyLabel(rDef.Name, 19, Colors.White, HorizontalAlignment.Center));
                var rDesc = MakeBodyLabel(rDef.Description, 15, new Color("CBD5E1"), HorizontalAlignment.Center, wrap: true);
                rDesc.SizeFlagsVertical = SizeFlags.ExpandFill;
                rDesc.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                rc.AddChild(rDesc);

                bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
                var buyBtn = MainMenu.MakePopActionBtn(offer.Sold ? "已装备" : $"◆ {offer.FinalPrice} DP", afford ? StudioMaterials.PopYellow : new Color("1E293B"), afford ? StudioMaterials.InkBlack : new Color("64748B"), StudioMaterials.InkBlack, height: 42f, fontSize: 17);
                buyBtn.Disabled = offer.Sold;
                buyBtn.Pressed += () =>
                {
                    if (Ctrl.TryBuyShopRelic(run, idx, GameApp.RogueMeta, out var err))
                    {
                        SoundManager.Play(this, SfxId.UiClick);
                        GameApp.SaveRogueMeta();
                        GameApp.SaveRogueRun();
                        ShowToast($"✦ 获得神器「{rDef.Name}」！");
                        RenderShopView();
                    }
                    else ShowToast(err ?? "购买失败", isError: true);
                };
                rc.AddChild(buyBtn);
                rCard.AddChild(rc);
                relRow.AddChild(rCard);
            }
        }
    }

    // ======================== 7. 通关 / 战败结算页 ========================

    private void RenderRunEndView(bool victory)
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        var meta = GameApp.RogueMeta;

        if (!victory)
        {
            RenderDefeatView(run, meta);
            return;
        }

        var center = new CenterContainer { AnchorRight = 1f, AnchorBottom = 1f };
        _contentHost.AddChild(center);

        var card = new PanelContainer { CustomMinimumSize = new Vector2(760f, 540f) };
        card.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("141B2D"), victory ? StudioMaterials.PopYellow : StudioMaterials.PopRed, 22, 30, 26));
        center.AddChild(card);

        var v = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        v.AddThemeConstantOverride("separation", 16);
        card.AddChild(v);

        v.AddChild(MakeHeavyLabel(victory ? "👑 肉鸽 8 关全通关！" : $"💀 止步第 {run.CurrentFloor} 关", 42, victory ? StudioMaterials.PopYellow : new Color("FDA4AF"), HorizontalAlignment.Center));
        v.AddChild(MakeBodyLabel(
            $"英雄：{GameApp.Db.GetHero(run.HeroId).Name}  ·  胜场：{run.BattlesWon}/8  ·  本轮累计 DP：{run.TotalDpEarned}",
            20, Colors.White, HorizontalAlignment.Center));

        int unlockedAscension = meta.GetUnlockedAscension(run.HeroId);
        if (unlockedAscension > run.Ascension)
            v.AddChild(MakeHeavyLabel($"该英雄已解锁至进阶 {unlockedAscension}", 24, StudioMaterials.PopYellow, HorizontalAlignment.Center));

        string relicStr = run.OwnedRelicIds.Count > 0
            ? string.Join(" / ", run.OwnedRelicIds.Select(id => Cat.TryGetRelic(id)?.Name ?? id))
            : "无";
        v.AddChild(MakeBodyLabel($"获得神器：{relicStr}", 18, StudioMaterials.TeamACyan, HorizontalAlignment.Center, wrap: true));

        var mythicsOwned = run.Collection.Keys.Where(id => GameApp.Db.TryGet(id, out var c) && c.Rarity == Rarity.Mythic)
            .Select(id => GameApp.Db.Get(id).Name).ToList();
        v.AddChild(MakeBodyLabel($"获得神话牌：{(mythicsOwned.Count > 0 ? string.Join(" / ", mythicsOwned) : "无")}", 18, new Color("FDA4AF"), HorizontalAlignment.Center, wrap: true));

        v.AddChild(new HSeparator());
        v.AddChild(MakeBodyLabel(
            $"元进度统计 (meta.json)：总挑战 {meta.TotalRuns} 次 · 总通关 {meta.TotalVictories} 次 · 历史最高第 {meta.HighestFloorReached} 关 · 图鉴神器 {meta.DiscoveredRelicIds.Count}/12 · 神话牌 {meta.DiscoveredMythicIds.Count}/9",
            16, new Color("94A3B8"), HorizontalAlignment.Center, wrap: true));

        var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddThemeConstantOverride("separation", 20);
        v.AddChild(btnRow);

        var retryBtn = MainMenu.MakePopActionBtn("🔄 开始新冒险", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 56f, fontSize: 23);
        retryBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            RenderHeroSelection();
        };
        btnRow.AddChild(retryBtn);

        var homeBtn = MainMenu.MakePopActionBtn("返回主菜单", new Color("1E293B"), Colors.White, StudioMaterials.TeamACyan, height: 56f, fontSize: 23);
        homeBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        btnRow.AddChild(homeBtn);
    }

    // ======================== 战败死亡结算（复盘） ========================

    private void RenderDefeatView(RunState run, RogueMetaProgress meta)
    {
        var d = run.Defeat;
        var enemy = string.IsNullOrEmpty(run.ActiveEnemyId) ? null : Cat.TryGetEnemy(run.ActiveEnemyId);
        string enemyName = d?.EnemyName ?? enemy?.Name ?? "未知对手";
        string enemyTitle = d?.EnemyTitle ?? enemy?.Title ?? "";
        string enemyHeroId = d?.EnemyHeroId ?? enemy?.HeroId ?? run.HeroId;
        string enemyAvatar = d?.EnemyAvatarArt ?? enemy?.AvatarArt ?? "";
        var enemyHeroDef = GameApp.Db.GetHero(enemyHeroId);
        string skillName = d?.EnemyHeroPowerName ?? enemy?.HeroPower?.Name ?? enemyHeroDef.HeroPower.Name;
        string skillText = d?.EnemyHeroPowerText ?? enemy?.HeroPower?.Text ?? enemyHeroDef.HeroPower.Text;
        bool skillPassive = d?.EnemyHeroPowerPassive ?? (enemy?.HeroPower?.Passive ?? enemyHeroDef.HeroPower.Passive);
        int skillCost = d?.EnemyHeroPowerCost ?? (enemy?.HeroPower?.Cost ?? enemyHeroDef.HeroPower.Cost);
        string cause = d?.Cause ?? "英雄生命归零。";
        int playerHp = d?.PlayerHp ?? 0;
        int playerMaxHp = d?.PlayerMaxHp ?? 0;
        int enemyHp = d?.EnemyHpLeft ?? 0;

        var scroll = new ScrollContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        _contentHost.AddChild(scroll);

        var margin = new MarginContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_left", 120);
        margin.AddThemeConstantOverride("margin_right", 120);
        margin.AddThemeConstantOverride("margin_top", 24);
        margin.AddThemeConstantOverride("margin_bottom", 24);
        scroll.AddChild(margin);

        var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        col.AddThemeConstantOverride("separation", 14);
        margin.AddChild(col);

        col.AddChild(MakeHeavyLabel("💀 冒险失败 · 死亡结算", 40, new Color("FDA4AF"), HorizontalAlignment.Center));
        col.AddChild(MakeBodyLabel(
            $"英雄：{GameApp.Db.GetHero(run.HeroId).Name}  ·  止步第 {run.CurrentFloor} 关  ·  胜场 {run.BattlesWon}/8  ·  累计 DP {run.TotalDpEarned}",
            20, Colors.White, HorizontalAlignment.Center));

        // 1) 击败你的敌人：头像 / 名称 / 决斗技能
        var enemyPanel = new PanelContainer();
        enemyPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("151C2E"), StudioMaterials.TeamBMagenta, 20, 20, 16));
        col.AddChild(enemyPanel);

        var erow = new HBoxContainer();
        erow.AddThemeConstantOverride("separation", 20);
        enemyPanel.AddChild(erow);

        var portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(132f, 132f) };
        portraitFrame.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(StudioMaterials.InkBlack, StudioMaterials.TeamBMagenta, 16, 4, 4));
        portraitFrame.AddChild(new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(!string.IsNullOrEmpty(enemyAvatar) ? enemyAvatar : enemyHeroDef.Art),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            CustomMinimumSize = new Vector2(124f, 124f),
        });
        erow.AddChild(portraitFrame);

        var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        infoCol.AddThemeConstantOverride("separation", 6);
        infoCol.AddChild(MakeHeavyLabel(enemyName, 30, Colors.White));
        if (!string.IsNullOrEmpty(enemyTitle))
            infoCol.AddChild(MakeBodyLabel(enemyTitle, 17, new Color("94A3B8")));
        var badges = new HBoxContainer();
        badges.AddThemeConstantOverride("separation", 10);
        badges.AddChild(MakeBadgeLabel($"♥ 剩余生命 {enemyHp}", new Color("3B1020"), new Color("FDA4AF")));
        badges.AddChild(MakeBadgeLabel($"你的生命 {playerHp}/{playerMaxHp}", new Color("15243A"), StudioMaterials.TeamACyan));
        infoCol.AddChild(badges);

        var skillPanel = new PanelContainer();
        skillPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("10192A"), StudioMaterials.TeamACyan, 12, 14, 10));
        var skCol = new VBoxContainer();
        skCol.AddThemeConstantOverride("separation", 4);
        skCol.AddChild(MakeHeavyLabel($"决斗技能：{skillName} ({(skillPassive ? "被动" : $"{skillCost} 费")})", 19, StudioMaterials.TeamACyan));
        skCol.AddChild(MakeBodyLabel(skillText, 16, new Color("E2E8F0"), wrap: true));
        skillPanel.AddChild(skCol);
        infoCol.AddChild(skillPanel);
        erow.AddChild(infoCol);

        // 2) 死因
        var causePanel = new PanelContainer();
        causePanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("2A0F19"), new Color("FB7185"), 16, 18, 12));
        col.AddChild(causePanel);
        var causeCol = new VBoxContainer();
        causeCol.AddThemeConstantOverride("separation", 4);
        causeCol.AddChild(MakeHeavyLabel("☠ 死因", 20, new Color("FDA4AF")));
        causeCol.AddChild(MakeBodyLabel(cause, 22, Colors.White, wrap: true));
        causePanel.AddChild(causeCol);

        // 3) 本局统计
        var statsPanel = new PanelContainer();
        statsPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("0F1626"), new Color("334155"), 16, 18, 14));
        col.AddChild(statsPanel);
        var statsCol = new VBoxContainer();
        statsCol.AddThemeConstantOverride("separation", 10);
        statsPanel.AddChild(statsCol);
        statsCol.AddChild(MakeHeavyLabel("📊 本局统计", 22, StudioMaterials.PopYellow));
        var grid = new GridContainer { Columns = 4, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 10);
        var stats = new (string Label, string Value)[]
        {
            ("回合数", (d?.TurnsTaken ?? 0).ToString()),
            ("打出随从", (d?.MinionsPlayed ?? 0).ToString()),
            ("施放法术", (d?.SpellsPlayed ?? 0).ToString()),
            ("触发陷阱", (d?.TrapsTriggered ?? 0).ToString()),
            ("融合召唤", (d?.FusionsSummoned ?? 0).ToString()),
            ("造成伤害", (d?.DamageDealt ?? 0).ToString()),
            ("承受伤害", (d?.DamageTaken ?? 0).ToString()),
            ("溢出伤害", (d?.OverkillDamage ?? 0).ToString()),
        };
        foreach (var (label, value) in stats)
            grid.AddChild(MakeStatCell(label, value));
        statsCol.AddChild(grid);

        // 4) 本局收获
        string relicStr = run.OwnedRelicIds.Count > 0
            ? string.Join(" / ", run.OwnedRelicIds.Select(id => Cat.TryGetRelic(id)?.Name ?? id))
            : "无";
        var mythicsOwned = run.Collection.Keys.Where(id => GameApp.Db.TryGet(id, out var c) && c.Rarity == Rarity.Mythic)
            .Select(id => GameApp.Db.Get(id).Name).ToList();
        col.AddChild(MakeBodyLabel($"获得神器：{relicStr}", 18, StudioMaterials.TeamACyan, HorizontalAlignment.Center, wrap: true));
        col.AddChild(MakeBodyLabel($"获得神话牌：{(mythicsOwned.Count > 0 ? string.Join(" / ", mythicsOwned) : "无")}", 18, new Color("FDA4AF"), HorizontalAlignment.Center, wrap: true));

        col.AddChild(new HSeparator());
        col.AddChild(MakeBodyLabel(
            $"元进度统计 (meta.json)：总挑战 {meta.TotalRuns} 次 · 总通关 {meta.TotalVictories} 次 · 历史最高第 {meta.HighestFloorReached} 关 · 图鉴神器 {meta.DiscoveredRelicIds.Count}/12 · 神话牌 {meta.DiscoveredMythicIds.Count}/9",
            16, new Color("94A3B8"), HorizontalAlignment.Center, wrap: true));

        var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddThemeConstantOverride("separation", 18);
        col.AddChild(btnRow);

        var reviewBtn = MainMenu.MakePopActionBtn("📚 浏览收藏与构筑", new Color("1E293B"), Colors.White, StudioMaterials.TeamACyan, height: 54f, fontSize: 22);
        reviewBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            ShowRunReviewOverlay(run);
        };
        btnRow.AddChild(reviewBtn);

        var retryBtn = MainMenu.MakePopActionBtn("🔄 开始新冒险", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 54f, fontSize: 22);
        retryBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            RenderHeroSelection();
        };
        btnRow.AddChild(retryBtn);

        var homeBtn = MainMenu.MakePopActionBtn("返回主菜单", new Color("1E293B"), Colors.White, StudioMaterials.TeamACyan, height: 54f, fontSize: 22);
        homeBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        btnRow.AddChild(homeBtn);
    }

    private static PanelContainer MakeStatCell(string label, string value)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("141C2E"), new Color("2B3A55"), 12, 12, 8));
        var v = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        v.AddThemeConstantOverride("separation", 0);
        v.AddChild(MakeHeavyLabel(value, 26, Colors.White, HorizontalAlignment.Center));
        v.AddChild(MakeBodyLabel(label, 15, new Color("94A3B8"), HorizontalAlignment.Center));
        panel.AddChild(v);
        return panel;
    }

    /// <summary>战败复盘：浏览当前收藏与 4 套卡组构筑。</summary>
    private void ShowRunReviewOverlay(RunState run)
    {
        foreach (var ch in _packPoolOverlay.GetChildren()) ch.QueueFree();

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var panel = new PanelContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            OffsetLeft = 48f + safeX, OffsetTop = 36f, OffsetRight = -(48f + safeX), OffsetBottom = -36f,
        };
        panel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("111827"), StudioMaterials.PopYellow, 20, 22, 18));
        _packPoolOverlay.AddChild(panel);

        var rootV = new VBoxContainer();
        rootV.AddThemeConstantOverride("separation", 12);
        panel.AddChild(rootV);

        int totalCards = run.Collection.Values.Sum();
        var headRow = new HBoxContainer();
        headRow.AddThemeConstantOverride("separation", 12);
        headRow.AddChild(MakeHeavyLabel("📚 复盘 · 收藏与构筑", 26, Colors.White));
        headRow.AddChild(MakeBadgeLabel($"收藏 {run.Collection.Count} 种 / {totalCards} 张", new Color("15243A"), StudioMaterials.TeamACyan));
        headRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var closeBtn = MainMenu.MakePopActionBtn("关闭", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 19);
        closeBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _packPoolOverlay.Visible = false;
        };
        headRow.AddChild(closeBtn);
        rootV.AddChild(headRow);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rootV.AddChild(scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12);
        scroll.AddChild(body);

        body.AddChild(MakeHeavyLabel($"收藏（{run.Collection.Count} 种 / {totalCards} 张）", 22, StudioMaterials.TeamACyan));
        var cards = run.Collection.Keys
            .Select(id => new { Id = id, Count = run.Collection[id] })
            .Where(x => GameApp.Db.TryGet(x.Id, out _))
            .Select(x => (Card: GameApp.Db.Get(x.Id), x.Count))
            .OrderByDescending(x => (int)x.Card.Rarity)
            .ThenBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal)
            .ToList();

        if (cards.Count == 0)
        {
            body.AddChild(MakeBodyLabel("本轮没有获得任何卡牌。", 18, new Color("94A3B8")));
        }
        else
        {
            var grid = new GridContainer { Columns = 7, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 12);
            grid.AddThemeConstantOverride("v_separation", 12);
            body.AddChild(grid);
            foreach (var (card, count) in cards)
            {
                var view = new StyledCard2D(card, Card2DPreset.CollectionTile, countBadge: count)
                {
                    CustomMinimumSize = new Vector2(176f, 250f),
                };
                CardDef capCard = card;
                _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
                grid.AddChild(view);
            }
        }

        body.AddChild(new HSeparator());
        body.AddChild(MakeHeavyLabel($"卡组构筑（共享收藏 · 最多 {RunState.MaxDecks} 套）", 22, StudioMaterials.TeamACyan));

        for (int i = 0; i < run.Decks.Count; i++)
        {
            var deck = run.Decks[i];
            bool active = i == run.ActiveDeckIndex;
            var deckPanel = new PanelContainer();
            deckPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("141C2E"), active ? StudioMaterials.PopYellow : new Color("334155"), 14, 14, 10));
            var dv = new VBoxContainer();
            dv.AddThemeConstantOverride("separation", 4);
            deckPanel.AddChild(dv);

            string heroName = GameApp.Db.GetHero(deck.HeroId).Name;
            dv.AddChild(MakeHeavyLabel($"卡组 {i + 1} · {deck.Name}{(active ? "（当前出战）" : "")}", 20, active ? StudioMaterials.PopYellow : Colors.White));
            dv.AddChild(MakeBodyLabel($"英雄：{heroName}  ·  主牌 {deck.CardIds.Count} 张  ·  额外 {deck.ExtraCardIds.Count} 张", 16, new Color("94A3B8")));

            string mainList = FormatDeckList(deck.CardIds);
            if (mainList.Length > 0)
                dv.AddChild(MakeBodyLabel(mainList, 16, new Color("E2E8F0"), wrap: true));
            if (deck.ExtraCardIds.Count > 0)
                dv.AddChild(MakeBodyLabel($"额外：{FormatDeckList(deck.ExtraCardIds)}", 16, StudioMaterials.TeamACyan, wrap: true));
            body.AddChild(deckPanel);
        }

        _packPoolOverlay.Visible = true;
    }

    private static string FormatDeckList(List<string> cardIds)
    {
        return string.Join("　", cardIds
            .GroupBy(id => id, StringComparer.Ordinal)
            .Select(g => new { Id = g.Key, Count = g.Count(), Def = GameApp.Db.TryGet(g.Key, out var def) ? def : null })
            .OrderByDescending(x => x.Def != null ? (int)x.Def.Rarity : -1)
            .ThenBy(x => x.Def?.Cost ?? 0)
            .ThenBy(x => x.Id, StringComparer.Ordinal)
            .Select(x => $"{x.Def?.Name ?? x.Id}×{x.Count}"));
    }

    // ======================== 自动化实景截图验收场景 ========================

    private void SetupCaptureMode(string mode)
    {
        if (mode == "hero_select")
        {
            GameApp.ActiveRogueRun = null;
            RenderHeroSelection();
            return;
        }

        var demo = Ctrl.StartNewRun("H-KAIBA", 20261129UL);
        GameApp.ActiveRogueRun = demo;

        if (mode == "pack_3d")
        {
            RenderCurrentPhase();
            _activePack3D?.SnapIdlePose();
            return;
        }

        if (mode == "pack_reveal")
        {
            var res = Ctrl.OpenNextPendingPack(demo);
            RenderOpenedCardsShowcase(res);
            return;
        }

        // 开完初始角色包（数量由 economy.json 的 initialHeroPacks 决定，当前为 5 包）
        while (demo.PendingPackIds.Count > 0)
        {
            Ctrl.OpenNextPendingPack(demo);
            Ctrl.FinishCurrentPackReveal(demo);
        }
        demo.OwnedRelicIds.AddRange(new[] { "R-04", "R-08", "R-10" });
        Ctrl.AddCardToCollection(demo, "MY-009");

        if (mode == "map_choose_enemy")
        {
            demo.Floors[0].Cleared = true;
            demo.CurrentFloor = 2;
            demo.Phase = RunPhase.ChooseEnemy;
            RenderCurrentPhase();
        }
        else if (mode == "battle_reward")
        {
            demo.CurrentFloor = 1;
            var en = Cat.GetEnemy(demo.Floors[0].CandidateEnemyIds[0]);
            demo.PendingReward = new PendingRewardState
            {
                Floor = 1,
                EnemyId = en.Id,
                EnemyName = en.Name,
                IsMythicOffer = true,
                OfferIds = new List<string> { "MY-009", "MY-005", "MY-006" },
                RewardPackIds = new List<string> { "PACK-HERO-KAIBA", en.EnemyPackId },
                DpReport = new DpReport
                {
                    Floor = 1,
                    EnemyName = en.Name,
                    TotalDp = 215,
                    Items = new List<DpBreakdownItem>
                    {
                        new() { Label = "第 1 关胜场基础奖", Amount = 70 },
                        new() { Label = "无伤完胜 (NO DAMAGE)", Amount = 60 },
                        new() { Label = "速战速决 (4 回合)", Amount = 40 },
                        new() { Label = "融合召唤演出 ×1", Amount = 25 },
                        new() { Label = "剩余生命奖励 (10 HP)", Amount = 20 },
                    },
                },
            };
            demo.Phase = RunPhase.BattleReward;
            RenderCurrentPhase();
        }
        else if (mode == "shop" || mode == "shop_pack_pool")
        {
            demo.DuelPoints = 680;
            Ctrl.GenerateShopForCurrentFloor(demo);
            demo.Phase = RunPhase.Shop;
            RenderCurrentPhase();
            if (mode == "shop_pack_pool" && demo.CurrentShop != null && demo.CurrentShop.Packs.Count > 0)
                ShowPackPoolOverlay(Cat.GetPack(demo.CurrentShop.Packs[0].PackId));
        }
        else if (mode == "deck_builder")
        {
            demo.Phase = RunPhase.ChooseEnemy;
            RenderCurrentPhase();
            OpenRogueDeckOverlay();
        }
        else if (mode == "defeat")
        {
            var en = Cat.GetEnemy(demo.Floors[0].CandidateEnemyIds[0]);
            var hp = en.HeroPower ?? GameApp.Db.GetHero(en.HeroId).HeroPower;
            demo.CurrentFloor = 3;
            demo.BattlesWon = 2;
            demo.ActiveEnemyId = en.Id;
            demo.Defeat = new DefeatReport
            {
                Floor = 3,
                EnemyId = en.Id,
                EnemyName = en.Name,
                EnemyTitle = en.Title,
                EnemyHeroId = en.HeroId,
                EnemyAvatarArt = en.AvatarArt,
                EnemyHeroPowerName = hp.Name,
                EnemyHeroPowerText = hp.Text,
                EnemyHeroPowerPassive = hp.Passive,
                EnemyHeroPowerCost = hp.Cost,
                EnemyHpLeft = 4,
                PlayerHp = 0,
                PlayerMaxHp = 20,
                Cause = "第 7 回合，被「青眼白龙」的 9 点伤害击破。",
                TurnNumber = 7,
                TurnsTaken = 7,
                MinionsPlayed = 11,
                SpellsPlayed = 4,
                TrapsTriggered = 2,
                FusionsSummoned = 1,
                DamageDealt = 22,
                DamageTaken = 20,
                OverkillDamage = 5,
                DeckCardCount = 20,
            };
            demo.Phase = RunPhase.Defeat;
            RenderCurrentPhase();
        }
    }

    // ======================== 补充包卡池列表预览浮层 ========================

    private void ShowPackPoolOverlay(BoosterPackDef pack)
    {
        SoundManager.Play(this, SfxId.UiClick);
        foreach (var ch in _packPoolOverlay.GetChildren()) ch.QueueFree();

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var panel = new PanelContainer
        {
            AnchorRight = 1f, AnchorBottom = 1f,
            OffsetLeft = 48f + safeX, OffsetTop = 36f, OffsetRight = -(48f + safeX), OffsetBottom = -36f,
        };
        Color accent = Color.FromHtml(pack.AccentColor);
        panel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("111827"), accent, 20, 22, 18));
        _packPoolOverlay.AddChild(panel);

        var rootV = new VBoxContainer();
        rootV.AddThemeConstantOverride("separation", 14);
        panel.AddChild(rootV);

        // 标题与稀有度分布统计 + 关闭按钮
        var cards = pack.CardIds
            .Distinct(StringComparer.Ordinal)
            .Where(id => GameApp.Db.TryGet(id, out _))
            .Select(id => GameApp.Db.Get(id))
            .OrderByDescending(c => (int)c.Rarity)
            .ThenBy(c => c.Cost)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();

        var headRow = new HBoxContainer();
        headRow.AddThemeConstantOverride("separation", 12);
        rootV.AddChild(headRow);

        headRow.AddChild(MakeHeavyLabel($"{pack.Name} · 收录卡池 ({cards.Count} 张)", 26, Colors.White));
        int cntL = cards.Count(c => c.Rarity == Rarity.Legendary);
        int cntE = cards.Count(c => c.Rarity == Rarity.Epic);
        int cntR = cards.Count(c => c.Rarity == Rarity.Rare);
        int cntC = cards.Count(c => c.Rarity == Rarity.Common);
        if (cntL > 0) headRow.AddChild(MakeBadgeLabel($"传说 {cntL}", new Color("2B2108"), StudioMaterials.RarityLegendary));
        if (cntE > 0) headRow.AddChild(MakeBadgeLabel($"史诗 {cntE}", new Color("241236"), StudioMaterials.RarityEpic));
        if (cntR > 0) headRow.AddChild(MakeBadgeLabel($"稀有 {cntR}", new Color("0E243C"), StudioMaterials.RarityRare));
        if (cntC > 0) headRow.AddChild(MakeBadgeLabel($"普通 {cntC}", new Color("1E293B"), new Color("CBD5E1")));
        headRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        var closeBtn = MainMenu.MakePopActionBtn("关闭", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 19);
        closeBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _packPoolOverlay.Visible = false;
        };
        headRow.AddChild(closeBtn);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        rootV.AddChild(scroll);

        var grid = new GridContainer { Columns = 6, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 14);
        scroll.AddChild(grid);

        foreach (var card in cards)
        {
            int owned = Run != null ? Ctrl.GetOwnedCount(Run, card.Id) : 0;
            var view = new StyledCard2D(card, Card2DPreset.CollectionTile, countBadge: owned)
            {
                CustomMinimumSize = new Vector2(204f, 290f),
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            grid.AddChild(view);
        }

        _packPoolOverlay.Visible = true;
    }

    // ======================== UI 样式辅助 ========================

    private static StyleBoxFlat MakeDarkPanelStyle(Color bg, Color border, int radius, int padX, int padY) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 3,
        CornerRadiusTopLeft = radius, CornerRadiusTopRight = radius,
        CornerRadiusBottomLeft = radius, CornerRadiusBottomRight = radius,
        ContentMarginLeft = padX, ContentMarginRight = padX,
        ContentMarginTop = padY, ContentMarginBottom = padY,
    };

    private static Texture2D? LoadHeroPortrait(HeroDef hero)
    {
        var tex = AcrylicActors.LoadCardArt(hero.Art);
        if (tex != null) return tex;
        string sigName = hero.Id switch
        {
            "H-KAIBA" => "青眼白龙",
            "H-YUGI" => "黑魔术师",
            "H-JOEY" => "真红眼黑龙",
            "H-ANZU" => "圣精灵",
            "H-KYARU" => "黑魔术师",
            _ => "青眼白龙",
        };
        var sig = GameApp.Db.FindByName(sigName);
        return sig != null ? AcrylicActors.LoadCardArt(sig.Art) : null;
    }

    private static Label MakeHeavyLabel(string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left, bool wrap = false)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        };
        if (wrap) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private static Label MakeBodyLabel(string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left, bool wrap = false)
    {
        var l = new Label
        {
            Text = text,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
        };
        if (wrap) l.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        return l;
    }

    private static Label MakeBadgeLabel(string text, Color bg, Color fg)
    {
        var l = new Label { Text = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        l.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        l.AddThemeFontSizeOverride("font_size", 17);
        l.AddThemeColorOverride("font_color", fg);
        l.AddThemeStyleboxOverride("normal", MakeDarkPanelStyle(bg, fg with { A = 0.65f }, 10, 12, 5));
        return l;
    }

    /// <summary>神器图标：优先用 relics.json 里的 icon（res://assets/relics/*.webp），缺图时退回 ✦ 字符。</summary>
    private static Control MakeRelicIcon(string iconPath, float size)
    {
        var tex = AcrylicActors.LoadCardArt(iconPath);
        if (tex == null)
            return MakeHeavyLabel("✦", (int)(size * 0.55f), StudioMaterials.PopYellow, HorizontalAlignment.Center);

        return new TextureRect
        {
            Texture = tex,
            CustomMinimumSize = new Vector2(size, size),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
        };
    }
}
