using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Replay;
using CardGame.Core.Rogue;
using CardGame.Core.Util;

namespace CardGame.Core.Model;

public enum Zone { Deck, Hand, Board, SpellZone, Graveyard, Removed, HeroZone, ExtraDeck, Attached }
public enum GamePhase { Mulligan, Main, GameOver }
public enum ChoiceKind { Discover, DiscardFromHand, EvolveWheel, JoustReroll, SpinWheel }
public enum AttachmentKind { None, Equipment, Support }

[Flags]
public enum KeywordFlags
{
    None         = 0,
    Taunt        = 1 << 0,
    DivineShield = 1 << 1,
    Rush         = 1 << 2,
    Charge       = 1 << 3,
    Windfury     = 1 << 4,
    Tradeable    = 1 << 5,
    Echo         = 1 << 6,
    Immune       = 1 << 7,
    Stealth      = 1 << 8,
    Deathtouch   = 1 << 9,
    Lifesteal    = 1 << 10,
    Spellproof   = 1 << 11,
    Synergy      = 1 << 12,
    CannotAttack = 1 << 13,
}

public static class KeywordFlagsExt
{
    public static KeywordFlags ToFlag(this Keyword kw) => kw switch
    {
        Keyword.Taunt => KeywordFlags.Taunt,
        Keyword.DivineShield => KeywordFlags.DivineShield,
        Keyword.Rush => KeywordFlags.Rush,
        Keyword.Charge => KeywordFlags.Charge,
        Keyword.Windfury => KeywordFlags.Windfury,
        Keyword.Tradeable => KeywordFlags.Tradeable,
        Keyword.Echo => KeywordFlags.Echo,
        Keyword.Immune => KeywordFlags.Immune,
        Keyword.Stealth => KeywordFlags.Stealth,
        Keyword.Deathtouch => KeywordFlags.Deathtouch,
        Keyword.Lifesteal => KeywordFlags.Lifesteal,
        Keyword.Spellproof => KeywordFlags.Spellproof,
        Keyword.Synergy => KeywordFlags.Synergy,
        Keyword.CannotAttack => KeywordFlags.CannotAttack,
        _ => KeywordFlags.None,
    };

    public static KeywordFlags ToFlags(this IEnumerable<Keyword> keywords)
    {
        var flags = KeywordFlags.None;
        foreach (var k in keywords) flags |= k.ToFlag();
        return flags;
    }
}

public sealed class Enchantment
{
    public int Id { get; init; }
    public string SourceCardId { get; init; } = "";
    public int AtkDelta { get; set; }
    public int HpDelta { get; set; }
    public int CostDelta { get; set; }
    public KeywordFlags GrantedKeywords { get; set; }
    public int MultiStrike { get; set; }
    public bool TemporaryThisTurn { get; init; }

    public Enchantment Clone() => (Enchantment)MemberwiseClone();
}

/// <summary>对局中的任意实体（英雄、随从、手牌/牌库中的卡、场上的陷阱/护符）。</summary>
public sealed class Entity
{
    public int Id { get; init; }
    public required string CardId { get; set; }
    public int OwnerSeat { get; set; }
    public Zone Zone { get; set; }
    public int SlotIndex { get; set; } = -1;

    public int BaseCost { get; set; }
    public int BaseAtk { get; set; }
    public int BaseHp { get; set; }
    public int Damage { get; set; }
    public int Armor { get; set; }
    public int Durability { get; set; }

    public KeywordFlags Keywords { get; set; }
    public KeywordFlags InheritedKeywords { get; set; }
    public int BaseMultiStrike { get; set; } = 1;
    public int InheritedMultiStrike { get; set; } = 1;
    public bool IsFrozen { get; set; }
    /// <summary>休眠剩余回合数（0 = 未休眠）。休眠中双方均无法触及，且不受其他卡牌影响。</summary>
    public int DormantTurns { get; set; }
    [JsonIgnore]
    public bool IsDormant => DormantTurns > 0;
    /// <summary>本回合已耗尽攻击次数后才被冻结，需留到下回合结束才解冻。</summary>
    public bool FrozenAfterExhausted { get; set; }
    public bool SummonedThisTurn { get; set; }
    public int AttacksThisTurn { get; set; }
    public bool IsEchoCopy { get; set; }
    public bool PaidBurst { get; set; }
    /// <summary>被消灭效果直接标记死亡（无视剩余生命与圣盾，统一在死亡结算阶段入墓并触发亡语）。</summary>
    public bool IsDestroyed { get; set; }
    /// <summary>最近一次对该随从造成有效伤害或消灭标记的来源座位（用于判定“被对手消灭”）。</summary>
    public int LastDestroyedBySeat { get; set; } = -1;
    /// <summary>失去亡语的复制体（双生精灵）。</summary>
    public bool SuppressDeathrattle { get; set; }
    public int PlayOrder { get; set; }
    /// <summary>陷阱盖伏入场时的全局回合号（规则：陷阱在设置的回合不能发动）。</summary>
    public int PlacedTurnNumber { get; set; } = -1;

