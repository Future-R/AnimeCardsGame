using System.Text.Json.Serialization;
using CardGame.Core.Effects;

namespace CardGame.Core.Data;

public enum CardType { Minion, Spell, Hero }
public enum SpellKind { Normal, Trap, Amulet, Equipment, Landmark }
public enum Rarity { Common, Rare, Epic, Legendary, Mythic }

/// <summary>引擎内建的静态关键词（不走 DSL）。</summary>
public enum Keyword { Taunt, DivineShield, Rush, Charge, Windfury, Tradeable, Echo, Immune, Stealth, Deathtouch, Lifesteal, Spellproof, Synergy, CannotAttack }

/// <summary>卡牌静态定义，对应 godot/data/cards/setN.json 中的一项。只读数据，运行时不修改。</summary>
public sealed class CardDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Set { get; init; } = "";
    public CardType Type { get; init; }
    public SpellKind? SpellKind { get; init; }
    public int? Durability { get; init; }
    public Rarity Rarity { get; init; }
    public int Cost { get; init; }
    public int? Attack { get; init; }
    public int? Health { get; init; }
    public List<string> Tribes { get; init; } = new();
    public List<Keyword> Keywords { get; init; } = new();
    /// <summary>爆裂X：剩余法力≥X 时可改为支付 X 并触发 Burst 效果。</summary>
    public int? Burst { get; init; }
    public int? Overload { get; init; }
    public int? SpellDamage { get; init; }
    /// <summary>X连击：每回合可攻击 X 次（有多个 X连击时取最高值）。</summary>
    public int? MultiStrike { get; init; }
    public int CostPerHandCard { get; init; }
    /// <summary>对手每比我方多 1 个随从，法力消耗减少该值（如狂野迅猛龙）。</summary>
    public int CostPerEnemyMinionLead { get; init; }
    /// <summary>对手场上每有 1 个随从，法力消耗减少该值（如魔导电子巨人）。</summary>
    public int CostPerEnemyMinion { get; init; }
    /// <summary>该随从召唤与攻击时不会触发陷阱（如龙战士）。</summary>
    public bool TrapProof { get; init; }
    /// <summary>是否冻结任何受到该随从伤害的角色（如多莉雅德）。</summary>
    public bool FreezeOnDamage { get; init; }
    /// <summary>只能被伤害消灭：效果消灭/牺牲等“消灭”会被忽略，只有生命值降到 0 才进入墓地（如千年龙）。</summary>
    public bool OnlyDiedByDamage { get; init; }
    /// <summary>血之代偿：拥有者召唤随从时用生命支付而非法力（生命消耗 = 该牌法力消耗）。</summary>
    public bool BloodPayment { get; init; }
    /// <summary>受伤时无法攻击（如女看守 迦南）。</summary>
    public bool CannotAttackWhileDamaged { get; init; }
    /// <summary>拥有者的恢复牌与技能改为造成等量伤害（如堕天使护士 蕾菲库儿）。</summary>
    public bool HealsBecomeDamage { get; init; }
    /// <summary>拥有者将牌洗入牌库时数量 +1（如强能雷象）。</summary>
    public bool ShuffleBonus { get; init; }
    public List<string> FusionMaterials { get; init; } = new();
    /// <summary>条件型融合素材规则（如「3个法力消耗7以上的青眼随从融合」）。</summary>
    public List<FusionMaterialRule> FusionRules { get; init; } = new();
    [JsonIgnore]
    public bool IsFusion => FusionMaterials.Count > 0 || FusionRules.Count > 0;

    /// <summary>装备限制的随从种族（如 Warrior / Mech）；为空表示任意英雄或随从可装备。</summary>
    public string? EquipRequireTribe { get; init; }
    /// <summary>是否允许英雄装备；有随从种族限制的装备默认不允许英雄装备。</summary>
    public bool CanEquipHero { get; init; } = true;
    /// <summary>协同后援授予宿主的被动能力。</summary>
    public SynergyDef? Synergy { get; init; }
    [JsonIgnore]
    public bool IsEquipment => Type == CardType.Spell && SpellKind is CardGame.Core.Data.SpellKind.Equipment;
    /// <summary>地标：存放在额外牌组、从额外牌组支付法力打出，永久占据后援区；全局同时只能存在 1 张。</summary>
    [JsonIgnore]
    public bool IsLandmark => Type == CardType.Spell && SpellKind is CardGame.Core.Data.SpellKind.Landmark;

    public IReadOnlyList<FusionMaterialRule> GetExpandedFusionSlots()
    {
        var slots = new List<FusionMaterialRule>();
        foreach (var name in FusionMaterials)
            slots.Add(new FusionMaterialRule { Count = 1, CardName = name });
        foreach (var rule in FusionRules)
        {
            int cnt = Math.Max(1, rule.Count);
            for (int i = 0; i < cnt; i++)
                slots.Add(new FusionMaterialRule
                {
                    Count = 1,
                    CardName = rule.CardName,
                    NameContains = rule.NameContains,
                    CostGte = rule.CostGte,
                    CostLte = rule.CostLte,
                    Tribe = rule.Tribe,
                });
        }
        return slots;
    }

    public string FormatFusionRecipe()
    {
        var parts = new List<string>(FusionMaterials);
        foreach (var rule in FusionRules) parts.Add(rule.Describe());
        return string.Join(" + ", parts);
    }
    public string Text { get; init; } = "";
    /// <summary>卡图路径；允许运行时按卡 ID 兜底补全（旧数据/编辑器漏字段时不至于丢图）。</summary>
    public string Art { get; set; } = "";
    public string ArtSource { get; init; } = "";
    public bool Collectible { get; init; } = true;
    public List<EffectDef> Effects { get; init; } = new();
    public string? Script { get; init; }

    public bool HasTribe(string tribe) => Tribes.Contains(tribe);
    public override string ToString() => $"{Id} {Name}";
}

