using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Data;

namespace CardGame.Core.Effects;

// 效果 DSL 的数据模型，规范见 docs/03_卡牌数据规范.md。
// 这些类型只描述"做什么"，执行逻辑在 Rules/Effects 的解释器中实现（M2）。

public enum Trigger
{
    Battlecry, Deathrattle, OnDiscard, Burst, ChooseOne, OnSpellCastFriendly, AfterSelfAttack,
    TurnStartSelf, TurnEndSelf, OnAmuletTick, OnAmuletExpire, Aura,
    TrapEnemyMinionAttacks, TrapHeroAttacked, OnPlaySpell, HeroPower, TrapMinionSummoned, TrapEnemyMinionPlayed,
    TrapFriendlyMinionDestroyedByEnemy, OnHealedSelf, OnCardAddedToHand,
    /// <summary>任意随从（双方）获得治疗时。</summary>
    OnAnyMinionHealed,
    /// <summary>己方随从受到溢出的治疗时（治疗量超过缺失生命；满血被治疗也算全额溢出）。</summary>
    OnFriendlyMinionOverhealed,
    /// <summary>任意一方进行融合召唤时。</summary>
    OnFusionSummon,
    /// <summary>任意一方回合结束时（护符类，例如危险机器6型）。</summary>
    TurnEndAny,
    /// <summary>该随从受到伤害后（伤害结算完成、未死亡时）。</summary>
    OnDamagedSelf,
    /// <summary>己方随从进入墓地时（不含自身死亡）。</summary>
    OnFriendlyMinionDied,
    /// <summary>敌方英雄受到伤害时（结算前，可用于减伤/免疫）。</summary>
    TrapHeroDamaged,
    /// <summary>己方「鹰身」随从离开战场时（死亡/回手/回牌库/融合）。</summary>
    TrapFriendlyHarpieLeftBoard,
    /// <summary>己方召唤机械随从时。</summary>
    TrapFriendlyMechSummoned,
    /// <summary>任意一方随从登场时（队列携带登场随从的实体 ID）。</summary>
    OnAnyMinionSummoned,
    /// <summary>任意一方随从死亡时（队列携带死亡随从的实体 ID）。</summary>
    OnAnyMinionDied,
    /// <summary>己方打出任意造物牌（随从或法术）时。</summary>
    OnPlayArtifact,
    /// <summary>己方打出造物随从时。</summary>
    OnPlayArtifactMinion,
    /// <summary>己方从非共鸣变为共鸣时。</summary>
    OnResonanceGained,
    /// <summary>己方休眠随从苏醒时。</summary>
    OnDormantWake,
    /// <summary>协同后援的宿主攻击后（后援自身的效果）。</summary>
    OnHostAttack,
    /// <summary>任意一方打出元素随从时（队列携带该随从实体）。</summary>
    OnAnyElementalMinionPlayed,
    /// <summary>己方完成一次抉择时。</summary>
    OnChooseOne,
    /// <summary>任意一方随从完成进化时（队列携带该随从实体）。</summary>
    OnMinionEvolved,
    /// <summary>己方弃置任意一张手牌时（队列携带被弃牌实体 ID，如「玛克扎尔的小鬼」）。</summary>
    OnFriendlyDiscard,
    /// <summary>己方回合结束时，这张牌仍在手牌中。</summary>
    TurnEndInHand,
}

public enum Who { Self, Chosen, All, Random, Drawn, Discovered, Source }
public enum Side { Friendly, Enemy, Any, Teammate }
public enum TargetKind { Minion, Hero, Character, Card, Support, Equipment, BoardCard, Backrow }
public enum ZoneFilter { Board, Hand, Deck, Graveyard, SpellZone, Anywhere, Attached, BoardAll, Backrow }
public enum Pool { SpellsCastThisGame, DeadMinionsThisGame, AllCards, MythicCards }
public enum Pick { Random, LowestCost, Chosen, HandOrder }
public enum Scope { Friendly, Enemy, Both }
public enum DiscoverThen { AddCopyToHand, AddToHand, Summon, SummonCopy, ShuffleCopiesIntoDeck, SetTrap, ShuffleIntoDeck, Discard, PutInHandGraveyardDeck, Cast }