    /// <summary>宿主当前装备的装备实体（英雄或随从，0=无）。</summary>
    public int EquipmentId { get; set; }
    /// <summary>协同后援附着的宿主实体（仅被附着的后援自身填写）。</summary>
    public int AttachedToId { get; set; }
    public AttachmentKind AttachmentKind { get; set; }
    /// <summary>宿主身上的协同后援，按附着先后排序（先挂先死）。</summary>
    [JsonInclude]
    public List<int> SupportIds { get; private set; } = new();
    /// <summary>正在攻击的瞬间标记，用于「攻击时免疫伤害」。</summary>
    public bool IsAttacking { get; set; }

    [JsonInclude]
    public List<Enchantment> Enchantments { get; private set; } = new();
    /// <summary>融合继承的效果来源；保留重复项，使同名素材的效果分别触发。</summary>
    [JsonInclude]
    public List<string> InheritedCardIds { get; private set; } = new();
    /// <summary>被本牌效果弃置并记住的牌（如「过期货物专卖商」，供亡语取用）。</summary>
    [JsonInclude]
    public List<string> StoredCardIds { get; private set; } = new();

    public Entity Clone()
    {
        var copy = (Entity)MemberwiseClone();
        copy.InheritedCardIds = new List<string>(InheritedCardIds);
        copy.StoredCardIds = new List<string>(StoredCardIds);
        copy.SupportIds = new List<int>(SupportIds);
        copy.Enchantments = new List<Enchantment>(Enchantments.Count);
        for (int i = 0; i < Enchantments.Count; i++)
            copy.Enchantments.Add(Enchantments[i].Clone());
        return copy;
    }
}

/// <summary>单局对战表现统计（用于肉鸽 Tag Force 6 风格决斗点 DP 评分结算，全整数确定性）。</summary>
public sealed class BattleMetrics
{
    public int TurnsTaken { get; set; }
    public int MinionsPlayed { get; set; }
    public int SpellsPlayed { get; set; }
    public int TrapsTriggered { get; set; }
    public int FusionsSummoned { get; set; }
    public int DamageTaken { get; set; }
    public int DamageDealt { get; set; }
    public int OverkillDamage { get; set; }

    public BattleMetrics Clone() => (BattleMetrics)MemberwiseClone();
}

public sealed class PlayerState
{
    public int Seat { get; init; }
    public int Team { get; init; }
    public required string HeroId { get; set; }
    public int HeroEntityId { get; set; }

    public bool IsAlive { get; set; } = true;
    public bool MulliganDone { get; set; }
    public bool TurnEnded { get; set; }

