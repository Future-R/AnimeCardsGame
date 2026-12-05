using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Data;
using CardGame.Core.Effects;

namespace CardGame.Core.Rogue;

/// <summary>肉鸽 12 神器的核心规则类型（与 godot/data/rogue/relics.json 一一对应）。</summary>
public enum RelicEffectKind
{
    DoubleBattlecry,       // 华丽登场：登场额外触发一次
    DoubleDeathrattle,     // 华丽谢幕：亡语额外触发一次
    ExtraDeckCopy,         // 扩容：同名卡可多放一张
    SkipEnemyFirstTurn,    // 绯红之王：跳过对方的第一个回合
    OverloadAllTargets,    // 超载：选择目标的效果改为对所有目标使用
    DoubleHeroHealth,      // 健壮：决斗开始时，生命和上限变为两倍
    NormalMinionsPlus3,    // 凡人的意志：通常随从获得+3/+3
    DragonMirror,          // 龙之镜：每回合第一次打出龙随从时，将一张法力消耗-4的复制置入手牌
    DarkMagicianRelic,     // 黑魔导：法术法力消耗-1，法术伤害+1
    MillenniumEye,         // 千年眼：对方的手牌和陷阱始终对你展示
    MillenniumScale,       // 千年天平：回合开始时，发现一张可作为你额外牌库中融合素材的随从，其法力消耗-1
    CallOfTheHaunted,      // 活死人的呼声：从手牌打出随从后，触发亡语
    MillenniumRod,         // 千年锡杖：法力消耗大于5的随从进入手牌时，法力消耗变为5
    TrapMaster,            // 陷阱大师：决斗开始时发现一个陷阱并设置；你的陷阱触发时，对随机敌人造成3点法术伤害
    WildNature,            // 狂野凶猛的大自然：使用野兽牌时抽一张牌，抽到野兽则使其获得+2/+2
}

public sealed class RelicDef
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = "";
    public string Icon { get; init; } = "";
    public RelicEffectKind EffectKind { get; init; }
    public int ShopPrice { get; init; } = 220;
}

/// <summary>肉鸽敌方特殊规则类型（如开局场上自带随从、每回合额外抽牌、开局额外护甲/法力上限等）。</summary>
public enum BattleSpecialRuleKind
{
    StartWithMinion,
    ExtraDrawPerTurn,
    StartArmor,
    StartMaxManaBonus,
}

public sealed class BattleSpecialRule
{
    public BattleSpecialRuleKind Kind { get; init; }
    public string? CardId { get; init; }
    public string? CardName { get; init; }
    public int Amount { get; init; } = 1;
    public string Description { get; init; } = "";

    public BattleSpecialRule Clone() => (BattleSpecialRule)MemberwiseClone();
}

/// <summary>肉鸽敌人 AI 性格与难度参数（全整数运算，严格确定性）。</summary>
public sealed class AiProfile
{
    public string Name { get; init; } = "标准";
    /// <summary>场面随从评分权重百分比（100=标准）。</summary>
    public int BoardWeightPct { get; init; } = 100;
    /// <summary>打脸与血差评分权重百分比（100=标准，越高越激进）。</summary>
    public int AggroWeightPct { get; init; } = 100;
    /// <summary>手牌资源评分权重百分比（100=标准）。</summary>
    public int HandWeightPct { get; init; } = 100;
    /// <summary>失误率（0~100，按确定性 RNG 决定该步是否选次优/随机动作）。</summary>
    public int MistakePercent { get; init; } = 0;
    /// <summary>发现/抉择时是否逐项模拟寻找最优解（false 则随机选择）。</summary>
    public bool SmartDiscover { get; init; } = true;

    public AiProfile Clone() => (AiProfile)MemberwiseClone();
}

