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
using CardGame.Core.Replay;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.Battle;

/// <summary>
/// M3 完整 3D 波普亚克力对战场景控制器：
/// - 根治频闪（RemoveChild 立即卸载旧节点、拉近 Near 裁剪面消除共面闪烁、全局材质缓存池、移除无 TAA 的 SSR）
/// - 强化屏障（金色力场罩+底座光环+「盾」徽章）与冻结（4 簇立体冰棱晶柱+冰霜罩+「冰」徽章）
/// - 双侧墓地 3D 托盘与墓地查看器弹窗（实时展示墓地随从强化属性）
/// - 隐藏盖伏陷阱的日志真名（仅触发翻开时揭示）
/// - 单机模式自动关闭回合倒计时（联机才启用）
/// - 全流程程序化合成音效接入
/// </summary>
public partial class BattleScene : Node3D
{
    private const float SlotSpacingX = 1.92f;
    private const float EnemySpellZ = -2.95f;
    private const float EnemyMinionZ = -1.20f;
    private const float PlayerMinionZ = +0.85f;
    private const float PlayerSpellZ = +2.50f;
    private const float PlayerSupportZ = +1.70f;
    private const float EnemySupportZ = -0.42f;

    // 居中英雄 + 右侧英雄技能 + 右侧 3D 法力水晶（类炉石对称视觉焦点）
    private static readonly Vector3 EnemyHeroPos = new(0f, 0.025f, -4.65f);
    private static readonly Vector3 EnemyHeroPowerPos = new(+1.92f, 0.025f, -4.65f);
    private static readonly Vector3 EnemyManaPos = new(+4.10f, 0.025f, -4.65f);
    private static readonly Vector3 PlayerHeroPos = new(0f, 0.025f, +4.18f);
    private static readonly Vector3 PlayerHeroPowerPos = new(+1.92f, 0.025f, +4.18f);
    private static readonly Vector3 PlayerManaPos = new(+4.35f, 0.025f, +4.18f);

    // 右侧列：敌方牌库 / 敌方墓地 / 3D 结束回合实体按键 / 我方墓地 / 我方牌库
    private static readonly Vector3 EnemyDeckPos = new(+7.40f, 0.025f, -3.60f);
    private static readonly Vector3 EnemyGravePos = new(+7.40f, 0.025f, -1.85f);
    private static readonly Vector3 EndTurnButtonPos = new(+7.40f, 0.025f, -0.15f);
    private static readonly Vector3 PlayerGravePos = new(+7.40f, 0.025f, +1.55f);
    private static readonly Vector3 PlayerDeckPos = new(+7.40f, 0.025f, +3.30f);

    // 左侧列：双方额外卡组
    private static readonly Vector3 PlayerExtraDeckPos = new(-7.35f, 0.025f, +3.95f);
    private static readonly Vector3 EnemyExtraDeckPos = new(-7.35f, 0.025f, -3.95f);


    private CardDatabase _db = null!;
    private IBattleSession _session = null!;
    private IAgent _ai = new GreedyAgent();
    private bool _isRogueBattle;
    private PanelContainer _relicBarPanel = null!;
    private HBoxContainer _relicBarRow = null!;
    private readonly Dictionary<string, Button> _relicChipNodes = new();
    private PanelContainer _relicTooltipPanel = null!;
    private Label _relicTooltipTitle = null!;
    private Label _relicTooltipBody = null!;
    private string? _hoveredRelicId;
    private string? _pinnedRelicId;
    private Button _gameOverPrimaryBtn = null!;
    private Button _gameOverHomeBtn = null!;

    // 3D 舞台节点
    private WorldEnvironment _worldEnv = null!;
    private DirectionalLight3D _keyLight = null!;
    private ReflectionProbe? _probe;
    private MeshInstance3D? _centerBoard;
    private Node3D? _endTurnGlowNode;
    private Node3D _cameraRig = null!;
    private Camera3D _camera = null!;
    private Node3D _boardActors = null!;
    private Node3D _fxLayer3D = null!;
    private Node3D _arrowRoot = null!;
    private readonly List<MeshInstance3D> _arrowBeads = new();
    private Node3D _equipLinkRoot = null!;
    private readonly List<MeshInstance3D> _equipLinkBeads = new();
    private MeshInstance3D _equipLinkTargetRing = null!;
    private readonly Dictionary<int, int> _equipmentHostMap = new();
    private readonly Dictionary<int, int> _hostEquipmentMap = new();
    private int _forcedEquipLinkEntityId;

    // 高反差动态槽位信标
    private readonly Node3D[] _minionSlotBeacons = new Node3D[5];
    private readonly MeshInstance3D[] _minionBeaconRims = new MeshInstance3D[5];
    private readonly Node3D[] _spellSlotBeacons = new Node3D[5];
    private readonly MeshInstance3D[] _spellBeaconRims = new MeshInstance3D[5];
    private Node3D _spellCastZoneBeacon = null!;
    private Node3D _tradeBeacon = null!;
    private CardPickArea3D? _tradePickArea;

    private readonly bool[] _minionSlotActive = new bool[5];
    private readonly bool[] _spellSlotActive = new bool[5];
    private bool _spellCastZoneActive;
    private bool _tradeActive;
    private float _pulseClock;

    private readonly Dictionary<int, Node3D> _entityNodes = new();
    private readonly Dictionary<int, Vector3> _lastKnownEntityPos = new();

    // 常驻极简 2D HUD 与按需弹窗（结束回合与法力水晶均已实体化至 3D 桌面）
    private Button _burstToggleBtn = null!;
    private ProgressBar _timerBar = null!;
    private PanelContainer _tooltipPanel = null!;
    private Label _tooltipTitle = null!;
    private Label _tooltipMeta = null!;
    private Label _tooltipBody = null!;
    private Label _tooltipKeywords = null!;

    private Control _turnOrderOverlay = null!;
    private Label _turnOrderTitle = null!;
    private Label _turnOrderStatus = null!;
    private EvolveWheelControl _turnOrderWheel = null!;
    private float _turnOrderAutoTimer = -1f;

    private Control _mulliganOverlay = null!;
    private Label _mulliganTitle = null!;
    private HBoxContainer _mulliganCardsRow = null!;
    private readonly HashSet<int> _mulliganTossed = new();

    private Control _choiceOverlay = null!;
    private Label _choiceTitle = null!;
    private HBoxContainer _choiceCardsRow = null!;
    private Button _chooseOneCancelBtn = null!;
    private bool _chooseOneOpen;

    // 进化 11 扇区随机转盘与强运重转弹窗
    private Control _evolveOverlay = null!;
    private Label _evolveTitle = null!;
    private Label _evolveCurrentLabel = null!;
    private EvolveWheelControl _evolveWheel = null!;
    private Button _evolvePrimaryBtn = null!;
    private Button _evolveRerollBtn = null!;
    private PendingChoice? _activeEvolveChoice;
    private float _evolveAutoConfirmTimer = -1f;
    private readonly List<Node3D> _windSwirlNodes = new();

    // 墓地查看器弹窗
    private Control _graveyardOverlay = null!;
    private Button _myGraveTabBtn = null!;
    private Button _oppGraveTabBtn = null!;
    private GridContainer _graveGrid = null!;
    private Label _graveDetailLabel = null!;
    private int _viewingGraveSeat = 0;

    private Control _fusionOverlay = null!;
    private GridContainer _fusionCardsGrid = null!;
    private Label _fusionDetailTitle = null!;
    private Label _fusionDetailBody = null!;
    private Label _fusionMaterialsHint = null!;
    private HBoxContainer _fusionMaterialsRow = null!;
    private HBoxContainer _fusionOptionsRow = null!;
    private GridContainer _fusionTargetsGrid = null!;
    private Button _fusionSummonBtn = null!;
    private Label _fusionTitle = null!;
    private int _selectedFusionId;
    private readonly HashSet<int> _fusionMaterialIds = new();
    private int _fusionSlot = -1;
    private int _fusionTargetId;
    private int _fusionChooseIndex;

    private Control _menuOverlay = null!;
    private VBoxContainer _logListBox = null!;
    private ScrollContainer _logScroll = null!;
    private Button _concedeBtn = null!;
    private Button _quitBtn = null!;
    private Button _qualityMenuBtn = null!;
    private Button _speedMenuBtn = null!;
    private Button _sfxMenuBtn = null!;
    private Button _msaaMenuBtn = null!;
    private Button _anisoMenuBtn = null!;
    private Button _visualModeMenuBtn = null!;
    private bool _confirmConcede;
    private bool _confirmQuit;
    private readonly List<string> _battleLogs = new();

    private Control _gameOverOverlay = null!;
    private Label _gameOverTitle = null!;
    private CardInspectOverlay _inspectOverlay = null!;

    // 交互与动效调度状态
    private int _selectedHandCardId;
    private int _drawAnimIndex;
    private int _pendingMinionSlot = -1;
    private int _pendingChooseIndex;
    private int _selectedAttackerId;
    private int _selectedSupportId;
    private bool _selectedHeroPower;
    private bool _useBurstToggle = true;

    private bool _pointerDown;
    private bool _isDragging;
    private Vector2 _pointerPressPos;
    private Node3D? _dragGhost;

    // 移动端长按悬停查看卡牌详情
    private bool _touchHoldCandidate;
    private bool _touchHoldShowing;
    private float _touchHoldTimer;
    private Vector2 _touchHoldScreenPos;

    private float _animBusyTimer;
    private float _aiThinkTimer;
    private OnlineBattleConnection? _online;
    private readonly Queue<(GameCommand Command, IReadOnlyList<GameEvent> Events)> _onlineAnimations = new();
    private ulong _lastOnlineTick;
    private string? _onlineEndMessage;
    private string? _onlineNotice;
    private ulong _onlineNoticeUntil;
    private Label _onlineNoticeLabel = null!;
    private StyleBoxFlat _timerFill = null!;
    private int LocalSeat => _session.LocalSeat;
    private int OpponentSeat => 1 - LocalSeat;
    private int LocalTeam => _session.State.Players[LocalSeat].Team;
    private bool OnlineInputBusy => _online is { Session.IsAwaitingCommand: true } || _onlineAnimations.Count > 0 || _onlineEndMessage != null;
    private readonly Vector3 _baseRigRot = new(-53f, 0f, 0f);

    private string? _capturePath;
    private int _captureFrames = -1;

    public override void _Ready()
    {
        if (GameApp.PendingReplay is { } document)
        {
            GameApp.PendingReplay = null;
            _replay = new ReplayPlaybackSession(document);
            _session = _replay;
            _db = _replay.Database;
            AcrylicActors.SetReplayArtwork(document.Artwork);
        }
        else
        {
            _db = GameApp.Db;
        }
        BuildStage3D();
        BuildHud2D();
        ApplyQuality(GameApp.Save.Quality);
        if (_replay != null)
        {
            RebuildAllVisuals();
            return;
        }
        _online = GameApp.PendingOnlineBattle;
        if (_online != null)
        {
            GameApp.PendingOnlineBattle = null;
            _session = _online.Session;
            BeginReplayRecording();
            _session.CommandApplied += QueueOnlineAnimation;
            _online.Session.Closed += OnOnlineClosed;
            _online.Session.Rejected += OnOnlineRejected;
            _lastOnlineTick = Time.GetTicksMsec();
            _timerBar.Visible = true;
            StartTurnOrderWheel(_session.State.FirstTeam);
            RebuildAllVisuals();
            return;
        }
        StartNewMatch();

        string? envCap = System.Environment.GetEnvironmentVariable("BATTLE_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            string mode = System.Environment.GetEnvironmentVariable("BATTLE_CAPTURE_MODE") ?? "normal";
            SetupCaptureScenario(mode);
            _captureFrames = 12;
        }
    }

    public override void _ExitTree()
    {
        _replayRecorder?.Dispose();
        if (_replay != null) AcrylicActors.SetReplayArtwork(null);
        if (_online is not { } online) return;
        _session.CommandApplied -= QueueOnlineAnimation;
        online.Session.Closed -= OnOnlineClosed;
        online.Session.Rejected -= OnOnlineRejected;
        online.Dispose();
        _online = null;
    }

    private void StartNewMatch()
    {
        _battleLogs.Clear();
        ClearChildrenImmediate(_logListBox);
        _mulliganTossed.Clear();
        _gameOverOverlay.Visible = false;
        _menuOverlay.Visible = false;
        _graveyardOverlay.Visible = false;
        _fusionOverlay.Visible = false;
        _evolveOverlay.Visible = false;
        _activeEvolveChoice = null;
        _evolveAutoConfirmTimer = -1f;

        GameEngine engine;
        GameState state;
        int firstTeam;
        if (GameApp.PendingRogueBattle is { } rogueBattle)
        {
            _isRogueBattle = true;
            engine = new GameEngine(_db);
            state = rogueBattle.State;
            firstTeam = state.FirstTeam;
            _ai = new RogueAiAgent(rogueBattle.Enemy.AiProfile, state.Rng.S0 ^ 0xCAFEBABEUL);
        }
        else
        {
            _isRogueBattle = false;
            _ai = new GreedyAgent();
            var playerDeck = GameApp.ActiveDeck;
            var starters = GameApp.LoadStarterDecks();
            var oppCandidates = starters.Where(d => d.HeroId != playerDeck.HeroId).ToList();
            if (oppCandidates.Count == 0) oppCandidates = starters;
            ulong seed = (ulong)Time.GetTicksUsec() ^ 0x9E3779B97F4A7C15UL;
            var aiDeck = oppCandidates[(int)(seed % (ulong)oppCandidates.Count)];
            firstTeam = new CardGame.Core.Util.DeterministicRng(seed).NextInt(2);

            engine = new GameEngine(_db);
            state = GameEngine.Create1v1(_db, seed, playerDeck.HeroId, playerDeck.CardIds, aiDeck.HeroId, aiDeck.CardIds,
                extraDeck0: playerDeck.ExtraCardIds, extraDeck1: aiDeck.ExtraCardIds, firstTeam: firstTeam);
        }

        _session = new LocalBattleSession(engine, state, localSeat: 0);
        BeginReplayRecording();
        _session.CommandApplied += OnCommandApplied;

        ClearSelection();
        _timerBar.Visible = _session.EnableTurnTimer;
        StartTurnOrderWheel(firstTeam);
        RebuildAllVisuals();
    }

    private void StartTurnOrderWheel(int firstTeam)
    {
        var st = _session.State;
        var p0 = st.Players[LocalSeat];
        var p1 = st.Players[OpponentSeat];
        var p0Hero = p0.DisplayNameOverride ?? _db.GetHero(p0.HeroId).Name;
        var p1Hero = p1.DisplayNameOverride ?? _db.GetHero(p1.HeroId).Name;
        _turnOrderTitle.Text = $"{p0Hero}  VS  {p1Hero} · 先后手决定";
        _turnOrderStatus.Text = "转盘旋转中，决定本局先攻方...";
        _turnOrderStatus.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        _turnOrderAutoTimer = -1f;
        _turnOrderOverlay.Visible = true;

        string[] labels = { "我方先手", "敌方先手", "我方先手", "敌方先手", "我方先手", "敌方先手" };
        Color[] palette =
        {
            StudioMaterials.TeamACyan, StudioMaterials.TeamBMagenta,
            StudioMaterials.TeamACyan, StudioMaterials.TeamBMagenta,
            StudioMaterials.TeamACyan, StudioMaterials.TeamBMagenta,
        };
        int slice = firstTeam == LocalTeam ? 0 : 1;
        _turnOrderWheel.PrepareCustomRoll(labels, palette, slice, autoStartSpin: true);
    }

    private void FinishTurnOrderOverlay()
    {
        _turnOrderAutoTimer = -1f;
        if (!_turnOrderOverlay.Visible) return;
        _turnOrderOverlay.Visible = false;
        SyncPopupsWithState();
    }

