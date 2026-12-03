using System;
using System.Collections.Generic;
using CardGame.Core.Data;

namespace CardGame.Core.Rogue;

public enum RunPhase
{
    OpeningInitialPacks, // 开局开 4 包角色包
    ChooseEnemy,         // 8 关地图：选择敌人与整理卡组
    InBattle,            // 战斗进行中
    BattleReward,        // 战后结算 DP + 发现神话牌(奇)/神器(偶)
    OpeningRewardPacks,  // 开战后奖励卡包（角色包 + 敌人包）
    Shop,                // 关间中场牌店
    OpeningShopPack,     // 在牌店购买补充包后的 3D 开包环节（开完回到 Shop）
    Victory,             // 第 8 关通关结算
    Defeat,              // 战败结算
}

public sealed class FloorNodeState
{
    public int Floor { get; set; }
    /// <summary>本层随机生成的候选敌人 ID（第 1 关和第 8 关 1 名，第 2~7 关 2 名二选一）。</summary>
    public List<string> CandidateEnemyIds { get; set; } = new();
    public string? ChosenEnemyId { get; set; }
    public bool Cleared { get; set; }
}

public sealed class PackCardPull
{
    public required string CardId { get; set; }
    public bool ConvertedToDp { get; set; }
    public int DustDp { get; set; }
    public bool WasGuaranteedRare { get; set; }
}

public sealed class PackOpenResult
{
    public required string PackId { get; set; }
    public required string PackName { get; set; }
    public BoosterPackKind Kind { get; set; }
    public string CoverArt { get; set; } = "";
    public string AccentColor { get; set; } = "#00D8FF";
    public List<PackCardPull> Pulls { get; set; } = new();
    public int TotalDustDp { get; set; }
}

public sealed class DpBreakdownItem
{
    public required string Label { get; set; }
    public int Amount { get; set; }
}

public sealed class DpReport
{
    public int Floor { get; set; }
    public string EnemyName { get; set; } = "";
    public List<DpBreakdownItem> Items { get; set; } = new();
    public int TotalDp { get; set; }
}

public sealed class ShopCardOffer
{
    public required string CardId { get; set; }
    public int BasePrice { get; set; }
    public int FinalPrice { get; set; }
    public bool Sold { get; set; }
}

public sealed class ShopPackOffer
{
    public required string PackId { get; set; }
    public int BasePrice { get; set; }
    public int FinalPrice { get; set; }
    public bool Sold { get; set; }
    /// <summary>是否为限时 5 折的特价包（牌店最左侧那包）。</summary>
    public bool HalfPrice { get; set; }
}

public sealed class ShopRelicOffer
{
    public required string RelicId { get; set; }
    public int BasePrice { get; set; }
    public int FinalPrice { get; set; }
    public bool Sold { get; set; }
}

public sealed class ShopState
{
    public int FloorAfter { get; set; }
    public int RefreshCount { get; set; }
    public int FreeRefreshesRemaining { get; set; }
    /// <summary>本次牌店的活动折扣（减免百分比）：第一关打完后的牌店开业酬宾 8 折 = 20，仅作用于单卡与补充包，神器不打折。</summary>
    public int SaleOffPct { get; set; }
    public List<ShopCardOffer> Cards { get; set; } = new();
    public List<ShopPackOffer> Packs { get; set; } = new();
    public List<ShopRelicOffer> Relics { get; set; } = new();
}

public sealed class PendingRewardState
{
    public int Floor { get; set; }
    public string EnemyId { get; set; } = "";
    public string EnemyName { get; set; } = "";
    public DpReport DpReport { get; set; } = new();
    public bool IsMythicOffer { get; set; }
    /// <summary>奇数关发现神话牌 ID 列表，偶数关发现神器 ID 列表。</summary>
    public List<string> OfferIds { get; set; } = new();
    public bool DiscoveryClaimed { get; set; }
    public string? ClaimedId { get; set; }
    public List<string> StolenCardIds { get; set; } = new();
    public List<string> RewardPackIds { get; set; } = new();
}

/// <summary>战败复盘快照：对手信息、死因与本局统计。</summary>
public sealed class DefeatReport
{
    public int Floor { get; set; }
    public string EnemyId { get; set; } = "";
    public string EnemyName { get; set; } = "";
    public string EnemyTitle { get; set; } = "";
    public string EnemyHeroId { get; set; } = "";
    public string EnemyAvatarArt { get; set; } = "";
    public string EnemyHeroPowerName { get; set; } = "";
    public string EnemyHeroPowerText { get; set; } = "";
    public bool EnemyHeroPowerPassive { get; set; }
    public int EnemyHeroPowerCost { get; set; }
    public int EnemyHpLeft { get; set; }
    public int PlayerHp { get; set; }
    public int PlayerMaxHp { get; set; }
    /// <summary>死因描述（最后一击来源/回合）。</summary>
    public string Cause { get; set; } = "";
    public int TurnNumber { get; set; }
    public int TurnsTaken { get; set; }
    public int MinionsPlayed { get; set; }
    public int SpellsPlayed { get; set; }
    public int TrapsTriggered { get; set; }
    public int FusionsSummoned { get; set; }
    public int DamageDealt { get; set; }
    public int DamageTaken { get; set; }
    public int OverkillDamage { get; set; }
    public int DeckCardCount { get; set; }
}