    public int Mana { get; set; }
    public int MaxMana { get; set; }
    public int OverloadLocked { get; set; }
    public int OverloadNext { get; set; }
    public int FatigueCounter { get; set; }
    public bool HeroPowerUsedThisTurn { get; set; }
    public bool PassiveUsedThisTurn { get; set; }
    /// <summary>城之内「强运」剩余重掷次数（每回合 +1，最多存 5 次）。</summary>
    public int StrongLuckCharges { get; set; }
    public bool PlayedElementalThisTurn { get; set; }
    public bool PlayedElementalLastTurn { get; set; }
    /// <summary>本回合打出过的牌的种族（去重，按首次出现顺序）；用于「传承」判定。</summary>
    public List<string> PlayedTribesThisTurn { get; private set; } = new();
    /// <summary>上回合打出过的牌的种族（去重，按首次出现顺序）。</summary>
    public List<string> PlayedTribesLastTurn { get; private set; } = new();
    /// <summary>本回合是否已解除过协同；为 true 时本回合不能再把随从协同到其他随从上。</summary>
    public bool SupportDetachedThisTurn { get; set; }
    /// <summary>本回合己方随从进化的次数。</summary>
    public int EvolutionsThisTurn { get; set; }
    /// <summary>本局己方随从累计进化次数。</summary>
    public int EvolutionsThisGame { get; set; }
    /// <summary>「优秀素质」：对手**下个回合的下一张**法术/随从牌费用增加（打出即消耗，回合结束未用则作废）。</summary>
    public int NextTurnSpellCostPenalty { get; set; }
    public int NextTurnMinionCostPenalty { get; set; }
    /// <summary>上述惩罚生效的回合号（-1 = 无）。</summary>
    public int CostPenaltyTurn { get; set; } = -1;
    /// <summary>本回合最近一次抉择的来源（用于待兼诗歌剧重放）。</summary>
    public bool HasLastChoice { get; set; }
    public string LastChoiceCardId { get; set; } = "";
    public int LastChoiceEntityId { get; set; }
    public int LastChoiceIndex { get; set; }
    public int LastChoiceTargetId { get; set; }
    public int LastChoiceTurn { get; set; } = -1;
    public int TurnsStarted { get; set; }
    public bool DragonMirrorUsedThisTurn { get; set; }
    /// <summary>上一次结算时的共鸣状态（用于检测“从非共鸣变为共鸣”）。</summary>
    public bool WasResonance { get; set; }
    /// <summary>本局己方造物死亡的累计次数。</summary>
    public int ArtifactsDied { get; set; }
    /// <summary>本回合结束时需要额外抽的牌数（一次性延迟效果，如「创造术」）。</summary>
    public int PendingEndTurnDraws { get; set; }
    /// <summary>本回合结束时需要返回手牌的随从实体（如「星遗物的机忆」召唤的 3/3 复制）。</summary>
    public List<int> PendingEndTurnReturns { get; private set; } = new();

    /// <summary>最后一次对本方英雄造成伤害的来源名称（战败复盘用；无来源时为空）。</summary>
    public string LastHeroDamageSource { get; set; } = "";
    public int LastHeroDamageAmount { get; set; }
    public int LastHeroDamageTurn { get; set; }

    [JsonInclude] public List<int> Deck { get; private set; } = new();
    [JsonInclude] public List<int> ExtraDeck { get; private set; } = new();
    [JsonInclude] public List<int> Hand { get; private set; } = new();
    [JsonInclude] public int[] MinionSlots { get; private set; } = new int[5];
    [JsonInclude] public int[] SpellSlots { get; private set; } = new int[5];
    [JsonInclude] public List<int> Graveyard { get; private set; } = new();
    [JsonInclude] public List<string> SpellsCastHistory { get; private set; } = new();

    /// <summary>肉鸽神器列表（如 R-01..R-12）。</summary>
    [JsonInclude] public List<string> RelicIds { get; private set; } = new();
    /// <summary>已触发过的一次性神器（如 R-04 绯红之王）。</summary>
    [JsonInclude] public List<string> TriggeredOnceRelics { get; private set; } = new();
    /// <summary>肉鸽敌方或 Boss 专属战场规则。</summary>
    [JsonInclude] public List<BattleSpecialRule> SpecialRules { get; private set; } = new();
    /// <summary>可选覆盖英雄技能（用于肉鸽 24 名独立敌人）。</summary>
    public HeroPowerDef? CustomHeroPower { get; set; }
    public string? DisplayNameOverride { get; set; }
    public string? HeroArtOverride { get; set; }
    /// <summary>由「神·强夺」在本局中永久收入肉鸽收藏的卡牌 ID 列表。</summary>
    [JsonInclude] public List<string> StolenToCollectionCardIds { get; private set; } = new();
    [JsonInclude] public BattleMetrics Metrics { get; private set; } = new();

    [JsonConstructor]
    public PlayerState() { }

    public PlayerState(int minionSlots = 5, int spellSlots = 5)
    {
        MinionSlots = new int[minionSlots];
        SpellSlots = new int[spellSlots];
    }

    public PlayerState Clone()
    {
        var copy = (PlayerState)MemberwiseClone();
        copy.Deck = new List<int>(Deck);
        copy.ExtraDeck = new List<int>(ExtraDeck);
        copy.Hand = new List<int>(Hand);
        copy.MinionSlots = (int[])MinionSlots.Clone();
        copy.SpellSlots = (int[])SpellSlots.Clone();
        copy.Graveyard = new List<int>(Graveyard);
        copy.SpellsCastHistory = new List<string>(SpellsCastHistory);
        copy.PendingEndTurnReturns = new List<int>(PendingEndTurnReturns);
        copy.PlayedTribesThisTurn = new List<string>(PlayedTribesThisTurn);
        copy.PlayedTribesLastTurn = new List<string>(PlayedTribesLastTurn);
        copy.RelicIds = new List<string>(RelicIds);
        copy.TriggeredOnceRelics = new List<string>(TriggeredOnceRelics);
        copy.SpecialRules = new List<BattleSpecialRule>(SpecialRules.Count);
        for (int i = 0; i < SpecialRules.Count; i++)
            copy.SpecialRules.Add(SpecialRules[i].Clone());
        copy.StolenToCollectionCardIds = new List<string>(StolenToCollectionCardIds);
        copy.Metrics = Metrics.Clone();
        return copy;
    }
}