    private void SetupCaptureScenario(string mode)
    {
        if (mode == "turn_order_wheel")
        {
            _turnOrderWheel.SnapImmediateToTarget();
            _turnOrderAutoTimer = -1f;
            return;
        }
        if (mode == "m12_mulligan")
        {
            _turnOrderOverlay.Visible = false;
            _turnOrderAutoTimer = -1f;
            SyncPopupsWithState();
            return;
        }
        _turnOrderOverlay.Visible = false;
        _turnOrderAutoTimer = -1f;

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
        var s = _session.State;
        s.Players[0].Mana = 10;
        s.Players[0].MaxMana = 10;

        if (mode == "fusion" || mode == "fusion_board")
        {
            s.Phase = GamePhase.Main;
            s.CurrentTeam = 0;
            s.PendingChoice = null;
            s.WinningTeam = null;
            s.ActionQueue.Clear();
            foreach (var player in s.Players)
            {
                player.IsAlive = true;
                s.GetEntity(player.HeroEntityId).Damage = 0;
            }
            s.Players[0].TurnEnded = false;
            s.Players[0].Mana = 0;
            for (int slot = 0; slot < s.Players[0].MinionSlots.Length; slot++)
            {
                int oldId = s.Players[0].MinionSlots[slot];
                if (oldId != 0) s.GetEntity(oldId).Zone = Zone.Removed;
                s.Players[0].MinionSlots[slot] = 0;
            }
            foreach (int oldId in s.Players[0].ExtraDeck) s.GetEntity(oldId).Zone = Zone.Removed;
            s.Players[0].ExtraDeck.Clear();
            var fusion = _session.Engine.CreateCardEntity(s, _db.FindByName("同胞英雄")!, 0, Zone.ExtraDeck);
            s.Players[0].ExtraDeck.Add(fusion.Id);
            for (int slot = 1; slot <= 2; slot++)
            {
                var material = _session.Engine.CreateCardEntity(s, _db.FindByName("我方英雄")!, 0, Zone.Board);
                material.SlotIndex = slot;
                material.PlayOrder = s.NextPlayOrder++;
                s.Players[0].MinionSlots[slot] = material.Id;
            }
            RebuildAllVisuals();
            if (mode == "fusion")
            {
                OpenFusionInspector();
                _selectedFusionId = fusion.Id;
                foreach (int id in s.Players[0].MinionSlots.Where(id => id != 0)) _fusionMaterialIds.Add(id);
                _fusionSlot = 1;
                RefreshFusionInspector();
            }
        }
        else if (mode == "shield_freeze")
        {
            // 在场上同时摆出：带屏障的青眼白龙(12/12 盾) + 被冻结的黑魔术师(7/7 冰棱) + 嘲讽栗子球，直观检验屏障与冻结辨识度及右侧双墓地托盘
            for (int i = 0; i < 5; i++) { s.Players[0].MinionSlots[i] = 0; s.Players[1].MinionSlots[i] = 0; }

            var bewd = _session.Engine.CreateCardEntity(s, _db.FindByName("青眼白龙")!, 0, Zone.Board);
            bewd.SlotIndex = 1; bewd.BaseAtk = 12; bewd.BaseHp = 12; bewd.Keywords |= KeywordFlags.DivineShield;
            s.Players[0].MinionSlots[1] = bewd.Id;

            var frozenDm = _session.Engine.CreateCardEntity(s, _db.FindByName("黑魔术师")!, 0, Zone.Board);
            frozenDm.SlotIndex = 2; frozenDm.IsFrozen = true;
            s.Players[0].MinionSlots[2] = frozenDm.Id;

            var enemyFrozen = _session.Engine.CreateCardEntity(s, _db.FindByName("真红眼黑龙")!, 1, Zone.Board);
            enemyFrozen.SlotIndex = 1; enemyFrozen.IsFrozen = true;
            s.Players[1].MinionSlots[1] = enemyFrozen.Id;

            var enemyShield = _session.Engine.CreateCardEntity(s, _db.FindByName("精灵剑士")!, 1, Zone.Board);
            enemyShield.SlotIndex = 2;
            s.Players[1].MinionSlots[2] = enemyShield.Id;

            RebuildAllVisuals();
        }
        else if (mode == "graveyard" || mode == "graveyard_opp")
        {
            // 在我方墓地放入强化过的青眼白龙(11/11)，打开墓地查看器验证我方/敌方页签切换高亮
            var deadBewd = _session.Engine.CreateCardEntity(s, _db.FindByName("青眼白龙")!, 0, Zone.Graveyard);
            deadBewd.Enchantments.Add(new Enchantment { Id = s.NextEnchantmentId++, AtkDelta = 2, HpDelta = 2 });
            s.Players[0].Graveyard.Insert(0, deadBewd.Id);
            RebuildAllVisuals();
            OpenGraveyardInspector(mode == "graveyard_opp" ? 1 : 0);
        }
        else if (mode == "evolve_wheel")
        {
            var starters = DeckCodec.CreateStarterDecks(_db);
            var joeyDeck = starters.FirstOrDefault(d => d.HeroId == "H-JOEY") ?? starters[0];
            var kaibaDeck = starters.FirstOrDefault(d => d.HeroId == "H-KAIBA") ?? starters[0];
            var eng = new GameEngine(_db);
            var st2 = GameEngine.Create1v1(_db, 2026UL, "H-JOEY", joeyDeck.CardIds, "H-KAIBA", kaibaDeck.CardIds,
                extraDeck0: joeyDeck.ExtraCardIds, extraDeck1: kaibaDeck.ExtraCardIds);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10;
            st2.Players[0].MaxMana = 10;
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;

            var tiger = eng.CreateCardEntity(st2, _db.FindByName("独眼白虎")!, 0, Zone.Hand);
            st2.Players[0].Hand.Add(tiger.Id);
            eng.Apply(st2, new PlayCardCmd(0, tiger.Id, SlotIndex: 2));
            RebuildAllVisuals();
            _evolveWheel.SnapImmediateToTarget();
            _evolveAutoConfirmTimer = -1f;
        }
        else if (mode == "flat_heroes_joey")
        {
            var starters = DeckCodec.CreateStarterDecks(_db);
            var joeyDeck = starters.FirstOrDefault(d => d.HeroId == "H-JOEY") ?? starters[0];
            var yugiDeck = starters.FirstOrDefault(d => d.HeroId == "H-YUGI") ?? starters[1];
            var eng = new GameEngine(_db);
            var st2 = GameEngine.Create1v1(_db, 777UL, "H-JOEY", joeyDeck.CardIds, "H-YUGI", yugiDeck.CardIds,
                extraDeck0: joeyDeck.ExtraCardIds, extraDeck1: yugiDeck.ExtraCardIds);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10;
            st2.Players[0].MaxMana = 10;
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;

            var jinzo = eng.CreateCardEntity(st2, _db.FindByName("人造人-念力震慑者")!, 1, Zone.Board);
            jinzo.SlotIndex = 2;
            st2.Players[1].MinionSlots[2] = jinzo.Id;

            var raptor = eng.CreateCardEntity(st2, _db.FindByName("狂野迅猛龙")!, 0, Zone.Board);
            raptor.SlotIndex = 1;
            raptor.SummonedThisTurn = false;
            st2.Players[0].MinionSlots[1] = raptor.Id;

            var harpieGirl = eng.CreateCardEntity(st2, _db.FindByName("鹰身少女")!, 0, Zone.Board);
            harpieGirl.SlotIndex = 2;
            harpieGirl.SummonedThisTurn = false;
            st2.Players[0].MinionSlots[2] = harpieGirl.Id;

            var chick = eng.CreateCardEntity(st2, _db.FindByName("黑龙之雏")!, 0, Zone.Board);
            chick.SlotIndex = 3;
            chick.SummonedThisTurn = false;
            st2.Players[0].MinionSlots[3] = chick.Id;

            RebuildAllVisuals();
        }
        else if (mode == "m8_rarity_and_fusion")
        {
            var starters = GameApp.LoadStarterDecks();
            var kaibaDeck = starters.First(d => d.HeroId == "H-KAIBA");
            var yugiDeck = starters.First(d => d.HeroId == "H-YUGI");
            var eng = new GameEngine(_db);
            var st2 = GameEngine.Create1v1(_db, 888UL, "H-KAIBA", kaibaDeck.CardIds, "H-YUGI", yugiDeck.CardIds,
                extraDeck0: new[] { _db.FindByName("青眼究极龙")!.Id, _db.FindByName("乘龙的飞龙")!.Id, _db.FindByName("同胞英雄")!.Id },
                extraDeck1: yugiDeck.ExtraCardIds);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10;
            st2.Players[0].MaxMana = 10;
            st2.Players[0].Hand.Clear();
            // 手牌放入 普通 / 稀有 / 史诗 / 传说 四阶稀有度卡牌展示清晰区分度
            foreach (string hName in new[] { "宝贝龙", "加农炮兵", "青眼亚白龙", "青眼白龙" })
            {
                var hEnt = eng.CreateCardEntity(st2, _db.FindByName(hName)!, 0, Zone.Hand);
                st2.Players[0].Hand.Add(hEnt.Id);
            }
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;

            var m0 = eng.CreateCardEntity(st2, _db.FindByName("青眼白龙")!, 0, Zone.Board);
            m0.SlotIndex = 0; st2.Players[0].MinionSlots[0] = m0.Id;
            var m1 = eng.CreateCardEntity(st2, _db.FindByName("青眼亚白龙")!, 0, Zone.Board);
            m1.SlotIndex = 1; st2.Players[0].MinionSlots[1] = m1.Id;
            var m2 = eng.CreateCardEntity(st2, _db.FindByName("青眼亚白龙")!, 0, Zone.Board);
            m2.SlotIndex = 2; st2.Players[0].MinionSlots[2] = m2.Id;
            var m3 = eng.CreateCardEntity(st2, _db.FindByName("蓝宝石龙")!, 0, Zone.Board);
            m3.SlotIndex = 3; st2.Players[0].MinionSlots[3] = m3.Id;

            var e0 = eng.CreateCardEntity(st2, _db.FindByName("黑魔术师")!, 1, Zone.Board);
            e0.SlotIndex = 2; st2.Players[1].MinionSlots[2] = e0.Id;

            RebuildAllVisuals();
            if (System.Environment.GetEnvironmentVariable("OPEN_FUSION_OVERLAY") == "1")
                OpenFusionInspector();
            else if (System.Environment.GetEnvironmentVariable("OPEN_INSPECT_OVERLAY") == "1")
            {
                // 精准复现多素材融合随从（炎之剑士 = 火焰操纵者 + 传说的剑豪）检视场景，验证长继承文本自适应与关键词分框
                var flameDef = _db.FindByName("炎之剑士")!;
                var matA = _db.FindByName("火焰操纵者")!;
                var matB = _db.FindByName("传说的剑豪")!;
                var flameEnt = eng.CreateCardEntity(st2, flameDef, 0, Zone.Board);
                flameEnt.BaseAtk = 6;
                flameEnt.BaseHp = 12;
                flameEnt.InheritedCardIds.Add(matA.Id);
                flameEnt.InheritedCardIds.Add(matB.Id);
                flameEnt.SlotIndex = 4;
                st2.Players[0].MinionSlots[4] = flameEnt.Id;
                RebuildAllVisuals();
                _inspectOverlay.ShowCard(flameDef, st2, eng, flameEnt);
            }
        }
        else if (mode == "m7_showcase")
        {
            for (int i = 0; i < 5; i++)
            {
                if (s.Players[0].MinionSlots[i] != 0) s.GetEntity(s.Players[0].MinionSlots[i]).Zone = Zone.Removed;
                if (s.Players[1].MinionSlots[i] != 0) s.GetEntity(s.Players[1].MinionSlots[i]).Zone = Zone.Removed;
                s.Players[0].MinionSlots[i] = 0;
                s.Players[1].MinionSlots[i] = 0;
            }
            var cannon = _session.Engine.CreateCardEntity(s, _db.FindByName("加农炮兵")!, 0, Zone.Board);
            cannon.SlotIndex = 1;
            s.Players[0].MinionSlots[1] = cannon.Id;

            var bewd = _session.Engine.CreateCardEntity(s, _db.FindByName("青眼白龙")!, 0, Zone.Board);
            bewd.SlotIndex = 2;
            s.Players[0].MinionSlots[2] = bewd.Id;

            var trap0 = _session.Engine.CreateCardEntity(s, _db.FindByName("炸裂装甲")!, 0, Zone.SpellZone);
            trap0.SlotIndex = 1;
            s.Players[0].SpellSlots[1] = trap0.Id;

            var trap1 = _session.Engine.CreateCardEntity(s, _db.FindByName("落穴")!, 0, Zone.SpellZone);
            trap1.SlotIndex = 2;
            s.Players[0].SpellSlots[2] = trap1.Id;

            var enemyTrap = _session.Engine.CreateCardEntity(s, _db.FindByName("落穴")!, 1, Zone.SpellZone);
            enemyTrap.SlotIndex = 2;
            s.Players[1].SpellSlots[2] = enemyTrap.Id;

            var doriado = _session.Engine.CreateCardEntity(s, _db.FindByName("多莉雅德")!, 1, Zone.Board);
            doriado.SlotIndex = 2;
            s.Players[1].MinionSlots[2] = doriado.Id;

            RebuildAllVisuals();
        }
        else if (mode == "new_keywords")
        {
            for (int i = 0; i < 5; i++)
            {
                if (s.Players[0].MinionSlots[i] != 0) s.GetEntity(s.Players[0].MinionSlots[i]).Zone = Zone.Removed;
                if (s.Players[1].MinionSlots[i] != 0) s.GetEntity(s.Players[1].MinionSlots[i]).Zone = Zone.Removed;
                s.Players[0].MinionSlots[i] = 0;
                s.Players[1].MinionSlots[i] = 0;
            }

            var tiger = _session.Engine.CreateCardEntity(s, _db.FindByName("独眼白虎")!, 0, Zone.Board);
            tiger.SlotIndex = 1;
            tiger.Enchantments.Add(new Enchantment { Id = s.NextEnchantmentId++, GrantedKeywords = KeywordFlags.Spellproof, MultiStrike = 2 });
            s.Players[0].MinionSlots[1] = tiger.Id;

            var baby = _session.Engine.CreateCardEntity(s, _db.FindByName("宝贝龙")!, 0, Zone.Board);
            baby.SlotIndex = 2;
            s.Players[0].MinionSlots[2] = baby.Id;

            var abyss = _session.Engine.CreateCardEntity(s, _db.FindByName("深渊士兵")!, 0, Zone.Board);
            abyss.SlotIndex = 3;
            s.Players[0].MinionSlots[3] = abyss.Id;

            var goddess = _session.Engine.CreateCardEntity(s, _db.FindByName("逆转的女神")!, 1, Zone.Board);
            goddess.SlotIndex = 2;
            s.Players[1].MinionSlots[2] = goddess.Id;

            RebuildAllVisuals();
        }
        else if (mode == "m11_visuals_showcase")
        {
            var starters = GameApp.LoadStarterDecks();
            var yugiDeck = starters.First(d => d.HeroId == "H-YUGI");
            var kaibaDeck = starters.First(d => d.HeroId == "H-KAIBA");
            var eng = new GameEngine(_db);
            var st2 = GameEngine.Create1v1(_db, 202611UL, "H-YUGI", yugiDeck.CardIds, "H-KAIBA", kaibaDeck.CardIds,
                extraDeck0: yugiDeck.ExtraCardIds, extraDeck1: kaibaDeck.ExtraCardIds);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10;
            st2.Players[0].MaxMana = 10;
            st2.Players[0].Hand.Clear();

            // 手牌：旋风（普通）+ 旋风（回响复制）+ 增援（普通）+ 增援（回响复制->暖色卡整体变蓝直观对比）+ 天之冥福
            var cycNormal = eng.CreateCardEntity(st2, _db.FindByName("旋风")!, 0, Zone.Hand);
            var cycEcho = eng.CreateCardEntity(st2, _db.FindByName("旋风")!, 0, Zone.Hand);
            cycEcho.IsEchoCopy = true;
            var rota = eng.CreateCardEntity(st2, _db.FindByName("增援")!, 0, Zone.Hand);
            var rotaEcho = eng.CreateCardEntity(st2, _db.FindByName("增援")!, 0, Zone.Hand);
            rotaEcho.IsEchoCopy = true;
            var blessing = eng.CreateCardEntity(st2, _db.FindByName("天之冥福")!, 0, Zone.Hand);
            st2.Players[0].Hand.AddRange(new[] { cycNormal.Id, cycEcho.Id, rota.Id, rotaEcho.Id, blessing.Id });

            // 我方 5 槽依次展示：守护(盾形) / 潜行(半透明) / 汲取(紫心攻底) / 3连击(风特效) / 守护+魔免(创世神)
            var m0 = eng.CreateCardEntity(st2, _db.FindByName("千年盾")!, 0, Zone.Board);
            m0.SlotIndex = 0; st2.Players[0].MinionSlots[0] = m0.Id;
            var m1 = eng.CreateCardEntity(st2, _db.FindByName("戈兰林")!, 0, Zone.Board);
            m1.SlotIndex = 1; st2.Players[0].MinionSlots[1] = m1.Id;
            var m2 = eng.CreateCardEntity(st2, _db.FindByName("青眼银僵尸")!, 0, Zone.Board);
            m2.SlotIndex = 2; st2.Players[0].MinionSlots[2] = m2.Id;
            var m3 = eng.CreateCardEntity(st2, _db.FindByName("青眼究极龙")!, 0, Zone.Board);
            m3.BaseAtk = 12; m3.BaseHp = 12;
            m3.SlotIndex = 3; st2.Players[0].MinionSlots[3] = m3.Id;
            var m4 = eng.CreateCardEntity(st2, _db.FindByName("创世神")!, 0, Zone.Board);
            m4.SlotIndex = 4; st2.Players[0].MinionSlots[4] = m4.Id;

            // 敌方：多面手女郎 + 敌方陷阱 + 敌方护符
            var e0 = eng.CreateCardEntity(st2, _db.FindByName("多面手女郎")!, 1, Zone.Board);
            e0.SlotIndex = 2; st2.Players[1].MinionSlots[2] = e0.Id;
            var eTrap = eng.CreateCardEntity(st2, _db.FindByName("天之冥福")!, 1, Zone.SpellZone);
            eTrap.SlotIndex = 1; st2.Players[1].SpellSlots[1] = eTrap.Id;
            var eAmulet = eng.CreateCardEntity(st2, _db.FindByName("光之护封剑")!, 1, Zone.SpellZone);
            eAmulet.SlotIndex = 3; eAmulet.Durability = 3; st2.Players[1].SpellSlots[3] = eAmulet.Id;

            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;
            if (System.Environment.GetEnvironmentVariable("SELECT_CYCLONE") == "1")
                _selectedHandCardId = cycEcho.Id;

            RebuildAllVisuals();
            if (System.Environment.GetEnvironmentVariable("OPEN_ECHO_INSPECT") == "1")
                _inspectOverlay.ShowCard(_db.Get(cycEcho.CardId), st2, eng, cycEcho);
        }
        else if (mode == "rogue_battle_showcase")
        {
            var ctrl = GameApp.Rogue;
            var demo = ctrl.StartNewRun("H-KAIBA", 20261129UL);
            while (demo.PendingPackIds.Count > 0)
            {
                ctrl.OpenNextPendingPack(demo);
                ctrl.FinishCurrentPackReveal(demo);
            }
            demo.OwnedRelicIds.AddRange(new[] { "R-01", "R-04", "R-08", "R-10" });
            demo.CurrentFloor = 8;
            // 给第 8 关准备合法 30 张卡组用于展示
            var bossId = demo.Floors[7].CandidateEnemyIds[0];
            var boss = GameApp.RogueCatalog.GetEnemy(bossId);
            var eng = new GameEngine(_db);
            var kaibaStarter = GameApp.LoadStarterDecks().First(d => d.HeroId == "H-KAIBA");
            var seats = new[]
            {
                new SeatSetup(0, 0, "H-KAIBA", kaibaStarter.CardIds, kaibaStarter.ExtraCardIds, HeroHealthOverride: 30, RelicIds: demo.OwnedRelicIds),
                new SeatSetup(1, 1, boss.HeroId, boss.Deck, boss.ExtraDeck, HeroHealthOverride: boss.HeroHealth, RelicIds: boss.RelicIds, SpecialRules: boss.SpecialRules, HeroPowerOverride: boss.HeroPower, DisplayNameOverride: boss.Name, HeroArtOverride: boss.AvatarArt),
            };
            var st2 = GameEngine.CreateGame(_db, 8888UL, seats, firstTeam: 0);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10;
            st2.Players[0].MaxMana = 10;
            st2.Players[0].Hand.Clear();
            var mCard1 = eng.CreateCardEntity(st2, _db.FindByName("龙女仆 托尔")!, 0, Zone.Hand);
            var mCard2 = eng.CreateCardEntity(st2, _db.FindByName("圣剑 石中剑")!, 0, Zone.Hand);
            var mCard3 = eng.CreateCardEntity(st2, _db.FindByName("万华镜 华丽的分身")!, 0, Zone.Hand);
            var mCard4 = eng.CreateCardEntity(st2, _db.FindByName("青眼白龙")!, 0, Zone.Hand);
            st2.Players[0].Hand.AddRange(new[] { mCard1.Id, mCard2.Id, mCard3.Id, mCard4.Id });

            var trap1 = eng.CreateCardEntity(st2, _db.FindByName("神圣防护罩-反射镜力-")!, 1, Zone.SpellZone);
            trap1.SlotIndex = 1; st2.Players[1].SpellSlots[1] = trap1.Id;
            var trap2 = eng.CreateCardEntity(st2, _db.FindByName("落穴")!, 1, Zone.SpellZone);
            trap2.SlotIndex = 3; st2.Players[1].SpellSlots[3] = trap2.Id;

            _isRogueBattle = true;
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;
            RebuildAllVisuals();
        }
        else if (mode == "equip_backrow_showcase")
        {
            var ctrl = GameApp.Rogue;
            var demo = ctrl.StartNewRun("H-KAIBA", 20261129UL);
            while (demo.PendingPackIds.Count > 0)
            {
                ctrl.OpenNextPendingPack(demo);
                ctrl.FinishCurrentPackReveal(demo);
            }
            demo.OwnedRelicIds.AddRange(new[] { "R-01", "R-04", "R-08", "R-10" });
            var eng = new GameEngine(_db);
            var kaibaStarter = GameApp.LoadStarterDecks().First(d => d.HeroId == "H-KAIBA");
            var yugiStarter = GameApp.LoadStarterDecks().First(d => d.HeroId == "H-YUGI");
            var seats = new[]
            {
                new SeatSetup(0, 0, "H-KAIBA", kaibaStarter.CardIds, kaibaStarter.ExtraCardIds, HeroHealthOverride: 30, RelicIds: demo.OwnedRelicIds),
                new SeatSetup(1, 1, "H-YUGI", yugiStarter.CardIds, yugiStarter.ExtraCardIds, HeroHealthOverride: 30),
            };
            var st2 = GameEngine.CreateGame(_db, 8899UL, seats, firstTeam: 0);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 10; st2.Players[0].MaxMana = 10;

            var bewd = eng.CreateCardEntity(st2, _db.FindByName("青眼白龙")!, 0, Zone.Board);
            bewd.SlotIndex = 2; st2.Players[0].MinionSlots[2] = bewd.Id;

            // 1. 英雄装备「圣剑 石中剑」(神话占位纹章) → 放置在后援区空槽 0
            var heroEq = eng.CreateCardEntity(st2, _db.FindByName("圣剑 石中剑")!, 0, Zone.Hand);
            st2.Players[0].Hand.Add(heroEq.Id);
            eng.Apply(st2, new PlayCardCmd(0, heroEq.Id, TargetId: st2.Players[0].HeroEntityId));

            // 2. 随从青眼白龙装备「恶魔之斧 / 天使的项链」 → 放置在后援区空槽 2 并强制展示悬停连线
            var artEqDef = _db.All.FirstOrDefault(c => c.IsEquipment && !string.IsNullOrEmpty(c.Art)) ?? _db.FindByName("圣剑 石中剑")!;
            var minEq = eng.CreateCardEntity(st2, artEqDef, 0, Zone.Hand);
            st2.Players[0].Hand.Add(minEq.Id);
            eng.Apply(st2, new PlayCardCmd(0, minEq.Id, TargetId: bewd.Id));

            // 3. 后援区还放一个我方陷阱对比区分
            var trap0 = eng.CreateCardEntity(st2, _db.FindByName("落穴")!, 0, Zone.SpellZone);
            trap0.SlotIndex = 4; st2.Players[0].SpellSlots[4] = trap0.Id;

            _isRogueBattle = true;
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;
            _forcedEquipLinkEntityId = minEq.Id;
            _pinnedRelicId = "R-08";
            _animBusyTimer = 0f;
            RebuildAllVisuals();
            UpdateEquipmentHoverLink(_forcedEquipLinkEntityId);
            Callable.From(UpdateRelicTooltipVisual).CallDeferred();
        }
        else if (mode == "no_actions_green_turn")
        {
            // 专门用于验收：我方已无任何可执行操作（0 费、英雄技能已用、场上随从已攻击完毕、手牌均为高费不可打出）→ 3D 结束回合按键变墨绿色并亮起一圈绿光！
            var starters = GameApp.LoadStarterDecks();
            var kaibaDeck = starters.First(d => d.HeroId == "H-KAIBA");
            var yugiDeck = starters.First(d => d.HeroId == "H-YUGI");
            var eng = new GameEngine(_db);
            var st2 = GameEngine.Create1v1(_db, 202612UL, "H-KAIBA", kaibaDeck.CardIds, "H-YUGI", yugiDeck.CardIds,
                extraDeck0: kaibaDeck.ExtraCardIds, extraDeck1: yugiDeck.ExtraCardIds, firstTeam: 0);
            eng.Apply(st2, new MulliganCmd(0));
            eng.Apply(st2, new MulliganCmd(1));
            st2.Players[0].Mana = 0;
            st2.Players[0].MaxMana = 5;
            st2.Players[0].HeroPowerUsedThisTurn = true;
            st2.Players[1].Mana = 4;
            st2.Players[1].MaxMana = 4;

            st2.Players[0].Hand.Clear();
            foreach (string hName in new[] { "青眼白龙", "青眼亚白龙", "黑魔术师", "强欲之壶", "增援" })
            {
                var def = _db.FindByName(hName);
                if (def != null)
                {
                    var hEnt = eng.CreateCardEntity(st2, def, 0, Zone.Hand);
                    st2.Players[0].Hand.Add(hEnt.Id);
                }
            }

            // 我方 2 名随从（均刚召唤/已攻击完毕，无法再攻击）+ 1 张盖伏陷阱；敌方 2 名随从
            var pMin1 = eng.CreateCardEntity(st2, _db.FindByName("精灵剑士")!, 0, Zone.Board);
            pMin1.SlotIndex = 1; pMin1.SummonedThisTurn = true; st2.Players[0].MinionSlots[1] = pMin1.Id;
            var pMin2 = eng.CreateCardEntity(st2, _db.FindByName("蓝宝石龙")!, 0, Zone.Board);
            pMin2.SlotIndex = 3; pMin2.SummonedThisTurn = true; st2.Players[0].MinionSlots[3] = pMin2.Id;
            var pTrap = eng.CreateCardEntity(st2, _db.FindByName("落穴")!, 0, Zone.SpellZone);
            pTrap.SlotIndex = 2; st2.Players[0].SpellSlots[2] = pTrap.Id;

            var eMin1 = eng.CreateCardEntity(st2, _db.FindByName("黑魔术师")!, 1, Zone.Board);
            eMin1.SlotIndex = 2; st2.Players[1].MinionSlots[2] = eMin1.Id;
            var eMin2 = eng.CreateCardEntity(st2, _db.FindByName("栗子球")!, 1, Zone.Board);
            eMin2.SlotIndex = 3; st2.Players[1].MinionSlots[3] = eMin2.Id;

            // 清空我方额外卡组以免融合召唤算作可执行操作
            foreach (int eid in st2.Players[0].ExtraDeck) st2.GetEntity(eid).Zone = Zone.Removed;
            st2.Players[0].ExtraDeck.Clear();

            _isRogueBattle = false;
            _session = new LocalBattleSession(eng, st2, localSeat: 0);
            _session.CommandApplied += OnCommandApplied;
            RebuildAllVisuals();
        }
        else
        {
            RebuildAllVisuals();
        }
    }

    public override void _Notification(int what)
    {
        if (what != NotificationWMGoBackRequest) return;
        if (_inspectOverlay.IsOpen) { _inspectOverlay.HideOverlay(); return; }
        if (_chooseOneOpen) { CancelChooseOne(); return; }
        if (_fusionOverlay.Visible) { _fusionOverlay.Visible = false; return; }
        if (_graveyardOverlay.Visible) { _graveyardOverlay.Visible = false; return; }
        if (_replay != null) { LeaveReplay(); return; }
        if (_menuOverlay.Visible) { _menuOverlay.Visible = false; return; }
        if (_choiceOverlay.Visible || _evolveOverlay.Visible) return;
        if (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedSupportId > 0 || _selectedHeroPower)
        {
            ClearSelection();
            RebuildAllVisuals();
            return;
        }
        _menuOverlay.Visible = true;
    }

    public override void _Process(double delta)
    {
        if (_online != null)
        {
            UpdateOnlineSession();
            if (_onlineEndMessage != null) return;
        }

        float dt = (float)delta;
        _pulseClock += dt;
        AnimateSlotBeacons(dt);
        for (int i = 0; i < _windSwirlNodes.Count; i++)
        {
            var w = _windSwirlNodes[i];
            if (!IsInstanceValid(w)) continue;
            float speed = w.HasMeta("wind_speed") ? (float)w.GetMeta("wind_speed") : 2.6f;
            w.RotateY(speed * dt);
        }
        if (_endTurnGlowNode != null && IsInstanceValid(_endTurnGlowNode))
        {
            float gw = 0.5f + 0.5f * Mathf.Sin(_pulseClock * 4.8f);
            float gs = Mathf.Lerp(1.00f, 1.055f, gw);
            _endTurnGlowNode.Scale = new Vector3(gs, 1f, gs);
            _endTurnGlowNode.Position = new Vector3(0f, Mathf.Lerp(0f, 0.018f, gw), 0f);
        }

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

        var vp = GetViewport();
        var vpSize = vp.GetVisibleRect().Size;
        if (!OS.HasFeature("mobile") && vpSize.X > 1f && vpSize.Y > 1f)
        {
            var mp = vp.GetMousePosition();
            float nx = Mathf.Clamp((mp.X / vpSize.X - 0.5f) * 2f, -1f, 1f);
            float ny = Mathf.Clamp((mp.Y / vpSize.Y - 0.5f) * 2f, -1f, 1f);
            _cameraRig.RotationDegrees = _cameraRig.RotationDegrees.Lerp(_baseRigRot + new Vector3(-ny * 0.5f, -nx * 0.7f, 0f), Math.Min(1f, dt * 6f));
        }

        if (_touchHoldCandidate && !_isDragging)
        {
            _touchHoldTimer += dt;
            if (_touchHoldTimer >= CardInspectOverlay.HoldThresholdSeconds && !_touchHoldShowing)
            {
                _touchHoldShowing = true;
                TryOpenInspectAtScreen(_touchHoldScreenPos);
            }
        }

        if (_replay != null)
        {
            UpdateReplay(dt);
            return;
        }

        if (_turnOrderOverlay.Visible && _turnOrderAutoTimer > 0f)
        {
            _turnOrderAutoTimer -= dt;
            if (_turnOrderAutoTimer <= 0f)
                FinishTurnOrderOverlay();
        }

        if (_evolveOverlay.Visible && _evolveAutoConfirmTimer > 0f)
        {
            _evolveAutoConfirmTimer -= dt;
            if (_evolveAutoConfirmTimer <= 0f)
            {
                _evolveAutoConfirmTimer = -1f;
                ConfirmCurrentEvolveChoice(0);
            }
        }

        if (_animBusyTimer > 0f)
        {
            _animBusyTimer = Math.Max(0f, _animBusyTimer - dt);
            return;
        }

        if (_onlineAnimations.TryDequeue(out var batch))
        {
            OnCommandApplied(batch.Command, batch.Events);
            return;
        }

        if (_session.State.Phase is GamePhase.Mulligan or GamePhase.Main
            && !_turnOrderOverlay.Visible && _session.State.PendingChoice?.Seat == LocalSeat
            && !_choiceOverlay.Visible && !_evolveOverlay.Visible)
            SyncPopupsWithState();

        if (_online == null) DriveAiIfNeeded(dt);
        UpdateAimingArrowAndDrag();
        UpdateHoverTooltip();
    }

    // ======================== 3D 舞台与高反差动态槽位信标构建 ========================