/// <summary>单轮肉鸽冒险完整状态（支持 JSON 持久化至 user://run.json 并跨进程确定性续关）。</summary>
public sealed class RunState
{
    public const int TotalFloors = 8;
    public const int MaxDecks = 4;

    public ulong Seed { get; set; }
    public uint RngS0 { get; set; }
    public uint RngS1 { get; set; }
    public uint RngS2 { get; set; }
    public uint RngS3 { get; set; }

    public string HeroId { get; set; } = "H-KAIBA";
    public int Ascension { get; set; }
    /// <summary>胜利结算后尚未恢复的伤害，进入下一场决斗时从新的生命上限扣除。</summary>
    public int CarriedDamage { get; set; }
    public RunPhase Phase { get; set; } = RunPhase.OpeningInitialPacks;
    public int CurrentFloor { get; set; } = 1;
    public int DuelPoints { get; set; }
    public int TotalDpEarned { get; set; }
    public int BattlesWon { get; set; }

    /// <summary>冒险技能带来的永久生命上限加成（如杏子「神圣庇护」），每场决斗开始时叠加。</summary>
    public int HeroHealthBonus { get; set; }

    /// <summary>「神圣庇护」最近一次已结算的场次序号（防止同一场重复进入战斗时重复加成）。</summary>
    public int HolySanctuaryAppliedIndex { get; set; }

    /// <summary>玩家当前拥有的卡牌收藏（CardId → 持有张数）。</summary>
    public Dictionary<string, int> Collection { get; set; } = new(StringComparer.Ordinal);
    public List<string> OwnedRelicIds { get; set; } = new();
    /// <summary>冒险中最多可构筑 4 套卡组，共享同一收藏。</summary>
    public List<DeckDefinition> Decks { get; set; } = new();
    public int ActiveDeckIndex { get; set; }

    /// <summary>8 关地图节点（下标 0..7 对应第 1..8 关）。</summary>
    public List<FloorNodeState> Floors { get; set; } = new();
    public string? ActiveEnemyId { get; set; }
    /// <summary>最近一次战败的复盘快照（仅 Defeat 阶段有效）。</summary>
    public DefeatReport? Defeat { get; set; }

    /// <summary>待开启的补充包队列（开局 4 包、战后奖励包、牌店刚买的包）。</summary>
    public List<string> PendingPackIds { get; set; } = new();
    public PackOpenResult? LastOpenedPack { get; set; }
    public PendingRewardState? PendingReward { get; set; }
    public ShopState? CurrentShop { get; set; }
    public int BattleIndexCounter { get; set; }

    /// <summary>牌组张数上限：1~2 关 10 张、3~4 关 20 张、5~6 关 30 张、7~8 关 40 张。</summary>
    public static int GetRequiredDeckSize(int floor) => floor switch
    {
        <= 2 => 10,
        <= 4 => 20,
        <= 6 => 30,
        _ => 40,
    };

    /// <summary>英雄基础生命：第 1 关 15 点，每关 +5（第 8 关 50）。牌组张数见 GetRequiredDeckSize。</summary>
    public static int GetHeroBaseHealth(int floor) => 15 + Math.Clamp(floor - 1, 0, 7) * 5;
}

/// <summary>元进度（跨局持久化到 user://meta.json）：解锁英雄、战绩统计与图鉴记录。</summary>
public sealed class RogueMetaProgress
{
    public int TotalRuns { get; set; }
    public int TotalVictories { get; set; }
    public int HighestFloorReached { get; set; }
    public int TotalDpLifetime { get; set; }
    public List<string> UnlockedHeroIds { get; set; } = new() { "H-KAIBA", "H-YUGI", "H-JOEY", "H-ANZU" };
    public List<string> DiscoveredRelicIds { get; set; } = new();
    public List<string> DiscoveredMythicIds { get; set; } = new();
    public List<string> ClearedHeroIds { get; set; } = new();
    public Dictionary<string, int> UnlockedAscensionByHero { get; set; } = new(StringComparer.Ordinal);

    public int GetUnlockedAscension(string heroId)
    {
        int oldProgress = ClearedHeroIds.Contains(heroId) ? 1 : 0;
        int recorded = UnlockedAscensionByHero.GetValueOrDefault(heroId);
        return Math.Clamp(Math.Max(oldProgress, recorded), 0, RogueAscension.MaxLevel);
    }
}