/// <summary>可克隆、可哈希的动作队列项（纯数据，不含任何委托引用）。</summary>
public sealed class QueuedAction
{
    public required ActionDef Action { get; init; }
    public int OwnerSeat { get; init; }
    public int SourceEntityId { get; init; }
    public string SourceCardId { get; init; } = "";
    public int ChosenTargetId { get; init; }
    public int DrawnEntityId { get; init; }
    public int PreferredSlot { get; init; } = -1;
    public int AttackerAttackVar { get; init; }
    /// <summary>融合召唤触发携带的素材实体 ID（按使用顺序）。</summary>
    public List<int> FusionMaterialEntityIds { get; init; } = new();

    public QueuedAction Clone() => (QueuedAction)MemberwiseClone();
}

/// <summary>需要玩家决策的挂起选择（发现/选牌弃置）。</summary>
public sealed class PendingChoice
{
    public ChoiceKind Kind { get; init; }
    public int Seat { get; init; }
    public int SourceEntityId { get; init; }
    public string SourceCardId { get; init; } = "";
    public int TargetEntityId { get; init; }
    public int RolledOptionIndex { get; init; } = -1;
    public bool IsRerolled { get; init; }
    public string JoustScriptName { get; init; } = "";
    public int JoustMyCost { get; init; }
    public int JoustEnemyCost { get; init; }
    public bool JoustWon { get; init; }
    public DiscoverThen DiscoverAction { get; init; }
    public ActionDef? DiscoverDefinition { get; init; }
    /// <summary>发现并获取的牌同时记入肉鸽收藏（如「神·强夺」）。</summary>
    public bool DiscoverAddsToCollection { get; init; }
    public KeywordFlags GiveKeywords { get; init; }
    public int PreferredSlot { get; init; } = -1;
    public List<string> OptionLabels { get; init; } = new();
    public List<string> OptionCardIds { get; init; } = new();
    public List<int> OptionEntityIds { get; init; } = new();

    public int OptionCount => OptionLabels.Count > 0
        ? OptionLabels.Count
        : Math.Max(OptionCardIds.Count, OptionEntityIds.Count);

    public PendingChoice Clone() => new()
    {
        Kind = Kind,
        Seat = Seat,
        SourceEntityId = SourceEntityId,
        SourceCardId = SourceCardId,
        TargetEntityId = TargetEntityId,
        RolledOptionIndex = RolledOptionIndex,
        IsRerolled = IsRerolled,
        JoustScriptName = JoustScriptName,
        JoustMyCost = JoustMyCost,
        JoustEnemyCost = JoustEnemyCost,
        JoustWon = JoustWon,
        DiscoverAction = DiscoverAction,
        DiscoverDefinition = DiscoverDefinition,
        DiscoverAddsToCollection = DiscoverAddsToCollection,
        GiveKeywords = GiveKeywords,
        PreferredSlot = PreferredSlot,
        OptionLabels = new List<string>(OptionLabels),
        OptionCardIds = new List<string>(OptionCardIds),
        OptionEntityIds = new List<int>(OptionEntityIds),
    };
}

/// <summary>
/// 完整确定性对局状态。所有实体按递增 Id 存于紧凑列表（下标 = Id - 1），
/// 彻底杜绝 Dictionary 遍历顺序不确定性，并使 AI 模拟所需的 Clone() 极低开销。
/// </summary>
public sealed class GameState
{
    private List<Entity> _entities = new();

    public RulesConfig Config { get; private set; }
    public GamePhase Phase { get; set; } = GamePhase.Mulligan;
    public int FirstTeam { get; set; }
    public int CurrentTeam { get; set; }
    public int TurnNumber { get; set; }
    /// <summary>null = 进行中；-1 = 平局；0/1 = 获胜队伍。</summary>
    public int? WinningTeam { get; set; }
    /// <summary>胜负原因（正常血量击杀为空；特殊胜利写卡名，如「被封印的艾克佐迪亚」），用于战报/死因文案。</summary>
    public string WinReason { get; set; } = "";