/// <summary>融合素材匹配规则（可按精确卡名、名称包含、费用区间、种族筛选场上友方随从）。</summary>
public sealed class FusionMaterialRule
{
    public int Count { get; init; } = 1;
    public string? CardName { get; init; }
    public string? NameContains { get; init; }
    public int? CostGte { get; init; }
    public int? CostLte { get; init; }
    public string? Tribe { get; init; }

    public string Describe()
    {
        if (!string.IsNullOrEmpty(CardName))
            return Count > 1 ? $"{Count}×{CardName}" : CardName;
        var parts = new List<string>();
        if (CostGte is { } gte) parts.Add($"费用≥{gte}");
        if (CostLte is { } lte) parts.Add($"费用≤{lte}");
        if (!string.IsNullOrEmpty(NameContains)) parts.Add($"「{NameContains}」");
        if (!string.IsNullOrEmpty(Tribe)) parts.Add(CardDatabase.TribeZhName(Tribe));
        string desc = parts.Count > 0 ? string.Join("", parts) + "随从" : "任意随从";
        return Count > 1 ? $"{Count}×{desc}" : desc;
    }
}

/// <summary>协同后援的静态被动：附着时授予宿主，取消协同时全部移除。</summary>
public sealed class SynergyDef
{
    /// <summary>宿主必须具有的种族；为空表示任意随从。</summary>
    public string? RequireTribe { get; init; }
    public List<Keyword> GrantKeywords { get; init; } = new();
    /// <summary>宿主攻击时无视守护。</summary>
    public bool IgnoreTaunt { get; init; }
    /// <summary>宿主攻击时免疫伤害（含反击与攻击前陷阱伤害）。</summary>
    public bool ImmuneWhileAttacking { get; init; }
    /// <summary>宿主额外攻击次数（取最高值，与 2连击 同类）。</summary>
    public int MultiStrike { get; init; }
    /// <summary>宿主对随从造成伤害时，溢出伤害由敌方英雄承担。</summary>
    public bool Trample { get; init; }
    /// <summary>宿主获得的攻击力加成。</summary>
    public int Atk { get; init; }
    /// <summary>宿主获得的生命上限加成。</summary>
    public int Hp { get; init; }
    /// <summary>宿主造成伤害时冻结受击角色。</summary>
    public bool FreezeOnDamage { get; init; }
}

public sealed class HeroPowerDef
{
    public required string Name { get; init; }
    public int Cost { get; init; } = 2;
    public bool Passive { get; init; }
    public string? PassiveId { get; init; }
    public string Text { get; init; } = "";
    /// <summary>技能图标资源路径（可选，编辑器配置，供 UI 后续使用）。</summary>
    public string Icon { get; init; } = "";
    public List<EffectDef> Effects { get; init; } = new();
}

public sealed class HeroDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Health { get; init; } = 30;
    public string Art { get; init; } = "";
    /// <summary>是否可作为出战英雄选择（false = 只能通过卡牌效果变身获得，如「猫耳魔法使 凯露」）。</summary>
    /// <remarks>序列化时保留该字段以便编辑器可视化编辑；默认 true 的历史数据缺省即视为可选。</remarks>
    public bool Selectable { get; init; } = true;
    public required HeroPowerDef HeroPower { get; init; }
}