/// <summary>肉鸽英雄冒险技能类型。</summary>
public enum AdventureSkillKind
{
    ExtraEnemyPackOnWin,     // 城之内：打败敌人后，多开一包敌人包
    WealthyMerchant,         // 旧海马：初始 +150 DP，牌店买牌/卡包 8 折（保留兼容）
    DestinyDraws,            // 游戏：进入牌店免费刷新 1 次，战后奖励发现候选 +1（4 选 1）
    OpeningPacks,            // 海马：开局额外开 N 包角色包，并获得额外 DP
    HolySanctuary,           // 杏子：奇数场次决斗开始前，生命上限永久 +N
}

public sealed class AdventureHeroConfig
{
    public required string HeroId { get; init; }
    public required string AdventureSkillName { get; init; }
    public string AdventureSkillDesc { get; init; } = "";
    public AdventureSkillKind SkillKind { get; init; }
    public required string StarterPackId { get; init; }
    public int StartingDpBonus { get; init; }
    /// <summary>开局时在初始角色包之外额外追加的同类补充包数量。</summary>
    public int ExtraStartingPacks { get; init; }
    public int ShopDiscountPct { get; init; }
    public int FreeShopRefreshes { get; init; }
    public int RewardDiscoverBonus { get; init; }
    public int ExtraEnemyPacksOnWin { get; init; }
    /// <summary>冒险技能「神圣庇护」：每个奇数场次决斗开始前，永久增加的生命上限。</summary>
    public int HolySanctuaryHp { get; init; } = 5;
    public bool UnlockedByDefault { get; init; } = true;
}

public enum BoosterPackKind
{
    Character, // 角色包
    Enemy,     // 敌人包
    Shop,      // 牌店包
}

public sealed class BoosterPackDef
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public BoosterPackKind Kind { get; set; } = BoosterPackKind.Shop;
    public string Description { get; set; } = "";
    /// <summary>卡包封面相对路径（如 res://assets/packs/pack_sample_1.png）。</summary>
    public string CoverArt { get; set; } = "res://assets/packs/pack_sample_1.png";
    public string AccentColor { get; set; } = "#00D8FF";
    public int Price { get; set; } = 120;
    public int CardsPerPack { get; set; } = 5;
    /// <summary>包内可开出的卡牌 ID 列表（去重；开包时按稀有度权重抽取，5 普通保底末张变为该包随机稀有牌）。</summary>
    public List<string> CardIds { get; set; } = new();
}

public sealed class EnemyDef
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    /// <summary>所属关卡层数（1~8）。</summary>
    public int Floor { get; set; } = 1;
    public string Title { get; set; } = "";
    public string HeroId { get; set; } = "H-KAIBA";
    public string AvatarArt { get; set; } = "";
    public int HeroHealth { get; set; } = 12;
    public HeroPowerDef? HeroPower { get; set; }
    public List<string> Deck { get; set; } = new();
    public List<string> ExtraDeck { get; set; } = new();
    public AiProfile AiProfile { get; set; } = new();
    public List<BattleSpecialRule> SpecialRules { get; set; } = new();
    public List<string> RelicIds { get; set; } = new();
    /// <summary>击败该敌人后掉落的专属敌人包 ID。</summary>
    public string EnemyPackId { get; set; } = "";
}

public sealed class RogueEconomyConfig
{
    public int StartingDp { get; init; } = 120;
    public int InitialHeroPacks { get; init; } = 5;
    public int CardsPerPack { get; init; } = 5;

    // 开包单张稀有度权重（百分比整数，总和 100）
    public int WeightCommon { get; init; } = 65;
    public int WeightRare { get; init; } = 24;
    public int WeightEpic { get; init; } = 8;
    public int WeightLegendary { get; init; } = 3;

    // 收藏溢出（超 4 张普通~史诗 / 超 2 张传说）自动折算 DP
    public int DuplicateDpCommon { get; init; } = 15;
    public int DuplicateDpRare { get; init; } = 35;
    public int DuplicateDpEpic { get; init; } = 70;
    public int DuplicateDpLegendary { get; init; } = 120;