    public DeterministicRng Rng { get; internal set; }
    public int NextPlayOrder { get; set; } = 1;
    public int NextEnchantmentId { get; set; } = 1;

    public PlayerState[] Players { get; private set; }
    public PendingChoice? PendingChoice { get; set; }
    public List<QueuedAction> ActionQueue { get; private set; } = new();
    public List<string> DeadMinionCardIds { get; private set; } = new();
    /// <summary>地标锁定：打出地标的座位（-1 = 无锁定）。</summary>
    public int LandmarkLockSeat { get; set; } = -1;
    /// <summary>地标锁定到期回合（该回合结束时解锁）。</summary>
    public int LandmarkLockExpireTurn { get; set; } = -1;

    public IReadOnlyList<Entity> Entities => _entities;
    internal ReplayEntityStats[]? ReplayStats { get; private set; }
    internal bool[]? ReplayHiddenZones { get; private set; }

    internal static GameState FromReplay(RulesConfig config, ReplayFrame frame) => new(
        config,
        new DeterministicRng(frame.RngState[0], frame.RngState[1], frame.RngState[2], frame.RngState[3]),
        frame.Players.Select(p => p.Clone()).ToArray())
    {
        Phase = frame.Phase,
        FirstTeam = frame.FirstTeam,
        CurrentTeam = frame.CurrentTeam,
        TurnNumber = frame.TurnNumber,
        WinningTeam = frame.WinningTeam,
        WinReason = frame.WinReason,
        NextPlayOrder = frame.NextPlayOrder,
        NextEnchantmentId = frame.NextEnchantmentId,
        PendingChoice = frame.PendingChoice?.Clone(),
        ActionQueue = frame.ActionQueue.Select(action => action.Clone()).ToList(),
        DeadMinionCardIds = new List<string>(frame.DeadMinionCardIds),
        _entities = frame.Entities.Select(e => e.Clone()).ToList(),
        ReplayStats = frame.Stats,
        ReplayHiddenZones = frame.RevealEnemyHiddenZones,
    };

    public GameState(RulesConfig config, ulong seed, PlayerState[] players)
    {
        Config = config;
        Rng = new DeterministicRng(seed);
        Players = players;
    }

    private GameState(RulesConfig config, DeterministicRng rng, PlayerState[] players)
    {
        Config = config;
        Rng = rng;
        Players = players;
    }

    public Entity CreateEntity(string cardId, int ownerSeat, Zone zone)
    {
        int id = _entities.Count + 1;
        var entity = new Entity { Id = id, CardId = cardId, OwnerSeat = ownerSeat, Zone = zone };
        _entities.Add(entity);
        return entity;
    }

    public Entity GetEntity(int id)
    {
        if (id <= 0 || id > _entities.Count)
            throw new ArgumentOutOfRangeException(nameof(id), $"无效实体 ID：{id}");
        return _entities[id - 1];
    }

    public Entity? TryGetEntity(int id) => id > 0 && id <= _entities.Count ? _entities[id - 1] : null;

    public GameState Clone()
    {
        var clonedPlayers = new PlayerState[Players.Length];
        for (int i = 0; i < Players.Length; i++)
            clonedPlayers[i] = Players[i].Clone();

        var clone = new GameState(Config.Clone(), Rng.Clone(), clonedPlayers)
        {
            Phase = Phase,
            FirstTeam = FirstTeam,
            CurrentTeam = CurrentTeam,
            TurnNumber = TurnNumber,
            WinningTeam = WinningTeam,
            NextPlayOrder = NextPlayOrder,
            NextEnchantmentId = NextEnchantmentId,
            PendingChoice = PendingChoice?.Clone(),
            LandmarkLockSeat = LandmarkLockSeat,
            LandmarkLockExpireTurn = LandmarkLockExpireTurn,
            ActionQueue = new List<QueuedAction>(ActionQueue.Count),
            DeadMinionCardIds = new List<string>(DeadMinionCardIds),
            _entities = new List<Entity>(_entities.Count),
        };
        for (int i = 0; i < ActionQueue.Count; i++)
            clone.ActionQueue.Add(ActionQueue[i].Clone());
        for (int i = 0; i < _entities.Count; i++)
            clone._entities.Add(_entities[i].Clone());
        return clone;
    }
}