    private void BuildStage3D()
    {
        _worldEnv = new WorldEnvironment();
        AddChild(_worldEnv);

        _keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-58f, -24f, 0f),
            LightColor = new Color(1.0f, 0.99f, 0.97f),
            LightEnergy = 0.66f,
            ShadowEnabled = true,
            ShadowBlur = 1.6f,
            DirectionalShadowMaxDistance = 42f,
        };
        AddChild(_keyLight);

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-36f, 54f, 0f),
            LightColor = new Color(0.84f, 0.94f, 1.0f),
            LightEnergy = 0.20f,
        });

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-24f, 128f, 0f),
            LightColor = new Color(1.0f, 0.88f, 0.93f),
            LightEnergy = 0.16f,
        });

        _cameraRig = new Node3D
        {
            Position = new Vector3(0f, 0f, 0.55f),
            RotationDegrees = _baseRigRot,
        };
        AddChild(_cameraRig);

        // Near 拉至 1.5m，将深度缓冲精度提升 7.5 倍，彻底根除远距共面闪烁！
        _camera = new Camera3D
        {
            Position = new Vector3(0f, 0f, 22.8f),
            Fov = 32f,
            Near = 1.5f,
            Far = 58f,
            Current = true,
        };
        _cameraRig.AddChild(_camera);

        // 展台大外框（顶面 Y = -0.04f）+ 中央波普网点桌垫（顶面精确位于 Y = 0.000f）
        var outerTable = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(19.4f, 12.1f, 0.30f, cornerRadius: 0.38f, bevel: 0.055f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, -0.19f, -0.22f),
        };
        outerTable.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.55f));
        outerTable.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow));
        AddChild(outerTable);

        _centerBoard = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(18.2f, 11.2f, 0.042f, cornerRadius: 0.26f, bevel: 0.012f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, -0.021f, -0.22f),
        };
        _centerBoard.SetSurfaceOverrideMaterial(0, StudioMaterials.CreatePopPlaymatMaterial());
        _centerBoard.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(Rarity.Rare));
        AddChild(_centerBoard);

        // 槽位框浮于桌面之上 Y = +0.016f（与桌面留出 16mm 干净深度差，绝不共面闪烁）
        var minionTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.72f, 1.12f, rimWidth: 0.052f, height: 0.020f, cornerRadius: 0.16f);
        var spellTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.26f, 1.26f, rimWidth: 0.050f, height: 0.020f, cornerRadius: 0.14f);
        var idleSlotMat = StudioMaterials.CreateMatteResin(new Color("262E45"), 0.48f);

        for (int i = 0; i < 5; i++)
        {
            float x = SlotX(i);

            AddChild(new MeshInstance3D { Mesh = spellTrayMesh, Position = new Vector3(x, 0.016f, EnemySpellZ), MaterialOverride = idleSlotMat });
            AddChild(new MeshInstance3D { Mesh = minionTrayMesh, Position = new Vector3(x, 0.016f, EnemyMinionZ), MaterialOverride = idleSlotMat });

            var pMinionTray = new MeshInstance3D { Mesh = minionTrayMesh, Position = new Vector3(x, 0.016f, PlayerMinionZ), MaterialOverride = idleSlotMat };
            AcrylicActors.AttachSlotPickArea(pMinionTray, PickTargetKind.FriendlyMinionSlot, i, new Vector3(1.85f, 0.40f, 1.30f));
            AddChild(pMinionTray);

            var (mBeacon, mRim) = CreateHighContrastSlotBeacon(1.66f, 1.06f, StudioMaterials.PopBlue, StudioMaterials.PopYellow);
            mBeacon.Position = new Vector3(x, 0.055f, PlayerMinionZ);
            AddChild(mBeacon);
            _minionSlotBeacons[i] = mBeacon;
            _minionBeaconRims[i] = mRim;

            var pSpellTray = new MeshInstance3D { Mesh = spellTrayMesh, Position = new Vector3(x, 0.016f, PlayerSpellZ), MaterialOverride = idleSlotMat };
            AcrylicActors.AttachSlotPickArea(pSpellTray, PickTargetKind.FriendlySpellSlot, i, new Vector3(1.45f, 0.40f, 1.40f));
            AddChild(pSpellTray);

            var (sBeacon, sRim) = CreateHighContrastSlotBeacon(1.20f, 1.20f, StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow);
            sBeacon.Position = new Vector3(x, 0.055f, PlayerSpellZ);
            AddChild(sBeacon);
            _spellSlotBeacons[i] = sBeacon;
            _spellBeaconRims[i] = sRim;
        }

        var (castBeacon, _) = CreateHighContrastSlotBeacon(5.2f, 2.2f, StudioMaterials.PopGreen, StudioMaterials.InkBlack);
        castBeacon.Position = new Vector3(0f, 0.06f, 0.0f);
        AddChild(castBeacon);
        _spellCastZoneBeacon = castBeacon;

        var tradeAnchor = new Node3D { Position = PlayerDeckPos };
        AcrylicActors.AttachSlotPickArea(tradeAnchor, PickTargetKind.FriendlyDeckTrade, 0, new Vector3(1.80f, 0.95f, 1.80f));
        _tradePickArea = tradeAnchor.GetChildren().OfType<CardPickArea3D>().FirstOrDefault();
        AddChild(tradeAnchor);

        _tradeBeacon = new Node3D { Visible = false };
        tradeAnchor.AddChild(_tradeBeacon);
        _tradeBeacon.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.84f, OuterRadius = 1.12f, Rings = 32, RingSegments = 12 },
            Position = new Vector3(0f, 0.05f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });
        _tradeBeacon.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.90f, OuterRadius = 1.06f, Rings = 32, RingSegments = 12 },
            Position = new Vector3(0f, 0.09f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.TeamACyan),
        });

        // 移动端 Mobile Vulkan 渲染器禁用 ReflectionProbe（防止盒投影烘焙异常产生巨型黑圆块）
        if (!OS.HasFeature("mobile"))
        {
            _probe = new ReflectionProbe
            {
                Position = new Vector3(0f, 3.0f, 0f),
                Size = new Vector3(22f, 10f, 16f),
                UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
                Intensity = 0.28f,
                BoxProjection = false,
            };
            AddChild(_probe);
        }

        _boardActors = new Node3D { Name = "BoardActors" };
        AddChild(_boardActors);

        _fxLayer3D = new Node3D { Name = "FxLayer3D" };
        AddChild(_fxLayer3D);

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

        // 装备牌悬停指示连线（后援区装备 → 装备目标英雄/随从的高亮拱形光珠与落点环）
        _equipLinkRoot = new Node3D { Name = "EquipmentLinkArc", Visible = false };
        AddChild(_equipLinkRoot);
        var linkBeadMesh = AcrylicSlabMesh.Create(0.20f, 0.20f, 0.055f, cornerRadius: 0.06f, bevel: 0.01f, cornerSegments: 3);
        var linkCyanMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.TeamACyan);
        var linkGoldMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow);
        for (int i = 0; i < 12; i++)
        {
            var bead = new MeshInstance3D
            {
                Mesh = linkBeadMesh,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = (i % 2 == 0) ? linkCyanMat : linkGoldMat,
                Scale = i == 11 ? new Vector3(1.38f, 1.38f, 1.15f) : new Vector3(0.95f, 0.95f, 1.0f),
            };
            _equipLinkRoot.AddChild(bead);
            _equipLinkBeads.Add(bead);
        }
        _equipLinkTargetRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.86f, OuterRadius = 1.02f, Rings = 32, RingSegments = 10 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = linkGoldMat,
        };
        _equipLinkRoot.AddChild(_equipLinkTargetRing);
    }

    private static (Node3D Root, MeshInstance3D Rim) CreateHighContrastSlotBeacon(float w, float d, Color primaryRimColor, Color centerCrossColor)
    {
        var root = new Node3D { Visible = false };

        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w, d, 0.018f, cornerRadius: 0.14f, bevel: 0.004f, cornerSegments: 4),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        var rim = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateSlotTray(w - 0.08f, d - 0.08f, rimWidth: 0.085f, height: 0.026f, cornerRadius: 0.12f),
            Position = new Vector3(0f, 0.010f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(primaryRimColor),
        };
        root.AddChild(rim);

        var crossMat = StudioMaterials.CreatePopBadgeFill(centerCrossColor);
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(0.36f, 0.09f, 0.022f, cornerRadius: 0.03f, bevel: 0.003f, cornerSegments: 3),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.028f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = crossMat,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(0.09f, 0.36f, 0.022f, cornerRadius: 0.03f, bevel: 0.003f, cornerSegments: 3),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.028f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = crossMat,
        });

        return (root, rim);
    }

    private void AnimateSlotBeacons(float dt)
    {
        float wave = 0.5f + 0.5f * Mathf.Sin(_pulseClock * 6.2f);
        float pulseScale = Mathf.Lerp(0.95f, 1.04f, wave);
        float pulseY = Mathf.Lerp(0.050f, 0.095f, wave);

        var cursorWorld = _camera != null ? ProjectToTablePlane(GetViewport().GetMousePosition(), 0.1f) : Vector3.Zero;
        // 直接从 StudioMaterials 静态缓存池获取，零分配零闪烁
        var hoverRimMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow);
        var minionIdleRim = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopBlue);
        var spellIdleRim = StudioMaterials.CreatePopBadgeFill(StudioMaterials.TeamBMagenta);

        for (int i = 0; i < 5; i++)
        {
            var mb = _minionSlotBeacons[i];
            if (mb != null)
            {
                mb.Visible = _minionSlotActive[i];
                if (_minionSlotActive[i])
                {
                    bool hovered = Math.Abs(cursorWorld.X - SlotX(i)) < 0.92f && Math.Abs(cursorWorld.Z - PlayerMinionZ) < 0.75f;
                    float targetS = hovered ? 1.10f : pulseScale;
                    float targetY = hovered ? 0.135f : pulseY;
                    mb.Scale = mb.Scale.Lerp(new Vector3(targetS, 1f, targetS), Math.Min(1f, dt * 14f));
                    mb.Position = new Vector3(SlotX(i), Mathf.Lerp(mb.Position.Y, targetY, Math.Min(1f, dt * 14f)), PlayerMinionZ);
                    var wantMat = hovered ? hoverRimMat : minionIdleRim;
                    if (_minionBeaconRims[i].MaterialOverride != wantMat) _minionBeaconRims[i].MaterialOverride = wantMat;
                }
            }

            var sb = _spellSlotBeacons[i];
            if (sb != null)
            {
                sb.Visible = _spellSlotActive[i];
                if (_spellSlotActive[i])
                {
                    bool hovered = Math.Abs(cursorWorld.X - SlotX(i)) < 0.80f && Math.Abs(cursorWorld.Z - PlayerSpellZ) < 0.80f;
                    float targetS = hovered ? 1.10f : pulseScale;
                    float targetY = hovered ? 0.135f : pulseY;
                    sb.Scale = sb.Scale.Lerp(new Vector3(targetS, 1f, targetS), Math.Min(1f, dt * 14f));
                    sb.Position = new Vector3(SlotX(i), Mathf.Lerp(sb.Position.Y, targetY, Math.Min(1f, dt * 14f)), PlayerSpellZ);
                    var wantMat = hovered ? hoverRimMat : spellIdleRim;
                    if (_spellBeaconRims[i].MaterialOverride != wantMat) _spellBeaconRims[i].MaterialOverride = wantMat;
                }
            }
        }

        if (_spellCastZoneBeacon != null)
        {
            _spellCastZoneBeacon.Visible = _spellCastZoneActive;
            if (_spellCastZoneActive)
            {
                _spellCastZoneBeacon.Scale = new Vector3(pulseScale, 1f, pulseScale);
                _spellCastZoneBeacon.Position = new Vector3(0f, pulseY, 0f);
            }
        }

        if (_tradeBeacon != null)
        {
            _tradeBeacon.Visible = _tradeActive;
            if (_tradeActive)
            {
                float ts = Mathf.Lerp(0.96f, 1.08f, wave);
                _tradeBeacon.Scale = new Vector3(ts, 1f, ts);
                _tradeBeacon.Position = new Vector3(0f, pulseY * 0.6f, 0f);
            }
        }
    }

    private static float SlotX(int slot) => (slot - 2) * SlotSpacingX;

    // ======================== 极简波普 2D HUD 与墓地/菜单弹窗 ========================

    private void BuildHud2D()
    {
        var hud = new CanvasLayer { Layer = 5 };
        AddChild(hud);

        float safeX = GameApp.GetHorizontalSafeInset(GetViewport());
        bool isMobile = OS.HasFeature("mobile");
        float hudScale = isMobile ? 1.28f : 1.0f;

        var menuBtn = MainMenu.MakePopActionBtn("≡ 菜单", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan, height: 54f, fontSize: 23);
        menuBtn.Visible = _replay == null;
        menuBtn.AnchorLeft = 1f; menuBtn.AnchorRight = 1f;
        menuBtn.OffsetLeft = -(Mathf.Round(156f * hudScale) + safeX);
        menuBtn.OffsetTop = 20f;
        menuBtn.OffsetRight = -(24f + safeX);
        menuBtn.OffsetBottom = 20f + Mathf.Round(54f * hudScale);
        menuBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _confirmConcede = false; _confirmQuit = false;
            _concedeBtn.Text = "投降";
            _quitBtn.Text = _online == null ? "退出至主菜单" : "退出至联机大厅";
            RefreshMenuSettingLabels();
            _menuOverlay.Visible = !_menuOverlay.Visible;
        };
        hud.AddChild(menuBtn);

        // 联机回合倒计时细条（单机模式自动隐藏；结束回合按键与法力水晶均实体化在 3D 棋盘上）
        _timerBar = new ProgressBar
        {
            AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -(Mathf.Round(196f * hudScale) + safeX),
            OffsetTop = -Mathf.Round(56f * hudScale),
            OffsetRight = -(24f + safeX),
            OffsetBottom = -Mathf.Round(42f * hudScale),
            MinValue = 0, MaxValue = 100, Value = 100,
            ShowPercentage = false,
            Visible = false,
            CustomMinimumSize = new Vector2(0f, isMobile ? 15f : 12f),
        };
        _timerBar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = StudioMaterials.InkBlack, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 });
        _timerFill = new StyleBoxFlat { BgColor = StudioMaterials.TeamACyan, CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6 };
        _timerBar.AddThemeStyleboxOverride("fill", _timerFill);
        hud.AddChild(_timerBar);

        _onlineNoticeLabel = new Label
        {
            Position = new Vector2(24f + safeX, 20f), Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _onlineNoticeLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _onlineNoticeLabel.AddThemeFontSizeOverride("font_size", 24);
        _onlineNoticeLabel.AddThemeColorOverride("font_color", Colors.White);
        _onlineNoticeLabel.AddThemeStyleboxOverride("normal", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.TeamACyan));
        hud.AddChild(_onlineNoticeLabel);

        _burstToggleBtn = MainMenu.MakePopActionBtn("⚡ 爆裂：开", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f, fontSize: 22);
        _burstToggleBtn.AnchorLeft = 0f; _burstToggleBtn.AnchorRight = 0f;
        _burstToggleBtn.AnchorTop = 1f; _burstToggleBtn.AnchorBottom = 1f;
        _burstToggleBtn.OffsetLeft = 24f + safeX;
        _burstToggleBtn.OffsetTop = -Mathf.Round(86f * hudScale);
        _burstToggleBtn.OffsetRight = 24f + safeX + Mathf.Round(220f * hudScale);
        _burstToggleBtn.OffsetBottom = -22f;
        _burstToggleBtn.Visible = false;
        _burstToggleBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _useBurstToggle = !_useBurstToggle;
            RefreshHudStatus();
        };
        hud.AddChild(_burstToggleBtn);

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

        _tooltipMeta = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330f, 0f) };
        _tooltipMeta.AddThemeFontSizeOverride("font_size", 20);
        _tooltipMeta.AddThemeColorOverride("font_color", new Color("A8E6FF"));
        tipBox.AddChild(_tooltipMeta);

        _tooltipBody = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330f, 0f) };
        _tooltipBody.AddThemeFontSizeOverride("font_size", 23);
        _tooltipBody.AddThemeColorOverride("font_color", Colors.White);
        tipBox.AddChild(_tooltipBody);

        _tooltipKeywords = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(330f, 0f) };
        _tooltipKeywords.AddThemeFontSizeOverride("font_size", 21);
        _tooltipKeywords.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        tipBox.AddChild(_tooltipKeywords);

        BuildTurnOrderOverlay(hud);
        BuildMulliganOverlay(hud);
        BuildChoiceOverlay(hud);
        BuildEvolveOverlay(hud);
        BuildGraveyardOverlay(hud);
        BuildFusionOverlay(hud);
        BuildMenuOverlay(hud);
        BuildGameOverOverlay(hud);

        // 肉鸽战斗顶部神器展示栏（仅当玩家持有神器时显示，悬停/点击查看详细效果）
        _relicBarPanel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0f, AnchorBottom = 0f,
            OffsetLeft = -460f, OffsetRight = 460f, OffsetTop = 10f, OffsetBottom = 56f,
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Pass,
        };
        _relicBarPanel.AddThemeStyleboxOverride("panel", MakePopBox(new Color(0.06f, 0.08f, 0.14f, 0.90f), StudioMaterials.PopYellow, pad: 8));
        hud.AddChild(_relicBarPanel);

        _relicBarRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _relicBarRow.AddThemeConstantOverride("separation", 8);
        _relicBarPanel.AddChild(_relicBarRow);
        if (_replay != null) BuildReplayControls(hud, safeX);

        // 独立神器详情浮窗（不受 3D UpdateHoverTooltip 每帧隐藏干扰，PC 悬停/点击与移动端点击/长按均可稳定阅读）
        _relicTooltipPanel = new PanelContainer
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            CustomMinimumSize = new Vector2(320f, 0f),
        };
        _relicTooltipPanel.AddThemeStyleboxOverride("panel", MakePopBox(new Color("0D1322"), StudioMaterials.PopYellow, pad: 14));
        hud.AddChild(_relicTooltipPanel);

        var rTipBox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rTipBox.AddThemeConstantOverride("separation", 6);
        _relicTooltipPanel.AddChild(rTipBox);

        _relicTooltipTitle = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _relicTooltipTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _relicTooltipTitle.AddThemeFontSizeOverride("font_size", 22);
        _relicTooltipTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        rTipBox.AddChild(_relicTooltipTitle);

        _relicTooltipBody = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(292f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _relicTooltipBody.AddThemeFontSizeOverride("font_size", 19);
        _relicTooltipBody.AddThemeColorOverride("font_color", Colors.White);
        rTipBox.AddChild(_relicTooltipBody);

        _inspectOverlay = new CardInspectOverlay();
        AddChild(_inspectOverlay);
    }

    private void BuildFusionOverlay(CanvasLayer hud)
    {
        _fusionOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.86f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_fusionOverlay);
        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -690f, OffsetRight = 690f, OffsetTop = -460f, OffsetBottom = 460f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.TeamACyan, pad: 20));
        _fusionOverlay.AddChild(panel);
        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 10);
        panel.AddChild(col);

        var header = new HBoxContainer();
        col.AddChild(header);
        _fusionTitle = new Label { Text = "额外卡组", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        _fusionTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _fusionTitle.AddThemeFontSizeOverride("font_size", 28);
        _fusionTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        header.AddChild(_fusionTitle);
        var close = MainMenu.MakePopActionBtn("关闭", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f, fontSize: 23);
        close.Pressed += () => { _fusionOverlay.Visible = false; SoundManager.Play(this, SfxId.UiClick); };
        header.AddChild(close);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0f, 220f) };
        col.AddChild(scroll);
        _fusionCardsGrid = new GridContainer { Columns = 5, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fusionCardsGrid.AddThemeConstantOverride("h_separation", 12);
        _fusionCardsGrid.AddThemeConstantOverride("v_separation", 12);
        scroll.AddChild(_fusionCardsGrid);

        // 点击即显的深色带底板卡牌效果详情框（无需等待鼠标悬停）
        var detailBox = new PanelContainer { CustomMinimumSize = new Vector2(0f, 96f) };
        detailBox.AddThemeStyleboxOverride("panel", MakePopBox(new Color("192338"), StudioMaterials.PopYellow, pad: 12));
        col.AddChild(detailBox);

        var detailCol = new VBoxContainer();
        detailCol.AddThemeConstantOverride("separation", 4);
        detailBox.AddChild(detailCol);

        _fusionDetailTitle = new Label();
        _fusionDetailTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _fusionDetailTitle.AddThemeFontSizeOverride("font_size", 23);
        _fusionDetailTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        detailCol.AddChild(_fusionDetailTitle);

        _fusionDetailBody = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _fusionDetailBody.AddThemeFontSizeOverride("font_size", 20);
        _fusionDetailBody.AddThemeColorOverride("font_color", Colors.White);
        detailCol.AddChild(_fusionDetailBody);

        _fusionMaterialsHint = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _fusionMaterialsHint.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _fusionMaterialsHint.AddThemeFontSizeOverride("font_size", 20);
        _fusionMaterialsHint.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        col.AddChild(_fusionMaterialsHint);

        _fusionMaterialsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _fusionMaterialsRow.AddThemeConstantOverride("separation", 12);
        col.AddChild(_fusionMaterialsRow);
        _fusionOptionsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _fusionOptionsRow.AddThemeConstantOverride("separation", 10);
        col.AddChild(_fusionOptionsRow);
        _fusionTargetsGrid = new GridContainer { Columns = 4 };
        _fusionTargetsGrid.AddThemeConstantOverride("h_separation", 10);
        _fusionTargetsGrid.AddThemeConstantOverride("v_separation", 6);
        col.AddChild(_fusionTargetsGrid);
        _fusionSummonBtn = MainMenu.MakePopActionBtn("融合召唤", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 54f, fontSize: 25);
        _fusionSummonBtn.Pressed += () =>
        {
            var cmd = GetSelectedFusionCommand();
            if (cmd == null) return;
            _fusionOverlay.Visible = false;
            SoundManager.Play(this, SfxId.CardSelect);
            if (SubmitCommand(cmd) != null)
            {
                _fusionOverlay.Visible = true;
                RefreshFusionInspector();
            }
        };
        col.AddChild(_fusionSummonBtn);
    }

    private void OpenFusionInspector()
    {
        ClearSelection();
        _fusionMaterialIds.Clear();
        _fusionSlot = -1;
        _fusionTargetId = 0;
        _fusionChooseIndex = 0;

        var st = _session.State;
        var legal = _session.Engine.GetLegalCommands(st, LocalSeat).OfType<FusionSummonCmd>().ToList();
        // 默认选中第一张当前可融合召唤的额外卡组卡牌（若暂无可召唤则选中第一张），打开即展示完整效果！
        _selectedFusionId = legal.Select(c => c.EntityId).FirstOrDefault();
        if (_selectedFusionId == 0 && st.Players[LocalSeat].ExtraDeck.Count > 0)
            _selectedFusionId = st.Players[LocalSeat].ExtraDeck[0];

        AutoPopulateUniqueFusionMaterials(legal);
        _fusionOverlay.Visible = true;
        RefreshFusionInspector();
    }

    private void AutoPopulateUniqueFusionMaterials(List<FusionSummonCmd> legal)
    {
        if (_selectedFusionId <= 0) return;
        var forCard = legal.Where(c => c.EntityId == _selectedFusionId).ToList();
        if (forCard.Count == 0) return;

        // 若场上满足该融合怪兽条件的素材组合唯一，自动预选该组随从，省去多余点击！
        var distinctCombos = new List<int[]>();
        foreach (var cmd in forCard)
        {
            if (!distinctCombos.Any(existing => existing.Length == cmd.MaterialIds.Length && existing.All(cmd.MaterialIds.Contains)))
                distinctCombos.Add(cmd.MaterialIds);
        }
        if (distinctCombos.Count == 1)
        {
            _fusionMaterialIds.Clear();
            foreach (int mid in distinctCombos[0]) _fusionMaterialIds.Add(mid);
        }
    }

    private FusionSummonCmd? GetSelectedFusionCommand() => _session.Engine.GetLegalCommands(_session.State, LocalSeat)
        .OfType<FusionSummonCmd>().FirstOrDefault(c => c.EntityId == _selectedFusionId
            && c.SlotIndex == _fusionSlot && c.TargetId == _fusionTargetId && c.ChooseIndex == _fusionChooseIndex
            && _fusionMaterialIds.SetEquals(c.MaterialIds));

    private void RefreshFusionInspector()
    {
        var st = _session.State;
        var eng = _session.Engine;
        var legal = eng.GetLegalCommands(st, LocalSeat).OfType<FusionSummonCmd>().ToList();
        _fusionTitle.Text = $"额外卡组 · {st.Players[LocalSeat].ExtraDeck.Count} 张（点击卡牌查看效果与融合）";
        ClearChildrenImmediate(_fusionCardsGrid);
        ClearChildrenImmediate(_fusionMaterialsRow);
        ClearChildrenImmediate(_fusionOptionsRow);
        ClearChildrenImmediate(_fusionTargetsGrid);

        foreach (int id in st.Players[LocalSeat].ExtraDeck)
        {
            var card = eng.GetCardDef(st.GetEntity(id).CardId);
            bool canSummon = legal.Any(c => c.EntityId == id);
            bool isSel = id == _selectedFusionId;
            var btn = CreateFusionPickerCard(card, $"[{eng.GetCost(st, st.GetEntity(id))}] {card.Name}", 168f, isSel);
            btn.Modulate = isSel || canSummon ? Colors.White : new Color("9BA4B8");
            _inspectOverlay.BindCardControl(btn, () => card, onShortClick: () =>
            {
                _selectedFusionId = id;
                _fusionMaterialIds.Clear();
                _fusionSlot = -1;
                _fusionTargetId = 0;
                _fusionChooseIndex = 0;
                AutoPopulateUniqueFusionMaterials(legal);
                SoundManager.Play(this, SfxId.CardSelect);
                RefreshFusionInspector();
            });
            _fusionCardsGrid.AddChild(btn);
        }

        UpdateFusionDetailBox(st, eng, legal);

        var cardCommands = legal.Where(c => c.EntityId == _selectedFusionId).ToList();
        int neededCount = _selectedFusionId > 0
            ? eng.GetCardDef(st.GetEntity(_selectedFusionId).CardId).GetExpandedFusionSlots().Count
            : 0;

        if (_selectedFusionId > 0 && cardCommands.Count == 0)
        {
            _fusionMaterialsHint.Text = "当前法力或场上随从暂未满足该融合条件";
            _fusionMaterialsHint.AddThemeColorOverride("font_color", new Color("94A3B8"));
        }
        else if (_selectedFusionId > 0)
        {
            _fusionMaterialsHint.Text = _fusionMaterialIds.Count < neededCount
                ? $"点击选择场上融合素材（已选 {_fusionMaterialIds.Count} / {neededCount}）："
                : $"融合素材已就绪（{_fusionMaterialIds.Count} / {neededCount}），可直接点击下方融合召唤！";
            _fusionMaterialsHint.AddThemeColorOverride("font_color",
                _fusionMaterialIds.Count < neededCount ? StudioMaterials.TeamACyan : StudioMaterials.PopGreen);
        }
        else
        {
            _fusionMaterialsHint.Text = "";
        }

        // 素材候选：我方全场 + 超融合时对手场上被合法融合指令引用的随从
        var materialCandidates = new List<int>();
        foreach (int id in st.Players[LocalSeat].MinionSlots)
            if (id != 0) materialCandidates.Add(id);
        for (int s = 0; s < st.Players.Length; s++)
        {
            var ep = st.Players[s];
            if (!ep.IsAlive || ep.Team == st.Players[LocalSeat].Team) continue;
            foreach (int id in ep.MinionSlots)
                if (id != 0 && cardCommands.Any(c => c.MaterialIds.Contains(id))) materialCandidates.Add(id);
        }

        foreach (int id in materialCandidates)
        {
            var entity = st.GetEntity(id);
            var card = eng.GetCardDef(entity.CardId);
            bool selected = _fusionMaterialIds.Contains(id);
            bool compatible = selected || cardCommands.Any(c => c.MaterialIds.Contains(id) && _fusionMaterialIds.All(c.MaterialIds.Contains));
            string matLabel = $"{(entity.OwnerSeat == LocalSeat ? "" : "敌·")}{eng.GetAttack(st, entity)}/{eng.GetHealth(st, entity)} {card.Name}";
            var btn = CreateFusionPickerCard(card, matLabel, 118f, selected);
            btn.Disabled = !compatible;
            btn.Modulate = compatible ? Colors.White : new Color("646E82");
            btn.Pressed += () =>
            {
                if (!_fusionMaterialIds.Remove(id)) _fusionMaterialIds.Add(id);
                _fusionSlot = -1;
                _fusionTargetId = 0;
                RefreshFusionInspector();
            };
            _fusionMaterialsRow.AddChild(btn);
        }

        // 素材选齐后自动分配落位槽位（优先落在所选第一个素材腾出的原槽位），彻底免去手动点选槽位序号！
        var matCommands = cardCommands.Where(c => _fusionMaterialIds.SetEquals(c.MaterialIds)).ToList();
        if (matCommands.Count > 0)
        {
            int preferredSlot = _fusionMaterialIds
                .Select(id => st.GetEntity(id).SlotIndex)
                .OrderBy(s => s)
                .FirstOrDefault(s => matCommands.Any(c => c.SlotIndex == s), -1);
            _fusionSlot = preferredSlot >= 0 ? preferredSlot : matCommands[0].SlotIndex;
        }
        else
        {
            _fusionSlot = -1;
        }

        var placedCommands = matCommands.Where(c => c.SlotIndex == _fusionSlot).ToList();
        var choices = placedCommands.Select(c => c.ChooseIndex).Distinct().OrderBy(i => i).ToList();
        if (choices.Count > 0 && !choices.Contains(_fusionChooseIndex))
            _fusionChooseIndex = choices[0];

        if (choices.Count > 1)
        {
            var effectSources = new List<Entity>();
            if (_selectedFusionId > 0) effectSources.Add(st.GetEntity(_selectedFusionId));
            effectSources.AddRange(_fusionMaterialIds.OrderBy(id => id).Select(st.GetEntity));
            var options = effectSources.SelectMany(e => eng.GetEffects(st, e)).FirstOrDefault(e => e.Trigger.Contains(Trigger.ChooseOne))?.Options;
            foreach (int choiceIndex in choices)
            {
                string text = options != null && choiceIndex < options.Count ? options[choiceIndex].Text : $"{choiceIndex + 1}";
                var btn = MainMenu.MakePopActionBtn(text, _fusionChooseIndex == choiceIndex ? StudioMaterials.PopYellow : new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 22);
                btn.Pressed += () => { _fusionChooseIndex = choiceIndex; _fusionTargetId = 0; RefreshFusionInspector(); };
                _fusionOptionsRow.AddChild(btn);
            }
        }
        _fusionOptionsRow.Visible = choices.Count > 1;

        var validTargets = placedCommands
            .Where(c => c.ChooseIndex == _fusionChooseIndex)
            .Select(c => c.TargetId)
            .Where(id => id != 0)
            .Distinct()
            .OrderBy(id => id)
            .ToList();

        if (validTargets.Count == 1 && _fusionTargetId == 0)
            _fusionTargetId = validTargets[0];
        else if (validTargets.Count == 0)
            _fusionTargetId = 0;

        foreach (int targetId in validTargets)
        {
            var entity = st.GetEntity(targetId);
            string side = entity.OwnerSeat == LocalSeat ? "我方" : "敌方";
            string name = entity.Zone == Zone.HeroZone ? _db.GetHero(entity.CardId).Name : eng.GetCardDef(entity.CardId).Name;
            string text = $"目标：{side}{(entity.Zone == Zone.Board ? $"#{entity.SlotIndex + 1}" : "")} {name}";
            var btn = MainMenu.MakePopActionBtn(text, _fusionTargetId == targetId ? StudioMaterials.PopYellow : new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 22);
            btn.ClipText = true;
            btn.CustomMinimumSize = new Vector2(300f, 44f);
            btn.Pressed += () => { _fusionTargetId = targetId; RefreshFusionInspector(); };
            _fusionTargetsGrid.AddChild(btn);
        }
        _fusionTargetsGrid.Visible = validTargets.Count > 0;

        var readyCmd = GetSelectedFusionCommand();
        _fusionSummonBtn.Disabled = readyCmd == null || _animBusyTimer > 0f;
        if (readyCmd != null && _selectedFusionId > 0)
        {
            var fCard = eng.GetCardDef(st.GetEntity(_selectedFusionId).CardId);
            int sumAtk = _fusionMaterialIds.Sum(id => eng.GetAttack(st, st.GetEntity(id)));
            int sumHp = _fusionMaterialIds.Sum(id => eng.GetHealth(st, st.GetEntity(id)));
            _fusionSummonBtn.Text = $"融合召唤：{fCard.Name}（{sumAtk}/{sumHp}）";
        }
        else
        {
            _fusionSummonBtn.Text = "融合召唤";
        }
    }

    private void UpdateFusionDetailBox(GameState st, GameEngine eng, List<FusionSummonCmd> legal)
    {
        if (_selectedFusionId <= 0 || !st.Players[LocalSeat].ExtraDeck.Contains(_selectedFusionId))
        {
            _fusionDetailTitle.Text = "额外卡组详情";
            _fusionDetailBody.Text = "点击上方任意融合随从即可查看其融合素材条件与完整效果。";
            return;
        }

        var fEnt = st.GetEntity(_selectedFusionId);
        var card = eng.GetCardDef(fEnt.CardId);
        int cost = eng.GetCost(st, fEnt);
        string tribes = card.Tribes.Count > 0 ? $" · {string.Join("/", card.Tribes.Select(FormatTribeZh))}" : "";
        _fusionDetailTitle.Text = $"{card.Name}  （{cost}费 · {FormatRarityZh(card.Rarity)} · 融合随从{tribes}）";
        _fusionDetailTitle.AddThemeColorOverride("font_color",
            card.Rarity == Rarity.Common ? Colors.White : StudioMaterials.GetRarityColor(card.Rarity));

        var lines = new List<string>
        {
            $"【融合条件】{card.FormatFusionRecipe()}（融合后继承全部素材的攻击力、生命值、关键词与效果）",
            $"【卡牌效果】{(card.Text.Length > 0 ? card.Text : "无额外效果。")}",
        };
        if (_fusionMaterialIds.Count > 0)
        {
            int sumAtk = _fusionMaterialIds.Sum(id => eng.GetAttack(st, st.GetEntity(id)));
            int sumHp = _fusionMaterialIds.Sum(id => eng.GetHealth(st, st.GetEntity(id)));
            var matNames = _fusionMaterialIds.Select(id => eng.GetCardDef(st.GetEntity(id).CardId).Name);
            lines.Add($"【已选素材】{string.Join(" + ", matNames)}  →  预计身材 {sumAtk}/{sumHp}");
        }
        _fusionDetailBody.Text = string.Join("\n", lines);
    }

    private static Button CreateFusionPickerCard(CardDef card, string caption, float artSize, bool selected)
    {
        var btn = new Button
        {
            CustomMinimumSize = new Vector2(artSize + 28f, artSize + 64f),
            FocusMode = Control.FocusModeEnum.None,
        };
        Color rarityCol = StudioMaterials.GetRarityColor(card.Rarity);
        Color bgCol = selected ? new Color("2B3D63") : StudioMaterials.InkBlack;
        Color borderCol = selected ? StudioMaterials.PopYellow : rarityCol;
        var style = MakePopBox(bgCol, borderCol, pad: 8);
        if (selected)
        {
            style.BorderWidthLeft = 5; style.BorderWidthRight = 5;
            style.BorderWidthTop = 5; style.BorderWidthBottom = 6;
        }
        btn.AddThemeStyleboxOverride("normal", style);
        btn.AddThemeStyleboxOverride("hover", style);
        btn.AddThemeStyleboxOverride("pressed", style);

        var box = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, OffsetLeft = 8f, OffsetTop = 8f, OffsetRight = -8f, OffsetBottom = -8f, MouseFilter = Control.MouseFilterEnum.Ignore };
        btn.AddChild(box);

        var artWrap = new Control { CustomMinimumSize = new Vector2(artSize, artSize), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter, MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddChild(artWrap);
        artWrap.AddChild(new TextureRect
        {
            Texture = AcrylicActors.LoadCardArt(card.Art),
            AnchorRight = 1f, AnchorBottom = 1f,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });

        var label = new Label
        {
            Text = selected && artSize >= 140f ? $"✦ {caption}" : caption,
            ClipText = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        label.AddThemeFontSizeOverride("font_size", artSize < 140f ? 17 : 21);
        label.AddThemeColorOverride("font_color", selected ? StudioMaterials.PopYellow : Colors.White);
        box.AddChild(label);
        return btn;
    }

    private void BuildGraveyardOverlay(CanvasLayer hud)
    {
        _graveyardOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.82f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_graveyardOverlay);

        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -660f, OffsetRight = 660f, OffsetTop = -390f, OffsetBottom = 390f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(Colors.White, StudioMaterials.InkBlack, pad: 24));
        _graveyardOverlay.AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 14);
        panel.AddChild(vbox);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 14);
        vbox.AddChild(header);

        _myGraveTabBtn = MainMenu.MakePopActionBtn("我方墓地", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 23);
        _myGraveTabBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _myGraveTabBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); OpenGraveyardInspector(0); };
        header.AddChild(_myGraveTabBtn);

        _oppGraveTabBtn = MainMenu.MakePopActionBtn("敌方墓地", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 23);
        _oppGraveTabBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _oppGraveTabBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); OpenGraveyardInspector(1); };
        header.AddChild(_oppGraveTabBtn);

        var closeBtn = MainMenu.MakePopActionBtn("关闭", StudioMaterials.InkBlack, Colors.White, StudioMaterials.InkBlack, height: 50f, fontSize: 23);
        closeBtn.CustomMinimumSize = new Vector2(140f, 50f);
        closeBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); _graveyardOverlay.Visible = false; };
        header.AddChild(closeBtn);

        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        vbox.AddChild(scroll);

        _graveGrid = new GridContainer { Columns = 5, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _graveGrid.AddThemeConstantOverride("h_separation", 14);
        _graveGrid.AddThemeConstantOverride("v_separation", 14);
        scroll.AddChild(_graveGrid);

        var detailBox = new PanelContainer { CustomMinimumSize = new Vector2(0f, 70f) };
        detailBox.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, new Color("9B59FF"), pad: 12));
        vbox.AddChild(detailBox);

        _graveDetailLabel = new Label
        {
            Text = "",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _graveDetailLabel.AddThemeFontSizeOverride("font_size", 22);
        _graveDetailLabel.AddThemeColorOverride("font_color", Colors.White);
        detailBox.AddChild(_graveDetailLabel);
    }

    private void OpenGraveyardInspector(int seat)
    {
        _viewingGraveSeat = seat;
        _graveyardOverlay.Visible = true;
        ClearChildrenImmediate(_graveGrid);

        var st = _session.State;
        var eng = _session.Engine;
        int c0 = st.Players[LocalSeat].Graveyard.Count;
        int c1 = st.Players[OpponentSeat].Graveyard.Count;
        _myGraveTabBtn.Text = $"我方墓地 ({c0})";
        _oppGraveTabBtn.Text = $"敌方墓地 ({c1})";
        ApplyGraveTabStyle(_myGraveTabBtn, active: seat == 0);
        ApplyGraveTabStyle(_oppGraveTabBtn, active: seat == 1);

        var list = st.Players[seat == 0 ? LocalSeat : OpponentSeat].Graveyard;
        if (list.Count == 0)
        {
            _graveDetailLabel.Text = seat == 0 ? "我方墓地暂无卡牌。" : "敌方墓地暂无卡牌。";
            return;
        }

        for (int i = list.Count - 1; i >= 0; i--)
        {
            var ent = st.GetEntity(list[i]);
            var card = eng.GetCardDef(ent.CardId);
            int? curAtk = card.Type == CardType.Minion ? eng.GetAttack(st, ent) : null;
            int? curMaxHp = card.Type == CardType.Minion ? eng.GetMaxHealth(st, ent) : null;
            var tile = CreateGraveyardCardTile(card, curAtk, curMaxHp);
            _graveGrid.AddChild(tile);

            if (i == list.Count - 1)
                UpdateGraveDetailText(card, curAtk, curMaxHp);
        }
    }

    private static void ApplyGraveTabStyle(Button btn, bool active)
    {
        Color bg = active ? StudioMaterials.PopYellow : new Color("E8EEF8");
        Color fg = active ? StudioMaterials.InkBlack : new Color("475569");
        Color border = active ? StudioMaterials.InkBlack : new Color("94A3B8");
        var normal = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = active ? 5 : 3,
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14, CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            ContentMarginLeft = 18, ContentMarginRight = 18, ContentMarginTop = 8, ContentMarginBottom = 8,
        };
        var hover = (StyleBoxFlat)normal.Duplicate();
        hover.BgColor = bg.Lightened(0.05f);
        btn.AddThemeStyleboxOverride("normal", normal);
        btn.AddThemeStyleboxOverride("hover", hover);
        btn.AddThemeStyleboxOverride("pressed", normal);
        btn.AddThemeColorOverride("font_color", fg);
        btn.AddThemeColorOverride("font_hover_color", fg);
        btn.AddThemeColorOverride("font_pressed_color", fg);
    }

    private Control CreateGraveyardCardTile(CardDef card, int? curAtk, int? curMaxHp)
    {
        var tile = new StyledCard2D(card, Card2DPreset.CollectionTile, overrideAtk: curAtk, overrideHp: curMaxHp)
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
        };
        tile.MouseEntered += () => UpdateGraveDetailText(card, curAtk, curMaxHp);
        _inspectOverlay.BindCardControl(tile, () => card, onShortClick: () => UpdateGraveDetailText(card, curAtk, curMaxHp));
        return tile;
    }

    private void UpdateGraveDetailText(CardDef card, int? curAtk, int? curMaxHp)
    {
        string stats = card.Type == CardType.Minion ? $" · {curAtk}/{curMaxHp}" : "";
        _graveDetailLabel.Text = $"{card.Name}（{card.Cost}费{stats}）：{(string.IsNullOrEmpty(card.Text) ? "无特殊效果。" : card.Text)}";
    }

    private void BuildTurnOrderOverlay(CanvasLayer hud)
    {
        _turnOrderOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.86f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_turnOrderOverlay);

        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -340f, OffsetRight = 340f, OffsetTop = -310f, OffsetBottom = 310f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.TeamACyan, pad: 22));
        _turnOrderOverlay.AddChild(panel);

        var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 10);
        panel.AddChild(vbox);

        _turnOrderTitle = new Label { Text = "先后手决定", HorizontalAlignment = HorizontalAlignment.Center };
        _turnOrderTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _turnOrderTitle.AddThemeFontSizeOverride("font_size", 30);
        _turnOrderTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        vbox.AddChild(_turnOrderTitle);

        _turnOrderStatus = new Label { Text = "转盘旋转中...", HorizontalAlignment = HorizontalAlignment.Center };
        _turnOrderStatus.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _turnOrderStatus.AddThemeFontSizeOverride("font_size", 24);
        _turnOrderStatus.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        vbox.AddChild(_turnOrderStatus);

        _turnOrderWheel = new EvolveWheelControl { SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
        vbox.AddChild(_turnOrderWheel);

        _turnOrderWheel.SliceChanged += idx =>
        {
            if (idx < 0 || idx >= _turnOrderWheel.Labels.Count) return;
            _turnOrderStatus.Text = $"▶ {_turnOrderWheel.Labels[idx]} ◀";
        };
        _turnOrderWheel.SpinLanded += _ =>
        {
            bool myFirst = _session.State.FirstTeam == LocalTeam;
            _turnOrderStatus.Text = myFirst
                ? "✦ 我方先手！（起始 3 张手牌）✦"
                : "✦ 我方后手！（起始 4 张手牌 + 幸运币）✦";
            _turnOrderStatus.AddThemeColorOverride("font_color", myFirst ? StudioMaterials.TeamACyan : StudioMaterials.PopYellow);
            // 无按钮，结果停留 1.9 秒后自动进入起手换牌
            _turnOrderAutoTimer = 1.90f;
        };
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

        _mulliganTitle = new Label { Text = "起手换牌", HorizontalAlignment = HorizontalAlignment.Center };
        _mulliganTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _mulliganTitle.AddThemeFontSizeOverride("font_size", 38);
        _mulliganTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        center.AddChild(_mulliganTitle);

        _mulliganCardsRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        _mulliganCardsRow.AddThemeConstantOverride("separation", 24);
        center.AddChild(_mulliganCardsRow);

        var confirmBtn = MainMenu.MakePopActionBtn("确认开战", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 64f, fontSize: 28);
        confirmBtn.CustomMinimumSize = new Vector2(280f, 64f);
        confirmBtn.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        confirmBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            if (SubmitCommand(new MulliganCmd(LocalSeat, _mulliganTossed.ToArray())) is { } error)
            {
                GD.PushWarning($"起手换牌失败：{error}");
                SyncPopupsWithState();
                return;
            }
            _mulliganOverlay.Visible = false;
        };
        center.AddChild(confirmBtn);
    }

    private void BuildChoiceOverlay(CanvasLayer hud)
    {
        _choiceOverlay = new ColorRect { Color = new Color(0.06f, 0.08f, 0.13f, 0.80f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_choiceOverlay);
        _choiceOverlay.GuiInput += ev =>
        {
            if (_chooseOneOpen && ev is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true })
                CancelChooseOne();
        };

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

        _chooseOneCancelBtn = MainMenu.MakePopActionBtn("取消", StudioMaterials.InkBlack, Colors.White, StudioMaterials.PopYellow, height: 54f, fontSize: 24);
        _chooseOneCancelBtn.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        _chooseOneCancelBtn.Visible = false;
        _chooseOneCancelBtn.Pressed += CancelChooseOne;
        center.AddChild(_chooseOneCancelBtn);
    }

    private void BuildEvolveOverlay(CanvasLayer hud)
    {
        _evolveOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.84f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_evolveOverlay);

        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -350f, OffsetRight = 350f, OffsetTop = -365f, OffsetBottom = 365f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.PopYellow, pad: 22));
        _evolveOverlay.AddChild(panel);

        var vbox = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        vbox.AddThemeConstantOverride("separation", 10);
        panel.AddChild(vbox);

        _evolveTitle = new Label { Text = "⚡ 进化", HorizontalAlignment = HorizontalAlignment.Center };
        _evolveTitle.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _evolveTitle.AddThemeFontSizeOverride("font_size", 32);
        _evolveTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        vbox.AddChild(_evolveTitle);

        _evolveCurrentLabel = new Label { Text = "点击下方按钮旋转转盘", HorizontalAlignment = HorizontalAlignment.Center };
        _evolveCurrentLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _evolveCurrentLabel.AddThemeFontSizeOverride("font_size", 26);
        _evolveCurrentLabel.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        vbox.AddChild(_evolveCurrentLabel);

        _evolveWheel = new EvolveWheelControl
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        vbox.AddChild(_evolveWheel);

        var btnRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        btnRow.AddThemeConstantOverride("separation", 16);
        vbox.AddChild(btnRow);

        _evolvePrimaryBtn = MainMenu.MakePopActionBtn("开始旋转！", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f, fontSize: 26);
        _evolvePrimaryBtn.CustomMinimumSize = new Vector2(250f, 58f);
        _evolvePrimaryBtn.Pressed += () =>
        {
            if (_evolveWheel.IsIdleReady)
            {
                _evolvePrimaryBtn.Disabled = true;
                _evolvePrimaryBtn.Text = "旋转中...";
                _evolveWheel.StartSpinToTarget();
            }
            else if (_evolveWheel.HasLanded)
            {
                ConfirmCurrentEvolveChoice(0);
            }
        };
        btnRow.AddChild(_evolvePrimaryBtn);

        _evolveRerollBtn = MainMenu.MakePopActionBtn("🎲 强运重转", StudioMaterials.PopGreen, StudioMaterials.InkBlack, StudioMaterials.PopYellow, height: 58f, fontSize: 26);
        _evolveRerollBtn.CustomMinimumSize = new Vector2(230f, 58f);
        _evolveRerollBtn.Visible = false;
        _evolveRerollBtn.Pressed += () =>
        {
            if (_evolveWheel.HasLanded)
                ConfirmCurrentEvolveChoice(1);
        };
        btnRow.AddChild(_evolveRerollBtn);

        _evolveWheel.SliceChanged += idx =>
        {
            if (idx < 0 || idx >= _evolveWheel.Labels.Count) return;
            _evolveCurrentLabel.Text = $"▶ {_evolveWheel.Labels[idx]} ◀";
        };

        _evolveWheel.SpinLanded += idx =>
        {
            string label = _evolveWheel.Labels[idx];
            _evolveCurrentLabel.Text = $"✦ 落格结果：【{label}】 ✦";
            _evolvePrimaryBtn.Disabled = false;
            _evolvePrimaryBtn.Text = $"确认：{label}";

            bool canReroll = _session.State.PendingChoice is { Kind: ChoiceKind.EvolveWheel } pc && pc.Seat == LocalSeat && pc.OptionCount >= 2;
            _evolveRerollBtn.Visible = canReroll;
            // 无强运重转分支时，展示结果片刻后自动确认（也可直接点击确认立即跳过）
            _evolveAutoConfirmTimer = canReroll ? -1f : 0.65f;
        };
    }

    private void ConfirmCurrentEvolveChoice(int optionIndex)
    {
        if (_activeEvolveChoice is not { } choice || !TrySubmitPendingChoice(choice, optionIndex)) return;
        SoundManager.Play(this, SfxId.UiClick);
        _evolveAutoConfirmTimer = -1f;
        _evolveOverlay.Visible = false;
        _activeEvolveChoice = null;
    }

    private void BuildMenuOverlay(CanvasLayer hud)
    {
        _menuOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.72f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_menuOverlay);

        var panel = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -410f, OffsetRight = 410f, OffsetTop = -390f, OffsetBottom = 390f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(Colors.White, StudioMaterials.InkBlack, pad: 24));
        _menuOverlay.AddChild(panel);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 10);
        panel.AddChild(vbox);

        var head = new Label { Text = "对局菜单 · 画面与系统设置", HorizontalAlignment = HorizontalAlignment.Center };
        head.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        head.AddThemeFontSizeOverride("font_size", 28);
        head.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        vbox.AddChild(head);

        var rowSettings = new HBoxContainer();
        rowSettings.AddThemeConstantOverride("separation", 10);
        vbox.AddChild(rowSettings);

        _qualityMenuBtn = MainMenu.MakePopActionBtn("画质：高", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 19);
        _qualityMenuBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _qualityMenuBtn.Pressed += () =>
        {
            GameApp.Save.Quality = (QualityTier)(((int)GameApp.Save.Quality + 1) % 3);
            ApplyBattleRenderSettingsLive();
        };
        rowSettings.AddChild(_qualityMenuBtn);

        _speedMenuBtn = MainMenu.MakePopActionBtn("动效：1x", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 19);
        _speedMenuBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _speedMenuBtn.Pressed += () =>
        {
            GameApp.Save.AnimSpeed = GameApp.Save.AnimSpeed < 1.2f ? 1.5f : GameApp.Save.AnimSpeed < 1.8f ? 2.0f : 1.0f;
            GameApp.PersistSave();
            SoundManager.Play(this, SfxId.UiClick);
            RefreshMenuSettingLabels();
        };
        rowSettings.AddChild(_speedMenuBtn);

        _sfxMenuBtn = MainMenu.MakePopActionBtn("音效：开", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 44f, fontSize: 19);
        _sfxMenuBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _sfxMenuBtn.Pressed += () =>
        {
            GameApp.Save.SfxMuted = !GameApp.Save.SfxMuted;
            GameApp.PersistSave();
            if (!GameApp.Save.SfxMuted) SoundManager.Play(this, SfxId.UiClick);
            RefreshMenuSettingLabels();
        };
        rowSettings.AddChild(_sfxMenuBtn);

        var rowRender = new HBoxContainer();
        rowRender.AddThemeConstantOverride("separation", 10);
        vbox.AddChild(rowRender);

        _msaaMenuBtn = MainMenu.MakePopActionBtn("抗锯齿：MSAA 4x", new Color("E0F2FE"), StudioMaterials.InkBlack, StudioMaterials.PopBlue, height: 44f, fontSize: 19);
        _msaaMenuBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _msaaMenuBtn.Pressed += () =>
        {
            GameApp.Save.Msaa = (MsaaLevel)(((int)GameApp.Save.Msaa + 1) % 3);
            ApplyBattleRenderSettingsLive();
        };
        rowRender.AddChild(_msaaMenuBtn);

        _anisoMenuBtn = MainMenu.MakePopActionBtn("各向异性：16x", new Color("E0F2FE"), StudioMaterials.InkBlack, StudioMaterials.PopBlue, height: 44f, fontSize: 19);
        _anisoMenuBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _anisoMenuBtn.Pressed += () =>
        {
            GameApp.Save.Anisotropy = (AnisotropyLevel)(((int)GameApp.Save.Anisotropy + 1) % 4);
            ApplyBattleRenderSettingsLive();
        };
        rowRender.AddChild(_anisoMenuBtn);

        _visualModeMenuBtn = MainMenu.MakePopActionBtn("卡牌材质：二次元保色（点击切换实时对比）", new Color("FEF9C3"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 20);
        _visualModeMenuBtn.Pressed += () =>
        {
            GameApp.Save.VisualMode = GameApp.Save.VisualMode == CardVisualMode.AnimeStudio
                ? CardVisualMode.LegacyPbr
                : CardVisualMode.AnimeStudio;
            ApplyBattleRenderSettingsLive();
        };
        vbox.AddChild(_visualModeMenuBtn);

        RefreshMenuSettingLabels();

        var graveMenuBtn = MainMenu.MakePopActionBtn("查看双方墓地", new Color("F3EEFF"), StudioMaterials.InkBlack, new Color("7C3AED"), height: 46f, fontSize: 21);
        graveMenuBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _menuOverlay.Visible = false;
            OpenGraveyardInspector(0);
        };
        vbox.AddChild(graveMenuBtn);

        _logScroll = new ScrollContainer { CustomMinimumSize = new Vector2(0f, 200f), SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        vbox.AddChild(_logScroll);
        _logListBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _logScroll.AddChild(_logListBox);

        _concedeBtn = MainMenu.MakePopActionBtn("投降", StudioMaterials.PopRed, Colors.White, StudioMaterials.InkBlack, height: 50f, fontSize: 23);
        _concedeBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            if (!_confirmConcede)
            {
                _confirmConcede = true;
                _concedeBtn.Text = "再次点击确认投降";
                return;
            }
            _menuOverlay.Visible = false;
            SubmitCommand(new ConcedeCmd(LocalSeat));
        };
        vbox.AddChild(_concedeBtn);

        _quitBtn = MainMenu.MakePopActionBtn("退出至主菜单", StudioMaterials.InkBlack, Colors.White, StudioMaterials.InkBlack, height: 50f, fontSize: 22);
        _quitBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            if (!_confirmQuit)
            {
                _confirmQuit = true;
                _quitBtn.Text = "再次点击确认退出";
                return;
            }
            GetTree().ChangeSceneToFile(_online == null ? "res://scenes/Main.tscn" : "res://scenes/Lobby.tscn");
        };
        vbox.AddChild(_quitBtn);

        var closeBtn = MainMenu.MakePopActionBtn("继续对局", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 50f, fontSize: 23);
        closeBtn.Pressed += () => { SoundManager.Play(this, SfxId.UiClick); _menuOverlay.Visible = false; };
        vbox.AddChild(closeBtn);
    }

    private void RefreshMenuSettingLabels()
    {
        if (_qualityMenuBtn == null) return;
        var s = GameApp.Save;
        string qName = s.Quality switch { QualityTier.High => "高", QualityTier.Medium => "中", _ => "低" };
        _qualityMenuBtn.Text = $"画质：{qName}";
        _speedMenuBtn.Text = $"动效：{s.AnimSpeed:0.#}x";
        _sfxMenuBtn.Text = s.SfxMuted ? "音效：关" : "音效：开";
        _msaaMenuBtn.Text = $"抗锯齿：{GameApp.FormatMsaaLabel(s.Msaa)}";
        _anisoMenuBtn.Text = $"各向异性：{GameApp.FormatAnisotropyLabel(s.Anisotropy)}";
        _visualModeMenuBtn.Text = $"卡牌材质：{GameApp.FormatVisualModeLabel(s.VisualMode)}（点此切换实时对比）";
    }

    private void ApplyBattleRenderSettingsLive()
    {
        GameApp.PersistSave();
        StudioMaterials.InvalidateRenderModeCaches();
        SoundManager.Play(this, SfxId.UiClick);
        ApplyQuality(GameApp.Save.Quality);
        RebuildAllVisuals();
        RefreshMenuSettingLabels();
    }

    private void BuildGameOverOverlay(CanvasLayer hud)
    {
        _gameOverOverlay = new ColorRect { Color = new Color(0.05f, 0.07f, 0.12f, 0.82f), AnchorRight = 1f, AnchorBottom = 1f, Visible = false };
        hud.AddChild(_gameOverOverlay);

        var box = new PanelContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.5f, AnchorBottom = 0.5f,
            OffsetLeft = -280f, OffsetRight = 280f, OffsetTop = -210f, OffsetBottom = 210f,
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

        _gameOverPrimaryBtn = MainMenu.MakePopActionBtn("再来一局", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 60f, fontSize: 26);
        _gameOverPrimaryBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            if (_isRogueBattle)
            {
                GameApp.CompleteRogueBattle(_session.Engine, _session.State);
                GetTree().ChangeSceneToFile("res://scenes/Rogue.tscn");
            }
            else if (_online != null)
            {
                GetTree().ChangeSceneToFile("res://scenes/Lobby.tscn");
            }
            else
            {
                StartNewMatch();
            }
        };
        vbox.AddChild(_gameOverPrimaryBtn);

        _gameOverHomeBtn = MainMenu.MakePopActionBtn("返回主菜单", Colors.White, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 54f, fontSize: 24);
        _gameOverHomeBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            if (_isRogueBattle)
                GameApp.CompleteRogueBattle(_session.Engine, _session.State);
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        };
        vbox.AddChild(_gameOverHomeBtn);
        BuildReplaySaveAction(vbox);
    }

    // ======================== 状态渲染与无闪烁节点替换 ========================

    /// <summary>立即将旧子节点移出场景树再释放，彻底杜绝 QueueFree 延迟一帧引起的新旧模型重叠闪烁！</summary>
    private static void ClearChildrenImmediate(Node? parent)
    {
        if (parent == null) return;
        for (int i = parent.GetChildCount() - 1; i >= 0; i--)
        {
            var c = parent.GetChild(i);
            parent.RemoveChild(c);
            c.QueueFree();
        }
    }

    private void RebuildAllVisuals()
    {
        if (_onlineEndMessage != null) return;
        ClearChildrenImmediate(_boardActors);
        _entityNodes.Clear();
        _windSwirlNodes.Clear();
        _equipmentHostMap.Clear();
        _hostEquipmentMap.Clear();
        _endTurnGlowNode = null;

        var st = _session.State;
        var eng = _session.Engine;
        bool refract = GameApp.Save.Quality == QualityTier.High;
        var p0 = st.Players[LocalSeat];
        var p1 = st.Players[OpponentSeat];
        bool isMyActiveMain = _replay == null && st.Phase == GamePhase.Main
            && st.PendingChoice == null && st.CurrentTeam == LocalTeam && !p0.TurnEnded;
        var myLegalCmds = isMyActiveMain ? eng.GetLegalCommands(st, LocalSeat) : new List<GameCommand>();

        var highlightedTargets = ComputeHighlightedTargetIds();

        var h0Base = _db.GetHero(p0.HeroId);
        var h0Def = new HeroDef
        {
            Id = h0Base.Id,
            Name = h0Base.Name,
            Health = h0Base.Health,
            Art = h0Base.Art,
            HeroPower = eng.GetHeroPower(p0),
        };
        var h0Ent = st.GetEntity(p0.HeroEntityId);
        bool heroCanAtk = isMyActiveMain && myLegalCmds.Any(c => c is AttackCmd a && a.AttackerId == h0Ent.Id);
        string fallbackArt0 = GetHeroFallbackArt(h0Def.Id);
        var hero0Node = AcrylicActors.CreateHeroStandee(h0Def, StudioMaterials.TeamACyan, refract,
            armor: h0Ent.Armor, fallbackArtPath: fallbackArt0, entityId: h0Ent.Id,
            currentHp: eng.GetHealth(st, h0Ent), isHighlightedTarget: highlightedTargets.Contains(h0Ent.Id),
            canAct: heroCanAtk);
        hero0Node.Position = PlayerHeroPos;
        hero0Node.Scale = Vector3.One * 0.85f;
        RegisterEntityNode(h0Ent.Id, hero0Node);

        bool hp0Usable = !h0Def.HeroPower.Passive && isMyActiveMain && !p0.HeroPowerUsedThisTurn && p0.Mana >= h0Def.HeroPower.Cost
            && myLegalCmds.Any(c => c is HeroPowerCmd);
        bool hp0Used = h0Def.HeroPower.Passive ? p0.PassiveUsedThisTurn : p0.HeroPowerUsedThisTurn;
        var hp0Node = AcrylicActors.CreateHeroPowerToken(h0Def, 0, hp0Usable, hp0Used);
        hp0Node.Position = PlayerHeroPowerPos;
        _boardActors.AddChild(hp0Node);

        var p0ManaNode = AcrylicActors.CreateManaCrystalActor3D(p0.Mana, p0.MaxMana, p0.OverloadLocked, isEnemy: false);
        p0ManaNode.Position = PlayerManaPos;
        _boardActors.AddChild(p0ManaNode);

        var h1Base = _db.GetHero(p1.HeroId);
        var h1Power = eng.GetHeroPower(p1);
        var h1Def = new HeroDef
        {
            Id = h1Base.Id,
            Name = p1.DisplayNameOverride ?? h1Base.Name,
            Health = h1Base.Health,
            Art = !string.IsNullOrEmpty(p1.HeroArtOverride) ? p1.HeroArtOverride : h1Base.Art,
            HeroPower = h1Power,
        };
        var h1Ent = st.GetEntity(p1.HeroEntityId);
        string fallbackArt1 = GetHeroFallbackArt(h1Base.Id);
        var hero1Node = AcrylicActors.CreateHeroStandee(h1Def, StudioMaterials.TeamBMagenta, refract,
            armor: h1Ent.Armor, fallbackArtPath: fallbackArt1, entityId: h1Ent.Id,
            currentHp: eng.GetHealth(st, h1Ent), isHighlightedTarget: highlightedTargets.Contains(h1Ent.Id));
        hero1Node.Position = EnemyHeroPos;
        hero1Node.Scale = Vector3.One * 0.85f;
        RegisterEntityNode(h1Ent.Id, hero1Node);

        bool hp1Used = h1Power.Passive ? p1.PassiveUsedThisTurn : p1.HeroPowerUsedThisTurn;
        var hp1Node = AcrylicActors.CreateHeroPowerToken(h1Def, 1, false, hp1Used);
        hp1Node.Position = EnemyHeroPowerPos;
        _boardActors.AddChild(hp1Node);

        var p1ManaNode = AcrylicActors.CreateManaCrystalActor3D(p1.Mana, p1.MaxMana, p1.OverloadLocked, isEnemy: true);
        p1ManaNode.Position = EnemyManaPos;
        _boardActors.AddChild(p1ManaNode);

        // 右侧中线 3D 立体结束回合按键（无牌可出/技能不可用/无未攻击随从/无融合或交易时切换为墨绿色 + 呼吸绿光环）
        bool hasExecutableAction = myLegalCmds.Any(c =>
            c is PlayCardCmd or HeroPowerCmd or AttackCmd or FusionSummonCmd or TradeCmd);
        EndTurnVisualState endTurnState = !isMyActiveMain
            ? EndTurnVisualState.EnemyTurn
            : hasExecutableAction
                ? EndTurnVisualState.PlayerHasActions
                : EndTurnVisualState.PlayerNoActions;
        if (_replay == null)
        {
            var endTurn3D = AcrylicActors.CreateEndTurnButton3D(endTurnState);
            endTurn3D.Position = EndTurnButtonPos;
            _boardActors.AddChild(endTurn3D);
            _endTurnGlowNode = endTurn3D.GetNodeOrNull<Node3D>("EndTurnGreenGlow");
        }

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
                    isHighlightedTarget: highlightedTargets.Contains(mEnt.Id),
                    isStealth: eng.HasKeyword(st, mEnt, KeywordFlags.Stealth),
                    isSpellproof: eng.HasKeyword(st, mEnt, KeywordFlags.Spellproof),
                    isDeathtouch: eng.HasKeyword(st, mEnt, KeywordFlags.Deathtouch),
                    isLifesteal: eng.HasKeyword(st, mEnt, KeywordFlags.Lifesteal),
                    multiStrike: eng.GetMaxAttacks(st, mEnt));
                node.Position = new Vector3(SlotX(slot), 0.025f, EnemyMinionZ);
                RegisterEntityNode(mEnt.Id, node);
            }

            int m0Id = p0.MinionSlots[slot];
            if (m0Id != 0)
            {
                var mEnt = st.GetEntity(m0Id);
                var mDef = eng.GetCardDef(mEnt.CardId);
                bool canAtk = isMyActiveMain && eng.GetLegalCommands(st, LocalSeat).Any(c => c is AttackCmd a && a.AttackerId == mEnt.Id);
                bool rushReady = canAtk && mEnt.SummonedThisTurn
                    && eng.HasKeyword(st, mEnt, KeywordFlags.Rush)
                    && !eng.HasKeyword(st, mEnt, KeywordFlags.Charge);
                var node = AcrylicActors.CreateMinionStandee(mDef, StudioMaterials.TeamACyan, refract,
                    overrideAtk: eng.GetAttack(st, mEnt), overrideHp: eng.GetHealth(st, mEnt),
                    forceDivineShield: eng.HasKeyword(st, mEnt, KeywordFlags.DivineShield),
                    entityId: mEnt.Id,
                    hasTauntOverride: eng.HasKeyword(st, mEnt, KeywordFlags.Taunt),
                    isFrozen: mEnt.IsFrozen,
                    isDormant: mEnt.IsDormant,
                    canAct: canAtk && !rushReady,
                    canActRush: rushReady,
                    isHighlightedTarget: highlightedTargets.Contains(mEnt.Id),
                    isStealth: eng.HasKeyword(st, mEnt, KeywordFlags.Stealth),
                    isSpellproof: eng.HasKeyword(st, mEnt, KeywordFlags.Spellproof),
                    isDeathtouch: eng.HasKeyword(st, mEnt, KeywordFlags.Deathtouch),
                    isLifesteal: eng.HasKeyword(st, mEnt, KeywordFlags.Lifesteal),
                    multiStrike: eng.GetMaxAttacks(st, mEnt));
                node.Position = new Vector3(SlotX(slot), 0.025f, PlayerMinionZ);
                RegisterEntityNode(mEnt.Id, node);
            }
        }

        bool seeEnemyHidden = eng.CanSeeEnemyHiddenZones(st, LocalSeat);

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
                    if (seeEnemyHidden)
                    {
                        // 神器「千年眼」：敌方盖伏陷阱对我方正面明示，并带黄金眼框便于辨识与检视
                        node = AcrylicActors.CreateTrapTile(sDef, StudioMaterials.PopYellow, showOwnerArt: true, entityId: sEnt.Id, isHighlightedTarget: highlightedTargets.Contains(sEnt.Id));
                    }
                    else
                    {
                        var hiddenCard = new CardDef { Id = "HIDDEN", Name = "敌方陷阱", Type = CardType.Spell, SpellKind = SpellKind.Trap, Text = "满足触发条件时自动翻开生效。" };
                        node = AcrylicActors.CreateTrapTile(hiddenCard, StudioMaterials.TeamBMagenta, showOwnerArt: false, entityId: sEnt.Id, isHighlightedTarget: highlightedTargets.Contains(sEnt.Id));
                    }
                }
                else
                {
                    node = AcrylicActors.CreateAmuletStandee(sDef, StudioMaterials.TeamBMagenta, refract, sEnt.Durability, entityId: sEnt.Id, isHighlightedTarget: highlightedTargets.Contains(sEnt.Id));
                }
                node.Position = new Vector3(SlotX(slot), 0.025f, EnemySpellZ);
                RegisterEntityNode(sEnt.Id, node);
            }

            int s0Id = p0.SpellSlots[slot];
            if (s0Id != 0)
            {
                var sEnt = st.GetEntity(s0Id);
                var sDef = eng.GetCardDef(sEnt.CardId);
                var node = sDef.SpellKind == SpellKind.Trap
                    ? AcrylicActors.CreateTrapTile(sDef, StudioMaterials.TeamACyan, showOwnerArt: true, entityId: sEnt.Id, isHighlightedTarget: highlightedTargets.Contains(sEnt.Id))
                    : AcrylicActors.CreateAmuletStandee(sDef, StudioMaterials.TeamACyan, refract, sEnt.Durability, entityId: sEnt.Id, isHighlightedTarget: highlightedTargets.Contains(sEnt.Id));
                node.Position = new Vector3(SlotX(slot), 0.025f, PlayerSpellZ);
                RegisterEntityNode(sEnt.Id, node);
            }
        }

        // 所有装备牌（无论装备给英雄还是随从）统一陈列在对应阵营的后援区槽位，悬停时亮起目标连线
        SpawnBackrowEquipmentTokens(st, eng, seat: OpponentSeat, StudioMaterials.TeamBMagenta, highlightedTargets);
        SpawnBackrowEquipmentTokens(st, eng, seat: LocalSeat, StudioMaterials.TeamACyan, highlightedTargets);
        SpawnSupportRow(st, eng, seat: OpponentSeat, StudioMaterials.TeamBMagenta, highlightedTargets);
        SpawnSupportRow(st, eng, seat: LocalSeat, StudioMaterials.TeamACyan, highlightedTargets);

        // 右侧双牌库（常驻显示直观余牌数徽章）+ 双可点击墓地托盘（外部不显示文字角标）
        var d1 = AcrylicActors.CreateCardStack(p1.Deck.Count, seat: 1, attachPickArea: true);
        d1.Position = EnemyDeckPos;
        _boardActors.AddChild(d1);

        var d0 = AcrylicActors.CreateCardStack(p0.Deck.Count, seat: 0, attachPickArea: false);
        d0.Position = PlayerDeckPos;
        _boardActors.AddChild(d0);

        if (p0.ExtraDeck.Count > 0)
        {
            var extra = AcrylicActors.CreateCardStack(p0.ExtraDeck.Count, seat: 0);
            extra.Position = PlayerExtraDeckPos;
            extra.Scale = Vector3.One * 0.86f;
            // 有可融合召唤的额外卡组随从时，额外卡组亮起弱黄光圈
            if (myLegalCmds.OfType<FusionSummonCmd>().Any())
                AcrylicActors.AddReadyGlowRing(extra, StudioMaterials.PopYellow, radius: 1.0f, y: 0.03f);
            AcrylicActors.AttachSlotPickArea(extra, PickTargetKind.ExtraDeckZone, 0, new Vector3(1.65f, 1f, 1.65f));
            extra.GetChildren().OfType<CardPickArea3D>().First().Card = new CardDef
            {
                Id = "EXTRA_0", Name = "额外卡组", Type = CardType.Spell,
            };
            _boardActors.AddChild(extra);
        }
        if (p1.ExtraDeck.Count > 0)
        {
            var extra = AcrylicActors.CreateCardStack(p1.ExtraDeck.Count, seat: 1);
            extra.Position = EnemyExtraDeckPos;
            extra.Scale = Vector3.One * 0.86f;
            _boardActors.AddChild(extra);
        }

        if (_tradePickArea != null)
        {
            _tradePickArea.Card = new CardDef
            {
                Id = "DECK_0",
                Name = $"我方牌库（剩余 {p0.Deck.Count} 张）",
                Type = CardType.Spell,
                Text = p0.Deck.Count > 0 ? "每回合开始抽一张牌。" : "牌库已空！每次抽牌将受到递增的疲劳伤害。",
            };
        }

        string? topArt1 = p1.Graveyard.Count > 0 ? eng.GetCardDef(st.GetEntity(p1.Graveyard[^1]).CardId).Art : null;
        var grave1 = AcrylicActors.CreateGraveyardActor(1, p1.Graveyard.Count, topArt1);
        grave1.Position = EnemyGravePos;
        _boardActors.AddChild(grave1);

        string? topArt0 = p0.Graveyard.Count > 0 ? eng.GetCardDef(st.GetEntity(p0.Graveyard[^1]).CardId).Art : null;
        var grave0 = AcrylicActors.CreateGraveyardActor(0, p0.Graveyard.Count, topArt0);
        grave0.Position = PlayerGravePos;
        _boardActors.AddChild(grave0);

        int oppHand = p1.Hand.Count;
        if (oppHand > 0)
        {
            if (seeEnemyHidden)
            {
                // 神器「千年眼」：敌方手牌陈列在左上方（避开居中敌方英雄），支持悬停/长按检视！
                const float oppCenterX = -4.15f;
                float span = Math.Min(4.3f, (oppHand - 1) * 0.90f);
                for (int i = 0; i < oppHand; i++)
                {
                    int eid = p1.Hand[i];
                    var cEnt = st.GetEntity(eid);
                    var cDef = eng.GetCardDef(cEnt.CardId);
                    float x = oppCenterX + (oppHand == 1 ? 0f : -span * 0.5f + span * i / (oppHand - 1));
                    var slab = AcrylicActors.CreateHandSlab(cDef, false,
                        entityId: eid,
                        overrideCost: eng.GetCost(st, cEnt),
                        overrideAtk: cDef.IsEquipment ? cDef.Attack : (cDef.Type == CardType.Minion ? eng.GetAttack(st, cEnt) : null),
                        overrideHp: cDef.IsEquipment ? cDef.Durability : (cDef.Type == CardType.Minion ? eng.GetHealth(st, cEnt) : null),
                        isPlayable: false,
                        isSelected: false,
                        isEchoCopy: cEnt.IsEchoCopy);
                    slab.Scale = Vector3.One * 0.54f;
                    slab.Position = new Vector3(x, 0.36f + i * 0.014f, -4.70f);
                    slab.RotationDegrees = new Vector3(-46f, 0f, 0f);
                    RegisterEntityNode(eid, slab);
                }
            }
            else
            {
                // 敌方手牌整齐置于左上方，为居中敌方英雄留出完整对称空间
                var backMesh = AcrylicSlabMesh.Create(0.72f, 0.72f, 0.045f, cornerRadius: 0.06f, bevel: 0.01f);
                var backMat = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow);
                const float oppCenterX = -3.95f;
                float span = Math.Min(4.0f, (oppHand - 1) * 0.72f);
                for (int i = 0; i < oppHand; i++)
                {
                    float x = oppCenterX + (oppHand == 1 ? 0f : -span * 0.5f + span * i / (oppHand - 1));
                    var m = new MeshInstance3D
                    {
                        Mesh = backMesh,
                        Position = new Vector3(x, 0.25f + i * 0.008f, -4.75f),
                        RotationDegrees = new Vector3(-35f, 0f, 0f),
                        MaterialOverride = backMat,
                    };
                    _boardActors.AddChild(m);
                }
            }
        }

        int handCount = p0.Hand.Count;
        if (handCount > 0 && (_replay != null || st.Phase != GamePhase.Mulligan))
        {
            float totalSpan = Math.Min(11.4f, (handCount - 1) * 1.48f);
            for (int i = 0; i < handCount; i++)
            {
                int cid = p0.Hand[i];
                var cEnt = st.GetEntity(cid);
                var cDef = eng.GetCardDef(cEnt.CardId);
                bool playable = myLegalCmds.Any(c => (c is PlayCardCmd pc && pc.EntityId == cid) || (c is TradeCmd tc && tc.EntityId == cid));
                bool selected = cid == _selectedHandCardId;

                var slab = AcrylicActors.CreateHandSlab(cDef, refract,
                    entityId: cid,
                    overrideCost: eng.GetCost(st, cEnt),
                    overrideAtk: cDef.IsEquipment ? cDef.Attack : (cDef.Type == CardType.Minion ? eng.GetAttack(st, cEnt) : null),
                    overrideHp: cDef.IsEquipment ? cDef.Durability : (cDef.Type == CardType.Minion ? eng.GetHealth(st, cEnt) : null),
                    isPlayable: playable,
                    isSelected: selected,
                    isEchoCopy: cEnt.IsEchoCopy,
                    forceTaunt: eng.HasKeyword(st, cEnt, KeywordFlags.Taunt));

                float t = handCount == 1 ? 0f : (float)i / (handCount - 1) - 0.5f;
                float x = handCount == 1 ? 0f : t * totalSpan;
                float archZ = Math.Abs(t) * 0.18f;
                slab.Scale = Vector3.One * (selected ? 0.92f : 0.83f);
                // 前景手牌稳稳收在屏幕下缘内侧，与居中英雄/技能/3D 法力水晶留出清晰视野
                slab.Position = new Vector3(x, selected ? 1.06f : 0.64f + i * 0.022f, (selected ? 5.82f : 6.14f) + archZ);
                slab.RotationDegrees = new Vector3(-52f, -t * 6f, -t * 4f);
                RegisterEntityNode(cid, slab);
            }
        }

        UpdateSlotHighlights();
        RefreshHudStatus();
        SyncPopupsWithState();
        if (_forcedEquipLinkEntityId > 0)
            UpdateEquipmentHoverLink(_forcedEquipLinkEntityId);
    }

    private string GetHeroFallbackArt(string heroId)
    {
        if (_replay != null) return ReplayDocument.HeroFallbackArtworkPath(heroId);
        string sigName = heroId switch
        {
            "H-KAIBA" => "青眼白龙",
            "H-YUGI" => "黑魔术师",
            "H-JOEY" => "真红眼黑龙",
            "H-ANZU" => "圣精灵",
            "H-KYARU" => "黑魔术师",
            _ => "青眼白龙",
        };
        return _db.FindByName(sigName)?.Art ?? _db.All[0].Art;
    }

    private void RegisterEntityNode(int entityId, Node3D node)
    {
        _boardActors.AddChild(node);
        _entityNodes[entityId] = node;
        _lastKnownEntityPos[entityId] = node.Position;
        if (node.GetNodeOrNull<Node3D>("WindSwirlGroup") is { } windGroup)
            _windSwirlNodes.Add(windGroup);
    }

    /// <summary>协同后援在各阵营随从排的镜头一侧独立展示，避免被随从遮挡。</summary>
    private void SpawnSupportRow(GameState st, GameEngine eng, int seat, Color teamColor, HashSet<int> highlighted)
    {
        var supports = new List<Entity>();
        foreach (int hostId in st.Players[seat].MinionSlots)
        {
            if (hostId == 0) continue;
            supports.AddRange(eng.GetSupports(st, st.GetEntity(hostId)));
        }

        bool useEnemyGaps = seat == OpponentSeat && supports.Count <= 4;
        float step = useEnemyGaps ? SlotSpacingX : Math.Min(1.35f, 8.8f / Math.Max(1, supports.Count));
        float scale = Math.Min(1.20f, step / 0.86f);
        float z = seat == LocalSeat ? PlayerSupportZ : EnemySupportZ;
        // 敌方后援与两边随从排错列，避免被我方前景随从挡住。
        float offsetX = useEnemyGaps && supports.Count % 2 != 0 ? SlotSpacingX * 0.5f : 0f;
        for (int i = 0; i < supports.Count; i++)
        {
            var support = supports[i];
            var def = eng.GetCardDef(support.CardId);
            var node = AcrylicActors.CreateSupportToken(def, teamColor, entityId: support.Id,
                isHighlightedTarget: support.Id == _selectedSupportId || highlighted.Contains(support.Id));
            node.Scale = Vector3.One * scale;
            node.Position = new Vector3(offsetX + (i - (supports.Count - 1) * 0.5f) * step, 0.025f, z);
            RegisterEntityNode(support.Id, node);
        }
    }

    /// <summary>将指定阵营全部生效中的装备牌（含英雄武器与随从装备）放置在后援区空槽，并登记与装备目标的双向映射。</summary>
    private void SpawnBackrowEquipmentTokens(GameState st, GameEngine eng, int seat, Color teamColor, HashSet<int> highlighted)
    {
        var p = st.Players[seat];
        float backrowZ = seat == OpponentSeat ? EnemySpellZ : PlayerSpellZ;
        var usedSlots = new bool[5];
        for (int s = 0; s < 5; s++)
            if (p.SpellSlots[s] != 0) usedSlots[s] = true;

        var items = new List<(Entity Equipment, Entity Host, int PreferredSlot)>();
        var hero = st.GetEntity(p.HeroEntityId);
        if (hero.EquipmentId > 0)
        {
            var eq = st.TryGetEntity(hero.EquipmentId);
            if (eq is { Zone: Zone.Attached, AttachmentKind: AttachmentKind.Equipment })
                items.Add((eq, hero, 0)); // 英雄装备优先贴近左侧英雄的 0 号后援槽
        }
        for (int s = 0; s < p.MinionSlots.Length; s++)
        {
            int mid = p.MinionSlots[s];
            if (mid == 0) continue;
            var m = st.GetEntity(mid);
            if (m.EquipmentId <= 0) continue;
            var eq = st.TryGetEntity(m.EquipmentId);
            if (eq is { Zone: Zone.Attached, AttachmentKind: AttachmentKind.Equipment })
                items.Add((eq, m, s)); // 随从装备优先放在该随从正后方的同列后援槽
        }

        int overflowIdx = 0;
        foreach (var (eq, host, prefSlot) in items)
        {
            int chosenSlot = -1;
            if (prefSlot >= 0 && prefSlot < 5 && !usedSlots[prefSlot])
            {
                chosenSlot = prefSlot;
            }
            else
            {
                // 按距离优先槽位由近到远挑一个空后援槽
                int bestDist = int.MaxValue;
                for (int s = 0; s < 5; s++)
                {
                    if (usedSlots[s]) continue;
                    int dist = Math.Abs(s - Math.Clamp(prefSlot, 0, 4));
                    if (dist < bestDist) { bestDist = dist; chosenSlot = s; }
                }
            }

            Vector3 pos;
            if (chosenSlot >= 0)
            {
                usedSlots[chosenSlot] = true;
                pos = new Vector3(SlotX(chosenSlot), 0.025f, backrowZ);
            }
            else
            {
                // 极端情况（如后援 5 槽全被陷阱占满或「超载」6 装备）整齐顺延在后援排外沿
                int side = (overflowIdx % 2 == 0) ? -1 : 1;
                int step = overflowIdx / 2 + 1;
                overflowIdx++;
                float x = side < 0 ? SlotX(0) - step * 1.32f : SlotX(4) + step * 1.32f;
                pos = new Vector3(x, 0.025f, backrowZ + (seat == OpponentSeat ? -0.18f : +0.18f));
            }

            var def = eng.GetCardDef(eq.CardId);
            var node = AcrylicActors.CreateEquipmentToken(def, teamColor, eq.BaseAtk, eq.Durability,
                entityId: eq.Id, isHighlightedTarget: highlighted.Contains(eq.Id));
            node.Position = pos;
            RegisterEntityNode(eq.Id, node);
            _equipmentHostMap[eq.Id] = host.Id;
            _hostEquipmentMap[host.Id] = eq.Id;
        }
    }

    private HashSet<int> ComputeHighlightedTargetIds()
    {
        var set = new HashSet<int>();
        var st = _session.State;
        var eng = _session.Engine;
        if (_replay != null || st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != LocalTeam) return set;

        if (_selectedAttackerId > 0)
        {
            foreach (var c in eng.GetLegalCommands(st, LocalSeat))
            {
                if (c is AttackCmd a && a.AttackerId == _selectedAttackerId) set.Add(a.TargetId);
                else if (c is AttachSupportCmd at && at.SupporterId == _selectedAttackerId) set.Add(at.HostId);
            }
        }
        else if (_selectedHeroPower)
        {
            foreach (var c in eng.GetLegalCommands(st, LocalSeat))
                if (c is HeroPowerCmd hp && hp.TargetId > 0) set.Add(hp.TargetId);
        }
        else if (_selectedHandCardId > 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent != null)
            {
                var def = eng.GetCardDef(ent.CardId);
                if (def.Type == CardType.Spell && (def.SpellKind == SpellKind.Normal || def.IsEquipment))
                {
                    foreach (var c in eng.GetLegalCommands(st, LocalSeat))
                        if (c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.TargetId > 0) set.Add(pc.TargetId);
                }
                else if (def.Type == CardType.Minion && _pendingMinionSlot >= 0)
                {
                    bool burst = def.Burst is { } b && st.Players[LocalSeat].Mana >= b && _useBurstToggle;
                    foreach (var c in eng.GetLegalCommands(st, LocalSeat))
                        if (c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.SlotIndex == _pendingMinionSlot
                            && pc.ChooseIndex == _pendingChooseIndex && pc.UseBurst == burst && pc.TargetId > 0)
                            set.Add(pc.TargetId);
                }
            }
        }
        return set;
    }

    private void UpdateSlotHighlights()
    {
        Array.Clear(_minionSlotActive);
        Array.Clear(_spellSlotActive);
        _spellCastZoneActive = false;
        _tradeActive = false;

        if (_session == null || _replay != null) return;
        var st = _session.State;
        if (_selectedSupportId > 0)
        {
            for (int i = 0; i < _minionSlotActive.Length; i++)
                _minionSlotActive[i] = _session.Engine.Validate(st, new DetachSupportCmd(LocalSeat, _selectedSupportId, i)) == null;
            return;
        }
        if (_selectedHandCardId <= 0 || _pendingMinionSlot >= 0 || st.Phase != GamePhase.Main)
            return;

        var ent = st.TryGetEntity(_selectedHandCardId);
        if (ent == null) return;

        var def = _session.Engine.GetCardDef(ent.CardId);
        var legal = _session.Engine.GetLegalCommands(st, LocalSeat);

        if (def.Type == CardType.Minion)
        {
            for (int i = 0; i < 5; i++)
                _minionSlotActive[i] = legal.Any(c => c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.SlotIndex == i);
        }
        else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
        {
            for (int i = 0; i < 5; i++)
                _spellSlotActive[i] = legal.Any(c => c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.SlotIndex == i);
        }
        else if (def.SpellKind == SpellKind.Normal)
        {
            _spellCastZoneActive = legal.Any(c => c is PlayCardCmd pc && pc.EntityId == _selectedHandCardId && pc.TargetId == 0);
        }

        _tradeActive = legal.Any(c => c is TradeCmd tc && tc.EntityId == _selectedHandCardId);
    }

    private void RefreshHudStatus()
    {
        var st = _session.State;
        var p0 = st.Players[LocalSeat];

        bool showBurst = false;
        if (_selectedHandCardId > 0 && _pendingMinionSlot < 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent != null && _session.Engine.GetCardDef(ent.CardId).Burst is { } b && p0.Mana >= b)
            {
                showBurst = true;
                _burstToggleBtn.Text = _useBurstToggle ? $"⚡ 爆裂{b}：开" : $"⚡ 爆裂{b}：关";
            }
        }
        _burstToggleBtn.Visible = showBurst;
        RefreshRelicBarHud(p0);
    }

    private void RefreshRelicBarHud(PlayerState p0)
    {
        if (_relicBarPanel == null) return;
        if (p0.RelicIds.Count == 0)
        {
            _relicBarPanel.Visible = false;
            return;
        }
        _relicBarPanel.Visible = true;
        ClearChildrenImmediate(_relicBarRow);
        _relicChipNodes.Clear();

        foreach (var rid in p0.RelicIds)
        {
            var rel = FindBattleRelic(rid);
            if (rel == null) continue;
            var chip = new Button
            {
                Text = rel.Name,
                FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0f, 34f),
                ExpandIcon = true,
            };
            var chipIcon = AcrylicActors.LoadCardArt(rel.Icon);
            if (chipIcon != null)
            {
                chip.Icon = chipIcon;
                chip.AddThemeConstantOverride("icon_max_width", 20);
            }
            else
            {
                chip.Text = $"✦ {rel.Name}";
            }
            chip.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
            chip.AddThemeFontSizeOverride("font_size", 15);
            chip.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
            var stNorm = new StyleBoxFlat
            {
                BgColor = new Color("1D1A38"),
                BorderColor = StudioMaterials.PopYellow,
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                CornerRadiusTopLeft = 9, CornerRadiusTopRight = 9, CornerRadiusBottomLeft = 9, CornerRadiusBottomRight = 9,
                ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 3, ContentMarginBottom = 3,
            };
            chip.AddThemeStyleboxOverride("normal", stNorm);
            chip.AddThemeStyleboxOverride("hover", stNorm);
            chip.AddThemeStyleboxOverride("pressed", stNorm);

            RelicDef captured = rel;
            string capId = rid;
            chip.MouseEntered += () =>
            {
                _hoveredRelicId = capId;
                UpdateRelicTooltipVisual();
            };
            chip.MouseExited += () =>
            {
                if (_hoveredRelicId == capId) _hoveredRelicId = null;
                UpdateRelicTooltipVisual();
            };
            chip.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _pinnedRelicId = _pinnedRelicId == capId ? null : capId;
                UpdateRelicTooltipVisual();
            };
            chip.GuiInput += (ev) =>
            {
                if (ev is InputEventScreenTouch st && st.Pressed)
                {
                    _hoveredRelicId = capId;
                    UpdateRelicTooltipVisual();
                }
            };
            _relicBarRow.AddChild(chip);
            _relicChipNodes[rid] = chip;
        }
        UpdateRelicTooltipVisual();
    }

    private void UpdateRelicTooltipVisual()
    {
        if (_relicTooltipPanel == null) return;
        string? activeId = _hoveredRelicId ?? _pinnedRelicId;
        if (string.IsNullOrEmpty(activeId))
        {
            _relicTooltipPanel.Visible = false;
            return;
        }
        var rel = FindBattleRelic(activeId);
        if (rel == null)
        {
            _relicTooltipPanel.Visible = false;
            return;
        }

        _relicTooltipTitle.Text = $"✦ {rel.Name}";
        _relicTooltipBody.Text = rel.Description;
        _relicTooltipPanel.Visible = true;
        _relicTooltipPanel.ResetSize();

        var vpSize = GetViewport().GetVisibleRect().Size;
        float panelW = Math.Max(320f, _relicTooltipPanel.Size.X);
        float centerX = vpSize.X * 0.5f;
        if (_relicChipNodes.TryGetValue(activeId, out var chip) && IsInstanceValid(chip))
            centerX = chip.GlobalPosition.X + chip.Size.X * 0.5f;
        float px = Mathf.Clamp(centerX - panelW * 0.5f, 20f, Math.Max(20f, vpSize.X - panelW - 20f));
        _relicTooltipPanel.Position = new Vector2(px, _replay == null ? 64f : 150f);
    }

    private void SyncPopupsWithState()
    {
        if (_replay != null) return;
        var st = _session.State;
        if (st.Phase != GamePhase.Main || st.PendingChoice != null) _fusionOverlay.Visible = false;
        if (st.PendingChoice?.Seat == LocalSeat)
        {
            _menuOverlay.Visible = false;
            _graveyardOverlay.Visible = false;
        }
        if (_chooseOneOpen && (st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != LocalTeam
            || st.Players[LocalSeat].TurnEnded || !st.Players[LocalSeat].Hand.Contains(_selectedHandCardId)))
        {
            ClearSelection();
        }

        if (st.Phase == GamePhase.Mulligan && st.PendingChoice == null
            && !st.Players[LocalSeat].MulliganDone && !_turnOrderOverlay.Visible)
        {
            _mulliganTitle.Text = st.FirstTeam == LocalTeam ? "起手换牌 · 我方先手" : "起手换牌 · 我方后手";
            _mulliganOverlay.Visible = true;
            ClearChildrenImmediate(_mulliganCardsRow);
            foreach (int cid in st.Players[LocalSeat].Hand)
            {
                var cEnt = st.GetEntity(cid);
                var def = _session.Engine.GetCardDef(cEnt.CardId);
                bool tossed = _mulliganTossed.Contains(cid);
                int? atk = def.Type == CardType.Minion ? _session.Engine.GetAttack(st, cEnt) : null;
                int? hp = def.Type == CardType.Minion ? _session.Engine.GetHealth(st, cEnt) : null;
                var btn = CreatePopupCardButton(def, tossed ? "↻ 换掉" : null, _session.Engine.GetCost(st, cEnt), atk, hp);
                _inspectOverlay.BindCardControl(btn, () => def, onShortClick: () =>
                {
                    SoundManager.Play(this, SfxId.CardSelect);
                    if (!_mulliganTossed.Remove(cid)) _mulliganTossed.Add(cid);
                    SyncPopupsWithState();
                });
                _mulliganCardsRow.AddChild(btn);
            }
        }
        else
        {
            _mulliganOverlay.Visible = false;
        }

        if (st.PendingChoice is { Kind: ChoiceKind.EvolveWheel } evoPc && evoPc.Seat == LocalSeat)
        {
            _choiceOverlay.Visible = false;
            int targetId = evoPc.TargetEntityId != 0 ? evoPc.TargetEntityId : evoPc.SourceEntityId;
            if (!_evolveOverlay.Visible || !ReferenceEquals(_activeEvolveChoice, evoPc))
            {
                _activeEvolveChoice = evoPc;
                _evolveAutoConfirmTimer = -1f;
                var targetEnt = st.TryGetEntity(targetId);
                string mName = targetEnt != null ? _session.Engine.GetCardDef(targetEnt.CardId).Name : "随从";
                string zoneSuffix = targetEnt?.Zone == Zone.Hand ? "（手牌）" : "";
                _evolveTitle.Text = evoPc.IsRerolled ? $"🎲 强运重转 · {mName}{zoneSuffix}" : $"⚡ 进化 · {mName}{zoneSuffix}";
                _evolveRerollBtn.Visible = false;
                _evolvePrimaryBtn.Disabled = evoPc.IsRerolled;
                _evolvePrimaryBtn.Text = evoPc.IsRerolled ? "重转中..." : "开始旋转！";
                _evolveOverlay.Visible = true;
                _evolveWheel.PrepareRoll(evoPc.RolledOptionIndex, autoStartSpin: evoPc.IsRerolled);
            }
        }
        else
        {
            _evolveOverlay.Visible = false;
            _activeEvolveChoice = null;
            _evolveAutoConfirmTimer = -1f;

            if (st.PendingChoice is { Kind: ChoiceKind.JoustReroll } jpc && jpc.Seat == LocalSeat)
            {
                _choiceOverlay.Visible = true;
                string statusTxt = jpc.JoustWon ? "拼点胜出" : "拼点未胜";
                _choiceTitle.Text = $"🎲 强运 · {statusTxt}（我方 {jpc.JoustMyCost} 费 vs 敌方 {jpc.JoustEnemyCost} 费）";
                ClearChildrenImmediate(_choiceCardsRow);

                if (jpc.OptionCardIds.Count >= 1 && !string.IsNullOrEmpty(jpc.OptionCardIds[0]))
                {
                    var myBtn = CreatePopupCardButton(_session.Engine.GetCardDef(jpc.OptionCardIds[0]), "我方揭示");
                    myBtn.Disabled = true;
                    _choiceCardsRow.AddChild(myBtn);
                }
                if (jpc.OptionCardIds.Count >= 2 && !string.IsNullOrEmpty(jpc.OptionCardIds[1]))
                {
                    var oppBtn = CreatePopupCardButton(_session.Engine.GetCardDef(jpc.OptionCardIds[1]), "敌方揭示");
                    oppBtn.Disabled = true;
                    _choiceCardsRow.AddChild(oppBtn);
                }

                var actionCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                actionCol.AddThemeConstantOverride("separation", 18);
                _choiceCardsRow.AddChild(actionCol);

                var keepBtn = MainMenu.MakePopActionBtn("保留当前结果", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 62f, fontSize: 25);
                keepBtn.CustomMinimumSize = new Vector2(250f, 62f);
                keepBtn.Pressed += () =>
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    SubmitPendingChoice(jpc, 0);
                };
                actionCol.AddChild(keepBtn);

                var rerollBtn = MainMenu.MakePopActionBtn("🎲 强运重掷", StudioMaterials.PopGreen, StudioMaterials.InkBlack, StudioMaterials.PopYellow, height: 62f, fontSize: 25);
                rerollBtn.CustomMinimumSize = new Vector2(250f, 62f);
                rerollBtn.Pressed += () =>
                {
                    SoundManager.Play(this, SfxId.Buff, pitchScale: 1.2f);
                    SubmitPendingChoice(jpc, 1);
                };
                actionCol.AddChild(rerollBtn);
            }
            else if (st.PendingChoice is { Kind: ChoiceKind.SpinWheel } spc && spc.Seat == LocalSeat)
            {
                _choiceOverlay.Visible = true;
                _choiceTitle.Text = spc.IsRerolled ? "🎡 强运重转 · 圣杯A" : "🎡 圣杯A · 转盘";
                ClearChildrenImmediate(_choiceCardsRow);

                string[] faces = { "抽一张", "抽两张", "抽三张", "对手抽一张", "对手抽两张", "对手抽三张" };
                var wheelCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                wheelCol.AddThemeConstantOverride("separation", 10);
                var faceRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                faceRow.AddThemeConstantOverride("separation", 10);
                for (int i = 0; i < faces.Length; i++)
                {
                    bool hit = i == spc.RolledOptionIndex;
                    var lab = new Label { Text = faces[i], HorizontalAlignment = HorizontalAlignment.Center };
                    lab.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
                    lab.AddThemeFontSizeOverride("font_size", hit ? 26 : 20);
                    lab.AddThemeColorOverride("font_color", hit ? StudioMaterials.PopYellow : new Color("94A3B8"));
                    lab.CustomMinimumSize = new Vector2(hit ? 150f : 120f, 44f);
                    faceRow.AddChild(lab);
                }
                wheelCol.AddChild(faceRow);

                var actionRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
                actionRow.AddThemeConstantOverride("separation", 18);
                var confirm = MainMenu.MakePopActionBtn("确认结果", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f, fontSize: 24);
                confirm.CustomMinimumSize = new Vector2(210f, 58f);
                confirm.Pressed += () =>
                {
                    SoundManager.Play(this, SfxId.UiClick);
                    SubmitPendingChoice(spc, 0);
                };
                actionRow.AddChild(confirm);

                if (spc.OptionCount > 1)
                {
                    var reroll = MainMenu.MakePopActionBtn("🎲 强运重转", StudioMaterials.PopGreen, StudioMaterials.InkBlack, StudioMaterials.PopYellow, height: 58f, fontSize: 24);
                    reroll.CustomMinimumSize = new Vector2(210f, 58f);
                    reroll.Pressed += () =>
                    {
                        SoundManager.Play(this, SfxId.Buff, pitchScale: 1.2f);
                        SubmitPendingChoice(spc, 1);
                    };
                    actionRow.AddChild(reroll);
                }
                wheelCol.AddChild(actionRow);
                _choiceCardsRow.AddChild(wheelCol);
            }
            else if (st.PendingChoice is { } pc && pc.Seat == LocalSeat)
            {
                // 先后手演出期间先不弹出（如「陷阱大师」在换牌前的开局发现），演出结束后再显示
                _choiceOverlay.Visible = !_turnOrderOverlay.Visible;
                _choiceTitle.Text = pc.Kind == ChoiceKind.DiscardFromHand
                    ? "选择一张手牌弃置"
                    : pc.DiscoverAction == DiscoverThen.SetTrap ? "发现一张陷阱并设置" : "发现一张卡牌";
                ClearChildrenImmediate(_choiceCardsRow);

                int count = pc.OptionCount;
                for (int i = 0; i < count; i++)
                {
                    int optIdx = i;
                    Entity? optEnt = pc.OptionEntityIds.Count > i && pc.OptionEntityIds[i] > 0
                        ? st.TryGetEntity(pc.OptionEntityIds[i])
                        : null;
                    CardDef def = pc.Kind == ChoiceKind.DiscardFromHand
                        ? _session.Engine.GetCardDef(st.GetEntity(pc.OptionEntityIds[i]).CardId)
                        : _session.Engine.GetCardDef(pc.OptionCardIds[i]);
                    int? oCost = optEnt != null ? _session.Engine.GetCost(st, optEnt) : null;
                    int? oAtk = optEnt != null && def.Type == CardType.Minion ? _session.Engine.GetAttack(st, optEnt) : null;
                    int? oHp = optEnt != null && def.Type == CardType.Minion ? _session.Engine.GetHealth(st, optEnt) : null;
                    var btn = CreatePopupCardButton(def, null, oCost, oAtk, oHp);
                    _inspectOverlay.BindCardControl(btn, () => def, onShortClick: () =>
                    {
                        SoundManager.Play(this, SfxId.CardSelect);
                        SubmitPendingChoice(pc, optIdx);
                    });
                    _choiceCardsRow.AddChild(btn);
                }
            }
            else if (!_chooseOneOpen)
            {
                _choiceOverlay.Visible = false;
            }
        }

        if (st.Phase == GamePhase.GameOver)
        {
            bool wasHidden = !_gameOverOverlay.Visible;
            _gameOverOverlay.Visible = true;
            _saveReplayButton.Visible = _replayRecorder?.IsComplete == true;
            if (wasHidden && _replayRecorder is { IsComplete: false })
            {
                _saveReplayStatus.Text = "本局录像不可用";
                _saveReplayStatus.Visible = true;
            }
            if (_online != null)
            {
                _gameOverPrimaryBtn.Text = "返回联机大厅";
            }
            else if (_isRogueBattle)
            {
                _gameOverPrimaryBtn.Text = st.WinningTeam == LocalTeam ? "领取战利品与决斗点 ➡" : "查看冒险结算";
                _gameOverHomeBtn.Text = "结算并返回主菜单";
            }
            else
            {
                _gameOverPrimaryBtn.Text = "再来一局";
                _gameOverHomeBtn.Text = "返回主菜单";
            }
            if (st.WinningTeam == LocalTeam)
            {
                _gameOverTitle.Text = "VICTORY · 胜利";
                _gameOverTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
                if (wasHidden) SoundManager.Play(this, SfxId.Victory);
            }
            else if (st.WinningTeam == st.Players[OpponentSeat].Team)
            {
                _gameOverTitle.Text = "DEFEAT · 落败";
                _gameOverTitle.AddThemeColorOverride("font_color", StudioMaterials.TeamBMagenta);
                if (wasHidden) SoundManager.Play(this, SfxId.Defeat);
            }
            else
            {
                _gameOverTitle.Text = "DRAW · 平局";
                _gameOverTitle.AddThemeColorOverride("font_color", Colors.White);
            }
        }
    }

    private void SubmitPendingChoice(PendingChoice choice, int optionIndex)
    {
        if (TrySubmitPendingChoice(choice, optionIndex)) _choiceOverlay.Visible = false;
    }

    private bool TrySubmitPendingChoice(PendingChoice choice, int optionIndex)
    {
        if (!ReferenceEquals(_session.State.PendingChoice, choice)) return false;
        if (SubmitCommand(new ChooseCmd(LocalSeat, optionIndex)) is { } error)
        {
            AppendLog(error);
            return false;
        }
        return true;
    }

    private Button CreatePopupCardButton(CardDef card, string? badgeOverlayText, int? overrideCost = null, int? overrideAtk = null, int? overrideHp = null)
    {
        var holder = new Button
        {
            Flat = true,
            CustomMinimumSize = new Vector2(244f, 368f),
            FocusMode = Control.FocusModeEnum.None,
        };
        var emptyStyle = new StyleBoxEmpty();
        holder.AddThemeStyleboxOverride("normal", emptyStyle);
        holder.AddThemeStyleboxOverride("hover", emptyStyle);
        holder.AddThemeStyleboxOverride("pressed", emptyStyle);
        holder.AddThemeStyleboxOverride("disabled", emptyStyle);

        var view = new StyledCard2D(card, Card2DPreset.PopupChoice, overrideCost, overrideAtk, overrideHp, stampText: badgeOverlayText)
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        holder.AddChild(view);
        return holder;
    }

    // ======================== 拖拽 + 点选双模输入（敌方回合仍允许随时点击墓地查看！） ========================

    public override void _Input(InputEvent @event)
    {
        // 拖拽开始后即使在 HUD 上松手，也要结束手势并撤销拖影。
        if (_selectedSupportId <= 0 || !_pointerDown || !_isDragging
            || @event is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } release)
            return;

        ResetPointerGesture();
        if (!HandlePointerReleaseOrClickTarget(release.Position, fromDrag: true))
        {
            ClearSelection();
            RebuildAllVisuals();
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_inspectOverlay.IsOpen) return;

        if ((@event is InputEventMouseButton { Pressed: true } || @event is InputEventScreenTouch { Pressed: true }) && _pinnedRelicId != null)
        {
            _pinnedRelicId = null;
            UpdateRelicTooltipVisual();
        }

        if (@event is InputEventKey { Pressed: true, Keycode: Key.Escape })
        {
            if (_chooseOneOpen) { CancelChooseOne(); GetViewport().SetInputAsHandled(); return; }
            if (_fusionOverlay.Visible) { _fusionOverlay.Visible = false; return; }
            if (_graveyardOverlay.Visible) { _graveyardOverlay.Visible = false; return; }
            if (_replay != null) { LeaveReplay(); GetViewport().SetInputAsHandled(); return; }
            if (_menuOverlay.Visible) { _menuOverlay.Visible = false; return; }
        }

        if (_evolveOverlay.Visible)
        {
            if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space or Key.Enter or Key.KpEnter })
            {
                if (_evolveWheel.IsIdleReady)
                {
                    _evolvePrimaryBtn.Disabled = true;
                    _evolvePrimaryBtn.Text = "旋转中...";
                    _evolveWheel.StartSpinToTarget();
                }
                else if (_evolveWheel.HasLanded)
                {
                    ConfirmCurrentEvolveChoice(0);
                }
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        if (_mulliganOverlay.Visible || _turnOrderOverlay.Visible || _choiceOverlay.Visible || _graveyardOverlay.Visible || _fusionOverlay.Visible || _menuOverlay.Visible || _gameOverOverlay.Visible)
            return;

        // 移动端触控长按查看详情跟踪（任何时刻包括敌方回合均可长按卡牌/墓地/牌库查看详情）
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left } holdMb)
        {
            if (holdMb.Pressed)
            {
                _touchHoldCandidate = true;
                _touchHoldShowing = false;
                _touchHoldTimer = 0f;
                _touchHoldScreenPos = holdMb.Position;
            }
            else
            {
                bool wasHoldShowing = _touchHoldShowing;
                _touchHoldCandidate = false;
                _touchHoldShowing = false;
                _touchHoldTimer = 0f;
                if (wasHoldShowing)
                {
                    _pointerDown = false;
                    return;
                }
            }
        }
        else if (@event is InputEventMouseMotion holdMm && _touchHoldCandidate)
        {
            if (holdMm.Position.DistanceTo(_touchHoldScreenPos) > 18f)
            {
                _touchHoldCandidate = false;
                _touchHoldShowing = false;
            }
        }

        // 任何时刻（包括敌方思考间隙）点击墓地托盘均可打开墓地查看器
        if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } graveCheckMb
            && _selectedHandCardId == 0 && _selectedAttackerId == 0 && _selectedSupportId == 0 && !_selectedHeroPower)
        {
            var hit = PickAtScreen(graveCheckMb.Position);
            if (hit is { Kind: PickTargetKind.GraveyardZone })
            {
                SoundManager.Play(this, SfxId.UiClick);
                OpenGraveyardInspector(hit.EntityId);
                return;
            }
            if (_replay == null && hit is { Kind: PickTargetKind.ExtraDeckZone } && _animBusyTimer <= 0f)
            {
                SoundManager.Play(this, SfxId.UiClick);
                OpenFusionInspector();
                return;
            }
        }

        if (_replay != null)
        {
            if (@event is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } click)
                TryOpenInspectAtScreen(click.Position);
            return;
        }

        if (_animBusyTimer > 0f || OnlineInputBusy) return;

        var st = _session.State;
        if (st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != LocalTeam || st.Players[LocalSeat].TurnEnded)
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
            if (mm.Position.DistanceTo(_pointerPressPos) > 14f && (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedSupportId > 0 || _selectedHeroPower))
            {
                _isDragging = true;
                if (_selectedSupportId > 0)
                    SpawnDragGhost(_selectedSupportId);
                else if (_selectedHandCardId > 0 && _pendingMinionSlot < 0)
                    SpawnDragGhost(_selectedHandCardId);
            }
        }
    }

    private void HandlePointerDown(Vector2 screenPos)
    {
        var picked = PickAtScreen(screenPos);

        if (picked is { Kind: PickTargetKind.EndTurnButton })
        {
            OnEndTurnPressed();
            return;
        }

        if (_selectedSupportId > 0)
        {
            if (HandlePointerReleaseOrClickTarget(screenPos, fromDrag: false)) return;
            ClearSelection();
            RebuildAllVisuals();
        }

        if (_selectedHandCardId > 0 || _selectedAttackerId > 0 || _selectedHeroPower)
        {
            if (picked is { Kind: PickTargetKind.HandCard } hc && hc.EntityId != _selectedHandCardId)
            {
                var handEnt = _session.State.TryGetEntity(hc.EntityId);
                if (handEnt != null && handEnt.OwnerSeat == LocalSeat)
                {
                    ClearSelection();
                    SelectHandCard(hc.EntityId);
                    RebuildAllVisuals();
                    return;
                }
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
            case PickTargetKind.GraveyardZone:
                SoundManager.Play(this, SfxId.UiClick);
                OpenGraveyardInspector(picked.EntityId);
                break;

            case PickTargetKind.HandCard:
            {
                var handEnt = _session.State.TryGetEntity(picked.EntityId);
                if (handEnt != null && handEnt.OwnerSeat != LocalSeat)
                {
                    // 千年眼展示的敌方手牌：点击直接放大检视，不作为我方出牌选中
                    _inspectOverlay.ShowCard(_session.Engine.GetCardDef(handEnt.CardId), _session.State, _session.Engine, handEnt);
                    break;
                }
                ClearSelection();
                SoundManager.Play(this, SfxId.CardSelect);
                SelectHandCard(picked.EntityId);
                RebuildAllVisuals();
                break;
            }

            case PickTargetKind.BoardEntity:
                var ent = _session.State.TryGetEntity(picked.EntityId);
                if (ent != null && ent.OwnerSeat == LocalSeat && ent.Zone == Zone.Board)
                {
                    var legal = _session.Engine.GetLegalCommands(_session.State, LocalSeat);
                    bool canAtk = legal.Any(c => c is AttackCmd a && a.AttackerId == ent.Id);
                    bool canSynergy = legal.Any(c => c is AttachSupportCmd a && a.SupporterId == ent.Id);
                    if (canAtk || canSynergy)
                    {
                        ClearSelection();
                        SoundManager.Play(this, SfxId.CardSelect);
                        _selectedAttackerId = ent.Id;
                        RebuildAllVisuals();
                    }
                }
                else if (ent != null && ent.OwnerSeat == LocalSeat && ent.Zone == Zone.HeroZone)
                {
                    var legal = _session.Engine.GetLegalCommands(_session.State, LocalSeat);
                    if (legal.Any(c => c is AttackCmd a && a.AttackerId == ent.Id))
                    {
                        ClearSelection();
                        SoundManager.Play(this, SfxId.CardSelect);
                        _selectedAttackerId = ent.Id;
                        RebuildAllVisuals();
                    }
                }
                else if (ent != null && ent.OwnerSeat == LocalSeat && ent.Zone == Zone.Attached && ent.AttachmentKind == AttachmentKind.Support)
                {
                    if (_session.Engine.Validate(_session.State, new DetachSupportCmd(LocalSeat, ent.Id)) == null)
                    {
                        ClearSelection();
                        SoundManager.Play(this, SfxId.CardSelect);
                        _selectedSupportId = ent.Id;
                        RebuildAllVisuals();
                    }
                }
                break;

            case PickTargetKind.HeroPower when picked.EntityId == 0:
                if (_session.Engine.GetLegalCommands(_session.State, LocalSeat).Any(c => c is HeroPowerCmd))
                {
                    ClearSelection();
                    SoundManager.Play(this, SfxId.CardSelect);
                    _selectedHeroPower = true;
                    if (_session.Engine.Validate(_session.State, new HeroPowerCmd(LocalSeat, 0)) == null)
                    {
                        ClearSelection();
                        SubmitCommand(new HeroPowerCmd(LocalSeat, 0));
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
            _useBurstToggle = def.Burst is { } b && _session.State.Players[LocalSeat].Mana >= b;
        }
    }

    private bool HandlePointerReleaseOrClickTarget(Vector2 screenPos, bool fromDrag)
    {
        var st = _session.State;
        var eng = _session.Engine;
        var picked = PickAtScreen(screenPos);
        var worldOnTable = ProjectToTablePlane(screenPos, 0.2f);

        if (_selectedSupportId > 0)
        {
            int slot = picked is { Kind: PickTargetKind.FriendlyMinionSlot } tray ? tray.SlotIndex
                : picked == null ? NearestEmptyMinionSlot(worldOnTable, fromDrag) : -1;
            if (slot < 0) return false;
            var cmd = new DetachSupportCmd(LocalSeat, _selectedSupportId, slot);
            if (eng.Validate(st, cmd) != null) return false;
            ClearSelection();
            if (SubmitCommand(cmd) is { } error)
            {
                AppendLog(error);
                RebuildAllVisuals();
            }
            return true;
        }

        if (_selectedAttackerId > 0)
        {
            if (picked is { Kind: PickTargetKind.BoardEntity } be)
            {
                var host = st.TryGetEntity(be.EntityId);
                if (host != null && host.OwnerSeat == LocalSeat)
                {
                    var attachCmd = new AttachSupportCmd(LocalSeat, _selectedAttackerId, be.EntityId);
                    if (eng.Validate(st, attachCmd) == null)
                    {
                        ClearSelection();
                        SubmitCommand(attachCmd);
                        return true;
                    }
                }

                var atkCmd = new AttackCmd(LocalSeat, _selectedAttackerId, be.EntityId);
                if (eng.Validate(st, atkCmd) == null)
                {
                    ClearSelection();
                    SubmitCommand(atkCmd);
                    return true;
                }
            }
            if (!fromDrag) { ClearSelection(); RebuildAllVisuals(); }
            return false;
        }

        if (_selectedHeroPower)
        {
            if (picked is { Kind: PickTargetKind.BoardEntity } be)
            {
                var hpCmd = new HeroPowerCmd(LocalSeat, be.EntityId);
                if (eng.Validate(st, hpCmd) == null)
                {
                    ClearSelection();
                    SubmitCommand(hpCmd);
                    return true;
                }
            }
            if (!fromDrag) { ClearSelection(); RebuildAllVisuals(); }
            return false;
        }

        if (_selectedHandCardId > 0)
        {
            var ent = st.TryGetEntity(_selectedHandCardId);
            if (ent == null) { ClearSelection(); return false; }
            var def = eng.GetCardDef(ent.CardId);
            bool burst = def.Burst is { } b && st.Players[LocalSeat].Mana >= b && _useBurstToggle;

            if (picked is { Kind: PickTargetKind.FriendlyDeckTrade })
            {
                var trCmd = new TradeCmd(LocalSeat, ent.Id);
                if (eng.Validate(st, trCmd) == null)
                {
                    ClearSelection();
                    SubmitCommand(trCmd);
                    return true;
                }
            }

            if (def.Type == CardType.Minion)
            {
                if (_pendingMinionSlot < 0)
                {
                    int slot = picked is { Kind: PickTargetKind.FriendlyMinionSlot } ms ? ms.SlotIndex : NearestEmptyMinionSlot(worldOnTable, fromDrag);
                    if (slot >= 0 && st.Players[LocalSeat].MinionSlots[slot] == 0)
                        return AdvanceMinionPlacement(ent, slot, burst);
                }
                else if (picked is { Kind: PickTargetKind.BoardEntity } targetArea)
                {
                    var cmd = new PlayCardCmd(LocalSeat, ent.Id, SlotIndex: _pendingMinionSlot, TargetId: targetArea.EntityId, ChooseIndex: _pendingChooseIndex, UseBurst: burst);
                    if (eng.Validate(st, cmd) == null)
                    {
                        SubmitMinionPlacement(cmd);
                        return true;
                    }
                }
            }
            else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
            {
                int slot = picked is { Kind: PickTargetKind.FriendlySpellSlot } ss ? ss.SlotIndex : NearestEmptySpellSlot(worldOnTable, fromDrag);
                if (slot >= 0)
                {
                    var cmd = new PlayCardCmd(LocalSeat, ent.Id, SlotIndex: slot, UseBurst: burst);
                    if (eng.Validate(st, cmd) == null)
                    {
                        ClearSelection();
                        SubmitCommand(cmd);
                        return true;
                    }
                }
            }
            else
            {
                if (picked is { Kind: PickTargetKind.BoardEntity } targetArea)
                {
                    var targeted = new PlayCardCmd(LocalSeat, ent.Id, TargetId: targetArea.EntityId, UseBurst: burst);
                    if (eng.Validate(st, targeted) == null)
                    {
                        ClearSelection();
                        SubmitCommand(targeted);
                        return true;
                    }
                }
                if (worldOnTable.Z < 5.35f)
                {
                    var untargeted = new PlayCardCmd(LocalSeat, ent.Id, UseBurst: burst);
                    if (eng.Validate(st, untargeted) == null)
                    {
                        ClearSelection();
                        SubmitCommand(untargeted);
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

    private bool AdvanceMinionPlacement(Entity ent, int slot, bool burst)
    {
        var st = _session.State;
        var eng = _session.Engine;

        var chooseEff = eng.GetEffects(st, ent).FirstOrDefault(e => e.Trigger.Contains(Trigger.ChooseOne));
        if (chooseEff?.Options is { Count: >= 2 } opts)
        {
            var playableOptions = eng.GetLegalCommands(st, LocalSeat).OfType<PlayCardCmd>()
                .Where(c => c.EntityId == ent.Id && c.SlotIndex == slot && c.UseBurst == burst)
                .Select(c => c.ChooseIndex).ToHashSet();
            if (playableOptions.Count == 0) return false;
            ShowChooseOnePopup(ent, opts, slot, burst, playableOptions);
            return true;
        }

        var direct = new PlayCardCmd(LocalSeat, ent.Id, SlotIndex: slot, TargetId: 0, UseBurst: burst);
        if (eng.Validate(st, direct) == null)
        {
            SubmitMinionPlacement(direct);
            return true;
        }

        bool anyTargetedValid = eng.GetLegalCommands(st, LocalSeat)
            .Any(c => c is PlayCardCmd pc && pc.EntityId == ent.Id && pc.SlotIndex == slot && pc.UseBurst == burst && pc.TargetId > 0);
        if (anyTargetedValid)
        {
            _pendingMinionSlot = slot;
            RebuildAllVisuals();
            return true;
        }

        return false;
    }

    private void ShowChooseOnePopup(Entity ent, List<ChooseOptionDef> opts, int slot, bool burst, HashSet<int> playableOptions)
    {
        ResetPointerGesture();
        _pendingMinionSlot = slot;
        _chooseOneOpen = true;
        _chooseOneCancelBtn.Visible = true;
        _choiceOverlay.Visible = true;
        _choiceTitle.Text = "抉择一项效果";
        ClearChildrenImmediate(_choiceCardsRow);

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
            btn.Disabled = !playableOptions.Contains(ci);
            btn.Pressed += () =>
            {
                if (_chooseOneOpen && _selectedHandCardId == ent.Id && _pendingMinionSlot == slot)
                    ConfirmMinionChoice(ent.Id, slot, burst, ci);
            };
            _choiceCardsRow.AddChild(btn);
        }
    }

    private void ConfirmMinionChoice(int entityId, int slot, bool burst, int chooseIndex)
    {
        CloseChooseOne();
        SoundManager.Play(this, SfxId.CardSelect);
        var cmd = new PlayCardCmd(LocalSeat, entityId, SlotIndex: slot, ChooseIndex: chooseIndex, UseBurst: burst);
        var st = _session.State;
        var eng = _session.Engine;
        if (eng.Validate(st, cmd) == null)
        {
            SubmitMinionPlacement(cmd);
            return;
        }

        if (eng.GetLegalCommands(st, LocalSeat).OfType<PlayCardCmd>().Any(c => c.EntityId == entityId
            && c.SlotIndex == slot && c.ChooseIndex == chooseIndex && c.UseBurst == burst && c.TargetId > 0))
        {
            _pendingChooseIndex = chooseIndex;
            RebuildAllVisuals();
            return;
        }

        ClearSelection();
        RebuildAllVisuals();
    }

    private void SubmitMinionPlacement(PlayCardCmd cmd)
    {
        ClearSelection();
        if (SubmitCommand(cmd) is { } error)
        {
            AppendLog(error);
            RebuildAllVisuals();
        }
    }

    private void CloseChooseOne()
    {
        if (!_chooseOneOpen) return;
        _chooseOneOpen = false;
        _chooseOneCancelBtn.Visible = false;
        _choiceOverlay.Visible = false;
    }

    private void CancelChooseOne()
    {
        ClearSelection();
        RebuildAllVisuals();
    }

    private int NearestEmptyMinionSlot(Vector3 worldPos, bool fromDrag)
    {
        if (!fromDrag || Math.Abs(worldPos.Z - PlayerMinionZ) > 1.35f) return -1;
        int best = -1; float bestDist = 1.15f;
        for (int i = 0; i < 5; i++)
        {
            if (_session.State.Players[LocalSeat].MinionSlots[i] != 0) continue;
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
            if (_session.State.Players[LocalSeat].SpellSlots[i] != 0) continue;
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
        _dragGhost = AcrylicActors.CreateHandSlab(def, false, entityId: 0, overrideCost: _session.Engine.GetCost(_session.State, ent), isEchoCopy: ent.IsEchoCopy,
            forceTaunt: _session.Engine.HasKeyword(_session.State, ent, KeywordFlags.Taunt));
        _dragGhost.Scale = Vector3.One * 0.78f;
        _fxLayer3D.AddChild(_dragGhost);
    }

    private void DestroyDragGhost()
    {
        if (_dragGhost != null)
        {
            if (_dragGhost.GetParent() != null) _dragGhost.GetParent().RemoveChild(_dragGhost);
            _dragGhost.QueueFree();
            _dragGhost = null;
        }
    }

    private void ClearSelection()
    {
        CloseChooseOne();
        _selectedHandCardId = 0;
        _pendingMinionSlot = -1;
        _pendingChooseIndex = 0;
        _selectedAttackerId = 0;
        _selectedSupportId = 0;
        _selectedHeroPower = false;
        _arrowRoot.Visible = false;
        DestroyDragGhost();
        UpdateSlotHighlights();
    }

    private void ResetPointerGesture()
    {
        _pointerDown = false;
        _isDragging = false;
        _touchHoldCandidate = false;
        _touchHoldShowing = false;
        _touchHoldTimer = 0f;
        DestroyDragGhost();
    }

    private void UpdateAimingArrowAndDrag()
    {
        if (_choiceOverlay.Visible)
        {
            _arrowRoot.Visible = false;
            return;
        }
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
                bool needsSpellTarget = def.IsEquipment
                    || (def.Type == CardType.Spell && def.SpellKind == SpellKind.Normal
                        && _session.Engine.GetEffects(_session.State, ent).Any(e => e.Target?.Who == Who.Chosen));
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

    // ======================== EventAnimator 动效、音效与保密日志 ========================

    private void OnCommandApplied(GameCommand cmd, IReadOnlyList<GameEvent> events)
    {
        if (_session.State.PendingChoice?.Seat == LocalSeat) ResetPointerGesture();
        float speed = Math.Max(0.5f, GameApp.Save.AnimSpeed);
        float batchDuration = 0.08f;
        int cmdTargetId = cmd is PlayCardCmd pCmd ? pCmd.TargetId : 0;

        AppendCommandLog(cmd);

        if (cmd is HeroPowerCmd hpCmd && hpCmd.TargetId > 0 && _lastKnownEntityPos.TryGetValue(hpCmd.TargetId, out var hpTgtPos))
        {
            var hpOrigin = (hpCmd.Seat == LocalSeat ? PlayerHeroPowerPos : EnemyHeroPowerPos) + new Vector3(0f, 0.35f, 0f);
            Color beamCol = hpCmd.Seat == LocalSeat ? StudioMaterials.PopYellow : StudioMaterials.TeamBMagenta;
            SpawnShockwaveRing(new Vector3(hpOrigin.X, 0.08f, hpOrigin.Z), beamCol, 1.35f, 0.28f / speed);
            SpawnSpellBeamToTarget(hpOrigin, hpTgtPos + new Vector3(0f, 0.65f, 0f), beamCol, speed);
            batchDuration = Math.Max(batchDuration, 0.36f / speed);
        }

        int finalAttackTargetId = 0;
        int attackSourceId = 0;
        bool hadTrapFlip = false;
        bool playedHitSound = false;
        _drawAnimIndex = 0;
        bool playedFreezeSound = false;
        bool playedBuffSound = false;

        foreach (var evt in events)
        {
            switch (evt)
            {
                case TurnStartedEvt ts:
                    AppendLog($"—— 第 {ts.TurnNumber} 回合（{(ts.Team == LocalTeam ? "我方" : "敌方")}） ——");
                    if (ts.Team == LocalTeam) SoundManager.Play(this, SfxId.TurnStart);
                    break;

                case CardPlayedEvt cp:
                {
                    var cDef = _session.Engine.GetCardDef(cp.CardId);
                    if (cDef.Type == CardType.Spell && (cDef.SpellKind == SpellKind.Normal || cDef.IsEquipment))
                    {
                        SoundManager.Play(this, SfxId.SpellCast);
                        PlaySpellCastShowcaseAnim(cp.Seat, cDef, cmdTargetId, speed);
                        batchDuration = Math.Max(batchDuration, 0.62f / speed);
                    }
                    break;
                }

                case EquipmentAttachedEvt ea:
                {
                    SoundManager.Play(this, SfxId.Buff, pitchScale: 1.15f);
                    var eqDef = _session.Engine.GetCardDef(ea.CardId);
                    AppendLog($"⚔ 装备「{eqDef.Name}」");
                    SpawnFloatingChip(ea.HostId, "装备!", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    batchDuration = Math.Max(batchDuration, 0.28f / speed);
                    break;
                }

                case EquipmentDurabilityEvt ed:
                    SpawnFloatingChip(ed.EntityId, $"耐久 {ed.Remaining}", StudioMaterials.IceCyan, StudioMaterials.InkBlack, speed);
                    break;

                case EquipmentDestroyedEvt ex:
                    AppendLog("⚔ 装备被破坏");
                    SpawnFloatingChip(ex.HostId, "装备破坏", StudioMaterials.PopRed, Colors.White, speed);
                    break;

                case SupportAttachedEvt sa:
                {
                    SoundManager.Play(this, SfxId.Buff, pitchScale: 1.24f);
                    var supDef = _session.Engine.GetCardDef(sa.CardId);
                    AppendLog($"🛡「{supDef.Name}」作为后援协同");
                    SpawnFloatingChip(sa.HostId, "协同!", new Color("34D399"), StudioMaterials.InkBlack, speed);
                    batchDuration = Math.Max(batchDuration, 0.28f / speed);
                    break;
                }

                case SupportDetachedEvt sd:
                    AppendLog("🛡 取消协同");
                    SpawnFloatingChip(sd.EntityId, "取消协同", new Color("34D399"), StudioMaterials.InkBlack, speed);
                    break;

                case SupportSacrificedEvt ss:
                    AppendLog("🛡 后援代替宿主被消灭");
                    SpawnFloatingChip(ss.HostId, "后援替死!", new Color("F97316"), StudioMaterials.InkBlack, speed);
                    break;

                case WheelSpunEvt ws:
                {
                    string wheelName = string.IsNullOrEmpty(ws.Source) ? "轮盘" : ws.Source;
                    AppendLog($"🎡 {wheelName}：{ws.Label}");
                    SpawnBannerChip3D(new Vector3(0f, 2.35f, 0f), $"🎡 {wheelName} · {ws.Label}",
                        StudioMaterials.PopYellow, StudioMaterials.InkBlack, 0.8f / speed);
                    SpawnFloatingChip(_session.State.Players[ws.Seat].HeroEntityId, ws.Label, StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    batchDuration = Math.Max(batchDuration, 0.5f / speed);
                    break;
                }

                case SpellPlacedEvt sp:
                {
                    var sDef = _session.Engine.GetCardDef(sp.CardId);
                    if (sp.Kind == SpellKind.Trap)
                    {
                        SoundManager.Play(this, SfxId.TrapSet);
                        PlayTrapSetAnim(sp.Seat, sDef, sp.SlotIndex, speed);
                        batchDuration = Math.Max(batchDuration, 0.56f / speed);
                    }
                    else
                    {
                        SoundManager.Play(this, SfxId.SpellCast);
                        PlayAmuletPlaceAnim(sp.Seat, sDef, sp.SlotIndex, speed);
                        batchDuration = Math.Max(batchDuration, 0.50f / speed);
                    }
                    break;
                }

                case AmuletTickedEvt at:
                {
                    SoundManager.Play(this, SfxId.SpellCast, pitchScale: 1.15f);
                    PlayAmuletTickAnim(at.EntityId, speed);
                    batchDuration = Math.Max(batchDuration, 0.45f / speed);
                    break;
                }

                case MinionSummonedEvt ms:
                {
                    SoundManager.Play(this, SfxId.MinionSummon);
                    var slotPos = new Vector3(SlotX(ms.SlotIndex), 0.06f, ms.Seat == LocalSeat ? PlayerMinionZ : EnemyMinionZ);
                    SpawnShockwaveRing(slotPos, ms.Seat == LocalSeat ? StudioMaterials.TeamACyan : StudioMaterials.TeamBMagenta, 1.35f, 0.30f / speed);
                    batchDuration = Math.Max(batchDuration, 0.26f / speed);
                    break;
                }

                case CardTradedEvt:
                    SoundManager.Play(this, SfxId.CardSelect, pitchScale: 1.2f);
                    break;

                case HeroSwappedEvt hs:
                {
                    var swappedHero = _db.GetHero(hs.NewHeroId);
                    AppendLog($"✦ {(hs.Seat == LocalSeat ? "我方" : "敌方")}英雄变为「{swappedHero.Name}」！");
                    SoundManager.Play(this, SfxId.CardSelect, pitchScale: 0.8f);
                    batchDuration = Math.Max(batchDuration, 0.42f / speed);
                    break;
                }

                case AttackDeclaredEvt ad:
                    attackSourceId = ad.AttackerId;
                    finalAttackTargetId = ad.TargetId;
                    break;

                case AttackRedirectedEvt ar:
                    finalAttackTargetId = ar.NewTargetId;
                    break;

                case TrapTriggeredEvt tr:
                {
                    hadTrapFlip = true;
                    SoundManager.Play(this, SfxId.TrapTrigger);
                    var trapDef = _session.Engine.GetCardDef(tr.CardId);
                    AppendLog($"⚡ 陷阱发动：{trapDef.Name}！");
                    PlayTrapFlipRevealAnim(tr.Seat, trapDef, tr.SlotIndex, speed);
                    batchDuration = Math.Max(batchDuration, 0.72f / speed);
                    break;
                }

                case DamagedEvt dm when dm.Amount > 0:
                    if (!playedHitSound) { SoundManager.Play(this, SfxId.AttackHit); playedHitSound = true; }
                    SpawnFloatingChip(dm.EntityId, $"-{dm.Amount}", StudioMaterials.PopRed, Colors.White, speed);
                    break;

                case DestroyPreventedEvt dp:
                {
                    var pDef = _session.Engine.GetCardDef(dp.CardId);
                    AppendLog($"🛡「{pDef.Name}」只能被伤害消灭，效果消灭无效");
                    SpawnFloatingChip(dp.EntityId, "免疫消灭", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    if (_lastKnownEntityPos.TryGetValue(dp.EntityId, out var dpPos))
                        SpawnShockwaveRing(dpPos + new Vector3(0f, 0.2f, 0f), StudioMaterials.PopYellow, 1.6f, 0.3f / speed);
                    batchDuration = Math.Max(batchDuration, 0.24f / speed);
                    break;
                }

                case EntityDiedEvt ed:
                {
                    // 死亡结算日志：谁死了、怎么死的（伤害致死 / 效果消灭）
                    var diedDef = _session.Engine.GetCardDef(ed.CardId);
                    string whoOwns = ed.OwnerSeat == LocalSeat ? "我方" : "敌方";
                    // 保密铁律：敌方未翻开的盖伏陷阱在日志里不写卡名
                    string diedName = diedDef.SpellKind == SpellKind.Trap && ed.OwnerSeat != LocalSeat ? "盖伏卡" : $"「{diedDef.Name}」";
                    var diedEnt = _session.State.TryGetEntity(ed.EntityId);
                    bool byDamage = diedEnt != null && _session.Engine.GetHealth(_session.State, diedEnt) <= 0;
                    AppendLog($"☠ {whoOwns}{diedName}进入墓地（{(byDamage ? "伤害致死" : "效果消灭")}）");
                    if (_lastKnownEntityPos.TryGetValue(ed.EntityId, out var deadPos))
                        SpawnShockwaveRing(deadPos + new Vector3(0f, 0.28f, 0f), StudioMaterials.PopRed, 1.5f, 0.3f / speed);
                    break;
                }

                case HeroEliminatedEvt he:
                    AppendLog($"☠ {(he.Seat == LocalSeat ? "我方" : "敌方")}英雄被击败");
                    break;

                case HealedEvt hl:
                    if (!playedBuffSound) { SoundManager.Play(this, SfxId.Buff); playedBuffSound = true; }
                    SpawnFloatingChip(hl.EntityId, $"+{hl.Amount}", StudioMaterials.PopGreen, StudioMaterials.InkBlack, speed);
                    break;

                case ArmorGainedEvt ag:
                    if (!playedBuffSound) { SoundManager.Play(this, SfxId.Buff); playedBuffSound = true; }
                    SpawnFloatingChip(_session.State.Players[ag.Seat].HeroEntityId, $"护甲+{ag.Amount}", new Color("DCE6F2"), StudioMaterials.InkBlack, speed);
                    break;

                case BuffedEvt bf:
                    if (!playedBuffSound) { SoundManager.Play(this, SfxId.Buff); playedBuffSound = true; }
                    SpawnFloatingChip(bf.EntityId, $"+{bf.AtkDelta}/+{bf.HpDelta}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    break;

                case StatsSwappedEvt sw:
                    if (!playedBuffSound) { SoundManager.Play(this, SfxId.Buff, pitchScale: 1.12f); playedBuffSound = true; }
                    SpawnFloatingChip(sw.EntityId, $"⇄ {sw.NewAtk}/{sw.NewHp}", StudioMaterials.PopBlue, Colors.White, speed);
                    break;

                case StrongLuckUsedEvt sl:
                {
                    SoundManager.Play(this, SfxId.Buff, pitchScale: 1.28f);
                    string whoLuck = sl.Seat == LocalSeat ? "我方" : "敌方";
                    AppendLog($"🎲 {whoLuck}发动【强运】重掷！");
                    int heroEid = _session.State.Players[sl.Seat].HeroEntityId;
                    SpawnFloatingChip(heroEid, "强运重掷!", StudioMaterials.PopGreen, StudioMaterials.InkBlack, speed);
                    break;
                }

                case DivineShieldPoppedEvt ds:
                    SoundManager.Play(this, SfxId.ShieldPop);
                    SpawnFloatingChip(ds.EntityId, "破盾!", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    if (_lastKnownEntityPos.TryGetValue(ds.EntityId, out var spPos))
                        SpawnShockwaveRing(spPos + new Vector3(0f, 0.4f, 0f), StudioMaterials.PopYellow, 2.2f, 0.32f / speed);
                    break;

                case FrozenEvt fz:
                    if (!playedFreezeSound) { SoundManager.Play(this, SfxId.Freeze); playedFreezeSound = true; }
                    SpawnFloatingChip(fz.EntityId, "冻结!", StudioMaterials.IceCyan, StudioMaterials.InkBlack, speed);
                    if (_lastKnownEntityPos.TryGetValue(fz.EntityId, out var fzPos))
                        SpawnShockwaveRing(fzPos + new Vector3(0f, 0.1f, 0f), StudioMaterials.IceCyan, 1.9f, 0.34f / speed);
                    break;

                case MinionEvolvedEvt ev:
                {
                    if (!playedBuffSound) { SoundManager.Play(this, SfxId.Buff, pitchScale: 1.18f); playedBuffSound = true; }
                    var eEnt = _session.State.TryGetEntity(ev.EntityId);
                    string eName = eEnt != null ? _session.Engine.GetCardDef(eEnt.CardId).Name : "随从";
                    string handTag = eEnt?.Zone == Zone.Hand ? "手牌" : "";
                    AppendLog($"✦ {handTag}「{eName}」进化获得了【{ev.OptionLabel}】！");
                    SpawnFloatingChip(ev.EntityId, $"进化·{ev.OptionLabel}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    if (_lastKnownEntityPos.TryGetValue(ev.EntityId, out var evoPos))
                        SpawnShockwaveRing(evoPos + new Vector3(0f, 0.12f, 0f), StudioMaterials.PopYellow, 2.3f, 0.36f / speed);
                    batchDuration = Math.Max(batchDuration, 0.36f / speed);
                    break;
                }

                case RelicTriggeredEvt rt:
                {
                    var rel = FindBattleRelic(rt.RelicId);
                    string rName = rel?.Name ?? rt.RelicId;
                    AppendLog($"✦ 神器触发：【{rName}】！");
                    int heroEid = _session.State.Players[rt.Seat].HeroEntityId;
                    SpawnFloatingChip(heroEid, $"✦ {rName}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, speed);
                    if (rt.Seat == LocalSeat && _relicChipNodes.TryGetValue(rt.RelicId, out var chipBtn))
                    {
                        var tw = CreateTween();
                        tw.TweenProperty(chipBtn, "modulate", new Color(1.6f, 1.4f, 0.7f), 0.12f);
                        tw.TweenProperty(chipBtn, "modulate", Colors.White, 0.25f);
                    }
                    break;
                }

                case TurnSkippedEvt ts:
                {
                    SoundManager.Play(this, SfxId.TrapTrigger, pitchScale: 0.9f);
                    AppendLog("⏱ 绯红之王发动！削去了对方的第一个回合！");
                    SpawnBannerChip3D(new Vector3(0f, 2.2f, 0f), "⏱ 绯红之王 · 跳过对方回合！", StudioMaterials.PopRed, Colors.White, 0.85f / speed);
                    batchDuration = Math.Max(batchDuration, 0.65f / speed);
                    break;
                }

                case JoustRevealedEvt jr:
                {
                    var joustLog = DescribeJoust(jr);
                    AppendLog($"⚔ 拼点：{joustLog}");
                    PlayJoustAnimation(jr, speed);
                    batchDuration = Math.Max(batchDuration, 1.15f / speed);
                    break;
                }

                case CardDrawnEvt cd when cd.FromDeck:
                    PlayDrawAnimation(cd, speed);
                    batchDuration = Math.Max(batchDuration, 0.34f / speed);
                    break;

                case CardAddedToCollectionEvt col:
                {
                    var cDef = _session.Engine.GetCardDef(col.CardId);
                    AppendLog($"★ 神·强夺：「{cDef.Name}」已永久收入本次肉鸽收藏！");
                    int heroEid = _session.State.Players[col.Seat].HeroEntityId;
                    SpawnFloatingChip(heroEid, $"收入收藏：{cDef.Name}", StudioMaterials.RarityMythic, Colors.White, speed);
                    break;
                }
            }
        }

        if (attackSourceId > 0 && finalAttackTargetId > 0)
        {
            if (!playedHitSound) SoundManager.Play(this, SfxId.AttackHit);
            PlayLungeAnimation(attackSourceId, finalAttackTargetId, speed, delay: hadTrapFlip ? 0.25f / speed : 0f);
            batchDuration = Math.Max(batchDuration, (hadTrapFlip ? 0.62f : 0.36f) / speed);
        }

        _animBusyTimer = batchDuration;
        _aiThinkTimer = 0.34f / speed;

        var tween = CreateTween();
        tween.TweenInterval(Math.Max(0.02f, batchDuration * 0.88f));
        tween.TweenCallback(Callable.From(RebuildAllVisuals));
    }

    private void PlaySpellCastShowcaseAnim(int seat, CardDef spellDef, int targetId, float speed)
    {
        var startPos = new Vector3(0f, 1.0f, seat == LocalSeat ? 4.6f : -4.4f);
        var showPos = new Vector3(seat == LocalSeat ? -1.8f : +1.8f, 2.35f, seat == LocalSeat ? 0.55f : -0.55f);

        var cardActor = AcrylicActors.CreateHandSlab(spellDef, false);
        cardActor.Position = startPos;
        cardActor.RotationDegrees = new Vector3(-52f, 0f, 0f);
        cardActor.Scale = Vector3.One * 0.35f;
        _fxLayer3D.AddChild(cardActor);

        Color ringCol = seat == LocalSeat ? StudioMaterials.PopGreen : StudioMaterials.TeamBMagenta;
        SpawnShockwaveRing(new Vector3(showPos.X, 0.08f, showPos.Z), StudioMaterials.InkBlack, 3.2f, 0.52f / speed);
        SpawnShockwaveRing(new Vector3(showPos.X, 0.11f, showPos.Z), ringCol, 2.8f, 0.48f / speed);
        SpawnBannerChip3D(showPos + new Vector3(0f, 1.52f, -0.18f), $"✦ {spellDef.Name}", ringCol, seat == LocalSeat ? StudioMaterials.InkBlack : Colors.White, 0.58f / speed);

        if (targetId > 0 && _lastKnownEntityPos.TryGetValue(targetId, out var tgtPos))
            SpawnSpellBeamToTarget(showPos, tgtPos + new Vector3(0f, 0.7f, 0f), ringCol, speed);

        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(cardActor, "position", showPos, 0.18f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(cardActor, "scale", Vector3.One * 1.18f, 0.18f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.SetParallel(false);
        tw.TweenInterval(0.28f / speed);
        tw.TweenProperty(cardActor, "scale", Vector3.One * 0.05f, 0.12f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(() => cardActor.QueueFree()));
    }

    private void PlayTrapSetAnim(int seat, CardDef trapDef, int slotIndex, float speed)
    {
        float slotZ = seat == LocalSeat ? PlayerSpellZ : EnemySpellZ;
        var slotPos = new Vector3(SlotX(slotIndex), 0.08f, slotZ);
        var startPos = new Vector3(0f, 1.1f, seat == LocalSeat ? 4.8f : -4.6f);
        var apexPos = slotPos + new Vector3(0f, 2.0f, 0f);

        Node3D actor;
        if (seat == LocalSeat)
        {
            actor = AcrylicActors.CreateHandSlab(trapDef, false);
            actor.RotationDegrees = new Vector3(-45f, 0f, 0f);
        }
        else
        {
            var hidden = new CardDef { Id = "SET", Name = "盖伏陷阱", Type = CardType.Spell, SpellKind = SpellKind.Trap };
            actor = AcrylicActors.CreateTrapTile(hidden, StudioMaterials.TeamBMagenta);
        }
        actor.Position = startPos;
        actor.Scale = Vector3.One * 0.85f;
        _fxLayer3D.AddChild(actor);

        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(actor, "position", apexPos, 0.22f / speed).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        if (seat == LocalSeat)
            tw.TweenProperty(actor, "rotation_degrees", new Vector3(-90f, 180f, 0f), 0.22f / speed);
        tw.SetParallel(false);

        tw.TweenProperty(actor, "position", slotPos, 0.14f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(() =>
        {
            SpawnShockwaveRing(slotPos, StudioMaterials.InkBlack, 2.1f, 0.34f / speed);
            SpawnShockwaveRing(slotPos + new Vector3(0f, 0.02f, 0f), StudioMaterials.TeamBMagenta, 1.85f, 0.32f / speed);
            SpawnBannerChip3D(slotPos + new Vector3(0f, 0.95f, 0f), "盖伏 SET", StudioMaterials.TeamBMagenta, Colors.White, 0.38f / speed);
        }));
        tw.TweenInterval(0.16f / speed);
        tw.TweenCallback(Callable.From(() => actor.QueueFree()));
    }

    private void PlayAmuletPlaceAnim(int seat, CardDef amuletDef, int slotIndex, float speed)
    {
        float slotZ = seat == LocalSeat ? PlayerSpellZ : EnemySpellZ;
        var slotPos = new Vector3(SlotX(slotIndex), 0.05f, slotZ);
        var actor = AcrylicActors.CreateAmuletStandee(amuletDef, seat == LocalSeat ? StudioMaterials.TeamACyan : StudioMaterials.TeamBMagenta, false);
        actor.Position = slotPos + new Vector3(0f, 2.2f, seat == LocalSeat ? 1.2f : -1.2f);
        actor.Scale = Vector3.One * 0.6f;
        _fxLayer3D.AddChild(actor);

        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(actor, "position", slotPos, 0.24f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(actor, "scale", Vector3.One * 1.05f, 0.24f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() =>
        {
            SpawnShockwaveRing(slotPos + new Vector3(0f, 0.05f, 0f), StudioMaterials.TeamACyan, 2.2f, 0.36f / speed);
            SpawnBannerChip3D(slotPos + new Vector3(0f, 1.3f, 0f), $"✦ {amuletDef.Name}", StudioMaterials.TeamACyan, StudioMaterials.InkBlack, 0.40f / speed);
        }));
        tw.TweenInterval(0.20f / speed);
        tw.TweenCallback(Callable.From(() => actor.QueueFree()));
    }

    private void PlayAmuletTickAnim(int entityId, float speed)
    {
        if (!_lastKnownEntityPos.TryGetValue(entityId, out var pos)) return;
        SpawnShockwaveRing(pos + new Vector3(0f, 0.08f, 0f), StudioMaterials.TeamACyan, 4.2f, 0.45f / speed);
        SpawnShockwaveRing(pos + new Vector3(0f, 0.11f, 0f), StudioMaterials.PopYellow, 3.0f, 0.40f / speed);
        if (_entityNodes.TryGetValue(entityId, out var node) && GodotObject.IsInstanceValid(node))
        {
            var basePos = node.Position;
            var tw = CreateTween();
            tw.TweenProperty(node, "position", basePos + new Vector3(0f, 0.55f, 0f), 0.14f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
            tw.TweenProperty(node, "position", basePos, 0.18f / speed).SetTrans(Tween.TransitionType.Bounce).SetEase(Tween.EaseType.Out);
        }
    }

    private void PlayTrapFlipRevealAnim(int seat, CardDef trapDef, int slotIndex, float speed)
    {
        float slotZ = seat == LocalSeat ? PlayerSpellZ : EnemySpellZ;
        var slotPos = new Vector3(SlotX(slotIndex), 0.08f, slotZ);
        var showPos = new Vector3(SlotX(slotIndex) * 0.6f, 2.45f, seat == LocalSeat ? 1.4f : -1.4f);

        var revealCard = AcrylicActors.CreateHandSlab(trapDef, false);
        revealCard.Position = slotPos;
        revealCard.RotationDegrees = new Vector3(-90f, 180f, 0f);
        revealCard.Scale = Vector3.One * 0.75f;
        _fxLayer3D.AddChild(revealCard);

        SpawnShockwaveRing(slotPos, StudioMaterials.PopYellow, 3.4f, 0.50f / speed);
        SpawnShockwaveRing(slotPos + new Vector3(0f, 0.03f, 0f), StudioMaterials.TeamBMagenta, 2.8f, 0.46f / speed);
        SpawnBannerChip3D(showPos + new Vector3(0f, 1.52f, -0.18f), $"⚡ 陷阱发动：{trapDef.Name}", StudioMaterials.PopYellow, StudioMaterials.InkBlack, 0.66f / speed);

        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(revealCard, "position", showPos, 0.22f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(revealCard, "rotation_degrees", new Vector3(-52f, 0f, 0f), 0.22f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(revealCard, "scale", Vector3.One * 1.22f, 0.22f / speed);
        tw.SetParallel(false);
        tw.TweenInterval(0.36f / speed);
        tw.TweenProperty(revealCard, "scale", Vector3.One * 0.05f, 0.12f / speed);
        tw.TweenCallback(Callable.From(() => revealCard.QueueFree()));
    }

    private void SpawnShockwaveRing(Vector3 center, Color color, float maxScale, float duration)
    {
        var ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.52f, OuterRadius = 0.68f, Rings = 32, RingSegments = 10 },
            Position = center,
            Scale = new Vector3(0.25f, 1f, 0.25f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(color),
        };
        _fxLayer3D.AddChild(ring);

        var tw = CreateTween();
        tw.TweenProperty(ring, "scale", new Vector3(maxScale, 0.2f, maxScale), duration)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => ring.QueueFree()));
    }

    private void SpawnSpellBeamToTarget(Vector3 from, Vector3 to, Color color, float speed)
    {
        var bolt = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.26f, Height = 0.52f },
            Position = from,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(color),
        };
        _fxLayer3D.AddChild(bolt);

        var tw = CreateTween();
        tw.TweenProperty(bolt, "position", to, 0.20f / speed).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(() =>
        {
            SpawnShockwaveRing(new Vector3(to.X, 0.10f, to.Z), color, 1.9f, 0.28f / speed);
            bolt.QueueFree();
        }));
    }

    private void SpawnBannerChip3D(Vector3 pos, string text, Color bg, Color fg, float duration)
    {
        float width = Math.Max(1.8f, text.Length * 0.26f + 0.5f);
        var chip = new Node3D { Position = pos, RotationDegrees = new Vector3(-52f, 0f, 0f), Scale = Vector3.One * 0.3f };
        _fxLayer3D.AddChild(chip);

        chip.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width + 0.10f, 0.52f, 0.036f, cornerRadius: 0.16f, bevel: 0.006f, cornerSegments: 4),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        chip.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width, 0.42f, 0.046f, cornerRadius: 0.13f, bevel: 0.005f, cornerSegments: 4),
            Position = new Vector3(0f, 0f, 0.008f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(bg),
        });

        chip.AddChild(new Label3D
        {
            Font = AcrylicActors.HeavyFont,
            Text = text,
            FontSize = 96,
            PixelSize = 0.0026f,
            Modulate = fg,
            OutlineSize = fg == Colors.White ? 6 : 0,
            OutlineModulate = StudioMaterials.InkBlack,
            Shaded = false,
            RenderPriority = 25,
            Position = new Vector3(0f, 0f, 0.038f),
        });

        var tw = CreateTween();
        tw.TweenProperty(chip, "scale", Vector3.One, duration * 0.25f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenInterval(duration * 0.55f);
        tw.TweenProperty(chip, "scale", Vector3.One * 0.1f, duration * 0.20f);
        tw.TweenCallback(Callable.From(() => chip.QueueFree()));
    }

    private void PlayLungeAnimation(int attackerId, int targetId, float speed, float delay = 0f)
    {
        if (!_entityNodes.TryGetValue(attackerId, out var atkNode) || !GodotObject.IsInstanceValid(atkNode)) return;
        if (!_lastKnownEntityPos.TryGetValue(targetId, out var targetPos)) return;

        var startPos = atkNode.Position;
        var hitPos = startPos.Lerp(targetPos, 0.72f) + new Vector3(0f, 0.35f, 0f);
        var tw = CreateTween();
        if (delay > 0f) tw.TweenInterval(delay);
        tw.TweenProperty(atkNode, "position", hitPos, 0.14f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.In);
        tw.TweenProperty(atkNode, "position", startPos, 0.16f / speed).SetTrans(Tween.TransitionType.Spring).SetEase(Tween.EaseType.Out);
    }

    // ======================== 拼点 / 抽牌动画 ========================

    /// <summary>拼点日志文案（双方卡名 + 费用 + 胜负）。</summary>
    private string DescribeJoust(JoustRevealedEvt ev)
    {
        bool ownerLocal = ev.Seat == LocalSeat;
        string mine = ev.FriendlyCardId != null ? _session.Engine.GetCardDef(ev.FriendlyCardId).Name : "无";
        string theirs = ev.EnemyCardId != null ? _session.Engine.GetCardDef(ev.EnemyCardId).Name : "无";
        string winner = ev.Won == ownerLocal ? "我方" : "敌方";
        return $"「{mine}」({ev.FriendlyCost}) vs 「{theirs}」({ev.EnemyCost}) → {winner}胜";
    }

    /// <summary>拼点演出：双方牌从各自牌库飞出、并排亮出费用，最后给出胜负。</summary>
    private void PlayJoustAnimation(JoustRevealedEvt ev, float speed)
    {
        bool ownerLocal = ev.Seat == LocalSeat;
        var leftDef = ResolveJoustDef(ownerLocal ? ev.FriendlyCardId : ev.EnemyCardId);
        var rightDef = ResolveJoustDef(ownerLocal ? ev.EnemyCardId : ev.FriendlyCardId);
        int leftCost = ownerLocal ? ev.FriendlyCost : ev.EnemyCost;
        int rightCost = ownerLocal ? ev.EnemyCost : ev.FriendlyCost;
        bool localWon = ev.Won == ownerLocal;

        var leftPos = new Vector3(-1.95f, 2.15f, 0.30f);
        var rightPos = new Vector3(+1.95f, 2.15f, -0.30f);
        Vector3 leftFrom = ownerLocal ? PlayerDeckPos : EnemyDeckPos;
        Vector3 rightFrom = ownerLocal ? EnemyDeckPos : PlayerDeckPos;

        var leftActor = SpawnJoustCard(leftDef, leftFrom, leftPos, speed, 0f);
        var rightActor = SpawnJoustCard(rightDef, rightFrom, rightPos, speed, 0.06f);

        var tw = CreateTween();
        tw.TweenInterval(0.36f / speed);
        tw.TweenCallback(Callable.From(() =>
        {
            SpawnBannerChip3D(leftPos + new Vector3(0f, 1.18f, 0f), $"费用 {leftCost}", StudioMaterials.TeamACyan, StudioMaterials.InkBlack, 0.5f / speed);
            SpawnBannerChip3D(rightPos + new Vector3(0f, 1.18f, 0f), $"费用 {rightCost}", StudioMaterials.TeamBMagenta, Colors.White, 0.5f / speed);
            SpawnBannerChip3D(new Vector3(0f, 3.15f, 0f),
                localWon ? "拼点胜利！" : "拼点失败",
                localWon ? StudioMaterials.PopGreen : StudioMaterials.PopRed,
                localWon ? StudioMaterials.InkBlack : Colors.White,
                0.6f / speed);
        }));

        var twEnd = CreateTween();
        twEnd.TweenInterval(0.92f / speed);
        twEnd.TweenCallback(Callable.From(() =>
        {
            ShrinkAndFree(leftActor, speed);
            ShrinkAndFree(rightActor, speed);
        }));
    }

    private CardDef? ResolveJoustDef(string? cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return null;
        return _session.Engine.GetCardDef(cardId);
    }

    private Node3D SpawnJoustCard(CardDef? def, Vector3 from, Vector3 to, float speed, float delay)
    {
        // 拼点必然公开牌面；牌库不足时用卡背占位，避免看起来像“没发生”
        Node3D actor = def != null ? AcrylicActors.CreateHandSlab(def, false) : CreateCardBackSlab(1.05f);
        actor.Position = from + new Vector3(0f, 0.45f, 0f);
        actor.Scale = Vector3.One * 0.28f;
        actor.RotationDegrees = new Vector3(-52f, 0f, 0f);
        _fxLayer3D.AddChild(actor);

        var tw = CreateTween();
        if (delay > 0f) tw.TweenInterval(delay);
        tw.SetParallel(true);
        tw.TweenProperty(actor, "position", to, 0.30f / speed).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(actor, "scale", Vector3.One * 0.98f, 0.30f / speed).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.SetParallel(false);
        return actor;
    }

    private void ShrinkAndFree(Node3D actor, float speed)
    {
        if (!GodotObject.IsInstanceValid(actor)) return;
        var target = actor.Position + new Vector3(0f, 0.35f, 0.75f);
        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(actor, "scale", Vector3.One * 0.05f, 0.14f / speed);
        tw.TweenProperty(actor, "position", target, 0.14f / speed);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() => actor.QueueFree()));
    }

    /// <summary>抽牌动画：牌从牌库飞向手牌区，敌方只显示卡背。</summary>
    private void PlayDrawAnimation(CardDrawnEvt ev, float speed)
    {
        bool local = ev.Seat == LocalSeat;
        var def = _session.Engine.GetCardDef(ev.CardId);
        int idx = _drawAnimIndex++;
        float delay = idx * 0.06f / speed;
        Vector3 from = local ? PlayerDeckPos : EnemyDeckPos;
        Vector3 to = local
            ? new Vector3(Mathf.Clamp(-0.6f + idx * 0.35f, -2.4f, 2.4f), 0.82f, 5.60f)
            : new Vector3(Mathf.Clamp(-3.95f + idx * 0.35f, -5.2f, -2.4f), 0.32f, -4.65f);

        Node3D actor = local ? AcrylicActors.CreateHandSlab(def, false) : CreateCardBackSlab(0.72f);
        actor.Scale = Vector3.One * (local ? 0.34f : 0.30f);
        actor.Position = from + new Vector3(0f, 0.45f, 0f);
        actor.RotationDegrees = new Vector3(-52f, 0f, 0f);
        _fxLayer3D.AddChild(actor);

        if (idx == 0) SoundManager.Play(this, SfxId.CardSelect, pitchScale: 1.25f);

        var tw = CreateTween();
        if (delay > 0f) tw.TweenInterval(delay);
        tw.SetParallel(true);
        tw.TweenProperty(actor, "position", to, 0.16f / speed).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(actor, "scale", Vector3.One * (local ? 0.74f : 0.46f), 0.16f / speed);
        tw.SetParallel(false);
        tw.TweenInterval(0.08f / speed);
        tw.SetParallel(true);
        tw.TweenProperty(actor, "scale", Vector3.One * 0.05f, 0.10f / speed);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() => actor.QueueFree()));
    }

    private static Node3D CreateCardBackSlab(float size)
    {
        var root = new Node3D();
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(size, size, 0.05f, cornerRadius: 0.07f, bevel: 0.01f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow),
        });
        return root;
    }

    private void SpawnFloatingChip(int entityId, string text, Color bg, Color fg, float speed)
    {
        if (!_lastKnownEntityPos.TryGetValue(entityId, out var basePos)) return;

        float w = Math.Max(0.84f, text.Length * 0.24f + 0.3f);
        var chip = new Node3D
        {
            Position = basePos + new Vector3(0f, 1.35f, 0.25f),
            RotationDegrees = new Vector3(-52f, 0f, 0f),
        };
        _fxLayer3D.AddChild(chip);

        chip.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w + 0.10f, 0.50f, 0.036f, cornerRadius: 0.16f, bevel: 0.005f, cornerSegments: 4),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        chip.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w, 0.40f, 0.046f, cornerRadius: 0.13f, bevel: 0.005f, cornerSegments: 4),
            Position = new Vector3(0f, 0f, 0.008f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(bg),
        });

        chip.AddChild(new Label3D
        {
            Font = AcrylicActors.HeavyFont,
            Text = text,
            FontSize = 96,
            PixelSize = 0.0029f,
            Modulate = fg,
            OutlineSize = fg == Colors.White ? 6 : 0,
            OutlineModulate = StudioMaterials.InkBlack,
            Shaded = false,
            RenderPriority = 24,
            Position = new Vector3(0f, 0f, 0.038f),
        });

        var tw = CreateTween();
        tw.TweenProperty(chip, "position", chip.Position + new Vector3(0f, 0.85f, 0f), 0.55f / speed)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => chip.QueueFree()));
    }

    private void AppendCommandLog(GameCommand cmd)
    {
        string who = cmd.Seat == LocalSeat ? "我方" : "敌方";
        switch (cmd)
        {
            case PlayCardCmd pc:
                var e = _session.State.TryGetEntity(pc.EntityId);
                if (e != null)
                {
                    var d = _session.Engine.GetCardDef(e.CardId);
                    // 保密铁律：盖伏陷阱绝不在日志中泄露卡名，仅在触发翻开时揭示！
                    if (d.SpellKind == SpellKind.Trap)
                        AppendLog($"{who}盖伏了一张陷阱牌");
                    else
                        AppendLog($"{who}打出「{d.Name}」{(pc.UseBurst ? " [爆裂]" : "")}");
                }
                break;
            case AttackCmd atk:
                var aEnt = _session.State.TryGetEntity(atk.AttackerId);
                var tEnt = _session.State.TryGetEntity(atk.TargetId);
                if (aEnt != null && tEnt != null)
                {
                    string aName = aEnt.Zone == Zone.HeroZone ? _db.GetHero(aEnt.CardId).Name : _session.Engine.GetCardDef(aEnt.CardId).Name;
                    string tName = tEnt.Zone == Zone.HeroZone ? _db.GetHero(tEnt.CardId).Name : _session.Engine.GetCardDef(tEnt.CardId).Name;
                    AppendLog($"{who}「{aName}」攻击「{tName}」");
                }
                break;
            case AttachSupportCmd attach:
                var supporter = _session.State.TryGetEntity(attach.SupporterId);
                var host = _session.State.TryGetEntity(attach.HostId);
                if (supporter != null && host != null)
                    AppendLog($"{who}「{_session.Engine.GetCardDef(supporter.CardId).Name}」协同到「{_session.Engine.GetCardDef(host.CardId).Name}」");
                break;
            case DetachSupportCmd detach:
                var detached = _session.State.TryGetEntity(detach.SupporterId);
                if (detached != null)
                    AppendLog($"{who}取消「{_session.Engine.GetCardDef(detached.CardId).Name}」的协同");
                break;
            case FusionSummonCmd fusion:
                var fused = _session.State.TryGetEntity(fusion.EntityId);
                if (fused != null) AppendLog($"{who}融合召唤「{_session.Engine.GetCardDef(fused.CardId).Name}」");
                break;
            case HeroPowerCmd:
                AppendLog($"{who}使用了英雄技能");
                break;
            case TradeCmd tr:
                var te = _session.State.TryGetEntity(tr.EntityId);
                if (te != null) AppendLog($"{who}重铸了「{_session.Engine.GetCardDef(te.CardId).Name}」");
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

    // ======================== AI 驱动与联机专用倒计时 ========================

    private void DriveAiIfNeeded(float dt)
    {
        var st = _session.State;
        if (st.Phase == GamePhase.GameOver || _turnOrderOverlay.Visible) return;

        int? aiSeat = null;
        if (st.PendingChoice is { } choice)
        {
            if (choice.Seat == OpponentSeat) aiSeat = OpponentSeat;
        }
        else if (st.Phase == GamePhase.Mulligan && st.Players[LocalSeat].MulliganDone && !st.Players[OpponentSeat].MulliganDone)
            aiSeat = OpponentSeat;
        else if (st.Phase == GamePhase.Main && st.CurrentTeam == st.Players[OpponentSeat].Team && !st.Players[OpponentSeat].TurnEnded)
            aiSeat = OpponentSeat;

        if (aiSeat == null) return;

        _aiThinkTimer -= dt;
        if (_aiThinkTimer > 0f) return;

        var aiCmd = _ai.Decide(_session.Engine, st, aiSeat.Value);
        _session.Submit(aiCmd);
    }

    private string? SubmitCommand(GameCommand command)
    {
        string? error = _session.Submit(command);
        if (error != null && _online != null) ShowOnlineNotice(error);
        return error;
    }

    private void QueueOnlineAnimation(GameCommand command, IReadOnlyList<GameEvent> events)
    {
        ClearSelection();
        ResetPointerGesture();
        _onlineAnimations.Enqueue((command, events));
    }

    private void ShowOnlineNotice(string message)
    {
        _onlineNotice = message;
        _onlineNoticeUntil = Time.GetTicksMsec() + 4000;
    }

    private void OnOnlineRejected(string message)
    {
        ShowOnlineNotice(message);
        RebuildAllVisuals();
    }

    private void OnOnlineClosed(string message)
    {
        _onlineEndMessage = message;
        _onlineAnimations.Clear();
        _inspectOverlay.HideOverlay();
        _menuOverlay.Visible = _graveyardOverlay.Visible = _fusionOverlay.Visible = false;
        _choiceOverlay.Visible = _evolveOverlay.Visible = _turnOrderOverlay.Visible = _mulliganOverlay.Visible = false;
        _tooltipPanel.Visible = _timerBar.Visible = _onlineNoticeLabel.Visible = false;
        _gameOverTitle.Text = message;
        _gameOverTitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _gameOverTitle.AddThemeFontSizeOverride("font_size", 28);
        _gameOverPrimaryBtn.Text = "返回联机大厅";
        _saveReplayButton.Visible = _saveReplayStatus.Visible = false;
        _gameOverOverlay.Visible = true;
    }

    private void UpdateOnlineSession()
    {
        var online = _online!;
        if (!online.Session.IsClosed) online.Connection.Poll();
        if (online.Session.IsClosed && _session.State.Phase != GamePhase.GameOver && _onlineEndMessage == null)
            OnOnlineClosed(online.Session.CloseReason ?? "联机连接已关闭");
        if (_onlineEndMessage != null) return;

        ulong now = Time.GetTicksMsec();
        online.Session.Tick((int)Math.Min(now - _lastOnlineTick, (ulong)int.MaxValue));
        _lastOnlineTick = now;
        if (_onlineEndMessage != null) return;

        var st = _session.State;
        _timerBar.Visible = st.Phase != GamePhase.GameOver;
        int milliseconds = online.Session.RemainingMilliseconds;
        _timerBar.Value = 100.0 * milliseconds / Math.Max(1, online.Session.ClockDurationMilliseconds);
        _timerFill.BgColor = milliseconds <= 15000 ? StudioMaterials.PopRed : StudioMaterials.TeamACyan;

        string? notice = now < _onlineNoticeUntil ? _onlineNotice : null;
        if (notice == null && online.Session.IsAwaitingCommand) notice = "正在同步操作…";
        if (notice == null && st.Phase == GamePhase.Mulligan && st.Players[LocalSeat].MulliganDone)
            notice = "等待对手换牌…";
        if (notice == null && st.PendingChoice?.Seat == OpponentSeat) notice = "等待对手选择…";
        _onlineNoticeLabel.Visible = notice != null && st.Phase != GamePhase.GameOver;
        _onlineNoticeLabel.Text = notice ?? "";
    }

    private void OnEndTurnPressed()
    {
        var st = _session.State;
        if (OnlineInputBusy || st.Phase != GamePhase.Main || st.PendingChoice != null || st.CurrentTeam != LocalTeam || st.Players[LocalSeat].TurnEnded)
            return;
        SoundManager.Play(this, SfxId.UiClick);
        ClearSelection();
        SubmitCommand(new EndTurnCmd(LocalSeat));
    }

    // ======================== 射线拾取与低开销抗锯齿配置 ========================

    private CardPickArea3D? PickAtScreen(Vector2 screenPos)
    {
        // 第一遍只判定后援区（陷阱/护符/装备/协同）：前场随从的判定体很高，
        // 从斜上方看过去会把后场目标整片挡住（旋风点不到对面后场的元凶）。
        var backrow = RayPickArea(screenPos, AcrylicActors.PickLayerBackrow);
        if (backrow != null) return backrow;
        return RayPickArea(screenPos, uint.MaxValue);
    }

    private CardPickArea3D? RayPickArea(Vector2 screenPos, uint mask)
    {
        var from = _camera.ProjectRayOrigin(screenPos);
        var to = from + _camera.ProjectRayNormal(screenPos) * 45f;
        var q = PhysicsRayQueryParameters3D.Create(from, to);
        q.CollideWithAreas = true;
        q.CollideWithBodies = false;
        q.CollisionMask = mask;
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

    private void TryOpenInspectAtScreen(Vector2 screenPos)
    {
        var picked = PickAtScreen(screenPos);
        if (picked?.Card is not { } card) return;
        if (card.Id.StartsWith("DECK_", StringComparison.Ordinal)
            || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
            || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
            || card.Id.StartsWith("MANA_", StringComparison.Ordinal)
            || card.Id == "END_TURN_3D"
            || card.Id == "HIDDEN")
            return;

        _pointerDown = false;
        _isDragging = false;
        DestroyDragGhost();
        var ent = picked.Kind is PickTargetKind.HandCard or PickTargetKind.BoardEntity
            ? _session.State.TryGetEntity(picked.EntityId)
            : null;
        ClearSelection();
        RebuildAllVisuals();
        SoundManager.Play(this, SfxId.CardSelect);
        _inspectOverlay.ShowCard(card, _session.State, _session.Engine, ent);
    }

    private void UpdateHoverTooltip()
    {
        if (_inspectOverlay.IsOpen || _isDragging || _mulliganOverlay.Visible || _choiceOverlay.Visible || _evolveOverlay.Visible || _graveyardOverlay.Visible || _fusionOverlay.Visible || _menuOverlay.Visible || _gameOverOverlay.Visible)
        {
            _tooltipPanel.Visible = false;
            UpdateEquipmentHoverLink(0);
            return;
        }

        // 移动端仅在手指长按时弹出详情，避免触控抬手后残留虚拟鼠标坐标常驻遮挡画面；PC 端保留即时悬停
        bool isMobile = OS.HasFeature("mobile");
        if (isMobile && !_touchHoldShowing)
        {
            _tooltipPanel.Visible = false;
            UpdateEquipmentHoverLink(_forcedEquipLinkEntityId);
            return;
        }

        var mp = _touchHoldShowing ? _touchHoldScreenPos : GetViewport().GetMousePosition();
        var picked = PickAtScreen(mp);
        UpdateEquipmentHoverLink(picked != null ? picked.EntityId : _forcedEquipLinkEntityId);
        if (picked?.Card is { } card)
        {
            var entity = _session.State.TryGetEntity(picked.EntityId);
            _tooltipTitle.Text = card.Name;
            Color tipAccent = card.Id.StartsWith("DECK_", StringComparison.Ordinal)
                || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
                || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
                || card.Id == "END_TURN_3D"
                ? StudioMaterials.PopYellow
                : card.Id.StartsWith("MANA_", StringComparison.Ordinal)
                    ? StudioMaterials.TeamACyan
                    : StudioMaterials.GetRarityColor(card.Rarity);
            bool isSpecialToken = card.Id.StartsWith("DECK_", StringComparison.Ordinal)
                || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
                || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
                || card.Id.StartsWith("MANA_", StringComparison.Ordinal)
                || card.Id == "END_TURN_3D";
            _tooltipTitle.AddThemeColorOverride("font_color", !isSpecialToken && card.Rarity == Rarity.Common ? Colors.White : tipAccent);
            _tooltipPanel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, tipAccent));
            string metaText = BuildCardMetaLine(card, entity);
            if (entity != null && _equipmentHostMap.TryGetValue(entity.Id, out int eqHostId))
            {
                var hostEnt = _session.State.TryGetEntity(eqHostId);
                string hostName = hostEnt == null ? ""
                    : hostEnt.Zone == Zone.HeroZone
                        ? (_session.State.Players[hostEnt.OwnerSeat].DisplayNameOverride ?? _db.GetHero(_session.State.Players[hostEnt.OwnerSeat].HeroId).Name)
                        : _session.Engine.GetCardDef(hostEnt.CardId).Name;
                if (hostName.Length > 0)
                    metaText = metaText.Length > 0 ? $"{metaText} · 装备于 {hostName}" : $"装备于 {hostName}";
            }
            _tooltipMeta.Text = metaText;
            _tooltipMeta.Visible = metaText.Length > 0;

            var descriptions = new List<string>();
            if (card.Text.Length > 0) descriptions.Add(card.Text);
            if (entity != null)
                foreach (string inheritedId in entity.InheritedCardIds)
                {
                    var inherited = _session.Engine.GetCardDef(inheritedId);
                    if (inherited.Text.Length > 0) descriptions.Add($"{inherited.Name}：{inherited.Text}");
                }
            _tooltipBody.Text = string.Join("\n", descriptions);
            _tooltipBody.Visible = descriptions.Count > 0;

            var callouts = CardInspectOverlay.CollectKeywordCallouts(card, _session.State, _session.Engine, entity);
            _tooltipKeywords.Text = string.Join("\n", callouts.Select(c => $"{c.Title}：{c.Desc}"));
            _tooltipKeywords.Visible = callouts.Count > 0;

            _tooltipPanel.Visible = true;
            var vpSize = GetViewport().GetVisibleRect().Size;
            float px = Mathf.Clamp(mp.X + (_touchHoldShowing ? -_tooltipPanel.Size.X * 0.5f : 22f), 20f, Math.Max(20f, vpSize.X - _tooltipPanel.Size.X - 20f));
            float py = _touchHoldShowing
                ? Mathf.Clamp(mp.Y - _tooltipPanel.Size.Y - 46f, 20f, Math.Max(20f, vpSize.Y - _tooltipPanel.Size.Y - 20f))
                : Mathf.Clamp(mp.Y - 24f, 20f, Math.Max(20f, vpSize.Y - _tooltipPanel.Size.Y - 20f));
            _tooltipPanel.Position = new Vector2(px, py);
        }
        else
        {
            _tooltipPanel.Visible = false;
        }
    }

    private string BuildCardMetaLine(CardDef card, Entity? entity)
    {
        if (card.Id.StartsWith("DECK_", StringComparison.Ordinal)
            || card.Id.StartsWith("GRAVE_", StringComparison.Ordinal)
            || card.Id.StartsWith("EXTRA_", StringComparison.Ordinal)
            || card.Id.StartsWith("MANA_", StringComparison.Ordinal)
            || card.Id == "END_TURN_3D")
            return "";
        if (card.Id == "HIDDEN")
            return "陷阱 · 盖放中";
        if (card.Id.EndsWith("_HP", StringComparison.Ordinal))
            return card.Cost > 0 ? $"{card.Cost}费 · 英雄技能" : "被动 · 英雄技能";
        if (card.Type == CardType.Hero)
            return "英雄 · 传说";

        var parts = new List<string>();
        int cost = entity != null ? _session.Engine.GetCost(_session.State, entity) : card.Cost;
        parts.Add($"{cost}费");
        parts.Add(FormatRarityZh(card.Rarity));

        string kindLabel = card.Type == CardType.Minion
            ? (card.IsFusion ? "融合随从" : "随从")
            : card.SpellKind switch
            {
                SpellKind.Trap => "陷阱",
                SpellKind.Amulet => "护符",
                SpellKind.Equipment => "装备",
                _ => "法术",
            };
        parts.Add(kindLabel);

        if (card.Tribes.Count > 0)
            parts.Add(string.Join(" / ", card.Tribes.Select(FormatTribeZh)));

        return string.Join(" · ", parts);
    }

    private void UpdateEquipmentHoverLink(int hoveredEntityId)
    {
        if (_equipLinkRoot == null) return;
        int eqId = 0, hostId = 0;
        if (hoveredEntityId > 0)
        {
            if (_equipmentHostMap.TryGetValue(hoveredEntityId, out int h))
            {
                eqId = hoveredEntityId;
                hostId = h;
            }
            else if (_hostEquipmentMap.TryGetValue(hoveredEntityId, out int e))
            {
                eqId = e;
                hostId = hoveredEntityId;
            }
        }

        if (eqId <= 0 || hostId <= 0
            || !_entityNodes.TryGetValue(eqId, out var eqNode) || !IsInstanceValid(eqNode)
            || !_entityNodes.TryGetValue(hostId, out var hostNode) || !IsInstanceValid(hostNode))
        {
            _equipLinkRoot.Visible = false;
            return;
        }

        _equipLinkRoot.Visible = true;
        Vector3 start = eqNode.GlobalPosition + new Vector3(0f, 0.72f, 0f);
        Vector3 end = hostNode.GlobalPosition + new Vector3(0f, 0.78f, 0f);
        float flow = (_pulseClock * 0.45f) % 1f;
        int count = _equipLinkBeads.Count;
        for (int i = 0; i < count; i++)
        {
            float t = (i == count - 1) ? 1.0f : ((float)i / (count - 1));
            Vector3 p = start.Lerp(end, t);
            p.Y += Mathf.Sin(t * Mathf.Pi) * 1.35f;
            var bead = _equipLinkBeads[i];
            bead.GlobalPosition = p;
            float wave = 0.85f + 0.30f * Mathf.Sin((t - flow) * Mathf.Pi * 4f);
            float baseScale = i == count - 1 ? 1.40f : 0.92f;
            bead.Scale = new Vector3(baseScale * wave, baseScale * wave, 1.05f);
        }

        var hostEnt = _session.State.TryGetEntity(hostId);
        float ringScale = hostEnt is { Zone: Zone.HeroZone } ? 1.32f : 1.02f;
        _equipLinkTargetRing.GlobalPosition = new Vector3(hostNode.GlobalPosition.X, 0.08f, hostNode.GlobalPosition.Z);
        _equipLinkTargetRing.Scale = new Vector3(ringScale, 1f, ringScale);
    }

    public static string FormatRarityZh(Rarity r) => r switch
    {
        Rarity.Common => "普通",
        Rarity.Rare => "稀有",
        Rarity.Epic => "史诗",
        Rarity.Legendary => "传说",
        Rarity.Mythic => "神话",
        _ => r.ToString(),
    };

    public static string FormatTribeZh(string tribe) => tribe switch
    {
        "Dragon" => "龙",
        "Spellcaster" => "魔法使",
        "Warrior" => "战士",
        "Mech" or "Machine" => "机械",
        "Demon" or "Fiend" => "恶魔",
        "Beast" => "野兽",
        "Undead" or "Zombie" => "亡灵",
        "Psychic" => "超能",
        "Aquatic" or "Aqua" => "水生",
        "Elemental" => "元素",
        "Rock" => "岩石",
        "Reptile" => "爬虫",
        "Divine" => "神",
        "Artifact" => "造物",
        _ => tribe,
    };

    private void ApplyQuality(QualityTier tier)
    {
        GameApp.ApplyRenderSettingsToViewport(GetViewport());
        _worldEnv.Environment = StudioMaterials.CreateStudioEnvironment(tier);
        _keyLight.ShadowEnabled = tier != QualityTier.Low;
        _camera.Attributes = tier == QualityTier.High
            ? new CameraAttributesPractical { DofBlurFarEnabled = true, DofBlurFarDistance = 28f, DofBlurFarTransition = 9f, DofBlurAmount = 0.022f }
            : null;
        _centerBoard?.SetSurfaceOverrideMaterial(0, StudioMaterials.CreatePopPlaymatMaterial());

        if (_probe != null)
        {
            _probe.Visible = tier == QualityTier.High;
            _probe.UpdateMode = ReflectionProbe.UpdateModeEnum.Once;
        }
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