    // 牌店定价与刷新
    public int ShopCardPriceCommon { get; init; } = 35;
    public int ShopCardPriceRare { get; init; } = 65;
    public int ShopCardPriceEpic { get; init; } = 110;
    public int ShopCardPriceLegendary { get; init; } = 180;
    public int ShopRelicPrice { get; init; } = 220;
    public int ShopRefreshBaseCost { get; init; } = 50;
    public int ShopRefreshStepCost { get; init; } = 25;
    /// <summary>第一关打完后（前往第二关前）的牌店开业酬宾：单卡与补充包减免的百分比，8 折 = 20。神器不参与，最左 5 折包不叠加。</summary>
    public int OpeningSaleOffPct { get; init; } = 20;

    // 战后 DP 结算（Tag Force 6 风格）
    public int WinBaseDp { get; init; } = 70;
    public int WinFloorStepDp { get; init; } = 15;
    public int NoDamageBonusDp { get; init; } = 60;
    public int ComebackBonusDp { get; init; } = 45;
    public int QuickWinTurnLimit { get; init; } = 5;
    public int QuickWinBonusDp { get; init; } = 40;
    public int FusionBonusPerSummonDp { get; init; } = 25;
    public int FusionBonusMaxDp { get; init; } = 75;
    public int SpellMasterThreshold { get; init; } = 3;
    public int SpellMasterBonusDp { get; init; } = 20;
    public int TrapTriggerBonusDp { get; init; } = 25;
    public int OverkillBonusPerDamageDp { get; init; } = 5;
    public int OverkillBonusMaxDp { get; init; } = 40;
    public int RemainingHpDpPerPoint { get; init; } = 2;

    // DP 结算条目名称（支持占位符：{floor} {turns} {count} {amount} {hp}）
    public string WinBaseLabel { get; init; } = "第 {floor} 关胜场基础奖";
    public string NoDamageLabel { get; init; } = "无伤完胜 (NO DAMAGE)";
    public string ComebackLabel { get; init; } = "逆境绝地翻盘 (COMEBACK)";
    public string QuickWinLabel { get; init; } = "速战速决 ({turns} 回合)";
    public string FusionLabel { get; init; } = "融合召唤演出 ×{count}";
    public string SpellMasterLabel { get; init; } = "魔法大师 (施法 {count} 次)";
    public string TrapLabel { get; init; } = "陷阱战术大师 ×{count}";
    public string OverkillLabel { get; init; } = "绝杀伤害溢出 (+{amount})";
    public string RemainingHpLabel { get; init; } = "剩余生命奖励 ({hp} HP)";
    public string PenaltyLabel { get; init; } = "弹尽援绝";

    public int GetCardShopPrice(Rarity r) => r switch
    {
        Rarity.Common => ShopCardPriceCommon,
        Rarity.Rare => ShopCardPriceRare,
        Rarity.Epic => ShopCardPriceEpic,
        _ => ShopCardPriceLegendary,
    };

    public int GetDuplicateDustDp(Rarity r) => r switch
    {
        Rarity.Common => DuplicateDpCommon,
        Rarity.Rare => DuplicateDpRare,
        Rarity.Epic => DuplicateDpEpic,
        _ => DuplicateDpLegendary,
    };
}

