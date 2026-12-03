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
/// 单人肉鸽闯关主场景（二次元潮玩 Urban Pop Designer Toy 统一视觉版）：
/// - 极简盲盒英雄立牌选择 → 二级进阶与技能档案确认 → 3D 撕补充包与 5 卡 3 行直读揭示 →
///   8 关街机路线与通缉令选敌 → 共用 ToyDeckWorkbench 四卡组工作台 → 街机小票战后结算 →
///   单屏完整 3 行描述潮玩牌店（3D 阶梯层板 + 爆炸折扣贴纸 + 亚克力手办神器盒）。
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
    private PanelContainer _toastBanner = null!;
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

    // 肉鸽 4 卡组工作台内部状态
    private int _editDeckIdx;
    private ToyDeckWorkbench? _rogueWorkbench;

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
            if (_toastTimer <= 0f) _toastBanner.Visible = false;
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
        _toastLbl.AddThemeColorOverride("font_color", isError ? new Color("FF8FA3") : ToyUiKit.PopYellow);
        _toastBanner.Visible = true;
        _toastTimer = 3.0f;
    }

    private void BuildShellUi()
    {
        AddChild(ToyUiKit.CreateScreenChassis());

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        var rootVBox = new VBoxContainer();
        rootVBox.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        rootVBox.AddThemeConstantOverride("separation", 8);
        AddChild(rootVBox);

        // 顶部墨黑潮玩机能状态顶栏（紧凑 54px 高，为下方单屏牌店释放充足纵向空间）
        var topPanel = new PanelContainer { CustomMinimumSize = new Vector2(0f, 54f) };
        topPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = ToyUiKit.HeaderInk,
            BorderColor = ToyUiKit.ComicInk,
            BorderWidthBottom = 4,
            ContentMarginLeft = 20f + safeX,
            ContentMarginRight = 20f + safeX,
            ContentMarginTop = 6f,
            ContentMarginBottom = 6f,
        });
        rootVBox.AddChild(topPanel);
        _topBar = topPanel;

        var topRow = new HBoxContainer();
        topRow.AddThemeConstantOverride("separation", 10);
        topPanel.AddChild(topRow);

        _topHeroLbl = ToyUiKit.MakeTitleLabel("单人冒险", 22, ToyUiKit.PopYellow);
        topRow.AddChild(_topHeroLbl);

        _topFloorLbl = ToyUiKit.MakePillBadge("第 1/8 关", new Color("1E273B"), ToyUiKit.ElectricCyan, new Color("38BDF8"), fontSize: 15);
        topRow.AddChild(_topFloorLbl);

        _topAscensionLbl = ToyUiKit.MakePillBadge("进阶 0", new Color("1E273B"), Colors.White, new Color("475569"), fontSize: 15);
        topRow.AddChild(_topAscensionLbl);

        _topDpLbl = ToyUiKit.MakePillBadge("◆ 0 DP", ToyUiKit.PopYellow, ToyUiKit.ComicInk, ToyUiKit.ComicInk, fontSize: 16);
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

        _topDeckBtn = ToyUiKit.MakeKeycapButton("📚 构筑", ToyBtnVariant.ElectricCyan, height: 40f, fontSize: 17);
        _topDeckBtn.Pressed += OpenRogueDeckOverlay;
        topRow.AddChild(_topDeckBtn);

        _topBackBtn = ToyUiKit.MakeKeycapButton("← 主菜单", ToyBtnVariant.DarkSlate, height: 40f, fontSize: 17);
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

        // 主体内容宿主（带左右安全区内边距）
        var bodyMargin = new MarginContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        bodyMargin.AddThemeConstantOverride("margin_left", (int)(18f + safeX));
        bodyMargin.AddThemeConstantOverride("margin_right", (int)(18f + safeX));
        bodyMargin.AddThemeConstantOverride("margin_top", 2);
        bodyMargin.AddThemeConstantOverride("margin_bottom", 12);
        rootVBox.AddChild(bodyMargin);

        _contentHost = new Control
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        bodyMargin.AddChild(_contentHost);

        // 浮动潮玩胶囊提示条
        _toastBanner = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -360f, OffsetRight = 360f, OffsetTop = -66f, OffsetBottom = -18f,
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _toastBanner.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, ToyUiKit.PopYellow, radius: 14, padX: 18, padY: 8, borderW: 3));
        _toastLbl = ToyUiKit.MakeTitleLabel("", 19, ToyUiKit.PopYellow, HorizontalAlignment.Center);
        _toastBanner.AddChild(_toastLbl);
        AddChild(_toastBanner);

        // 4 卡组构筑二级全屏工作台浮层
        _deckOverlay = new Control { AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        AddChild(_deckOverlay);

        // 补充包卡池列表预览浮层
        _packPoolOverlay = new ColorRect { Color = new Color(0.04f, 0.06f, 0.11f, 0.88f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        AddChild(_packPoolOverlay);

        // 全局卡牌放大检视与关键词分框遮罩
        _inspectOverlay = new CardInspectOverlay();
        AddChild(_inspectOverlay);
    }

    private void RefreshTopBar(bool forceHeroSelect = false)
    {
        var run = forceHeroSelect ? null : Run;
        _topBackBtn.Text = _choosingAscension ? "← 英雄选择" : "← 主菜单";
        ClearNodesImmediate(_topRelicRow);

        if (run == null)
        {
            _topHeroLbl.Text = "单人冒险 · 选择决斗者";
            _topFloorLbl.Visible = false;
            _topAscensionLbl.Visible = false;
            _topDpLbl.Visible = false;
            _topDeckBtn.Visible = false;
            return;
        }

        var hero = GameApp.Db.GetHero(run.HeroId);
        _topHeroLbl.Text = run.HeroHealthBonus > 0 ? $"{hero.Name}（HP+{run.HeroHealthBonus}）" : hero.Name;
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
            var capturedRel = rel;
            var chip = ToyUiKit.CreateRelicKeychainChip(rel.Name, rel.Icon, $"{rel.Name}\n{rel.Description}");
            chip.Pressed += () => ShowToast($"✦ 神器【{capturedRel.Name}】：{capturedRel.Description}");
            _topRelicRow.AddChild(chip);
        }
    }

    private void ClearContent()
    {
        _activePack3D = null;
        _packViewportWrap = null;
        ClearNodesImmediate(_contentHost);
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

    // ======================== 1. 极简英雄选择页（仅展示英雄形象 + 名称 + 最高进阶难度） ========================

    private void RenderHeroSelection()
    {
        _choosingAscension = false;
        ClearContent();
        RefreshTopBar(forceHeroSelect: true);

        var centerV = new VBoxContainer
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        centerV.AddThemeConstantOverride("separation", 26);
        _contentHost.AddChild(centerV);

        var titleCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        titleCol.AddThemeConstantOverride("separation", 6);
        titleCol.AddChild(ToyUiKit.MakeTitleLabel("选择出战决斗者", 38, Colors.White, HorizontalAlignment.Center, outline: true));
        centerV.AddChild(titleCol);

        var heroCfgs = Cat.HeroConfigs
            .Where(c => GameApp.Db.Heroes.Any(h => h.Id == c.HeroId && h.Selectable))
            .ToList();

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 470f),
        };
        centerV.AddChild(scroll);

        var rowWrap = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        rowWrap.AddThemeConstantOverride("separation", 24);
        scroll.AddChild(rowWrap);

        foreach (var hCfg in heroCfgs)
        {
            var hero = GameApp.Db.GetHero(hCfg.HeroId);
            var pack = Cat.GetPack(hCfg.StarterPackId);
            Color accent = Color.FromHtml(pack.AccentColor);
            int maxAsc = GameApp.RogueMeta.GetUnlockedAscension(hero.Id);

            // 极简潮玩人物盲盒立牌卡：仅保留 1:1 英雄形象 + 角色名称 + 最高进阶徽章
            var standee = new PanelContainer
            {
                CustomMinimumSize = new Vector2(332f, 444f),
                MouseFilter = MouseFilterEnum.Stop,
            };
            var normalStyle = ToyUiKit.MakeCreamStageStyle(radius: 20, padX: 18, padY: 16);
            var hoverStyle = ToyUiKit.MakeCreamStageStyle(radius: 20, padX: 18, padY: 16);
            hoverStyle.BorderColor = accent;
            hoverStyle.BgColor = new Color("FAF8F1");
            standee.AddThemeStyleboxOverride("panel", normalStyle);
            rowWrap.AddChild(standee);

            var col = new VBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            col.AddThemeConstantOverride("separation", 12);
            standee.AddChild(col);

            // 顶部角色代表色识别细条
            var topAccentBar = new ColorRect
            {
                Color = accent,
                CustomMinimumSize = new Vector2(0f, 8f),
                MouseFilter = MouseFilterEnum.Ignore,
            };
            col.AddChild(topAccentBar);

            // 严格 1:1 正方形英雄形象视窗
            var artFrame = new PanelContainer
            {
                CustomMinimumSize = new Vector2(292f, 292f),
                SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            artFrame.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, ToyUiKit.ComicInk, radius: 14, padX: 4, padY: 4, borderW: 3));
            artFrame.AddChild(new TextureRect
            {
                Texture = LoadHeroPortrait(hero),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                CustomMinimumSize = new Vector2(284f, 284f),
                MouseFilter = MouseFilterEnum.Ignore,
            });
            col.AddChild(artFrame);

            // 英雄名字 + 最高进阶徽章
            var bottomBar = new HBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            bottomBar.AddThemeConstantOverride("separation", 12);
            bottomBar.AddChild(ToyUiKit.MakeTitleLabel(hero.Name, 28, ToyUiKit.ComicInk));
            bottomBar.AddChild(ToyUiKit.MakePillBadge(
                $"最高进阶 {maxAsc}",
                maxAsc > 0 ? ToyUiKit.PopYellow : ToyUiKit.ComicInk,
                maxAsc > 0 ? ToyUiKit.ComicInk : Colors.White,
                ToyUiKit.ComicInk,
                fontSize: 15));
            col.AddChild(bottomBar);

            var capCfg = hCfg;
            var capHero = hero;
            Color capAccent = accent;
            standee.MouseEntered += () => standee.AddThemeStyleboxOverride("panel", hoverStyle);
            standee.MouseExited += () => standee.AddThemeStyleboxOverride("panel", normalStyle);
            standee.GuiInput += ev =>
            {
                if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    RenderAscensionSelection(capCfg, capHero, capAccent);
                }
            };
        }
    }

    // ======================== 2. 3D 补充包撕包与 5 卡 3 行直读揭示 ========================

    private void RenderPackOpeningStage()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;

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

        var root = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        root.AddThemeConstantOverride("separation", 10);
        _contentHost.AddChild(root);

        _packTitleLbl = ToyUiKit.MakeTitleLabel(nextPack.Name, 34, Colors.White, HorizontalAlignment.Center, outline: true);
        root.AddChild(_packTitleLbl);

        var metaRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        metaRow.AddThemeConstantOverride("separation", 12);
        _packSubLbl = ToyUiKit.MakePillBadge($"待开启 {run.PendingPackIds.Count} 包", ToyUiKit.PopYellow, ToyUiKit.ComicInk, fontSize: 16);
        metaRow.AddChild(_packSubLbl);
        var capNextPack = nextPack;
        var peekPoolBtn = ToyUiKit.MakeFilterPill("🔍 查看本包卡池", active: false, height: 34f, fontSize: 15);
        peekPoolBtn.Pressed += () => ShowPackPoolOverlay(capNextPack);
        metaRow.AddChild(peekPoolBtn);
        root.AddChild(metaRow);

        var stageWrap = new Control
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(900f, 540f),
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

        _packViewportWrap.GuiInput += ev =>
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
        btnRow.AddThemeConstantOverride("separation", 16);
        root.AddChild(btnRow);

        _packActionBtn = ToyUiKit.MakeKeycapButton("⚡ 撕开补充包", ToyBtnVariant.HazardLime, height: 58f, fontSize: 24);
        _packActionBtn.CustomMinimumSize = new Vector2(290f, 58f);
        _packActionBtn.Pressed += StartRipCurrentPack;
        btnRow.AddChild(_packActionBtn);

        if (run.PendingPackIds.Count > 1)
        {
            var openAllBtn = ToyUiKit.MakeKeycapButton($"一键全开 ({run.PendingPackIds.Count} 包)", ToyBtnVariant.DarkSlate, height: 58f, fontSize: 20, customBorder: accent);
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

    private void RenderOpenedCardsShowcase(PackOpenResult res, bool instantReveal = false)
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 22);
        _contentHost.AddChild(vbox);

        vbox.AddChild(ToyUiKit.MakeTitleLabel("✦ 开包收获 ✦", 34, ToyUiKit.PopYellow, HorizontalAlignment.Center, outline: true));

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 20);
        vbox.AddChild(row);
        _packCardsRevealHost = row;

        const float cardW = 264f;
        const float cardH = 414f;

        float revealCursor = 0.12f;
        float revealEnd = 0.12f;
        for (int i = 0; i < res.Pulls.Count; i++)
        {
            var pull = res.Pulls[i];
            var card = GameApp.Db.Get(pull.CardId);

            var shakeHost = new Control { CustomMinimumSize = new Vector2(cardW, cardH) };
            row.AddChild(shakeHost);
            var fx = new Control { Size = new Vector2(cardW, cardH) };
            shakeHost.AddChild(fx);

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
                    glows.Add(MakePackGlow(rarityCol, spreads[g], spreads[g] + 4f, alphas[Math.Min(g, alphas.Length - 1)], cardW, cardH));
                for (int g = glows.Count - 1; g >= 0; g--)
                {
                    glows[g].Visible = instantReveal;
                    fx.AddChild(glows[g]);
                }
            }

            var back = new Panel { Position = Vector2.Zero, Size = new Vector2(cardW, cardH), Visible = !instantReveal };
            back.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("111827"), new Color("3B4A66"), radius: 16, padX: 0, padY: 0, borderW: 3));
            var qMark = ToyUiKit.MakeTitleLabel("?", 96, new Color("3B4A66"), HorizontalAlignment.Center);
            qMark.SetAnchorsPreset(LayoutPreset.FullRect);
            qMark.MouseFilter = MouseFilterEnum.Ignore;
            back.AddChild(qMark);
            fx.AddChild(back);

            int owned = Ctrl.GetOwnedCount(run, card.Id);
            string dockTag = pull.ConvertedToDp ? $"满编折算 +{pull.DustDp} DP" : $"收藏持有 ×{owned}";
            string? stamp = pull.ConvertedToDp ? $"+{pull.DustDp} DP" : null;

            var cardView = new StyledCard2D(
                card,
                Card2DPreset.PopupChoice,
                stampText: stamp,
                isSelectedHighlight: card.Rarity is Rarity.Legendary or Rarity.Epic or Rarity.Mythic,
                bottomDockTag: dockTag)
            {
                CustomMinimumSize = new Vector2(cardW, cardH),
                Position = Vector2.Zero,
                Size = new Vector2(cardW, cardH),
                PivotOffset = new Vector2(cardW * 0.5f, cardH * 0.5f),
                Visible = instantReveal,
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(cardView, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            fx.AddChild(cardView);

            if (!instantReveal)
            {
                float shakeDur = card.Rarity switch
                {
                    Rarity.Legendary or Rarity.Mythic => 0.9f,
                    Rarity.Epic => 0.4f,
                    _ => 0f,
                };
                SchedulePackCardReveal(fx, glows, back, cardView, revealCursor, shakeDur, card.Rarity);
                revealEnd = Math.Max(revealEnd, revealCursor + shakeDur + 0.20f);
                revealCursor += 0.10f;
            }
        }

        string btnTxt = run.PendingPackIds.Count > 0
            ? $"收下并开启下一包 (剩余 {run.PendingPackIds.Count} 包)"
            : run.Phase == RunPhase.OpeningInitialPacks
                ? "✓ 完成开包 · 进入第 1 关"
                : run.Phase == RunPhase.OpeningShopPack
                    ? "✓ 收下并返回牌店"
                    : run.CurrentFloor >= RunState.TotalFloors ? "✓ 收下 · 查看通关结算" : "✓ 收下 · 进入决斗者牌店";

        var contBtn = ToyUiKit.MakeKeycapButton(btnTxt, ToyBtnVariant.HazardLime, height: 58f, fontSize: 23);
        contBtn.CustomMinimumSize = new Vector2(420f, 58f);
        contBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        if (!instantReveal)
        {
            contBtn.Modulate = new Color(1f, 1f, 1f, 0f);
            contBtn.MouseFilter = MouseFilterEnum.Ignore;
        }
        contBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            Ctrl.FinishCurrentPackReveal(run);
            if (run.Phase == RunPhase.Victory)
            {
                Ctrl.RecordRunToMeta(run, GameApp.RogueMeta, victory: true);
                GameApp.SaveRogueMeta();
                GameApp.ClearRogueRun();
                GameApp.ActiveRogueRun = run;
            }
            else
            {
                GameApp.SaveRogueRun();
            }
            RenderCurrentPhase();
        };
        vbox.AddChild(contBtn);

        if (!instantReveal)
        {
            var btnTw = contBtn.CreateTween();
            btnTw.TweenInterval(revealEnd + 0.15f);
            btnTw.TweenCallback(Callable.From(() =>
            {
                contBtn.MouseFilter = MouseFilterEnum.Stop;
                var fade = contBtn.CreateTween();
                fade.TweenProperty(contBtn, "modulate:a", 1f, 0.18f);
            }));
        }
    }

    private static Panel MakePackGlow(Color color, int shadowSize, float pad, float alpha, float w, float h)
    {
        var glow = new Panel
        {
            MouseFilter = MouseFilterEnum.Ignore,
            Position = new Vector2(-pad, -pad),
            Size = new Vector2(w + pad * 2f, h + pad * 2f),
            Modulate = new Color(1f, 1f, 1f, alpha),
        };
        glow.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(color.R, color.G, color.B, 0.04f),
            ShadowColor = new Color(color.R, color.G, color.B, 0.65f),
            ShadowSize = shadowSize,
            CornerRadiusTopLeft = 24,
            CornerRadiusTopRight = 24,
            CornerRadiusBottomLeft = 24,
            CornerRadiusBottomRight = 24,
        });
        return glow;
    }

    private void SchedulePackCardReveal(Control fx, List<Panel> glows, Panel back, StyledCard2D view, float startAt, float shakeDur, Rarity rarity)
    {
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
            float amp = 1.4f + 10f * t * t;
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
            }, pitchScale: rarity == Rarity.Rare ? 1.3f : 1f);
        }));
        tw.TweenProperty(view, "scale", Vector2.One, 0.20f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() =>
        {
            if (glows.Count > 0)
            {
                var pulse = glows[0].CreateTween().SetLoops();
                pulse.TweenProperty(glows[0], "modulate:a", 1f, 0.6f);
                pulse.TweenProperty(glows[0], "modulate:a", 0.5f, 0.6f);
            }
        }));
    }

    // ======================== 3. 8 关街机路线图与潮玩通缉令选敌页 ========================

    private void RenderFloorMapAndEnemies()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        int floor = run.CurrentFloor;
        var node = run.Floors[floor - 1];

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        vbox.AddThemeConstantOverride("separation", 12);
        _contentHost.AddChild(vbox);

        // 顶部 8 关街机地铁站路线条
        var mapPanel = new PanelContainer();
        mapPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("141926"), ToyUiKit.ComicInk, radius: 14, padX: 14, padY: 10, borderW: 3));
        vbox.AddChild(mapPanel);

        var mapRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        mapRow.AddThemeConstantOverride("separation", 8);
        mapPanel.AddChild(mapRow);

        for (int f = 1; f <= RunState.TotalFloors; f++)
        {
            var fn = run.Floors[f - 1];
            bool isCur = f == floor;
            bool isBoss = f == RunState.TotalFloors;
            Color bg = fn.Cleared ? new Color("153828") : isCur ? ToyUiKit.PopYellow : (isBoss ? new Color("311626") : new Color("1E2638"));
            Color fg = isCur ? ToyUiKit.ComicInk : (fn.Cleared ? ToyUiKit.HazardLime : (isBoss ? new Color("FDA4AF") : new Color("94A3B8")));
            Color bd = isCur ? ToyUiKit.ComicInk : (fn.Cleared ? ToyUiKit.HazardLime : (isBoss ? ToyUiKit.DockCoral : new Color("334155")));

            string icon = fn.Cleared ? "✓" : isBoss ? "👑" : isCur ? "⚔" : "●";
            var pill = ToyUiKit.MakePillBadge($"{icon} 第 {f} 关", bg, fg, bd, fontSize: 16);
            pill.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            pill.CustomMinimumSize = new Vector2(0f, 40f);
            mapRow.AddChild(pill);
        }

        string pickHint = node.CandidateEnemyIds.Count == 1
            ? (floor == RunState.TotalFloors ? "👑 最终决战 · 迎战第 8 关终极 BOSS" : $"⚔ 第 {floor} 关 · 迎战对手")
            : $"⚔ 第 {floor} 关 · 选择一名对手迎战";
        vbox.AddChild(ToyUiKit.MakeTitleLabel(pickHint, 26, Colors.White, HorizontalAlignment.Center, outline: true));

        // 中部：潮玩通缉令对手档案卡（暖米白盲盒展板 + 墨黑斜切角标）
        var enemyRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsVertical = SizeFlags.ExpandFill };
        enemyRow.AddThemeConstantOverride("separation", 28);
        vbox.AddChild(enemyRow);

        var activeDeck = run.Decks[Math.Clamp(run.ActiveDeckIndex, 0, run.Decks.Count - 1)];
        var deckErrors = Ctrl.ValidateRogueDeck(run, activeDeck);

        foreach (var eid in node.CandidateEnemyIds)
        {
            var en = Cat.GetEnemy(eid);
            var enPack = !string.IsNullOrEmpty(en.EnemyPackId) ? Cat.TryGetPack(en.EnemyPackId) : null;
            var hpDef = en.HeroPower ?? GameApp.Db.GetHero(en.HeroId).HeroPower;
            bool isBoss = floor == RunState.TotalFloors;

            var (dossierPanel, ec) = ToyUiKit.CreateCreamStagePanel(
                isBoss ? "终极 BOSS 通缉令" : "对手情报档案",
                padX: 20, padY: 16, showHalftone: true);
            dossierPanel.CustomMinimumSize = new Vector2(560f, 440f);
            dossierPanel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            enemyRow.AddChild(dossierPanel);

            // 敌方 1:1 头像 + 名称 + 血量/牌库胶囊
            var topE = new HBoxContainer();
            topE.AddThemeConstantOverride("separation", 16);
            ec.AddChild(topE);

            var portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(120f, 120f) };
            portraitFrame.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, isBoss ? ToyUiKit.DockCoral : ToyUiKit.ComicInk, radius: 14, padX: 4, padY: 4, borderW: 3));
            portraitFrame.AddChild(new TextureRect
            {
                Texture = AcrylicActors.LoadCardArt(!string.IsNullOrEmpty(en.AvatarArt) ? en.AvatarArt : GameApp.Db.GetHero(en.HeroId).Art),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                CustomMinimumSize = new Vector2(112f, 112f),
            });
            topE.AddChild(portraitFrame);

            var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            infoCol.AddThemeConstantOverride("separation", 6);
            infoCol.AddChild(ToyUiKit.MakeTitleLabel(en.Name, 28, ToyUiKit.ComicInk));
            if (!string.IsNullOrEmpty(en.Title))
                infoCol.AddChild(ToyUiKit.MakeBodyLabel(en.Title, 15, ToyUiKit.TextMutedOnCream));

            var statRow = new HBoxContainer();
            statRow.AddThemeConstantOverride("separation", 8);
            int enemyHealth = en.HeroHealth + RogueAscension.GetEnemyHealthBonus(run.Ascension, floor);
            statRow.AddChild(ToyUiKit.MakePillBadge($"♥ 生命 {enemyHealth}", new Color("E11D48"), Colors.White, ToyUiKit.ComicInk, fontSize: 15));
            statRow.AddChild(ToyUiKit.MakePillBadge($"牌库 {en.Deck.Count} 张", ToyUiKit.ComicInk, ToyUiKit.ElectricCyan, ToyUiKit.ComicInk, fontSize: 15));
            infoCol.AddChild(statRow);
            topE.AddChild(infoCol);

            // 敌方决斗技能暗色嵌入式铭牌
            var skillPanel = new PanelContainer();
            skillPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("161D2E"), ToyUiKit.ComicInk, radius: 12, padX: 12, padY: 8, borderW: 2));
            var skCol = new VBoxContainer();
            skCol.AddThemeConstantOverride("separation", 3);
            string skCost = hpDef.Passive ? "被动" : $"{hpDef.Cost} 费";
            skCol.AddChild(ToyUiKit.MakeTitleLabel($"⚡ 决斗技能：{hpDef.Name}（{skCost}）", 17, ToyUiKit.ElectricCyan));
            skCol.AddChild(ToyUiKit.MakeBodyLabel(hpDef.Text, 15, new Color("E2E8F0"), wrap: true));
            skillPanel.AddChild(skCol);
            ec.AddChild(skillPanel);

            if (en.SpecialRules.Count > 0)
            {
                var srPanel = new PanelContainer();
                srPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("2D1322"), ToyUiKit.DockCoral, radius: 12, padX: 12, padY: 8, borderW: 2));
                string srText = string.Join("\n", en.SpecialRules.Select(r => $"★ 战场规则：{r.Description}"));
                srPanel.AddChild(ToyUiKit.MakeBodyLabel(srText, 15, new Color("FFE4E6"), wrap: true));
                ec.AddChild(srPanel);
            }

            if (enPack != null)
            {
                var capEnPack = enPack;
                var dropBox = new PanelContainer();
                dropBox.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("1C2334"), ToyUiKit.ComicInk, radius: 12, padX: 12, padY: 8, borderW: 2));
                var dRow = new HBoxContainer();
                dRow.AddThemeConstantOverride("separation", 12);
                dropBox.AddChild(dRow);

                dRow.AddChild(new TextureRect
                {
                    Texture = BoosterPack3D.LoadCoverTexture(enPack.CoverArt),
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    CustomMinimumSize = new Vector2(46f, 68f),
                });
                var dInfo = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
                dInfo.AddThemeConstantOverride("separation", 2);
                dInfo.AddChild(ToyUiKit.MakeTitleLabel($"战利品：{enPack.Name}", 16, ToyUiKit.PopYellow));
                dInfo.AddChild(ToyUiKit.MakeBodyLabel("获胜后掉落 1 包专属补充包", 13, ToyUiKit.TextMutedOnDark));
                dRow.AddChild(dInfo);

                var poolBtn = ToyUiKit.MakeFilterPill("🔍 卡池", active: false, height: 34f, fontSize: 14);
                poolBtn.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                poolBtn.Pressed += () => ShowPackPoolOverlay(capEnPack);
                dRow.AddChild(poolBtn);
                ec.AddChild(dropBox);
            }

            ec.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

            string targetEnemyId = eid;
            var fightBtn = ToyUiKit.MakeKeycapButton(
                deckErrors.Count == 0 ? "⚔ 迎战对手" : "⚠ 先补齐出战卡组",
                deckErrors.Count == 0 ? ToyBtnVariant.HazardLime : ToyBtnVariant.CoralDanger,
                height: 52f,
                fontSize: 22);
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

        // 底部 4 套共享收藏卡组快速切换底座
        var deckBar = new PanelContainer();
        deckBar.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(
            new Color("141926"),
            deckErrors.Count == 0 ? ToyUiKit.HazardLime : ToyUiKit.DockCoral,
            radius: 14, padX: 16, padY: 8, borderW: 3));
        vbox.AddChild(deckBar);

        var dbRow = new HBoxContainer();
        dbRow.AddThemeConstantOverride("separation", 10);
        deckBar.AddChild(dbRow);

        dbRow.AddChild(ToyUiKit.MakeTitleLabel("出战卡组：", 18, Colors.White));
        int reqSz = RunState.GetRequiredDeckSize(floor);
        for (int i = 0; i < run.Decks.Count; i++)
        {
            int idx = i;
            var d = run.Decks[i];
            bool selected = i == run.ActiveDeckIndex;
            bool ok = Ctrl.ValidateRogueDeck(run, d).Count == 0;
            var b = ToyUiKit.MakeFilterPill(
                $"{d.Name} ({d.CardIds.Count}/{reqSz})",
                selected,
                height: 38f,
                fontSize: 16,
                activeColor: ok ? ToyUiKit.PopYellow : ToyUiKit.DockCoral);
            b.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                run.ActiveDeckIndex = idx;
                GameApp.SaveRogueRun();
                RenderFloorMapAndEnemies();
            };
            dbRow.AddChild(b);
        }

        dbRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        if (deckErrors.Count > 0)
        {
            var autoBtn = ToyUiKit.MakeKeycapButton($"✨ 智能补齐 ({reqSz}张)", ToyBtnVariant.HazardLime, height: 40f, fontSize: 17);
            autoBtn.Pressed += () =>
            {
                Ctrl.AutoCompleteDeck(run, run.ActiveDeckIndex);
                GameApp.SaveRogueRun();
                ShowToast($"已智能补齐「{run.Decks[run.ActiveDeckIndex].Name}」至 {reqSz} 张！");
                RenderFloorMapAndEnemies();
            };
            dbRow.AddChild(autoBtn);
        }

        var editBtn = ToyUiKit.MakeKeycapButton("✏ 编辑卡组", ToyBtnVariant.ElectricCyan, height: 40f, fontSize: 17);
        editBtn.Pressed += OpenRogueDeckOverlay;
        dbRow.AddChild(editBtn);
    }

    // ======================== 4. 肉鸽 4 套共享收藏卡组工作台（100% 复用 ToyDeckWorkbench） ========================

    private void OpenRogueDeckOverlay()
    {
        if (Run == null) return;
        _editDeckIdx = Math.Clamp(Run.ActiveDeckIndex, 0, Run.Decks.Count - 1);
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
        ClearNodesImmediate(_deckOverlay);
        var run = Run!;
        int reqSz = RunState.GetRequiredDeckSize(run.CurrentFloor);

        _rogueWorkbench = new ToyDeckWorkbench(_inspectOverlay, showMythicFilter: true, showOwnedDockTag: true);
        _deckOverlay.AddChild(_rogueWorkbench);

        _rogueWorkbench.Configure(
            getDeckTabs: () =>
            {
                var tabs = new List<WorkbenchDeckTab>(run.Decks.Count);
                int curReq = RunState.GetRequiredDeckSize(run.CurrentFloor);
                for (int i = 0; i < run.Decks.Count; i++)
                {
                    int idx = i;
                    var d = run.Decks[idx];
                    bool valid = Ctrl.ValidateRogueDeck(run, d).Count == 0;
                    tabs.Add(new WorkbenchDeckTab(
                        $"{d.Name} ({d.CardIds.Count}/{curReq})",
                        idx == _editDeckIdx,
                        valid,
                        () =>
                        {
                            _editDeckIdx = idx;
                            _rogueWorkbench?.RefreshAll();
                        }));
                }
                return tabs;
            },
            getHeroSwitcher: () => null,
            getPoolEntries: () =>
            {
                return run.Collection
                    .Where(kv => kv.Value > 0 && GameApp.Db.TryGet(kv.Key, out _))
                    .Select(kv =>
                    {
                        var c = GameApp.Db.Get(kv.Key);
                        int owned = kv.Value;
                        int max = Math.Min(owned, Ctrl.GetRuleMaxCopies(run, c));
                        return (Entry: new WorkbenchPoolEntry(c, owned, max), IsMythic: c.Rarity == Rarity.Mythic);
                    })
                    .OrderByDescending(x => x.IsMythic ? 1 : 0)
                    .ThenBy(x => x.Entry.Card.Cost)
                    .ThenBy(x => x.Entry.Card.Id, StringComparer.Ordinal)
                    .Select(x => x.Entry)
                    .ToList();
            },
            getCurrentDeck: () =>
            {
                var deck = run.Decks[_editDeckIdx];
                int curReq = RunState.GetRequiredDeckSize(run.CurrentFloor);
                var errs = Ctrl.ValidateRogueDeck(run, deck);
                string? sub = Ctrl.HasRelic(run, RelicEffectKind.ExtraDeckCopy)
                    ? "✦ 扩容神器生效：同名牌上限 +1"
                    : null;
                return (deck.CardIds, curReq, deck.ExtraCardIds, 10, sub, errs.Count == 0);
            },
            onTryAddCard: TryAddCardToRogueDeck,
            onRemoveCard: card =>
            {
                var deck = run.Decks[_editDeckIdx];
                var targetList = card.IsFusion ? deck.ExtraCardIds : deck.CardIds;
                int idx = targetList.LastIndexOf(card.Id);
                if (idx >= 0) targetList.RemoveAt(idx);
                _rogueWorkbench?.RefreshHeaderTabs();
                _rogueWorkbench?.RefreshDeckPanel();
                _rogueWorkbench?.RefreshPoolGrid();
            },
            topRightActions: new[]
            {
                new WorkbenchActionBtn("✓ 保存并返回", ToyBtnVariant.HazardLime, () =>
                {
                    run.ActiveDeckIndex = _editDeckIdx;
                    CloseRogueDeckOverlay();
                }),
            },
            bottomDockActions: new[]
            {
                new WorkbenchActionBtn($"✨ 智能补齐 ({reqSz}张)", ToyBtnVariant.PopYellow, () =>
                {
                    Ctrl.AutoCompleteDeck(run, _editDeckIdx);
                    _rogueWorkbench?.ShowToast($"✓ 已智能补齐至 {reqSz} 张");
                    _rogueWorkbench?.RefreshAll();
                }),
                new WorkbenchActionBtn("清空本套", ToyBtnVariant.CoralDanger, () =>
                {
                    run.Decks[_editDeckIdx].CardIds.Clear();
                    run.Decks[_editDeckIdx].ExtraCardIds.Clear();
                    _rogueWorkbench?.ShowToast("已清空当前卡组");
                    _rogueWorkbench?.RefreshAll();
                }),
            });

        _rogueWorkbench.BuildLayout(GameApp.GetHorizontalSafeInset(GetViewport()));
        _rogueWorkbench.RefreshAll();
    }

    private void TryAddCardToRogueDeck(CardDef card)
    {
        var run = Run!;
        var deck = run.Decks[_editDeckIdx];
        var zone = card.IsFusion ? deck.ExtraCardIds : deck.CardIds;
        int zoneCap = card.IsFusion ? 10 : RunState.GetRequiredDeckSize(run.CurrentFloor);
        if (zone.Count >= zoneCap)
        {
            _rogueWorkbench?.ShowToast(card.IsFusion ? "额外卡组已达 10 张上限" : $"第 {run.CurrentFloor} 关主卡组已满 {zoneCap} 张", isError: true);
            return;
        }
        int owned = Ctrl.GetOwnedCount(run, card.Id);
        int curById = zone.Count(id => id == card.Id);
        int curByName = zone.Count(id => GameApp.Db.Get(id).Name == card.Name);
        int maxAllowed = Math.Min(owned, Ctrl.GetRuleMaxCopies(run, card));
        if (curById >= owned || curByName >= maxAllowed)
        {
            _rogueWorkbench?.ShowToast($"「{card.Name}」已达可携带上限 ({maxAllowed} 张)", isError: true);
            return;
        }
        zone.Add(card.Id);
        _rogueWorkbench?.SetExtraTab(card.IsFusion);
        SoundManager.Play(this, SfxId.CardSelect);
        _rogueWorkbench?.RefreshHeaderTabs();
        _rogueWorkbench?.RefreshDeckPanel();
        _rogueWorkbench?.RefreshPoolGrid();
    }

    // ======================== 5. 战后奖励页（街机小票评分 + 神话牌 3 行直读 / 亚克力盒神器发现） ========================

    private void RenderBattleRewardView()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        var rew = run.PendingReward;
        if (rew == null) { RenderCurrentPhase(); return; }

        var split = new HBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        split.AddThemeConstantOverride("separation", 18);
        _contentHost.AddChild(split);

        // 左栏：暖米白街机战绩评分小票
        var (receiptPanel, lv) = ToyUiKit.CreateCreamStagePanel($"第 {rew.Floor} 关决斗评分", padX: 20, padY: 16, showHalftone: true);
        receiptPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        receiptPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        receiptPanel.SizeFlagsStretchRatio = 1.0f;
        split.AddChild(receiptPanel);

        lv.AddChild(ToyUiKit.MakeTitleLabel($"🏆 击败 {rew.EnemyName}", 26, ToyUiKit.ComicInk));

        var scoreScroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        lv.AddChild(scoreScroll);

        var scoreList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scoreList.AddThemeConstantOverride("separation", 8);
        scoreScroll.AddChild(scoreList);

        foreach (var item in rew.DpReport.Items)
        {
            var rPanel = new PanelContainer();
            rPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
            {
                BgColor = Colors.White,
                BorderColor = new Color("D6D3C9"),
                BorderWidthBottom = 2,
                CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
                ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 6, ContentMarginBottom = 6,
            });
            var r = new HBoxContainer();
            r.AddChild(ToyUiKit.MakeBodyLabel(item.Label, 16, ToyUiKit.ComicInk));
            r.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            r.AddChild(ToyUiKit.MakeTitleLabel($"{item.Amount:+#;-#;0} DP", 17, new Color("B45309")));
            rPanel.AddChild(r);
            scoreList.AddChild(rPanel);
        }

        // 总计 DP 墨黑高亮横条
        var totalBanner = new PanelContainer();
        totalBanner.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, ToyUiKit.ComicInk, radius: 12, padX: 16, padY: 10, borderW: 2));
        var totalRow = new HBoxContainer();
        totalRow.AddChild(ToyUiKit.MakeTitleLabel("本战合计入账", 20, Colors.White));
        totalRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        totalRow.AddChild(ToyUiKit.MakeTitleLabel($"+{rew.DpReport.TotalDp} DP", 26, ToyUiKit.PopYellow));
        totalBanner.AddChild(totalRow);
        lv.AddChild(totalBanner);

        if (rew.StolenCardIds.Count > 0)
        {
            var stolenNames = string.Join("、", rew.StolenCardIds.Select(id => GameApp.Db.Get(id).Name));
            lv.AddChild(ToyUiKit.MakePillBadge($"★ 神·强夺入库：{stolenNames}", new Color("311026"), new Color("FDA4AF"), ToyUiKit.ComicInk, fontSize: 15));
        }

        var deckPeekBtn = ToyUiKit.MakeKeycapButton("📚 查看 / 调整卡组", ToyBtnVariant.ElectricCyan, height: 46f, fontSize: 19);
        deckPeekBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            OpenRogueDeckOverlay();
        };
        lv.AddChild(deckPeekBtn);

        // 右栏：潮玩斜纹机能发现奖励舱
        var (rightOuter, rv) = ToyUiKit.CreateHazardDockPanel(
            rew.IsMythicOffer ? ToyUiKit.DockCoral : ToyUiKit.DockCyan,
            rew.IsMythicOffer ? "神话牌三选一发现" : "秘宝神器三选一发现",
            innerPadX: 18, innerPadY: 16);
        rightOuter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightOuter.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightOuter.SizeFlagsStretchRatio = 1.95f;
        split.AddChild(rightOuter);

        rv.Alignment = BoxContainer.AlignmentMode.Center;
        rv.AddThemeConstantOverride("separation", 18);

        string offerTitle = rew.IsMythicOffer
            ? $"选择 1 张神话牌收入收藏（{rew.OfferIds.Count} 选 1）"
            : $"选择 1 件秘宝神器装备（{rew.OfferIds.Count} 选 1）";
        rv.AddChild(ToyUiKit.MakeTitleLabel(offerTitle, 26, ToyUiKit.PopYellow, HorizontalAlignment.Center));

        var offersRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        offersRow.AddThemeConstantOverride("separation", 20);
        rv.AddChild(offersRow);

        if (rew.OfferIds.Count == 0)
        {
            var skipBtn = ToyUiKit.MakeKeycapButton("继续前进", ToyBtnVariant.HazardLime, height: 54f, fontSize: 22);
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

                var itemCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                itemCol.AddThemeConstantOverride("separation", 10);

                var cardView = new StyledCard2D(card, Card2DPreset.PopupChoice, isSelectedHighlight: true)
                {
                    CustomMinimumSize = new Vector2(268f, 408f),
                };
                void ClaimThisCard()
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    Ctrl.ClaimBattleDiscovery(run, pickId, GameApp.RogueMeta);
                    GameApp.SaveRogueMeta();
                    GameApp.SaveRogueRun();
                    RenderCurrentPhase();
                }

                _inspectOverlay.BindCardControl(cardView, () => capCard, onShortClick: ClaimThisCard);
                itemCol.AddChild(cardView);

                var pickBtn = ToyUiKit.MakeKeycapButton("✦ 收下此神话牌", ToyBtnVariant.PopYellow, height: 42f, fontSize: 17);
                pickBtn.Pressed += ClaimThisCard;
                itemCol.AddChild(pickBtn);

                offersRow.AddChild(itemCol);
            }
        }
        else
        {
            foreach (var rid in rew.OfferIds)
            {
                var rel = Cat.GetRelic(rid);
                string pickId = rid;
                var relBox = ToyUiKit.CreateRelicDisplayBox(
                    rel.Name,
                    rel.Description,
                    rel.Icon,
                    "✦ 装备此神器",
                    canAct: true,
                    isCompletedOrSold: false,
                    onAction: () =>
                    {
                        SoundManager.Play(this, SfxId.UiClick);
                        Ctrl.ClaimBattleDiscovery(run, pickId, GameApp.RogueMeta);
                        GameApp.SaveRogueMeta();
                        GameApp.SaveRogueRun();
                        RenderCurrentPhase();
                    },
                    minWidth: 270f,
                    boxHeight: 128f);
                relBox.CustomMinimumSize = new Vector2(270f, 360f);
                offersRow.AddChild(relBox);
            }
        }
    }

    // ======================== 6. 潮玩决斗者牌店（单屏完整 3 行描述 + 3D 阶梯层板 + 亚克力神器盒） ========================

    private void RenderShopView()
    {
        ClearContent();
        RefreshTopBar();
        var run = Run!;
        if (run.CurrentShop == null) Ctrl.GenerateShopForCurrentFloor(run);
        var shop = run.CurrentShop!;
        var hCfg = Cat.GetHeroConfig(run.HeroId);

        var rootV = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        rootV.AddThemeConstantOverride("separation", 8);
        _contentHost.AddChild(rootV);

        // 顶部紧凑操作条（42px）
        var bannerRow = new HBoxContainer();
        bannerRow.AddThemeConstantOverride("separation", 10);
        rootV.AddChild(bannerRow);

        bannerRow.AddChild(ToyUiKit.MakePillBadge("🛒 决斗者牌店", ToyUiKit.PopYellow, ToyUiKit.ComicInk, fontSize: 18));
        if (hCfg.ShopDiscountPct > 0)
            bannerRow.AddChild(ToyUiKit.MakePillBadge($"VIP {(100 - hCfg.ShopDiscountPct) / 10} 折", new Color("2B2108"), ToyUiKit.PopYellow, ToyUiKit.PopYellow, fontSize: 15));
        if (shop.SaleOffPct > 0)
            bannerRow.AddChild(ToyUiKit.MakePillBadge($"全场酬宾 {(100 - shop.SaleOffPct) / 10} 折", new Color("E11D48"), Colors.White, ToyUiKit.ComicInk, fontSize: 15));

        bannerRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });

        int refreshCost = Ctrl.GetShopRefreshCost(run);
        string refreshTxt = refreshCost == 0
            ? $"🔄 刷新货架 (免费 ×{shop.FreeRefreshesRemaining})"
            : $"🔄 刷新货架 ({refreshCost} DP)";
        var refreshBtn = ToyUiKit.MakeKeycapButton(refreshTxt, ToyBtnVariant.ElectricCyan, height: 40f, fontSize: 17);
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

        var nextFloorBtn = ToyUiKit.MakeKeycapButton($"前往第 {run.CurrentFloor + 1} 关 ➡", ToyBtnVariant.HazardLime, height: 40f, fontSize: 18);
        nextFloorBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            Ctrl.LeaveShopToNextFloor(run);
            GameApp.SaveRogueRun();
            RenderCurrentPhase();
        };
        bannerRow.AddChild(nextFloorBtn);

        // ---------------- 上排：精选单卡货架（暖米白展柜 + 5 张完整 3 行描述卡 + 3D 阶梯层板 + 购买按钮） ----------------
        var (upperPanel, upperBody) = ToyUiKit.CreateCreamStagePanel("精选单卡货架", padX: 16, padY: 8, showHalftone: true);
        upperBody.AddThemeConstantOverride("separation", 5);
        rootV.AddChild(upperPanel);

        const float shopCardW = 242f;
        const float shopCardH = 378f;
        const int shelfGap = 24;

        var cardsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        cardsRow.AddThemeConstantOverride("separation", shelfGap);
        upperBody.AddChild(cardsRow);

        var buyBtnsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        buyBtnsRow.AddThemeConstantOverride("separation", shelfGap);

        for (int i = 0; i < shop.Cards.Count; i++)
        {
            int idx = i;
            var offer = shop.Cards[i];
            var card = GameApp.Db.Get(offer.CardId);

            var view = new StyledCard2D(
                card,
                Card2DPreset.CollectionTile,
                stampText: offer.Sold ? "已售罄" : null)
            {
                CustomMinimumSize = new Vector2(shopCardW, shopCardH),
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            cardsRow.AddChild(view);

            bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
            string pTxt = offer.Sold
                ? "已售罄"
                : (offer.FinalPrice < offer.BasePrice ? $"◆ {offer.FinalPrice} DP (折)" : $"◆ {offer.FinalPrice} DP");
            var buyBtn = ToyUiKit.MakeKeycapButton(
                pTxt,
                offer.Sold || !afford ? ToyBtnVariant.DarkSlate : ToyBtnVariant.PopYellow,
                height: 36f,
                fontSize: 16,
                customFg: offer.Sold || !afford ? new Color("94A3B8") : ToyUiKit.ComicInk);
            buyBtn.CustomMinimumSize = new Vector2(shopCardW, 36f);
            buyBtn.Disabled = offer.Sold;
            buyBtn.Pressed += () =>
            {
                if (Ctrl.TryBuyShopCard(run, idx, out var err))
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    GameApp.SaveRogueRun();
                    ShowToast($"✓ 已购入「{capCard.Name}」！可在构筑台编入卡组。");
                    RenderShopView();
                }
                else ShowToast(err ?? "购买失败", isError: true);
            };
            buyBtnsRow.AddChild(buyBtn);
        }

        // 3D 阶梯货架托板紧承 5 张卡牌底部，购买键帽对齐排在托板正下方
        upperBody.AddChild(new ToyUiKit.ShelfLedge3DBar(height: 18f));
        upperBody.AddChild(buyBtnsRow);

        // ---------------- 下排：左栏 3 包补充包货架 + 右栏珊瑚粉斜纹秘宝神器货架 ----------------
        var lowerRow = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        lowerRow.AddThemeConstantOverride("separation", 14);
        rootV.AddChild(lowerRow);

        // 下左：补充包货架
        var (packsPanel, pv) = ToyUiKit.CreateCreamStagePanel("补充包货架", padX: 14, padY: 10, showHalftone: false);
        packsPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        packsPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        packsPanel.SizeFlagsStretchRatio = 1.48f;
        lowerRow.AddChild(packsPanel);

        var packSlotsRow = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        packSlotsRow.AddThemeConstantOverride("separation", 12);
        pv.AddChild(packSlotsRow);

        for (int i = 0; i < shop.Packs.Count; i++)
        {
            int idx = i;
            var offer = shop.Packs[i];
            var pDef = Cat.GetPack(offer.PackId);
            Color acc = Color.FromHtml(pDef.AccentColor);

            string kindZh = pDef.Kind switch
            {
                BoosterPackKind.Character => " · 角色包",
                BoosterPackKind.Enemy => " · 敌人包",
                _ => "",
            };
            string? sticker = offer.HalfPrice ? "限时5折"
                : (shop.SaleOffPct > 0 && offer.FinalPrice < offer.BasePrice ? $"限时{(100 - shop.SaleOffPct) / 10}折" : null);

            bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
            var capPack = pDef;
            var slot = ToyUiKit.CreateBoosterPackSlot(
                pDef.Name,
                $"{pDef.CardsPerPack} 张 / 包{kindZh}",
                BoosterPack3D.LoadCoverTexture(pDef.CoverArt),
                acc,
                sticker,
                offer.Sold ? "已售罄" : $"◆ {offer.FinalPrice} DP",
                canAfford: afford,
                isSold: offer.Sold,
                onInspectPool: () => ShowPackPoolOverlay(capPack),
                onBuy: () =>
                {
                    if (Ctrl.TryBuyShopPack(run, idx, out var err))
                    {
                        SoundManager.Play(this, SfxId.UiClick);
                        GameApp.SaveRogueRun();
                        RenderCurrentPhase();
                    }
                    else ShowToast(err ?? "购买失败", isError: true);
                },
                minWidth: 230f,
                minHeight: 248f);
            slot.SizeFlagsVertical = SizeFlags.ExpandFill;
            packSlotsRow.AddChild(slot);
        }

        // 下右：珊瑚粉 + 酸柠黄警示斜纹秘宝神器货架（亚克力手办展示盒）
        var (relicOuter, rv) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "秘宝神器货架", innerPadX: 10, innerPadY: 10);
        relicOuter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        relicOuter.SizeFlagsVertical = SizeFlags.ExpandFill;
        relicOuter.SizeFlagsStretchRatio = 1.0f;
        lowerRow.AddChild(relicOuter);

        if (shop.Relics.Count == 0)
        {
            var doneLbl = ToyUiKit.MakeTitleLabel("✦ 你已集齐全部秘宝神器！", 19, ToyUiKit.HazardLime, HorizontalAlignment.Center);
            doneLbl.SizeFlagsVertical = SizeFlags.ExpandFill;
            rv.AddChild(doneLbl);
        }
        else
        {
            var relRow = new HBoxContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
            };
            relRow.AddThemeConstantOverride("separation", 10);
            rv.AddChild(relRow);

            for (int i = 0; i < shop.Relics.Count; i++)
            {
                int idx = i;
                var offer = shop.Relics[i];
                var rDef = Cat.GetRelic(offer.RelicId);
                bool afford = !offer.Sold && run.DuelPoints >= offer.FinalPrice;
                var capRel = rDef;

                var rBox = ToyUiKit.CreateRelicDisplayBox(
                    rDef.Name,
                    rDef.Description,
                    rDef.Icon,
                    offer.Sold ? "已装备" : $"◆ {offer.FinalPrice} DP",
                    canAct: afford,
                    isCompletedOrSold: offer.Sold,
                    onAction: () =>
                    {
                        if (Ctrl.TryBuyShopRelic(run, idx, GameApp.RogueMeta, out var err))
                        {
                            SoundManager.Play(this, SfxId.UiClick);
                            GameApp.SaveRogueMeta();
                            GameApp.SaveRogueRun();
                            ShowToast($"✦ 获得秘宝神器「{capRel.Name}」！");
                            RenderShopView();
                        }
                        else ShowToast(err ?? "购买失败", isError: true);
                    },
                    minWidth: 196f,
                    boxHeight: 96f);
                rBox.SizeFlagsVertical = SizeFlags.ExpandFill;
                relRow.AddChild(rBox);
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

        var (card, v) = ToyUiKit.CreateCreamStagePanel("冒险大捷 · 通关表彰", padX: 32, padY: 24, showHalftone: true);
        card.CustomMinimumSize = new Vector2(800f, 540f);
        center.AddChild(card);

        v.Alignment = BoxContainer.AlignmentMode.Center;
        v.AddThemeConstantOverride("separation", 14);

        v.AddChild(ToyUiKit.MakeTitleLabel("👑 肉鸽 8 关全通关！", 40, ToyUiKit.ComicInk, HorizontalAlignment.Center));
        v.AddChild(ToyUiKit.MakePillBadge(
            $"英雄：{GameApp.Db.GetHero(run.HeroId).Name}  ·  胜场：{run.BattlesWon}/8  ·  累计获得：{run.TotalDpEarned} DP",
            ToyUiKit.ComicInk, ToyUiKit.PopYellow, fontSize: 17));

        int unlockedAscension = meta.GetUnlockedAscension(run.HeroId);
        if (unlockedAscension > run.Ascension)
            v.AddChild(ToyUiKit.MakePillBadge($"★ 新难度解锁：进阶 {unlockedAscension}", ToyUiKit.HazardLime, ToyUiKit.ComicInk, fontSize: 18));

        string relicStr = run.OwnedRelicIds.Count > 0
            ? string.Join(" / ", run.OwnedRelicIds.Select(id => Cat.TryGetRelic(id)?.Name ?? id))
            : "无";
        var mythicsOwned = run.Collection.Keys.Where(id => GameApp.Db.TryGet(id, out var c) && c.Rarity == Rarity.Mythic)
            .Select(id => GameApp.Db.Get(id).Name).ToList();

        var lootBox = new PanelContainer();
        lootBox.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("161D2E"), ToyUiKit.ComicInk, radius: 14, padX: 18, padY: 12, borderW: 2));
        var lootCol = new VBoxContainer();
        lootCol.AddThemeConstantOverride("separation", 6);
        lootCol.AddChild(ToyUiKit.MakeBodyLabel($"✦ 本轮神器：{relicStr}", 16, ToyUiKit.ElectricCyan, wrap: true));
        lootCol.AddChild(ToyUiKit.MakeBodyLabel($"✦ 本轮神话牌：{(mythicsOwned.Count > 0 ? string.Join(" / ", mythicsOwned) : "无")}", 16, new Color("FDA4AF"), wrap: true));
        lootCol.AddChild(ToyUiKit.MakeBodyLabel(
            $"档案统计：总挑战 {meta.TotalRuns} 次 · 通关 {meta.TotalVictories} 次 · 图鉴神器 {meta.DiscoveredRelicIds.Count}/12 · 神话牌 {meta.DiscoveredMythicIds.Count}/9",
            14, ToyUiKit.TextMutedOnDark, wrap: true));
        lootBox.AddChild(lootCol);
        v.AddChild(lootBox);

        var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddThemeConstantOverride("separation", 18);
        v.AddChild(btnRow);

        var retryBtn = ToyUiKit.MakeKeycapButton("🔄 开始新冒险", ToyBtnVariant.HazardLime, height: 54f, fontSize: 22);
        retryBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            RenderHeroSelection();
        };
        btnRow.AddChild(retryBtn);

        var homeBtn = ToyUiKit.MakeKeycapButton("返回主菜单", ToyBtnVariant.DarkSlate, height: 54f, fontSize: 21);
        homeBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        btnRow.AddChild(homeBtn);
    }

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

        var split = new HBoxContainer { AnchorRight = 1f, AnchorBottom = 1f };
        split.AddThemeConstantOverride("separation", 18);
        _contentHost.AddChild(split);

        // 左栏：暖米白战败复盘报告
        var (leftPanel, col) = ToyUiKit.CreateCreamStagePanel($"战败复盘 · 止步第 {run.CurrentFloor} 关", padX: 20, padY: 16, showHalftone: true);
        leftPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        leftPanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        leftPanel.SizeFlagsStretchRatio = 1.25f;
        split.AddChild(leftPanel);

        var erow = new HBoxContainer();
        erow.AddThemeConstantOverride("separation", 16);
        col.AddChild(erow);

        var portraitFrame = new PanelContainer { CustomMinimumSize = new Vector2(112f, 112f) };
        portraitFrame.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, ToyUiKit.DockCoral, radius: 14, padX: 4, padY: 4, borderW: 3));
        portraitFrame.AddChild(new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(!string.IsNullOrEmpty(enemyAvatar) ? enemyAvatar : enemyHeroDef.Art),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            CustomMinimumSize = new Vector2(104f, 104f),
        });
        erow.AddChild(portraitFrame);

        var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
        infoCol.AddThemeConstantOverride("separation", 6);
        infoCol.AddChild(ToyUiKit.MakeTitleLabel($"击败者：{enemyName}", 26, ToyUiKit.ComicInk));
        if (!string.IsNullOrEmpty(enemyTitle))
            infoCol.AddChild(ToyUiKit.MakeBodyLabel(enemyTitle, 15, ToyUiKit.TextMutedOnCream));

        var badges = new HBoxContainer();
        badges.AddThemeConstantOverride("separation", 8);
        badges.AddChild(ToyUiKit.MakePillBadge($"对手余血 {enemyHp}", new Color("E11D48"), Colors.White, ToyUiKit.ComicInk, fontSize: 14));
        badges.AddChild(ToyUiKit.MakePillBadge($"我方生命 {playerHp}/{playerMaxHp}", ToyUiKit.ComicInk, ToyUiKit.ElectricCyan, ToyUiKit.ComicInk, fontSize: 14));
        infoCol.AddChild(badges);
        erow.AddChild(infoCol);

        var causePanel = new PanelContainer();
        causePanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("2D1220"), ToyUiKit.DockCoral, radius: 12, padX: 14, padY: 10, borderW: 2));
        var causeCol = new VBoxContainer();
        causeCol.AddThemeConstantOverride("separation", 4);
        causeCol.AddChild(ToyUiKit.MakeTitleLabel("☠ 致命一击", 17, new Color("FDA4AF")));
        causeCol.AddChild(ToyUiKit.MakeBodyLabel(cause, 18, Colors.White, wrap: true));
        causePanel.AddChild(causeCol);
        col.AddChild(causePanel);

        var skillPanel = new PanelContainer();
        skillPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("161D2E"), ToyUiKit.ComicInk, radius: 12, padX: 14, padY: 10, borderW: 2));
        var skCol = new VBoxContainer();
        skCol.AddThemeConstantOverride("separation", 4);
        skCol.AddChild(ToyUiKit.MakeTitleLabel($"对手技能：{skillName}（{(skillPassive ? "被动" : $"{skillCost} 费")}）", 17, ToyUiKit.ElectricCyan));
        skCol.AddChild(ToyUiKit.MakeBodyLabel(skillText, 15, new Color("E2E8F0"), wrap: true));
        skillPanel.AddChild(skCol);
        col.AddChild(skillPanel);

        col.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var btnRow = new HBoxContainer();
        btnRow.AddThemeConstantOverride("separation", 12);
        col.AddChild(btnRow);

        var reviewBtn = ToyUiKit.MakeKeycapButton("📚 复盘收藏与卡组", ToyBtnVariant.ElectricCyan, height: 48f, fontSize: 18);
        reviewBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        reviewBtn.Pressed += () => ShowRunReviewOverlay(run);
        btnRow.AddChild(reviewBtn);

        var retryBtn = ToyUiKit.MakeKeycapButton("🔄 重新挑战", ToyBtnVariant.HazardLime, height: 48f, fontSize: 19);
        retryBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        retryBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            RenderHeroSelection();
        };
        btnRow.AddChild(retryBtn);

        var homeBtn = ToyUiKit.MakeKeycapButton("返回主菜单", ToyBtnVariant.DarkSlate, height: 48f, fontSize: 18);
        homeBtn.Pressed += () =>
        {
            GameApp.ClearRogueRun();
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        btnRow.AddChild(homeBtn);

        // 右栏：数据统计舱
        var (rightOuter, rv) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "本轮战斗数据", innerPadX: 16, innerPadY: 14);
        rightOuter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rightOuter.SizeFlagsVertical = SizeFlags.ExpandFill;
        rightOuter.SizeFlagsStretchRatio = 1.0f;
        split.AddChild(rightOuter);

        rv.AddChild(ToyUiKit.MakeBodyLabel(
            $"英雄：{GameApp.Db.GetHero(run.HeroId).Name} · 胜场 {run.BattlesWon}/8 · 累计 {run.TotalDpEarned} DP",
            16, ToyUiKit.PopYellow));

        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 10);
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
        rv.AddChild(grid);

        string relicStr = run.OwnedRelicIds.Count > 0
            ? string.Join(" / ", run.OwnedRelicIds.Select(id => Cat.TryGetRelic(id)?.Name ?? id))
            : "无";
        var mythicsOwned = run.Collection.Keys.Where(id => GameApp.Db.TryGet(id, out var c) && c.Rarity == Rarity.Mythic)
            .Select(id => GameApp.Db.Get(id).Name).ToList();
        rv.AddChild(ToyUiKit.MakeBodyLabel($"✦ 获得神器：{relicStr}", 15, ToyUiKit.ElectricCyan, wrap: true));
        rv.AddChild(ToyUiKit.MakeBodyLabel($"✦ 获得神话牌：{(mythicsOwned.Count > 0 ? string.Join(" / ", mythicsOwned) : "无")}", 15, new Color("FDA4AF"), wrap: true));
        rv.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
        rv.AddChild(ToyUiKit.MakeBodyLabel(
            $"图鉴累计：挑战 {meta.TotalRuns} · 通关 {meta.TotalVictories} · 神器 {meta.DiscoveredRelicIds.Count}/12 · 神话 {meta.DiscoveredMythicIds.Count}/9",
            13, ToyUiKit.TextMutedOnDark, wrap: true));
    }

    private static PanelContainer MakeStatCell(string label, string value)
    {
        var panel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("242C40"), new Color("3B4762"), radius: 10, padX: 12, padY: 8, borderW: 2));
        var v = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        v.AddThemeConstantOverride("separation", 2);
        v.AddChild(ToyUiKit.MakeTitleLabel(value, 24, Colors.White, HorizontalAlignment.Center));
        v.AddChild(ToyUiKit.MakeBodyLabel(label, 14, ToyUiKit.TextMutedOnDark, HorizontalAlignment.Center));
        panel.AddChild(v);
        return panel;
    }

    // ======================== 补充包卡池预览 & 战败复盘浮层（4 列完整 3 行描述直读） ========================

    private void ShowPackPoolOverlay(BoosterPackDef pack)
    {
        SoundManager.Play(this, SfxId.UiClick);
        ClearNodesImmediate(_packPoolOverlay);

        var cards = pack.CardIds
            .Distinct(StringComparer.Ordinal)
            .Where(id => GameApp.Db.TryGet(id, out _))
            .Select(id => GameApp.Db.Get(id))
            .OrderByDescending(c => (int)c.Rarity)
            .ThenBy(c => c.Cost)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();

        Color accent = Color.FromHtml(pack.AccentColor);
        var (_, body, _) = ToyUiKit.CreateModalWindow(
            _packPoolOverlay,
            $"{pack.Name} · 收录卡池 ({cards.Count} 张)",
            new Vector2(880f, 492f),
            shellAccent: accent,
            creamBody: true,
            onClose: () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _packPoolOverlay.Visible = false;
            });

        var statsRow = new HBoxContainer();
        statsRow.AddThemeConstantOverride("separation", 8);
        int cntL = cards.Count(c => c.Rarity == Rarity.Legendary);
        int cntE = cards.Count(c => c.Rarity == Rarity.Epic);
        int cntR = cards.Count(c => c.Rarity == Rarity.Rare);
        int cntC = cards.Count(c => c.Rarity == Rarity.Common);
        if (cntL > 0) statsRow.AddChild(ToyUiKit.MakePillBadge($"传说 {cntL}", ToyUiKit.ComicInk, StudioMaterials.RarityLegendary, fontSize: 15));
        if (cntE > 0) statsRow.AddChild(ToyUiKit.MakePillBadge($"史诗 {cntE}", ToyUiKit.ComicInk, StudioMaterials.RarityEpic, fontSize: 15));
        if (cntR > 0) statsRow.AddChild(ToyUiKit.MakePillBadge($"稀有 {cntR}", ToyUiKit.ComicInk, StudioMaterials.RarityRare, fontSize: 15));
        if (cntC > 0) statsRow.AddChild(ToyUiKit.MakePillBadge($"普通 {cntC}", ToyUiKit.ComicInk, new Color("CBD5E1"), fontSize: 15));
        body.AddChild(statsRow);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        body.AddChild(scroll);

        var centerHost = new HBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        scroll.AddChild(centerHost);

        var grid = new GridContainer { Columns = 5 };
        grid.AddThemeConstantOverride("h_separation", 16);
        grid.AddThemeConstantOverride("v_separation", 16);
        centerHost.AddChild(grid);

        foreach (var card in cards)
        {
            int owned = Run != null ? Ctrl.GetOwnedCount(Run, card.Id) : 0;
            var view = new StyledCard2D(card, Card2DPreset.CollectionTile, countBadge: owned)
            {
                CustomMinimumSize = new Vector2(262f, 396f),
            };
            CardDef capCard = card;
            _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
            grid.AddChild(view);
        }

        _packPoolOverlay.Visible = true;
    }

    private void ShowRunReviewOverlay(RunState run)
    {
        SoundManager.Play(this, SfxId.UiClick);
        ClearNodesImmediate(_packPoolOverlay);

        int totalCards = run.Collection.Values.Sum();
        var (_, body, _) = ToyUiKit.CreateModalWindow(
            _packPoolOverlay,
            $"📚 本轮收藏与卡组复盘（共 {run.Collection.Count} 种 / {totalCards} 张）",
            new Vector2(880f, 492f),
            shellAccent: ToyUiKit.DockCyan,
            creamBody: true,
            onClose: () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _packPoolOverlay.Visible = false;
            });

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        body.AddChild(scroll);

        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 14);
        scroll.AddChild(content);

        var cards = run.Collection.Keys
            .Select(id => new { Id = id, Count = run.Collection[id] })
            .Where(x => x.Count > 0 && GameApp.Db.TryGet(x.Id, out _))
            .Select(x => (Card: GameApp.Db.Get(x.Id), x.Count))
            .OrderByDescending(x => (int)x.Card.Rarity)
            .ThenBy(x => x.Card.Cost)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal)
            .ToList();

        if (cards.Count > 0)
        {
            var centerGrid = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center };
            content.AddChild(centerGrid);
            var grid = new GridContainer { Columns = 5 };
            grid.AddThemeConstantOverride("h_separation", 14);
            grid.AddThemeConstantOverride("v_separation", 14);
            centerGrid.AddChild(grid);

            foreach (var (card, count) in cards)
            {
                var view = new StyledCard2D(card, Card2DPreset.CollectionTile, countBadge: count)
                {
                    CustomMinimumSize = new Vector2(262f, 396f),
                };
                CardDef capCard = card;
                _inspectOverlay.BindCardControl(view, () => capCard, onShortClick: () => _inspectOverlay.ShowCard(capCard));
                grid.AddChild(view);
            }
        }

        for (int i = 0; i < run.Decks.Count; i++)
        {
            var deck = run.Decks[i];
            bool active = i == run.ActiveDeckIndex;
            var deckPanel = new PanelContainer();
            deckPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("161D2E"), active ? ToyUiKit.PopYellow : ToyUiKit.ComicInk, radius: 12, padX: 14, padY: 10, borderW: 2));
            var dv = new VBoxContainer();
            dv.AddThemeConstantOverride("separation", 4);
            deckPanel.AddChild(dv);

            dv.AddChild(ToyUiKit.MakeTitleLabel($"卡组 {i + 1} · {deck.Name}{(active ? "（出战中）" : "")} — 主牌 {deck.CardIds.Count} / 额外 {deck.ExtraCardIds.Count}", 18, active ? ToyUiKit.PopYellow : Colors.White));
            string mainList = FormatDeckList(deck.CardIds);
            if (mainList.Length > 0)
                dv.AddChild(ToyUiKit.MakeBodyLabel(mainList, 15, new Color("E2E8F0"), wrap: true));
            if (deck.ExtraCardIds.Count > 0)
                dv.AddChild(ToyUiKit.MakeBodyLabel($"额外：{FormatDeckList(deck.ExtraCardIds)}", 15, ToyUiKit.ElectricCyan, wrap: true));
            content.AddChild(deckPanel);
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

        if (mode == "ascension_confirm")
        {
            GameApp.ActiveRogueRun = null;
            var hCfg = Cat.HeroConfigs[0];
            var hero = GameApp.Db.GetHero(hCfg.HeroId);
            var pack = Cat.GetPack(hCfg.StarterPackId);
            RenderAscensionSelection(hCfg, hero, Color.FromHtml(pack.AccentColor));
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
            RenderOpenedCardsShowcase(res, instantReveal: true);
            return;
        }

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
        else if (mode == "battle_reward" || mode == "battle_reward_relic")
        {
            bool relicMode = mode == "battle_reward_relic";
            demo.CurrentFloor = relicMode ? 2 : 1;
            var en = Cat.GetEnemy(demo.Floors[0].CandidateEnemyIds[0]);
            demo.PendingReward = new PendingRewardState
            {
                Floor = demo.CurrentFloor,
                EnemyId = en.Id,
                EnemyName = en.Name,
                IsMythicOffer = !relicMode,
                OfferIds = relicMode
                    ? new List<string> { "R-01", "R-05", "R-07" }
                    : new List<string> { "MY-009", "MY-005", "MY-006" },
                RewardPackIds = new List<string> { "PACK-HERO-KAIBA", en.EnemyPackId },
                DpReport = new DpReport
                {
                    Floor = demo.CurrentFloor,
                    EnemyName = en.Name,
                    TotalDp = 215,
                    Items = new List<DpBreakdownItem>
                    {
                        new() { Label = "胜场基础奖", Amount = 70 },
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
            Ctrl.AutoCompleteDeck(demo, 0);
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

    private static void ClearNodesImmediate(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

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
}
