using System.Text.Json.Serialization;
using CardGame.Core.Effects;

namespace CardGame.Core.Data;

public enum CardType { Minion, Spell, Hero }
public enum SpellKind { Normal, Trap, Amulet }
public enum Rarity { Common, Rare, Epic, Legendary }

/// <summary>引擎内建的静态关键词（不走 DSL）。</summary>
public enum Keyword { Taunt, DivineShield, Rush, Charge, Windfury, Tradeable, Echo, Immune, Stealth, Deathtouch, Lifesteal, Spellproof }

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
    /// <summary>是否冻结任何受到该随从伤害的角色（如多莉雅德）。</summary>
    public bool FreezeOnDamage { get; init; }
    public List<string> FusionMaterials { get; init; } = new();
    [JsonIgnore]
    public bool IsFusion => FusionMaterials.Count > 0;
    public string Text { get; init; } = "";
    public string Art { get; init; } = "";
    public string ArtSource { get; init; } = "";
    public bool Collectible { get; init; } = true;
    public List<EffectDef> Effects { get; init; } = new();
    public string? Script { get; init; }

    public bool HasTribe(string tribe) => Tribes.Contains(tribe);
    public override string ToString() => $"{Id} {Name}";
}

public sealed class HeroPowerDef
{
    public required string Name { get; init; }
    public int Cost { get; init; } = 2;
    public bool Passive { get; init; }
    public string? PassiveId { get; init; }
    public string Text { get; init; } = "";
    public List<EffectDef> Effects { get; init; } = new();
}

public sealed class HeroDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public int Health { get; init; } = 30;
    public string Art { get; init; } = "";
    public required HeroPowerDef HeroPower { get; init; }
}
