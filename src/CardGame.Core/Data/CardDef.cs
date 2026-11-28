using System.Text.Json.Serialization;
using CardGame.Core.Effects;

namespace CardGame.Core.Data;

public enum CardType { Minion, Spell, Hero }
public enum SpellKind { Normal, Trap, Amulet }
public enum Rarity { Common, Rare, Epic, Legendary }

/// <summary>引擎内建的静态关键词（不走 DSL）。</summary>
public enum Keyword { Taunt, DivineShield, Rush, Charge, Windfury, Tradeable, Echo, Immune, Stealth, Deathtouch, Lifesteal }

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
    public int CostPerHandCard { get; init; }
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