/// <summary>肉鸽静态总库（由 JSON 文本加载，Core 零文件系统依赖）。</summary>
public sealed class RogueCatalog
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly Dictionary<string, RelicDef> _relicsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BoosterPackDef> _packsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EnemyDef> _enemiesById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AdventureHeroConfig> _heroConfigsById = new(StringComparer.Ordinal);

    public IReadOnlyList<RelicDef> Relics { get; private set; } = Array.Empty<RelicDef>();
    public IReadOnlyList<BoosterPackDef> Packs { get; private set; } = Array.Empty<BoosterPackDef>();
    public IReadOnlyList<EnemyDef> Enemies { get; private set; } = Array.Empty<EnemyDef>();
    public IReadOnlyList<AdventureHeroConfig> HeroConfigs { get; private set; } = Array.Empty<AdventureHeroConfig>();
    public RogueEconomyConfig Economy { get; private set; } = new();

    public static RogueCatalog Load(
        string relicsJson,
        string packsJson,
        string enemiesJson,
        string heroConfigsJson,
        string? economyJson = null)
    {
        var cat = new RogueCatalog();

        var relics = JsonSerializer.Deserialize<List<RelicDef>>(relicsJson, JsonOptions) ?? new();
        foreach (var r in relics)
            if (!cat._relicsById.TryAdd(r.Id, r)) throw new InvalidDataException($"重复的神器 ID：{r.Id}");
        cat.Relics = cat._relicsById.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();

        var packs = JsonSerializer.Deserialize<List<BoosterPackDef>>(packsJson, JsonOptions) ?? new();
        foreach (var p in packs)
            if (!cat._packsById.TryAdd(p.Id, p)) throw new InvalidDataException($"重复的补充包 ID：{p.Id}");
        cat.Packs = cat._packsById.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

        var enemies = JsonSerializer.Deserialize<List<EnemyDef>>(enemiesJson, JsonOptions) ?? new();
        foreach (var e in enemies)
            if (!cat._enemiesById.TryAdd(e.Id, e)) throw new InvalidDataException($"重复的敌人 ID：{e.Id}");
        cat.Enemies = cat._enemiesById.Values.OrderBy(e => e.Floor).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();

        var heroes = JsonSerializer.Deserialize<List<AdventureHeroConfig>>(heroConfigsJson, JsonOptions) ?? new();
        foreach (var h in heroes)
            if (!cat._heroConfigsById.TryAdd(h.HeroId, h)) throw new InvalidDataException($"重复的冒险英雄配置：{h.HeroId}");
        cat.HeroConfigs = cat._heroConfigsById.Values.OrderBy(h => h.HeroId, StringComparer.Ordinal).ToList();

        if (!string.IsNullOrWhiteSpace(economyJson))
            cat.Economy = JsonSerializer.Deserialize<RogueEconomyConfig>(economyJson, JsonOptions) ?? new();

        return cat;
    }

    public RelicDef? TryGetRelic(string id) => _relicsById.TryGetValue(id, out var r) ? r : null;
    public RelicDef GetRelic(string id) => _relicsById[id];
    public BoosterPackDef? TryGetPack(string id) => _packsById.TryGetValue(id, out var p) ? p : null;
    public BoosterPackDef GetPack(string id) => _packsById[id];
    public EnemyDef? TryGetEnemy(string id) => _enemiesById.TryGetValue(id, out var e) ? e : null;
    public EnemyDef GetEnemy(string id) => _enemiesById[id];
    public AdventureHeroConfig GetHeroConfig(string heroId) => _heroConfigsById[heroId];
    public AdventureHeroConfig? TryGetHeroConfig(string heroId) => _heroConfigsById.TryGetValue(heroId, out var h) ? h : null;

    public List<EnemyDef> GetEnemiesForFloor(int floor) =>
        Enemies.Where(e => e.Floor == floor).OrderBy(e => e.Id, StringComparer.Ordinal).ToList();

    public List<BoosterPackDef> GetPacksByKind(BoosterPackKind kind) =>
        Packs.Where(p => p.Kind == kind).OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

    public List<string> Validate(CardDatabase db)
    {
        var errs = new List<string>();
        foreach (var h in HeroConfigs)
        {
            if (!db.Heroes.Any(x => x.Id == h.HeroId)) errs.Add($"冒险英雄不存在：{h.HeroId}");
            if (!_packsById.ContainsKey(h.StarterPackId)) errs.Add($"英雄 {h.HeroId} 引用了不存在的角色包：{h.StarterPackId}");
        }
        foreach (var p in Packs)
        {
            if (p.CardIds.Count == 0) errs.Add($"补充包 {p.Id}({p.Name}) 没有任何卡牌");
            foreach (var cid in p.CardIds)
                if (!db.TryGet(cid, out var c) || !c.Collectible || c.Rarity == Rarity.Mythic)
                    errs.Add($"补充包 {p.Id} 包含无效/不可收集/神话卡牌：{cid}");
            bool hasRare = p.CardIds.Any(cid => db.TryGet(cid, out var c) && c.Rarity == Rarity.Rare);
            if (!hasRare)
                errs.Add($"补充包 {p.Id}({p.Name}) 至少需包含 1 张稀有(Rare)牌以支持 5 普通保底");
        }
        for (int f = 1; f <= 8; f++)
        {
            var fl = GetEnemiesForFloor(f);
            if (fl.Count < 3) errs.Add($"第 {f} 关配置的敌人不足 3 名（当前 {fl.Count} 名）");
        }
        foreach (var e in Enemies)
        {
            if (e.Floor is < 1 or > 8) errs.Add($"敌人 {e.Id} 层数超出 1~8：{e.Floor}");
            if (e.HeroHealth <= 0) errs.Add($"敌人 {e.Id} 生命值必须大于 0");
            if (e.Deck.Count == 0) errs.Add($"敌人 {e.Id} 牌组为空");
            foreach (var cid in e.Deck)
                if (!db.TryGet(cid, out var c) || c.IsFusion) errs.Add($"敌人 {e.Id} 主牌组包含无效或融合卡：{cid}");
            foreach (var cid in e.ExtraDeck)
                if (!db.TryGet(cid, out var c) || !(c.IsFusion || c.IsLandmark)) errs.Add($"敌人 {e.Id} 额外牌组包含非融合/地标卡：{cid}");
            if (!string.IsNullOrEmpty(e.EnemyPackId) && !_packsById.ContainsKey(e.EnemyPackId))
                errs.Add($"敌人 {e.Id} 引用了不存在的敌人包：{e.EnemyPackId}");
            foreach (var rid in e.RelicIds)
                if (!_relicsById.ContainsKey(rid)) errs.Add($"敌人 {e.Id} 引用了不存在的神器：{rid}");
        }
        return errs;
    }

    /// <summary>内置 12 神器效果映射（方便引擎在无外挂 RogueCatalog 时直接通过 RelicId 或枚举识别）。</summary>
    public static bool TryMapBuiltinRelicKind(string relicId, out RelicEffectKind kind)
    {
        switch (relicId)
        {
            case "R-01": kind = RelicEffectKind.DoubleBattlecry; return true;
            case "R-02": kind = RelicEffectKind.DoubleDeathrattle; return true;
            case "R-03": kind = RelicEffectKind.ExtraDeckCopy; return true;
            case "R-04": kind = RelicEffectKind.SkipEnemyFirstTurn; return true;
            case "R-05": kind = RelicEffectKind.OverloadAllTargets; return true;
            case "R-06": kind = RelicEffectKind.DoubleHeroHealth; return true;
            case "R-07": kind = RelicEffectKind.NormalMinionsPlus3; return true;
            case "R-08": kind = RelicEffectKind.DragonMirror; return true;
            case "R-09": kind = RelicEffectKind.DarkMagicianRelic; return true;
            case "R-10": kind = RelicEffectKind.MillenniumEye; return true;
            case "R-11": kind = RelicEffectKind.MillenniumScale; return true;
            case "R-12": kind = RelicEffectKind.CallOfTheHaunted; return true;
            case "R-13": kind = RelicEffectKind.MillenniumRod; return true;
            case "R-14": kind = RelicEffectKind.TrapMaster; return true;
            case "R-15": kind = RelicEffectKind.WildNature; return true;
            default: kind = default; return false;
        }
    }
}