public enum ActionOp
{
    Damage, SplitDamage, Destroy, Heal, Buff, SwapAtkHp, SwapWithTarget, GiveKeyword, GiveMultiStrike, Evolve, Freeze, Draw, Discover, Summon,
    AddToHand, Discard, GainArmor, GainControl, CostModifier, DisableTraps, ReturnToHand, Prevent,
    RedirectAttack, EchoCopy, CheckEnemyMinionPlayedTraps, Script, WinGame, SetCost,
    /// <summary>恢复法力（不超过上限）。</summary>
    GainMana,
    /// <summary>将指定卡（按卡名/ID，可随机取不重复的若干种）洗入己方牌库。</summary>
    ShuffleIntoDeck,
    /// <summary>安排本回合结束时抽牌（一次性的延迟效果）。</summary>
    ScheduleEndTurnDraw,
}

public sealed class EffectDef
{
    [JsonConverter(typeof(TriggerListConverter))]
    public List<Trigger> Trigger { get; init; } = new();
    public ConditionDef? Condition { get; init; }
    public SelectorDef? Target { get; init; }
    public List<ActionDef> Actions { get; init; } = new();
    public List<ChooseOptionDef>? Options { get; init; }
}

public sealed class ChooseOptionDef
{
    public string Text { get; init; } = "";
    public List<ActionDef> Actions { get; init; } = new();

    internal bool UsesChosenTarget => Actions.Any(action => action.UsesChosenTarget);
}

public sealed class SelectorDef
{
    public Who Who { get; init; } = Who.All;
    public int? Count { get; init; }
    public Side? Side { get; init; }
    public TargetKind? Kind { get; init; }
    public ZoneFilter? Zone { get; init; }
    public Pool? Pool { get; init; }
    public string? Tribe { get; init; }
    /// <summary>排除指定种族（如「对所有非龙随从造成 6 点伤害」）。</summary>
    public string? ExcludeTribe { get; init; }
    public Keyword? Keyword { get; init; }
    public string? CardName { get; init; }
    public string? ExcludeCardName { get; init; }
    public bool? NormalMinion { get; init; }
    public string? NameContains { get; init; }
    /// <summary>卡面文字包含（支持用 | 分隔多个词，任一命中即可；用于「具有治疗的法术」）。</summary>
    public string? TextContains { get; init; }
    public int? CostGte { get; init; }
    public int? CostLte { get; init; }
    /// <summary>当前攻击力不小于 / 不大于（按引擎实时攻击力，含强化与光环）。</summary>
    public int? AtkGte { get; init; }
    public int? AtkLte { get; init; }
    public CardType? Type { get; init; }
    public bool ExcludeSelf { get; init; }
    public bool? DamagedOnly { get; init; }
}

public sealed class ConditionDef
{
    public bool ElementalChain { get; init; }
    /// <summary>传承：上回合打出过的牌中，有与本牌相同的种族标签（任一交集即触发）。</summary>
    public bool Inheritance { get; init; }
    public bool HasEmptyMinionSlot { get; init; }
    public SelectorDef? Has { get; init; }
    public ConditionDef? Not { get; init; }
    public List<ConditionDef>? All { get; init; }
    /// <summary>共鸣：己方牌库剩余张数为偶数。</summary>
    public bool Resonance { get; init; }
    /// <summary>当前是否为己方回合。</summary>
    public bool YourTurn { get; init; }
    /// <summary>手牌中是否有衍生物（collectible=false 的牌）。</summary>
    public bool HasTokenInHand { get; init; }
    /// <summary>本回合己方进化次数 ≥ 指定值。</summary>
    public int? EvolutionsThisTurnGte { get; init; }
    /// <summary>本局己方累计进化次数 ≥ 指定值。</summary>
    public int? EvolutionsThisGameGte { get; init; }
}

