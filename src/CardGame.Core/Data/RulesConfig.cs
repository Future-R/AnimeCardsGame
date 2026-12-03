namespace CardGame.Core.Data;

/// <summary>
/// 全局规则参数配置（见 docs/01_游戏规则.md 与 docs/07_待确认问题.md）。
/// 所有可调数值与待确认开关集中在此，禁止在引擎逻辑里写魔法常数。
/// </summary>
public sealed class RulesConfig
{
    public const string CoinCardId = "SYS-COIN";

    public int HeroHealth { get; init; } = 30;
    public int DeckSize { get; init; } = 30;
    public int ExtraDeckSize { get; init; } = 10;
    public int MaxCopiesPerCard { get; init; } = 3;
    public int MaxCopiesLegendary { get; init; } = 1;
    public int MaxHandSize { get; init; } = 10;
    public int MaxMana { get; init; } = 10;
    public int MinionSlots { get; init; } = 5;
    public int SpellSlots { get; init; } = 5;
    public int FirstTeamStartHand { get; init; } = 3;
    public int SecondTeamStartHand { get; init; } = 4;
    public int DefaultHeroPowerCost { get; init; } = 2;
    public int TradeCost { get; init; } = 1;
    public int TurnDurationSeconds { get; init; } = 75;
    public int RogueFloor { get; init; }
    public bool RogueOpeningCurse { get; init; }

    /// <summary>待确认 #2：2v2 中嘲讽是否保护整个敌方阵营（默认 true）。</summary>
    public bool TauntProtectsWholeTeam { get; init; } = true;

    /// <summary>待确认 #3：2v2 中同队英雄生命是否相加并共享（默认 true，即 30+30=60）。</summary>
    public bool SharedTeamHealthIn2v2 { get; init; } = true;

    /// <summary>待确认 #8：同名陷阱是否禁止同时存在于同一玩家的法术区（默认 false，允许同名陷阱共存）。</summary>
    public bool UniqueTrapByName { get; init; } = false;

    /// <summary>待确认 #15：回响复制牌的最低费用下限（默认 1，与炉石一致，防止黑魔术少女+千把刀+熟练黑魔术师单回合无限刷属性）。</summary>
    public int EchoMinCost { get; init; } = 1;

    public RulesConfig Clone() => (RulesConfig)MemberwiseClone();
}
