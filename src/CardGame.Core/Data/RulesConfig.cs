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
    public int MaxCopiesPerCard { get; init; } = 2;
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

    /// <summary>待确认 #2：2v2 中嘲讽是否保护整个敌方阵营（默认 true）。</summary>
    public bool TauntProtectsWholeTeam { get; init; } = true;

    /// <summary>待确认 #8：同名陷阱不能同时存在于同一玩家的法术区（默认 true）。</summary>
    public bool UniqueTrapByName { get; init; } = true;

    public RulesConfig Clone() => (RulesConfig)MemberwiseClone();
}