public sealed class ActionDef
{
    public ActionOp Op { get; init; }
    public ConditionDef? If { get; init; }
    public ValueDef? Amount { get; init; }
    public SelectorDef? Target { get; init; }
    public SelectorDef? Filter { get; init; }
    public SelectorDef? From { get; init; }
    public SelectorDef? To { get; init; }
    public Keyword? Keyword { get; init; }
    public List<Keyword>? GiveKeywords { get; init; }
    public int? Atk { get; init; }
    public int? Hp { get; init; }
    public int? Count { get; init; }
    public string? CardId { get; init; }
    /// <summary>按卡名引用（用于衍生物/同名卡，避免硬编码生成 ID）。</summary>
    public string? CardName { get; init; }
    /// <summary>AddToHand / Discover 生成或移动后的法力消耗覆盖（如鹰身先知变为0费）。</summary>
    public int? Cost { get; init; }
    /// <summary>Discover / AddToHand 生成或移动后追加的费用修正附魔（如千年天平 -1 费）。</summary>
    public int? CostDelta { get; init; }
    public DiscoverThen? Then { get; init; }
    public List<ActionDef>? ThenActions { get; init; }
    public Pick? Pick { get; init; }
    public Scope? Scope { get; init; }
    public bool Spell { get; init; }
    /// <summary>Buff 是否仅持续到当前回合结束。</summary>
    public bool Temporary { get; init; }
    /// <summary>在逆向区域移动（如墓地→战场、战场→手牌、手牌→牌库）时显式保留强化。</summary>
    public bool KeepEnchantments { get; init; }
    /// <summary>Script 动作的脚本名。</summary>
    public string? Name { get; init; }
    /// <summary>Summon 时召唤出的随从进入休眠的回合数（0 = 不休眠）。</summary>
    public int? DormantTurns { get; init; }
    /// <summary>ShuffleIntoDeck 时可供随机挑选的卡名列表（按 count 取不重复的项）。</summary>
    public List<string>? CardNames { get; init; }

    internal bool UsesChosenTarget => Target?.Who == Who.Chosen
        || From?.Who == Who.Chosen
        || To?.Who == Who.Chosen
        || ThenActions?.Any(action => action.UsesChosenTarget) == true;
}

/// <summary>数值：JSON 中可写整数，或 {base, bonusIf, bonus} / {var}。</summary>
[JsonConverter(typeof(ValueDefConverter))]
public sealed class ValueDef
{
    public int Base { get; init; }
    public ConditionDef? BonusIf { get; init; }
    public int Bonus { get; init; }
    /// <summary>运行时变量名，如 AttackerAttack。</summary>
    public string? Var { get; init; }

    public static implicit operator ValueDef(int v) => new() { Base = v };
}

internal sealed class ValueDefConverter : JsonConverter<ValueDef>
{
    internal sealed class Dto
    {
        public int Base { get; init; }
        public ConditionDef? BonusIf { get; init; }
        public int Bonus { get; init; }
        public string? Var { get; init; }
    }

    public override ValueDef Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number) return new ValueDef { Base = reader.GetInt32() };
        var dto = JsonSerializer.Deserialize<Dto>(ref reader, options) ?? throw new JsonException("数值为空");
        return new ValueDef { Base = dto.Base, BonusIf = dto.BonusIf, Bonus = dto.Bonus, Var = dto.Var };
    }

    public override void Write(Utf8JsonWriter writer, ValueDef value, JsonSerializerOptions options)
    {
        if (value.BonusIf == null && value.Var == null && value.Bonus == 0) { writer.WriteNumberValue(value.Base); return; }
        JsonSerializer.Serialize(writer, new Dto { Base = value.Base, BonusIf = value.BonusIf, Bonus = value.Bonus, Var = value.Var }, options);
    }
}

/// <summary>trigger 可写成单个字符串或字符串数组。</summary>
internal sealed class TriggerListConverter : JsonConverter<List<Trigger>>
{
    public override List<Trigger> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return new List<Trigger> { JsonSerializer.Deserialize<Trigger>(ref reader, options) };
        return JsonSerializer.Deserialize<List<Trigger>>(ref reader, options) ?? new();
    }

    public override void Write(Utf8JsonWriter writer, List<Trigger> value, JsonSerializerOptions options)
    {
        if (value.Count == 1) JsonSerializer.Serialize(writer, value[0], options);
        else JsonSerializer.Serialize(writer, value, options);
    }
}
