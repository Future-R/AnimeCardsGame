using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using AnimeCardsGame.Visuals;
using CardGame.Core.AI;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Battle;

/// <summary>
/// M3 完整 3D 波普亚克力对战场景控制器（1v1 对战 AI，通过 IBattleSession 提交命令并消费 GameEvent 播放动效）。
/// 同时支持【拖拽出牌/拖拽攻击】与【点选-点选】两套输入，严格遵守 AGENTS.md 与 08_美术与UI规范.md。
/// </summary>
public partial class BattleScene : Node3D
{
    private const float SlotSpacingX = 1.96f;
    private const float EnemySpellZ = -3.15f;
    private const float EnemyMinionZ = -1.10f;
    private const float PlayerMinionZ = +1.10f;
    private const float PlayerSpellZ = +3.15f;
    private static readonly Vector3 EnemyHeroPos = new(-6.60f, 0.03f, -2.55f);
    private static readonly Vector3 EnemyHeroPowerPos = new(-6.60f, 0.03f, -0.78f);
    private static readonly Vector3 PlayerHeroPos = new(-6.60f, 0.03f, +2.85f);
    private static readonly Vector3 PlayerHeroPowerPos = new(-6.60f, 0.03f, +0.92f);
    private static readonly Vector3 EnemyDeckPos = new(+6.50f, 0.03f, -2.35f);
    private static readonly Vector3 PlayerGravePos = new(+6.50f, 0.03f, +0.50f);
    private static readonly Vector3 PlayerDeckPos = new(+6.50f, 0.03f, +2.35f);

    private static readonly Dictionary<Keyword, string> KeywordGlossary = new()
    {
        [Keyword.Taunt] = "嘲讽：敌人必须先攻击具有嘲讽的随从",
        [Keyword.DivineShield] = "圣盾：抵消下一次受到的伤害",
        [Keyword.Rush] = "突袭：召唤当回合可攻击随从",
        [Keyword.Charge] = "冲锋：召唤当回合可攻击任意目标",
        [Keyword.Windfury] = "风怒：每回合可攻击两次",
        [Keyword.Tradeable] = "可交易：拖至右侧牌库花 1 费洗回并抽 1 张",
        [Keyword.Echo] = "回响：本回合可重复打出临时复制（最低 1 费）",
        [Keyword.Immune] = "免疫：不会受到伤害",
    };

    private CardDatabase _db = null!;
    private IBattleSession _session = null!;
    private readonly GreedyAgent _ai = new();

    // 3D 舞台节点
    private WorldEnvironment _worldEnv = null!;
    private DirectionalLight3D _keyLight = null!;
    private ReflectionProbe _probe = null!;
    private Node3D _cameraRig = null!;
    private Camera3D _camera = null!;
    private Node3D _boardActors = null!;
    private Node3D _fxLayer3D = null!;
    private Node3D _arrowRoot = null!;
    private readonly List<MeshInstance3D> _arrowBeads = new();
    private readonly MeshInstance3D[] _playerMinionSlotTrays = new MeshInstance3D[5];
    private readonly MeshInstance3D[] _playerSpellSlotTrays = new MeshInstance3D[5];
    private MeshInstance3D _tradeRing = null!;
    private readonly Dictionary<int, Node3D> _entityNodes = new();
    private readonly Dictionary<int, Vector3> _lastKnownEntityPos = new();

    // 常驻极简 2D HUD 与按需弹窗
    private Label _manaLabel = null!;
    private Button _burstToggleBtn = null!;
    private Button _endTurnBtn = null!;
    private ProgressBar _timerBar = null!;
    private PanelContainer _tooltipPanel = null!;
    private Label _tooltipTitle = null!;
    private Label _tooltipBody = null!;
    private Label _tooltipKeywords = null!;
    private PanelContainer _opponentToast = null!;
    private TextureRect _opponentToastArt = null!;
    private Label _opponentToastName = null!;

    private Control _mulliganOverlay = null!;
    private HBoxContainer _mulliganCardsRow = null!;
    private readonly HashSet<int> _mulliganTossed = new();

    private Control _choiceOverlay = null!;
    private Label _choiceTitle = null!;
    private HBoxContainer _choiceCardsRow = null!;

    private Control _menuOverlay = null!;
    private VBoxContainer _logListBox = null!;
    private ScrollContainer _logScroll = null!;
    private Button _concedeBtn = null!;
    private Button _quitBtn = null!;
    private bool _confirmConcede;
    private bool _confirmQuit;
    private readonly List<string> _battleLogs = new();

    private Control _gameOverOverlay = null!;
    private Label _gameOverTitle = null!;

    // 交互与动效调度状态
    private int _selectedHandCardId;
    private int _pendingMinionSlot = -1;
    private int _pendingChooseIndex;
    private int _selectedAttackerId;
    private bool _selectedHeroPower;
    private bool _useBurstToggle = true;

    private bool _pointerDown;
    private bool _isDragging;
    private Vector2 _pointerPressPos;
    private Node3D? _dragGhost;

    private float _animBusyTimer;
    private float _aiThinkTimer;
    private float _turnTimerRemaining = 75f;
    private readonly Vector3 _baseRigRot = new(-52f, 0f, 0f);

    private string? _capturePath;
    private int _captureFrames = -1;

    public override void _Ready()
    {
        _db = GameApp.Db;
        BuildStage3D();
        BuildHud2D();
        ApplyQuality(GameApp.Save.Quality);
        StartNewMatch();

        string? envCap = System.Environment.GetEnvironmentVariable("BATTLE_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            FastForwardDemoStateForCapture();
            _captureFrames = 14;
        }
    }

    private void StartNewMatch()
    {
        _battleLogs.Clear();
        _mulliganTossed.Clear();
        ClearSelection();
        _gameOverOverlay.Visible = false;
        _menuOverlay.Visible = false;

        var playerDeck = GameApp.ActiveDeck;
        var starters = DeckCodec.CreateStarterDecks(_db);
        var aiDeck = playerDeck.HeroId == "H-KAIBA" ? starters[1] : starters[0];
        ulong seed = (ulong)Time.GetTicksUsec() ^ 0x9E3779B97F4A7C15UL;

        var engine = new GameEngine(_db);
        var state = GameEngine.Create1v1(_db, seed, playerDeck.HeroId, playerDeck.CardIds, aiDeck.HeroId, aiDeck.CardIds);
        _session = new LocalBattleSession(engine, state, localSeat: 0);
        _session.CommandApplied += OnCommandApplied;

        _turnTimerRemaining = state.Config.TurnDurationSeconds;
        RebuildAllVisuals();
    }

    /// <summary>自动化截图自评辅助：快进至第 5 回合实战对峙局面，验证满屏攻防信息与槽位无遮挡。</summary>
    private void FastForwardDemoStateForCapture()
    {
        int safety = 0;
        while (_session.State.Phase != GamePhase.GameOver && _session.State.TurnNumber < 9 && ++safety < 120)
        {
            var st = _session.State;
            int seat = st.Phase == GamePhase.Mulligan
                ? (!st.Players[0].MulliganDone ? 0 : 1)
                : st.PendingChoice != null ? st.PendingChoice.Seat : st.CurrentTeam;
            if (st.TurnNumber == 9 && seat == 0 && st.PendingChoice == null) break;
            var cmd = _ai.Decide(_session.Engine, st, seat);
            _session.Engine.Apply(st, cmd);
        }
        _animBusyTimer = 0f;
        _aiThinkTimer = 999f;
        RebuildAllVisuals();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        if (_captureFrames > 0)
        {
            if (--_captureFrames == 0 && !string.IsNullOrEmpty(_capturePath))
            {
                var img = GetViewport().GetTexture().GetImage();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_capturePath)!);
                img.SavePng(_capturePath);
                GetTree().Quit(0);
            }
            return;
        }

        // 轻微摄影视差
        var vp = GetViewport();
        var vpSize = vp.GetVisibleRect().Size;
        if (vpSize.X > 1f && vpSize.Y > 1f)
        {
            var mp = vp.GetMousePosition();
            float nx = Mathf.Clamp((mp.X / vpSize.X - 0.5f) * 2f, -1f, 1f);
            float ny = Mathf.Clamp((mp.Y / vpSize.Y - 0.5f) * 2f, -1f, 1f);
            _cameraRig.RotationDegrees = _cameraRig.RotationDegrees.Lerp(_baseRigRot + new Vector3(-ny * 0.6f, -nx * 0.8f, 0f), Math.Min(1f, dt * 6f));
        }

        if (_animBusyTimer > 0f)
        {
            _animBusyTimer = Math.Max(0f, _animBusyTimer - dt);
            return;
        }

        UpdateTurnTimer(dt);
        DriveAiIfNeeded(dt);
        UpdateAimingArrowAndDrag();
        UpdateHoverTooltip();
    }

    // ======================== 3D 舞台构建 ========================

    private void BuildStage3D()
    {
        _worldEnv = new WorldEnvironment();
        AddChild(_worldEnv);

        _keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-58f, -24f, 0f),
            LightColor = new Color(1.0f, 0.99f, 0.96f),
            LightEnergy = 1.05f,
            ShadowEnabled = true,
            ShadowBlur = 1.6f,
            DirectionalShadowMaxDistance = 42f,
        };
        AddChild(_keyLight);

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-36f, 54f, 0f),
            LightColor = new Color(0.82f, 0.95f, 1.0f),
            LightEnergy = 0.42f,
        });

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-34f, 160f, 0f),
            LightColor = new Color(1.0f, 0.86f, 0.92f),
            LightEnergy = 0.55f,
        });

        _cameraRig = new Node3D
        {
            Position = new Vector3(0f, 0f, 0.55f),
            RotationDegrees = _baseRigRot,
        };
        AddChild(_cameraRig);

        _camera = new Camera3D
        {
            Position = new Vector3(0f, 0f, 20.6f),
            Fov = 31f,
            Near = 0.2f,
            Far = 65f,
            Current = true,
        };
        _cameraRig.AddChild(_camera);

        // 展台大外框 + 中央波普网点桌垫
        var outerTable = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(18.2f, 11.6f, 0.30f, cornerRadius: 0.38f, bevel: 0.055f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, -0.15f, -0.15f),
        };
        outerTable.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.55f));
        outerTable.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow));
        AddChild(outerTable);

        var centerBoard = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(17.0f, 10.6f, 0.042f, cornerRadius: 0.26f, bevel: 0.012f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.010f, -0.15f),
        };
        centerBoard.SetSurfaceOverrideMaterial(0, StudioMaterials.CreatePopPlaymatMaterial());
        centerBoard.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(Rarity.Rare));
        AddChild(centerBoard);

        // 双方 5 随从槽 + 5 法术槽定位框
        var minionTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.72f, 1.10f, rimWidth: 0.048f, height: 0.020f, cornerRadius: 0.16f);
        var spellTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.24f, 1.24f, rimWidth: 0.045f, height: 0.020f, cornerRadius: 0.14f);
        var idleSlotMat = StudioMaterials.CreateMatteResin(new Color("36405A"), 0.45f);

        for (int i = 0; i < 5; i++)
        {
            float x = SlotX(i);

            AddChild(new MeshInstance3D { Mesh = spellTrayMesh, Position = new Vector3(x, 0.028f, EnemySpellZ), MaterialOverride = idleSlotMat });
            AddChild(new MeshInstance3D { Mesh = minionTrayMesh, Position = new Vector3(x, 0.028f, EnemyMinionZ), MaterialOverride = idleSlotMat });

            var pMinionTray = new MeshInstance3D { Mesh = minionTrayMesh, Position = new Vector3(x, 0.028f, PlayerMinionZ), MaterialOverride = idleSlotMat };
            AcrylicActors.AttachSlotPickArea(pMinionTray, PickTargetKind.FriendlyMinionSlot, i, new Vector3(1.80f, 0.35f, 1.25f));
            AddChild(pMinionTray);
            _playerMinionSlotTrays[i] = pMinionTray;

            var pSpellTray = new MeshInstance3D { Mesh = spellTrayMesh, Position = new Vector3(x, 0.028f, PlayerSpellZ), MaterialOverride = idleSlotMat };
            AcrylicActors.AttachSlotPickArea(pSpellTray, PickTargetKind.FriendlySpellSlot, i, new Vector3(1.40f, 0.35f, 1.35f));
            AddChild(pSpellTray);
            _playerSpellSlotTrays[i] = pSpellTray;
        }

        // 右下我方牌库可交易高亮环 + 拾取区
        var tradeAnchor = new Node3D { Position = PlayerDeckPos };
        AcrylicActors.AttachSlotPickArea(tradeAnchor, PickTargetKind.FriendlyDeckTrade, 0, new Vector3(1.70f, 0.9f, 1.70f));
        AddChild(tradeAnchor);

        _tradeRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.88f, OuterRadius = 0.98f, Rings = 32, RingSegments = 12 },
            Position = new Vector3(0f, 0.06f, 0f),
            Visible = false,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.TeamACyan),
        };
        tradeAnchor.AddChild(_tradeRing);

        _probe = new ReflectionProbe
        {
            Position = new Vector3(0f, 3.0f, 0f),
            Size = new Vector3(22f, 10f, 16f),
            UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            Intensity = 0.75f,
            BoxProjection = true,
        };
        AddChild(_probe);

        _boardActors = new Node3D { Name = "BoardActors" };
        AddChild(_boardActors);

        _fxLayer3D = new Node3D { Name = "FxLayer3D" };
        AddChild(_fxLayer3D);

        // 3D 抛物线指向箭头节点池
        _arrowRoot = new Node3D { Name = "TargetingArrow", Visible = false };
        AddChild(_arrowRoot);
        var beadMesh = AcrylicSlabMesh.Create(0.24f, 0.24f, 0.06f, cornerRadius: 0.06f, bevel: 0.01f, cornerSegments: 3);
        var beadMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow);
        var headMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopRed);
        for (int i = 0; i < 14; i++)
        {
            var bead = new MeshInstance3D
            {
                Mesh = beadMesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = i == 13 ? headMat : beadMat,
                Scale = i == 13 ? new Vector3(1.45f, 1.45f, 1.2f) : Vector3.One,
            };
            _arrowRoot.AddChild(bead);
            _arrowBeads.Add(bead);
        }
    }

    private static float SlotX(int slot) => (slot - 2) * SlotSpacingX;

    // ======================== 极简波普 2D HUD 与弹窗构建 ========================

    private void BuildHud2D()
    {
        var hud = new CanvasLayer { Layer = 5 };
        AddChild(hud);

        // 1. 右上角菜单按钮（常驻元素 #1）
        var menuBtn = MainMenu.MakePopActionBtn("≡ 菜单", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan, height: 54f, fontSize: 23);
        menuBtn.AnchorLeft = 1f; menuBtn.AnchorRight = 1f;
        menuBtn.OffsetLeft = -156f; menuBtn.OffsetTop = 20f; menuBtn.OffsetRight = -24f; menuBtn.OffsetBottom = 74f;
        menuBtn.Pressed += () =>
        {
            _confirmConcede = false; _confirmQuit = false;
            _concedeBtn.Text = "投降"; _quitBtn.Text = "退出至主菜单";
            _menuOverlay.Visible = !_menuOverlay.Visible;
        };
        hud.AddChild(menuBtn);

        // 2. 右侧中部：结束回合按钮 + 75s 导火索计时条（常驻元素 #2）
        var endBox = new VBoxContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -202f, OffsetTop = -48f, OffsetRight = -24f, OffsetBottom = 42f,
        };
        endBox.AddThemeConstantOverride("separation", 6);
        hud.AddChild(endBox);

        _endTurnBtn = MainMenu.MakePopActionBtn("结束回合", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 62f, fontSize: 25);
        _endTurnBtn.Pressed += OnEndTurnPressed;
        endBox.AddChild(_endTurnBtn);

        _timerBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 100, Value = 100,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0f, 12f),
        };
        _timerBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = StudioMaterials.InkBlack, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        _timerBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = StudioMaterials.TeamACyan, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        endBox.AddChild(_timerBar);

        // 3. 右下角：法力水晶胶囊 + 条件爆裂开关（常驻元素 #3）
        var manaRow = new HBoxContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -450f, OffsetTop = -86f, OffsetRight = -24f, OffsetBottom = -22f,
            Alignment = BoxContainer.AlignmentMode.End,
        };
        manaRow.AddThemeConstantOverride("separation", 12);
        hud.AddChild(manaRow);

        _burstToggleBtn = MainMenu.MakePopActionBtn("⚡ 爆裂：开", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f, fontSize: 22);
        _burstToggleBtn.Visible = false;
        _burstToggleBtn.Pressed += () =>
        {
            _useBurstToggle = !_useBurstToggle;
            RefreshHudStatus();
        };
        manaRow.AddChild(_burstToggleBtn);

        var manaPanel = new PanelContainer { CustomMinimumSize = new Vector2(210f, 60f) };
        manaPanel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.PopBlue));
        manaRow.AddChild(manaPanel);

        _manaLabel = new Label
        {
            Text = "◆ 1 / 1",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _manaLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _manaLabel.AddThemeFontSizeOverride("font_size", 26);
        _manaLabel.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        manaPanel.AddChild(_manaLabel);

        // 左侧敌方最近行动 1.2s 自动滑出缩略提示（08 规范 §2.6）
        _opponentToast = new PanelContainer
        {
            Visible = false,
            OffsetLeft = 24f, OffsetTop = 220f, OffsetRight = 224f, OffsetBottom = 456f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _opponentToast.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.TeamBMagenta, pad: 10));
        hud.AddChild(_opponentToast);

        var toastV = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        toastV.AddThemeConstantOverride("separation", 6);
        _opponentToast.AddChild(toastV);

        _opponentToastArt = new TextureRect
        {
            CustomMinimumSize = new Vector2(176f, 176f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        toastV.AddChild(_opponentToastArt);

        _opponentToastName = new Label { HorizontalAlignment = HorizontalAlignment.Center, ClipText = true };
        _opponentToastName.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _opponentToastName.AddThemeFontSizeOverride("font_size", 22);
        _opponentToastName.AddThemeColorOverride("font_color", Colors.White);
        toastV.AddChild(_opponentToastName);

        // 悬停/长按详情浮层
        _tooltipPanel = new PanelContainer
        {
            Visible = false,
            CustomMinimumSize = new Vector2(360f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipPanel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.PopYellow));
        hud.AddChild(_tooltipPanel);

        var tipBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        tipBox.AddThemeConstantOverride("separation", 6);
        _tooltipPanel.AddChild(tipBox);

        _tooltipTitle = new Label();
        _tooltipTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _tooltipTitle.AddThemeFontSizeOverride("font_size", 26);
        _tooltipTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        tipBox.AddChild(_tooltipTitle);

        _tooltipBody = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330f, 0f) };
        _tooltipBody.AddThemeFontSizeOverride("font_size", 23);
        _tooltipBody.AddThemeColorOverride("font_color", Colors.White);
        tipBox.AddChild(_tooltipBody);

        _tooltipKeywords = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330f, 0f) };
        _tooltipKeywords.AddThemeFontSizeOverride("font_size", 21);
        _tooltipKeywords.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        tipBox.AddChild(_tooltipKeywords);

        BuildMulliganOverlay(hud);
        BuildChoiceOverlay(hud);
        BuildMenuOverlay(hud);
        BuildGameOverOverlay(hud);
    }

    private void BuildMulliganOverlay(CanvasLayer hud)
    {
        _mulliganOverlay = new ColorRect { Color = new Color(0.06f, 0.08f, 0.13f, 0.78f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_mulliganOverlay);

        var center = new VBoxContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -620f, OffsetRight = 620f, OffsetTop = -250f, OffsetBottom = 250f,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        center.AddThemeConstantOverride("separation", 26);
        _mulliganOverlay.AddChild(center);

        var title = new Label { Text = "起手换牌", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        title.AddThemeFontSizeOverride("font_size", 38);
        title.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        center.AddChild(title);

        _mulliganCardsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _mulliganCardsRow.AddThemeConstantOverride("separation", 24);
        center.AddChild(_mulliganCardsRow);

        var confirmBtn = MainMenu.MakePopActionBtn("确认开战", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 64f, fontSize: 28);
        confirmBtn.CustomMinimumSize = new Vector2(280f, 64f);
        confirmBtn.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        confirmBtn.Pressed += () =>
        {
            _session.Submit(new MulliganCmd(0, _mulliganTossed.ToArray()));
            _mulliganOverlay.Visible = false;
        };
        center.AddChild(confirmBtn);
    }

    private void BuildChoiceOverlay(CanvasLayer hud)
    {
        _choiceOverlay = new ColorRect { Color = new Color(0.06f, 0.08f, 0.13f, 0.80f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_choiceOverlay);

        var center = new VBoxContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -680f, OffsetRight = 680f, OffsetTop = -240f, OffsetBottom = 240f,
            Alignment = BoxContainer.AlignmentMode.Center,
        };
        center.AddThemeConstantOverride("separation", 24);
        _choiceOverlay.AddChild(center);

        _choiceTitle = new Label { Text = "发现", HorizontalAlignment = HorizontalAlignment.Center };
        _choiceTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _choiceTitle.AddThemeFontSizeOverride("font_size", 36);
        _choiceTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        center.AddChild(_choiceTitle);

        _choiceCardsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _choiceCardsRow.AddThemeConstantOverride("separation", 26);
        center.AddChild(_choiceCardsRow);
    }

    private void BuildMenuOverlay(CanvasLayer hud)
    {
        _menuOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.72f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_menuOverlay);

        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -340f, OffsetRight = 340f, OffsetTop = -300f, OffsetBottom = 300f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(Colors.White, StudioMaterials.InkBlack, pad: 26));
        _menuOverlay.AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 14);
        panel.AddChild(vbox);

        var head = new Label { Text = "对局菜单", HorizontalAlignment = HorizontalAlignment.Center };
        head.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        head.AddThemeFontSizeOverride("font_size", 32);
        head.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        vbox.AddChild(head);

        var rowSettings = new HBoxContainer();
        rowSettings.AddThemeConstantOverride("separation", 12);
        vbox.AddChild(rowSettings);

        var qBtn = MainMenu.MakePopActionBtn("切换画质", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f, fontSize: 22);
        qBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        qBtn.Pressed += () =>
        {
            GameApp.Save.Quality = (QualityTier)(((int)GameApp.Save.Quality + 1) % 3);
            GameApp.PersistSave();
            ApplyQuality(GameApp.Save.Quality);
            RebuildAllVisuals();
        };
        rowSettings.AddChild(qBtn);

        var spdBtn = MainMenu.MakePopActionBtn("切换倍速", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f, fontSize: 22);
        spdBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        spdBtn.Pressed += () =>
        {
            GameApp.Save.AnimSpeed = GameApp.Save.AnimSpeed < 1.2f ? 1.5f : GameApp.Save.AnimSpeed < 1.8f ? 2.0f : 1.0f;
            GameApp.PersistSave();
            spdBtn.Text = $"动效：{GameApp.Save.AnimSpeed:0.#}x";
        };
        rowSettings.AddChild(spdBtn);

        // 战斗日志默认收纳在菜单内（08 规范 §2.6）
        _logScroll = new ScrollContainer { CustomMinimumSize = new Vector2(0f, 220f), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        vbox.AddChild(_logScroll);
        _logListBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _logScroll.AddChild(_logListBox);

        _concedeBtn = MainMenu.MakePopActionBtn("投降", StudioMaterials.PopRed, Colors.White, StudioMaterials.InkBlack, height: 52f, fontSize: 24);
        _concedeBtn.Pressed += () =>
        {
            if (!_confirmConcede)
            {
                _confirmConcede = true;
                _concedeBtn.Text = "再次点击确认投降";
                return;
            }
            _menuOverlay.Visible = false;
            _session.Submit(new ConcedeCmd(0));
        };
        vbox.AddChild(_concedeBtn);

        _quitBtn = MainMenu.MakePopActionBtn("退出至主菜单", StudioMaterials.InkBlack, Colors.White, StudioMaterials.InkBlack, height: 52f, fontSize: 22);
        _quitBtn.Pressed += () =>
        {
            if (!_confirmQuit)
            {
                _confirmQuit = true;
                _quitBtn.Text = "再次点击确认退出";
                return;
            }
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        vbox.AddChild(_quitBtn);

        var closeBtn = MainMenu.MakePopActionBtn("继续对局", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 52f, fontSize: 24);
        closeBtn.Pressed += () => _menuOverlay.Visible = false;
        vbox.AddChild(closeBtn);
    }

    private void BuildGameOverOverlay(CanvasLayer hud)
    {
        _gameOverOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.82f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_gameOverOverlay);

        var box = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -280f, OffsetRight = 280f, OffsetTop = -170f, OffsetBottom = 170f,
        };
        box.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.PopYellow, pad: 32));
        _gameOverOverlay.AddChild(box);

        var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 20);
        box.AddChild(vbox);

        _gameOverTitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _gameOverTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _gameOverTitle.AddThemeFontSizeOverride("font_size", 46);
        vbox.AddChild(_gameOverTitle);

        var againBtn = MainMenu.MakePopActionBtn("再来一局", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 60f, fontSize: 26);
        againBtn.Pressed += StartNewMatch;
        vbox.AddChild(againBtn);

        var homeBtn = MainMenu.MakePopActionBtn("返回主菜单", Colors.White, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 54f, fontSize: 24);
        homeBtn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        vbox.AddChild(homeBtn);
    }

    // ======================== 状态渲染与高亮同步 ========================

    private void RebuildAllVisuals()
    {
        foreach (var child in _boardActors.GetChildren()) child.QueueFree();
        _entityNodes.Clear();

        var st = _session.State;
        var eng = _session.Engine;
        bool refract = GameApp.Save.Quality == QualityTier.High;
        var p0 = st.Players[0];
        var p1 = st.Players[1];
        bool isMyActiveMain = st.Phase == GamePhase.Main && st.PendingChoice == null && st.CurrentTeam == 0 && !p0.TurnEnded;

        var highlightedTargets = ComputeHighlightedTargetIds();

        // 1. 双方英雄与英雄技能
        var h0Def = _db.GetHero(p0.HeroId);
        var h0Ent = st.GetEntity(p0.HeroEntityId);
        string fallbackArt0 = _db.FindByName("青眼白龙")?.Art ?? _db.All[0].Art;
        var hero0Node = AcrylicActors.CreateHeroStandee(h0Def, StudioMaterials.TeamACyan, refract,
            armor: h0Ent.Armor, fallbackArtPath: fallbackArt0, entityId: h0Ent.Id,
            currentHp: eng.GetHealth(st, h0Ent), isHighlightedTarget: highlightedTargets.Contains(h0Ent.Id));
        hero0Node.Position = PlayerHeroPos;
        RegisterEntityNode(h0Ent.Id, hero0Node);

        bool hp0Usable = isMyActiveMain && !p0.HeroPowerUsedThisTurn && p0.Mana >= h0Def.HeroPower.Cost
            && eng.GetLegalCommands(st, 0).Any(c => c is HeroPowerCmd);
        var hp0Node = AcrylicActors.CreateHeroPowerToken(h0Def, 0, hp0Usable, p0.HeroPowerUsedThisTurn);
        hp0Node.Position = PlayerHeroPowerPos;
        _boardActors.AddChild(hp0Node);

        var h1Def = _db.GetHero(p1.HeroId);
        var h1Ent = st.GetEntity(p1.HeroEntityId);
        string fallbackArt1 = _db.FindByName("黑魔术师")?.Art ?? _db.All[0].Art;
        var hero1Node = AcrylicActors.CreateHeroStandee(h1Def, StudioMaterials.TeamBMagenta, refract,
            armor: h1Ent.Armor, fallbackArtPath: fallbackArt1, entityId: h1Ent.Id,
            currentHp: eng.GetHealth(st, h1Ent), isHighlightedTarget: highlightedTargets.Contains(h1Ent.Id));
        hero1Node.Position = EnemyHeroPos;
        RegisterEntityNode(h1Ent.Id, hero1Node);

        var hp1Node = AcrylicActors.CreateHeroPowerToken(h1Def, 1, false, p1.HeroPowerUsedThisTurn);
        hp1Node.Position = EnemyHeroPowerPos;
        _boardActors.AddChild(hp1Node);

        // 2. 双方 5 随从槽
        for (int slot = 0; slot < 5; slot++)
        {
            int m1Id = p1.MinionSlots[slot];
            if (m1Id != 0)
            {
                var mEnt = st.GetEntity(m1Id);
                var mDef = eng.GetCardDef(mEnt.CardId);
                var node = AcrylicActors.CreateMinionStandee(mDef, StudioMaterials.TeamBMagenta, refract,
                    overrideAtk: eng.GetAttack(st, mEnt), overrideHp: eng.GetHealth(st, mEnt),
                    forceDivineShield: eng.HasKeyword(st, mEnt, KeywordFlags.DivineShield),
                    entityId: mEnt.Id,
                    hasTauntOverride: eng.HasKeyword(st, mEnt, KeywordFlags.Taunt),
                    isFrozen: mEnt.IsFrozen,
                    isHighlightedTarget: highlightedTargets.Contains(mEnt.Id));
                node.Position = new Vector3(SlotX(slot), 0.03f, EnemyMinionZ);
                RegisterEntityNode(mEnt.Id, node);
            }

            int m0Id = p0.MinionSlots[slot];
            if (m0Id != 0)
            {
                var mEnt = st.GetEntity(m0Id);
                var mDef = eng.GetCardDef(mEnt.CardId);
                bool canAtk = isMyActiveMain && eng.GetLegalCommands(st, 0).Any(c => c is AttackCmd a && a.AttackerId == mEnt.Id);
                var node = AcrylicActors.CreateMinionStandee(mDef, StudioMaterials.TeamACyan, refract,
                    overrideAtk: eng.GetAttack(st, mEnt), overrideHp: eng.GetHealth(st, mEnt),
                    forceDivineShield: eng.HasKeyword(st, mEnt, KeywordFlags.DivineShield),
                    entityId: mEnt.Id,
                    hasTauntOverride: eng.HasKeyword(st, mEnt, KeywordFlags.Taunt),
                    isFrozen: mEnt.IsFrozen,
                    canAct: canAtk,
                    isHighlightedTarget: highlightedTargets.Contains(mEnt.Id));
                node.Position = new Vector3(SlotX(slot), 0.03f, PlayerMinionZ);
                RegisterEntityNode(mEnt.Id, node);
            }
        }

        // 3. 双方 5 法术/陷阱/护符槽（敌方陷阱背面盖牌隐藏身份，我方陷阱可悬停查看）
        for (int slot = 0; slot < 5; slot++)
        {
            int s1Id = p1.SpellSlots[slot];
            if (s1Id != 0)
            {
                var sEnt = st.GetEntity(s1Id);
                var sDef = eng.GetCardDef(sEnt.CardId);
                Node3D node;
                if (sDef.SpellKind == SpellKind.Trap)
                {
                    var hiddenCard = new CardDef { Id = "HIDDEN", Name = "敌方陷阱", Type = CardType.Spell, SpellKind = SpellKind.Trap, Text = "满足触发条件时自动翻开生效。" };
                    node = AcrylicActors.CreateTrapTile(hiddenCard, StudioMaterials.TeamBMagenta);
                }
                else
                {
                    node = AcrylicActors.CreateAmuletStandee(sDef, StudioMaterials.TeamBMagenta, refract, sEnt.Durability);
                }
                node.Position = new Vector3(SlotX(slot), 0.03f, EnemySpellZ);
                RegisterEntityNode(sEnt.Id, node);
            }

            int s0Id = p0.SpellSlots[slot];
            if (s0Id != 0)
            {
                var sEnt = st.GetEntity(s0Id);
                var sDef = eng.GetCardDef(sEnt.CardId);
                var node = sDef.SpellKind == SpellKind.Trap
                    ? AcrylicActors.CreateTrapTile(sDef, StudioMaterials.TeamACyan)
                    : AcrylicActors.CreateAmuletStandee(sDef, StudioMaterials.TeamACyan, refract, sEnt.Durability);
                node.Position = new Vector3(SlotX(slot), 0.03f, PlayerSpellZ);
                RegisterEntityNode(sEnt.Id, node);
            }
        }

        // 4. 牌库摞、墓地摞与远端敌方手牌卡背扇形
        if (p1.Deck.Count > 0)
        {
            var d1 = AcrylicActors.CreateCardStack(p1.Deck.Count);
            d1.Position = EnemyDeckPos;
            _boardActors.AddChild(d1);
        }
        if (p0.Deck.Count > 0)
        {
            var d0 = AcrylicActors.CreateCardStack(p0.Deck.Count);
            d0.Position = PlayerDeckPos;
            _boardActors.AddChild(d0);
        }
        if (p0.Graveyard.Count > 0)
        {
            var g0 = AcrylicActors.CreateCardStack(p0.Graveyard.Count);
            g0.Position = PlayerGravePos;
            _boardActors.AddChild(g0);
        }

        // 远端敌方手牌数（纯 3D 卡背砖排列，不写多余文字）
        int oppHand = p1.Hand.Count;
        if (oppHand > 0)
        {
            var backMesh = AcrylicSlabMesh.Create(0.76f, 0.76f, 0.045f, cornerRadius: 0.06f, bevel: 0.01f);
            var backMat = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow);
            float span = Math.Min(6.8f, (oppHand - 1) * 0.82f);
            for (int i = 0; i < oppHand; i++)
            {
                float x = oppHand == 1 ? 0f : -span * 0.5f + span * i / (oppHand - 1);
                var m = new MeshInstance3D
                {
                    Mesh = backMesh,
                    Position = new Vector3(x, 0.25f, -4.65f),
                    RotationDegrees = new Vector3(-35f, 0f, 0f),
                    MaterialOverride = backMat,
                };
                _boardActors.AddChild(m);
            }
        }

        // 5. 前景我方手牌扇形
        int handCount = p0.Hand.Count;
        if (handCount > 0 && st.Phase != GamePhase.Mulligan)
        {
            var legalCmds = isMyActiveMain ? eng.GetLegalCommands(st, 0) : new List<GameCommand>();
            float totalSpan = Math.Min(11.4f, (handCount - 1) * 1.56f);
            for (int i = 0; i < handCount; i++)
            {
                int cid = p0.Hand[i];
                var cEnt = st.GetEntity(cid);
                var cDef = eng.GetCardDef(cEnt.CardId);
                bool playable = legalCmds.Any(c => (c is PlayCardCmd pc && pc.EntityId == cid) || (c is TradeCmd tc && tc.EntityId == cid));
                bool selected = cid == _selectedHandCardId;

                var slab = AcrylicActors.CreateHandSlab(cDef, refract,
                    entityId: cid,
                    overrideCost: eng.GetCost(st, cEnt),
                    overrideAtk: cDef.Type == CardType.Minion ? eng.GetAttack(st, cEnt) : null,
                    overrideHp: cDef.Type == CardType.Minion ? eng.GetHealth(st, cEnt) : null,
                    isPlayable: playable,
                    isSelected: selected);

                float t = handCount == 1 ? 0f : (float)i / (handCount - 1) - 0.5f;
                float x = handCount == 1 ? 0f : t * totalSpan;
                float archZ = Math.Abs(t) * 0.35f;
                slab.Position = new Vector3(x, selected ? 1.15f : 0.78f + i * 0.008f, (selected ? 4.82f : 5.08f) + archZ);
                slab.RotationDegrees = new Vector3(-48f, -t * 7f, -t * 5f);
                RegisterEntityNode(cid, slab);
            }
        }

        UpdateSlotHighlights();
        RefreshHudStatus();
        SyncPopupsWithState();
    }

    private void RegisterEntityNode(int entityId, Node3D node)
    {
        _boardActors.AddChild(node);
        _entityNodes[entityId] = node;
        _lastKnownEntityPos[entityId] = node.Position;
    }

    private HashSet<int> ComputeHighlightedTargetIds()
    {
        var set = new HashSet<int>();
        var st = _session.State;
        var eng = _session.Engine;
        if (st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != 0) return set;

        if (_selectedAttackerId > 0)
        {
            foreach (var c in eng.GetLegalCommands(st, 0))
                if (c is AttackCmd a && a.AttackerId == _selectedAttackerId) set.Add(a.TargetId);
        }
        else if (_selectedHeroPower)
        {
            foreach (var c in eng.GetLegalCommands(st, 0))
                if (c is HeroPowerCmd hp && hp.TargetId > 0) set.Add(hp.TargetId);
        }
        else if (_selectedHandCardId > 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent != null)
            {
                var def = eng.GetCardDef(ent.CardId);
                if (def.Type == CardType.Spell && def.SpellKind == SpellKind.Normal)
                {
                    foreach (var c in eng.GetLegalCommands(st, 0))
                        if (c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.TargetId > 0) set.Add(pc.TargetId);
                }
                else if (def.Type == CardType.Minion && _pendingMinionSlot >= 0)
                {
                    foreach (var c in eng.GetLegalCommands(st, 0))
                        if (c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.SlotIndex == _pendingMinionSlot && pc.TargetId > 0)
                            set.Add(pc.TargetId);
                }
            }
        }
        return set;
    }

    private void UpdateSlotHighlights()
    {
        var idleMat = StudioMaterials.CreateMatteResin(new Color("36405A"), 0.45f);
        var activeMinionMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow);
        var activeSpellMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.TeamACyan);

        bool highlightMinionSlots = false;
        bool highlightSpellSlots = false;
        bool highlightTrade = false;

        var st = _session.State;
        if (_selectedHandCardId > 0 && _pendingMinionSlot < 0 && st.Phase == GamePhase.Main)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent != null)
            {
                var def = _session.Engine.GetCardDef(ent.CardId);
                var legal = _session.Engine.GetLegalCommands(st, 0);
                highlightMinionSlots = def.Type == CardType.Minion && legal.Any(c => c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId);
                highlightSpellSlots = def.Type == CardType.Spell && def.SpellKind is SpellKind.Trap or SpellKind.Amulet
                    && legal.Any(c => c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId);
                highlightTrade = legal.Any(c => c is TradeCmd tc && tc.EntityId == _selectedHandCardId);
            }
        }

        for (int i = 0; i < 5; i++)
        {
            _playerMinionSlotTrays[i].MaterialOverride = highlightMinionSlots && st.Players[0].MinionSlots[i] == 0 ? activeMinionMat : idleMat;
            _playerSpellSlotTrays[i].MaterialOverride = highlightSpellSlots && st.Players[0].SpellSlots[i] == 0 ? activeSpellMat : idleMat;
        }
        _tradeRing.Visible = highlightTrade;
    }

    private void RefreshHudStatus()
    {
        var st = _session.State;
        var p0 = st.Players[0];
        string lockTxt = p0.OverloadLocked > 0 ? $" (锁{p0.OverloadLocked})" : "";
        _manaLabel.Text = $"◆ {p0.Mana} / {p0.MaxMana}{lockTxt}";

        bool myTurn = st.Phase == GamePhase.Main && st.CurrentTeam == 0 && !p0.TurnEnded;
        _endTurnBtn.Disabled = !myTurn || st.PendingChoice != null;
        _endTurnBtn.Text = myTurn ? "结束回合" : "敌方回合";

        // 爆裂小开关：仅在选中具备爆裂且剩余法力足够的手牌时显示
        bool showBurst = false;
        if (_selectedHandCardId > 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent != null && _session.Engine.GetCardDef(ent.CardId).Burst is { } b && p0.Mana >= b)
            {
                showBurst = true;
                _burstToggleBtn.Text = _useBurstToggle ? $"⚡ 爆裂{b}：开" : $"⚡ 爆裂{b}：关";
            }
        }
        _burstToggleBtn.Visible = showBurst;
    }

    private void SyncPopupsWithState()
    {
        var st = _session.State;

        // 1. 开局换牌界面
        if (st.Phase == GamePhase.Mulligan && !st.Players[0].MulliganDone)
        {
            _mulliganOverlay.Visible = true;
            foreach (var c in _mulliganCardsRow.GetChildren()) c.QueueFree();
            foreach (int cid in st.Players[0].Hand)
            {
                var def = _session.Engine.GetCardDef(st.GetEntity(cid).CardId);
                bool tossed = _mulliganTossed.Contains(cid);
                var btn = CreatePopupCardButton(def, tossed ? "↻ 换掉" : null);
                btn.Pressed += () =>
                {
                    if (!_mulliganTossed.Remove(cid)) _mulliganTossed.Add(cid);
                    SyncPopupsWithState();
                };
                _mulliganCardsRow.AddChild(btn);
            }
        }
        else
        {
            _mulliganOverlay.Visible = false;
        }

        // 2. 发现 / 选牌弃置弹窗
        if (st.PendingChoice is { Seat: 0 } pc)
        {
            _choiceOverlay.Visible = true;
            _choiceTitle.Text = pc.Kind == ChoiceKind.DiscardFromHand ? "选择一张手牌弃置" : "发现一张卡牌";
            foreach (var c in _choiceCardsRow.GetChildren()) c.QueueFree();

            int count = pc.OptionCount;
            for (int i = 0; i < count; i++)
            {
                int optIdx = i;
                CardDef def = pc.Kind == ChoiceKind.DiscardFromHand
                    ? _session.Engine.GetCardDef(st.GetEntity(pc.OptionEntityIds[i]).CardId)
                    : _session.Engine.GetCardDef(pc.OptionCardIds[i]);
                var btn = CreatePopupCardButton(def, null);
                btn.Pressed += () =>
                {
                    _choiceOverlay.Visible = false;
                    _session.Submit(new ChooseCmd(0, optIdx));
                };
                _choiceCardsRow.AddChild(btn);
            }
        }
        else if (_pendingMinionSlot < 0 || !_choiceOverlay.Visible)
        {
            _choiceOverlay.Visible = false;
        }

        // 3. 胜负结算面板
        if (st.Phase == GamePhase.GameOver)
        {
            _gameOverOverlay.Visible = true;
            if (st.WinningTeam == 0)
            {
                _gameOverTitle.Text = "VICTORY · 胜利";
                _gameOverTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
            }
            else if (st.WinningTeam == 1)
            {
                _gameOverTitle.Text = "DEFEAT · 落败";
                _gameOverTitle.AddThemeColorOverride("font_color", StudioMaterials.TeamBMagenta);
            }
            else
            {
                _gameOverTitle.Text = "DRAW · 平局";
                _gameOverTitle.AddThemeColorOverride("font_color", Colors.White);
            }
        }
    }

    private Button CreatePopupCardButton(CardDef card, string? badgeOverlayText)
    {
        var holder = new Button
        {
            CustomMinimumSize = new Vector2(268f, 356f),
            FocusMode = Control.FocusModeEnum.None,
        };
        var style = MakePopBox(StudioMaterials.InkBlack, badgeOverlayText != null ? StudioMaterials.PopRed : StudioMaterials.PopYellow, pad: 10);
        holder.AddThemeStyleboxOverride("normal", style);
        holder.AddThemeStyleboxOverride("hover", style);
        holder.AddThemeStyleboxOverride("pressed", style);

        var vbox = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, OffsetLeft = 10f, OffsetTop = 10f, OffsetRight = -10f, OffsetBottom = -10f, MouseFilter = Control.MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 8);
        holder.AddChild(vbox);

        var art = new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(card.Art),
            CustomMinimumSize = new Vector2(240f, 240f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        vbox.AddChild(art);

        var name = new Label
        {
            Text = badgeOverlayText != null ? $"{card.Name}  [{badgeOverlayText}]" : $"[{card.Cost}] {card.Name}",
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        name.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        name.AddThemeFontSizeOverride("font_size", 22);
        name.AddThemeColorOverride("font_color", badgeOverlayText != null ? StudioMaterials.PopRed : Colors.White);
        vbox.AddChild(name);

        var desc = new Label
        {
            Text = card.Text,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxLinesVisible = 2,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        desc.AddThemeFontSizeOverride("font_size", 18);
        desc.AddThemeColorOverride("font_color", new Color("CBD5E8"));
        vbox.AddChild(desc);

        return holder;
    }

    // ======================== 拖拽 + 点选双模输入 ========================

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_animBusyTimer > 0f || _mulliganOverlay.Visible || _choiceOverlay.Visible || _menuOverlay.Visible || _gameOverOverlay.Visible)
            return;

        var st = _session.State;
        if (st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != 0 || st.Players[0].TurnEnded)
            return;

        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
        {
            ClearSelection();
            RebuildAllVisuals();
            return;
        }

        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mb)
        {
            if (mb.Pressed)
            {
                _pointerDown = true;
                _isDragging = false;
                _pointerPressPos = mb.Position;
                HandlePointerDown(mb.Position);
            }
            else if (_pointerDown)
            {
                _pointerDown = false;
                if (_isDragging)
                {
                    _isDragging = false;
                    DestroyDragGhost();
                    HandlePointerReleaseOrClickTarget(mb.Position, fromDrag: true);
                }
            }
        }
        else if (@event is InputEventMouseMotion mm && _pointerDown && !_isDragging)
        {
            if (mm.Position.DistanceTo(_pointerPressPos) > 14f && (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedHeroPower))
            {
                _isDragging = true;
                if (_selectedHandCardId > 0 && _pendingMinionSlot < 0)
                    SpawnDragGhost(_selectedHandCardId);
            }
        }
    }

    private void HandlePointerDown(Vector2 screenPos)
    {
        var picked = PickAtScreen(screenPos);

        // 若已经处于选目标/选槽位状态，优先尝试把本次点击作为目标提交！
        if (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedHeroPower)
        {
            // 点击另一张手牌则直接切换选中手牌
            if (picked is { Kind: PickTargetKind.HandCard } hc && hc.EntityId != _selectedHandCardId)
            {
                ClearSelection();
                SelectHandCard(hc.EntityId);
                RebuildAllVisuals();
                return;
            }
            if (HandlePointerReleaseOrClickTarget(screenPos, fromDrag: false))
                return;
        }

        if (picked == null)
        {
            if (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedHeroPower)
            {
                ClearSelection();
                RebuildAllVisuals();
            }
            return;
        }

        switch (picked.Kind)
        {
            case PickTargetKind.HandCard:
                ClearSelection();
                SelectHandCard(picked.EntityId);
                RebuildAllVisuals();
                break;

            case PickTargetKind.BoardEntity:
                var ent = _session.State.TryGetEntity(picked.EntityId);
                if (ent != null && ent.OwnerSeat == 0 && ent.Zone == Zone.Board)
                {
                    bool canAtk = _session.Engine.GetLegalCommands(_session.State, 0)
                        .Any(c => c is AttackCmd a && a.AttackerId == ent.Id);
                    if (canAtk)
                    {
                        ClearSelection();
                        _selectedAttackerId = ent.Id;
                        RebuildAllVisuals();
                    }
                }
                break;

            case PickTargetKind.HeroPower when picked.EntityId == 0:
                if (_session.Engine.GetLegalCommands(_session.State, 0).Any(c => c is HeroPowerCmd))
                {
                    ClearSelection();
                    _selectedHeroPower = true;
                    // 若英雄技能无需目标则直接释放
                    if (_session.Engine.Validate(_session.State, new HeroPowerCmd(0, 0)) == null)
                    {
                        ClearSelection();
                        _session.Submit(new HeroPowerCmd(0, 0));
                    }
                    else
                    {
                        RebuildAllVisuals();
                    }
                }
                break;
        }
    }

    private void SelectHandCard(int entityId)
    {
        _selectedHandCardId = entityId;
        var ent = _session.State.TryGetEntity(entityId);
        if (ent != null)
        {
            var def = _session.Engine.GetCardDef(ent.CardId);
            _useBurstToggle = def.Burst is { } b && _session.State.Players[0].Mana >= b;
        }
    }

    private bool HandlePointerReleaseOrClickTarget(Vector2 screenPos, bool fromDrag)
    {
        var st = _session.State;
        var eng = _session.Engine;
        var picked = PickAtScreen(screenPos);
        var worldOnTable = ProjectToTablePlane(screenPos, 0.2f);

        // 1. 随从攻击指向
        if (_selectedAttackerId > 0)
        {
            if (picked is { Kind: PickTargetKind.BoardEntity } be)
            {
                var atkCmd = new AttackCmd(0, _selectedAttackerId, be.EntityId);
                if (eng.Validate(st, atkCmd) == null)
                {
                    ClearSelection();
                    _session.Submit(atkCmd);
                    return true;
                }
            }
            if (!fromDrag) { ClearSelection(); RebuildAllVisuals(); }
            return false;
        }

        // 2. 英雄技能指向
        if (_selectedHeroPower)
        {
            if (picked is { Kind: PickTargetKind.BoardEntity } be)
            {
                var hpCmd = new HeroPowerCmd(0, be.EntityId);
                if (eng.Validate(st, hpCmd) == null)
                {
                    ClearSelection();
                    _session.Submit(hpCmd);
                    return true;
                }
            }
            if (!fromDrag) { ClearSelection(); RebuildAllVisuals(); }
            return false;
        }

        // 3. 手牌出牌或交易
        if (_selectedHandCardId > 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent == null) { ClearSelection(); return false; }
            var def = eng.GetCardDef(ent.CardId);
            bool burst = def.Burst is { } b && st.Players[0].Mana >= b && _useBurstToggle;

            // 3a. 拖到右侧我方牌库触发「可交易」
            if (picked is { Kind: PickTargetKind.FriendlyDeckTrade })
            {
                var trCmd = new TradeCmd(0, ent.Id);
                if (eng.Validate(st, trCmd) == null)
                {
                    ClearSelection();
                    _session.Submit(trCmd);
                    return true;
                }
            }

            // 3b. 随从：先选空槽 → 若有抉择弹窗抉择 → 若有登场目标再指目标
            if (def.Type == CardType.Minion)
            {
                if (_pendingMinionSlot < 0)
                {
                    int slot = picked is { Kind: PickTargetKind.FriendlyMinionSlot } ms ? ms.SlotIndex : NearestEmptyMinionSlot(worldOnTable, fromDrag);
                    if (slot >= 0 && st.Players[0].MinionSlots[slot] == 0)
                    {
                        return AdvanceMinionPlacement(ent, def, slot, burst);
                    }
                }
                else if (picked is { Kind: PickTargetKind.BoardEntity } targetArea)
                {
                    var cmd = new PlayCardCmd(0, ent.Id, SlotIndex: _pendingMinionSlot, TargetId: targetArea.EntityId, ChooseIndex: _pendingChooseIndex, UseBurst: burst);
                    if (eng.Validate(st, cmd) == null)
                    {
                        ClearSelection();
                        _session.Submit(cmd);
                        return true;
                    }
                }
            }
            // 3c. 陷阱 / 护符：放入空法术槽
            else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
            {
                int slot = picked is { Kind: PickTargetKind.FriendlySpellSlot } ss ? ss.SlotIndex : NearestEmptySpellSlot(worldOnTable, fromDrag);
                if (slot >= 0)
                {
                    var cmd = new PlayCardCmd(0, ent.Id, SlotIndex: slot, UseBurst: burst);
                    if (eng.Validate(st, cmd) == null)
                    {
                        ClearSelection();
                        _session.Submit(cmd);
                        return true;
                    }
                }
            }
            // 3d. 普通法术（指向或非指向）
            else
            {
                if (picked is { Kind: PickTargetKind.BoardEntity } targetArea)
                {
                    var targeted = new PlayCardCmd(0, ent.Id, TargetId: targetArea.EntityId, UseBurst: burst);
                    if (eng.Validate(st, targeted) == null)
                    {
                        ClearSelection();
                        _session.Submit(targeted);
                        return true;
                    }
                }
                if (worldOnTable.Z < 3.95f)
                {
                    var untargeted = new PlayCardCmd(0, ent.Id, UseBurst: burst);
                    if (eng.Validate(st, untargeted) == null)
                    {
                        ClearSelection();
                        _session.Submit(untargeted);
                        return true;
                    }
                }
            }

            if (!fromDrag && (picked == null || picked.EntityId != _selectedHandCardId))
            {
                ClearSelection();
                RebuildAllVisuals();
            }
        }

        return false;
    }

    private bool AdvanceMinionPlacement(Entity ent, CardDef def, int slot, bool burst)
    {
        var st = _session.State;
        var eng = _session.Engine;

        // 检查是否有抉择（如青眼的贤士）
        var chooseEff = def.Effects.FirstOrDefault(e => e.Trigger.Contains(Trigger.ChooseOne));
        if (chooseEff?.Options is { Count: >= 2 } opts)
        {
            _pendingMinionSlot = slot;
            ShowChooseOnePopup(ent, opts, slot, burst);
            return true;
        }

        // 检查无需目标即可直接打出
        var direct = new PlayCardCmd(0, ent.Id, SlotIndex: slot, TargetId: 0, UseBurst: burst);
        if (eng.Validate(st, direct) == null)
        {
            ClearSelection();
            _session.Submit(direct);
            return true;
        }

        // 需要选择登场目标：进入拉箭头瞄准阶段
        bool anyTargetedValid = eng.GetLegalCommands(st, 0)
            .Any(c => c is PlayCardCmd pc && pc.EntityId == ent.Id && pc.SlotIndex == slot && pc.UseBurst == burst && pc.TargetId > 0);
        if (anyTargetedValid)
        {
            _pendingMinionSlot = slot;
            RebuildAllVisuals();
            return true;
        }

        return false;
    }

    private void ShowChooseOnePopup(Entity ent, List<ChooseOptionDef> opts, int slot, bool burst)
    {
        _choiceOverlay.Visible = true;
        _choiceTitle.Text = "抉择一项效果";
        foreach (var c in _choiceCardsRow.GetChildren()) c.QueueFree();

        var baseDef = _session.Engine.GetCardDef(ent.CardId);
        for (int i = 0; i < opts.Count; i++)
        {
            int ci = i;
            var optCard = new CardDef
            {
                Id = $"{baseDef.Id}_OPT{i}",
                Name = $"选项 {i + 1}",
                Type = CardType.Spell,
                Cost = baseDef.Cost,
                Art = baseDef.Art,
                Text = opts[i].Text,
            };
            var btn = CreatePopupCardButton(optCard, null);
            btn.Pressed += () =>
            {
                _choiceOverlay.Visible = false;
                var cmd = new PlayCardCmd(0, ent.Id, SlotIndex: slot, ChooseIndex: ci, UseBurst: burst);
                ClearSelection();
                _session.Submit(cmd);
            };
            _choiceCardsRow.AddChild(btn);
        }
    }

    private int NearestEmptyMinionSlot(Vector3 worldPos, bool fromDrag)
    {
        if (!fromDrag || Math.Abs(worldPos.Z - PlayerMinionZ) > 1.35f) return -1;
        int best = -1; float bestDist = 1.15f;
        for (int i = 0; i < 5; i++)
        {
            if (_session.State.Players[0].MinionSlots[i] != 0) continue;
            float d = Math.Abs(worldPos.X - SlotX(i));
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    private int NearestEmptySpellSlot(Vector3 worldPos, bool fromDrag)
    {
        if (!fromDrag || Math.Abs(worldPos.Z - PlayerSpellZ) > 1.25f) return -1;
        int best = -1; float bestDist = 1.10f;
        for (int i = 0; i < 5; i++)
        {
            if (_session.State.Players[0].SpellSlots[i] != 0) continue;
            float d = Math.Abs(worldPos.X - SlotX(i));
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    private void SpawnDragGhost(int entityId)
    {
        DestroyDragGhost();
        var ent = _session.State.TryGetEntity(entityId);
        if (ent == null) return;
        var def = _session.Engine.GetCardDef(ent.CardId);
        _dragGhost = AcrylicActors.CreateHandSlab(def, false, entityId: 0, overrideCost: _session.Engine.GetCost(_session.State, ent));
        _dragGhost.Scale = Vector3.One * 0.78f;
        _fxLayer3D.AddChild(_dragGhost);
    }

    private void DestroyDragGhost()
    {
        if (_dragGhost != null)
        {
            _dragGhost.QueueFree();
            _dragGhost = null;
        }
    }

    private void ClearSelection()
    {
        _selectedHandCardId = 0;
        _pendingMinionSlot = -1;
        _pendingChooseIndex = 0;
        _selectedAttackerId = 0;
        _selectedHeroPower = false;
        _arrowRoot.Visible = false;
        DestroyDragGhost();
    }

    private void UpdateAimingArrowAndDrag()
    {
        var mp = GetViewport().GetMousePosition();
        var cursorWorld = ProjectToTablePlane(mp, 0.55f);

        if (_dragGhost != null)
        {
            _dragGhost.Position = _dragGhost.Position.Lerp(cursorWorld + new Vector3(0f, 0.65f, 0f), 0.35f);
            _dragGhost.RotationDegrees = new Vector3(-55f, 0f, 0f);
        }

        Vector3? arrowStart = null;
        if (_selectedAttackerId > 0 && _entityNodes.TryGetValue(_selectedAttackerId, out var atkNode))
            arrowStart = atkNode.Position + new Vector3(0f, 0.75f, 0f);
        else if (_selectedHeroPower)
            arrowStart = PlayerHeroPowerPos + new Vector3(0f, 0.45f, 0f);
        else if (_selectedHandCardId > 0 && _pendingMinionSlot >= 0)
            arrowStart = new Vector3(SlotX(_pendingMinionSlot), 0.65f, PlayerMinionZ);
        else if (_selectedHandCardId > 0)
        {
            var ent = _session.State.TryGetEntity(_selectedHandCardId);
            if (ent != null)
            {
                var def = _session.Engine.GetCardDef(ent.CardId);
                bool needsSpellTarget = def.Type == CardType.Spell && def.SpellKind == SpellKind.Normal
                    && def.Effects.Any(e => e.Target?.Who == Who.Chosen);
                if (needsSpellTarget && _entityNodes.TryGetValue(_selectedHandCardId, out var hcNode))
                    arrowStart = hcNode.Position + new Vector3(0f, 0.3f, -0.3f);
            }
        }

        if (arrowStart == null)
        {
            _arrowRoot.Visible = false;
            return;
        }

        _arrowRoot.Visible = true;
        var p0 = arrowStart.Value;
        var p2 = cursorWorld;
        var mid = (p0 + p2) * 0.5f + new Vector3(0f, 1.85f, 0f);

        for (int i = 0; i < _arrowBeads.Count; i++)
        {
            float t = (float)(i + 1) / _arrowBeads.Count;
            float omt = 1f - t;
            var pos = omt * omt * p0 + 2f * omt * t * mid + t * t * p2;
            _arrowBeads[i].Position = pos;
        }
    }

    // ======================== EventAnimator 动效与日志消费 ========================

    private void OnCommandApplied(GameCommand cmd, IReadOnlyList<GameEvent> events)
    {
        float speed = Math.Max(0.5f, GameApp.Save.AnimSpeed);
        float batchDuration = 0.08f;

        AppendCommandLog(cmd);

        foreach (var evt in events)
        {
            switch (evt)
            {
                case TurnStartedEvt ts:
                    _turnTimerRemaining = _session.State.Config.TurnDurationSeconds;
                    AppendLog($"—— 第 {ts.TurnNumber} 回合（{(ts.Team == 0 ? "我方" : "敌方")}） ——");
                    break;

                case CardPlayedEvt cp when cp.Seat == 1:
                    ShowOpponentCardToast(cp.CardId);
                    batchDuration = Math.Max(batchDuration, 0.42f / speed);
                    break;

                case AttackDeclaredEvt ad:
                    PlayLungeAnimation(ad.AttackerId, ad.TargetId, speed);
                    batchDuration = Math.Max(batchDuration, 0.34f / speed);
                    break;

                case TrapTriggeredEvt tr:
                    var trapDef = _session.Engine.GetCardDef(tr.CardId);
                    AppendLog($"⚡ 陷阱触发：{trapDef.Name}！");
                    ShowOpponentCardToast(tr.CardId);
                    batchDuration = Math.Max(batchDuration, 0.50f / speed);
                    break;

                case DamagedEvt dm when dm.Amount > 0:
                    SpawnFloatingChip(dm.EntityId, $"-{dm.Amount}", StudioMaterials.PopRed, Colors.White, speed);
                    break;

                case HealedEvt hl:
                    SpawnFloatingChip(hl.EntityId, $"+{hl.Amount}", StudioMaterials.PopGreen, StudioMaterials.InkBlack, speed);
                    break;

                case BuffedEvt bf:
                    SpawnFloatingChip(bf.EntityId, $"+{bf.AtkDelta}/+{bf.HpDelta}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    break;

                case DivineShieldPoppedEvt ds:
                    SpawnFloatingChip(ds.EntityId, "破盾", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    break;
            }
        }

        _animBusyTimer = batchDuration;
        _aiThinkTimer = 0.32f / speed;

        // 动效预约完成后刷新最新确定性视图
        var tween = CreateTween();
        tween.TweenInterval(Math.Max(0.02f, batchDuration * 0.85f));
        tween.TweenCallback(Callable.From(RebuildAllVisuals));
    }

    private void PlayLungeAnimation(int attackerId, int targetId, float speed)
    {
        if (!_entityNodes.TryGetValue(attackerId, out var atkNode) || !GodotObject.IsInstanceValid(atkNode)) return;
        if (!_lastKnownEntityPos.TryGetValue(targetId, out var targetPos)) return;

        var startPos = atkNode.Position;
        var hitPos = startPos.Lerp(targetPos, 0.72f) + new Vector3(0f, 0.35f, 0f);
        var tw = CreateTween();
        tw.TweenProperty(atkNode, "position", hitPos, 0.14f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenProperty(atkNode, "position", startPos, 0.16f / speed).SetTrans(Tween.TransitionType.Spring).SetEase(Tween.EaseType.Out);
    }

    private void SpawnFloatingChip(int entityId, string text, Color bg, Color fg, float speed)
    {
        if (!_lastKnownEntityPos.TryGetValue(entityId, out var basePos)) return;

        var chip = new Node3D
        {
            Position = basePos + new Vector3(0f, 1.35f, 0.25f),
            RotationDegrees = new Vector3(-52f, 0f, 0f),
        };
        _fxLayer3D.AddChild(chip);

        var plate = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(0.76f, 0.44f, 0.04f, cornerRadius: 0.14f, bevel: 0.006f, cornerSegments: 4),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(bg),
        };
        chip.AddChild(plate);

        var lbl = new Label3D
        {
            Font = AcrylicActors.HeavyFont,
            Text = text,
            FontSize = 96,
            PixelSize = 0.0032f,
            Modulate = fg,
            OutlineSize = fg == Colors.White ? 8 : 0,
            OutlineModulate = StudioMaterials.InkBlack,
            Shaded = false,
            RenderPriority = 20,
            Position = new Vector3(0f, 0f, 0.03f),
        };
        chip.AddChild(lbl);

        var tw = CreateTween();
        tw.TweenProperty(chip, "position", chip.Position + new Vector3(0f, 0.85f, 0f), 0.55f / speed)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => chip.QueueFree()));
    }

    private void ShowOpponentCardToast(string cardId)
    {
        var def = _session.Engine.GetCardDef(cardId);
        _opponentToastArt.Texture = AcrylicActors.LoadCardArt(def.Art);
        _opponentToastName.Text = def.Name;
        _opponentToast.Visible = true;
        _opponentToast.Modulate = Colors.White;

        var tw = CreateTween();
        tw.TweenInterval(1.1f / Math.Max(0.5f, GameApp.Save.AnimSpeed));
        tw.TweenProperty(_opponentToast, "modulate:a", 0f, 0.25f);
        tw.TweenCallback(Callable.From(() => _opponentToast.Visible = false));
    }

    private void AppendCommandLog(GameCommand cmd)
    {
        string who = cmd.Seat == 0 ? "我方" : "敌方";
        switch (cmd)
        {
            case PlayCardCmd pc:
                var e = _session.State.TryGetEntity(pc.EntityId);
                if (e != null)
                {
                    var d = _session.Engine.GetCardDef(e.CardId);
                    AppendLog($"{who}打出「{d.Name}」{(pc.UseBurst ? " [爆裂]" : "")}");
                }
                break;
            case AttackCmd atk:
                var aEnt = _session.State.TryGetEntity(atk.AttackerId);
                var tEnt = _session.State.TryGetEntity(atk.TargetId);
                if (aEnt != null && tEnt != null)
                {
                    string aName = _session.Engine.GetCardDef(aEnt.CardId).Name;
                    string tName = tEnt.Zone == Zone.HeroZone ? _db.GetHero(tEnt.CardId).Name : _session.Engine.GetCardDef(tEnt.CardId).Name;
                    AppendLog($"{who}「{aName}」攻击「{tName}」");
                }
                break;
            case HeroPowerCmd:
                AppendLog($"{who}使用了英雄技能");
                break;
            case TradeCmd tr:
                var te = _session.State.TryGetEntity(tr.EntityId);
                if (te != null) AppendLog($"{who}交易了「{_session.Engine.GetCardDef(te.CardId).Name}」");
                break;
        }
    }

    private void AppendLog(string line)
    {
        _battleLogs.Add(line);
        var lbl = new Label { Text = line, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        lbl.AddThemeFontSizeOverride("font_size", 20);
        lbl.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        _logListBox.AddChild(lbl);
    }

    // ======================== AI 驱动与回合计时 ========================

    private void DriveAiIfNeeded(float dt)
    {
        var st = _session.State;
        if (st.Phase == GamePhase.GameOver) return;

        int? aiSeat = null;
        if (st.Phase == GamePhase.Mulligan && st.Players[0].MulliganDone && !st.Players[1].MulliganDone)
            aiSeat = 1;
        else if (st.PendingChoice is { Seat: 1 })
            aiSeat = 1;
        else if (st.Phase == GamePhase.Main && st.PendingChoice == null && st.CurrentTeam == 1 && !st.Players[1].TurnEnded)
            aiSeat = 1;

        if (aiSeat == null) return;

        _aiThinkTimer -= dt;
        if (_aiThinkTimer > 0f) return;

        var aiCmd = _ai.Decide(_session.Engine, st, aiSeat.Value);
        _session.Submit(aiCmd);
    }

    private void UpdateTurnTimer(float dt)
    {
        var st = _session.State;
        if (st.Phase != GamePhase.Main || st.CurrentTeam != 0 || st.Players[0].TurnEnded)
        {
            _timerBar.Value = 100;
            return;
        }

        _turnTimerRemaining = Math.Max(0f, _turnTimerRemaining - dt);
        float ratio = _turnTimerRemaining / st.Config.TurnDurationSeconds;
        _timerBar.Value = ratio * 100f;

        // 最后 15 秒导火索变亮红警示
        var fillColor = _turnTimerRemaining <= 15f ? StudioMaterials.PopRed : StudioMaterials.TeamACyan;
        _timerBar.AddThemeStyleboxOverride("fill", new StyleBoxFlat
        {
            BgColor = fillColor,
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
        });

        if (_turnTimerRemaining <= 0f)
        {
            if (st.PendingChoice is { Seat: 0 })
                _session.Submit(new ChooseCmd(0, 0));
            else
                OnEndTurnPressed();
        }
    }

    private void OnEndTurnPressed()
    {
        ClearSelection();
        _session.Submit(new EndTurnCmd(0));
    }

    // ======================== 射线拾取与画质配置 ========================

    private CardPickArea3D? PickAtScreen(Vector2 screenPos)
    {
        var from = _camera.ProjectRayOrigin(screenPos);
        var to = from + _camera.ProjectRayNormal(screenPos) * 45f;
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        q.CollideWithAreas = true;
        q.CollideWithBodies = false;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count > 0 ? hit["collider"].AsGodotObject() as CardPickArea3D : null;
    }

    private Vector3 ProjectToTablePlane(Vector2 screenPos, float planeY)
    {
        var origin = _camera.ProjectRayOrigin(screenPos);
        var dir = _camera.ProjectRayNormal(screenPos);
        if (Math.Abs(dir.Y) < 0.001f) return Vector3.Zero;
        float t = (planeY - origin.Y) / dir.Y;
        return origin + dir * Math.Max(0f, t);
    }

    private void UpdateHoverTooltip()
    {
        if (_isDragging || _mulliganOverlay.Visible || _choiceOverlay.Visible || _menuOverlay.Visible || _gameOverOverlay.Visible)
        {
            _tooltipPanel.Visible = false;
            return;
        }

        var mp = GetViewport().GetMousePosition();
        var picked = PickAtScreen(mp);
        if (picked?.Card is { } card)
        {
            _tooltipTitle.Text = card.Name;
            _tooltipBody.Text = card.Text;
            _tooltipBody.Visible = !string.IsNullOrEmpty(card.Text);

            var kwNotes = card.Keywords.Where(KeywordGlossary.ContainsKey).Select(k => KeywordGlossary[k]).ToList();
            if (card.Burst is { } b) kwNotes.Add($"爆裂{b}：剩余法力≥{b}时可改为支付{b}费触发");
            _tooltipKeywords.Text = string.Join("\n", kwNotes);
            _tooltipKeywords.Visible = kwNotes.Count > 0;

            _tooltipPanel.Visible = true;
            var vpSize = GetViewport().GetVisibleRect().Size;
            float px = Mathf.Clamp(mp.X + 22f, 20f, Math.Max(20f, vpSize.X - _tooltipPanel.Size.X - 20f));
            float py = Mathf.Clamp(mp.Y - 24f, 20f, Math.Max(20f, vpSize.Y - _tooltipPanel.Size.Y - 20f));
            _tooltipPanel.Position = new Vector2(px, py);
        }
        else
        {
            _tooltipPanel.Visible = false;
        }
    }

    private void ApplyQuality(QualityTier tier)
    {
        _worldEnv.Environment = StudioMaterials.CreateStudioEnvironment(tier);
        _keyLight.ShadowEnabled = tier != QualityTier.Low;
        _camera.Attributes = tier == QualityTier.High
            ? new CameraAttributesPractical { DofBlurFarEnabled = true, DofBlurFarDistance = 26f, DofBlurFarTransition = 9f, DofBlurAmount = 0.025f }
            : null;
        GetViewport().Msaa3D = tier switch
        {
            QualityTier.High => Viewport.Msaa.Msaa4X,
            QualityTier.Medium => Viewport.Msaa.Msaa2X,
            _ => Viewport.Msaa.Disabled,
        };
        _probe.UpdateMode = ReflectionProbe.UpdateModeEnum.Once;
    }

    private static StyleBoxFlat MakePopBox(Color bg, Color border, int pad = 16) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
        CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16,
        CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
        ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad, ContentMarginBottom = pad,
    };
}
