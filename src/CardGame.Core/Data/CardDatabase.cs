using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Effects;

namespace CardGame.Core.Data;

/// <summary>
/// 卡牌数据库。Core 不访问文件系统：由调用方（Godot / 测试 / 工具）读取 JSON 文本后传入。
/// 注意：只传 setN.json，不要传 setN.effects.json（那是导入器的输入）。
/// </summary>
public sealed class CardDatabase
{
    public static readonly string[] KnownTribes = { "Dragon", "Undead", "Spellcaster", "Demon", "Warrior", "Mech", "Rock", "Aquatic", "Elemental", "Beast", "Reptile", "Divine", "Psychic", "Artifact", "Plant" };

    /// <summary>种族英文键 → 中文名（Core 层展示用，规则里不参与判断）。</summary>
    public static string TribeZhName(string tribe) => tribe switch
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

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // 拼错字段直接报错
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly Dictionary<string, CardDef> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HeroDef> _heroes = new(StringComparer.Ordinal);

    /// <summary>按 Id 排序的全部卡牌（确定性顺序）。</summary>
    public IReadOnlyList<CardDef> All { get; private set; } = Array.Empty<CardDef>();
    public IReadOnlyList<HeroDef> Heroes { get; private set; } = Array.Empty<HeroDef>();
    /// <summary>可作为出战英雄选择的英雄（排除只能变身获得的衍生物英雄）。</summary>
    public IReadOnlyList<HeroDef> SelectableHeroes { get; private set; } = Array.Empty<HeroDef>();

    public static CardDatabase Load(IEnumerable<string> cardJsonArrays, string? heroesJson = null)
        => FromDefinitions(
            cardJsonArrays.SelectMany(json => JsonSerializer.Deserialize<List<CardDef>>(json, JsonOptions) ?? new()),
            heroesJson == null ? Array.Empty<HeroDef>() : JsonSerializer.Deserialize<List<HeroDef>>(heroesJson, JsonOptions) ?? new());

    internal static CardDatabase FromDefinitions(IEnumerable<CardDef> cards, IEnumerable<HeroDef> heroes)
    {
        var db = new CardDatabase();
        foreach (var c in cards)
            if (!db._byId.TryAdd(c.Id, c)) throw new InvalidDataException($"重复的卡牌 ID：{c.Id}");
        db.All = db._byId.Values.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();

        foreach (var h in heroes)
            if (!db._heroes.TryAdd(h.Id, h)) throw new InvalidDataException($"重复的英雄 ID：{h.Id}");
        db.Heroes = db._heroes.Values.OrderBy(h => h.Id, StringComparer.Ordinal).ToList();
        db.SelectableHeroes = db.Heroes.Where(h => h.Selectable).ToList();
        return db;
    }

    public CardDef Get(string id) => _byId.TryGetValue(id, out var c) ? c : throw new KeyNotFoundException($"未知卡牌：{id}");
    public bool TryGet(string id, out CardDef card) => _byId.TryGetValue(id, out card!);
    public CardDef? FindByName(string name) => All.FirstOrDefault(c => c.Name == name);
    public HeroDef GetHero(string id) => _heroes.TryGetValue(id, out var h) ? h : throw new KeyNotFoundException($"未知英雄：{id}");

    /// <summary>语义校验，返回错误列表（空 = 通过）。</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        foreach (var c in All)
        {
            void Err(string msg) => errors.Add($"{c}: {msg}");
            if (c.Cost < 0) Err("费用为负");
            if (c.Type == CardType.Minion && !c.IsFusion && (c.Attack is null || c.Health is null)) Err("随从缺少攻击/生命");
            if (c.IsFusion)
            {
                if (c.Type != CardType.Minion) Err("融合牌必须是随从");
                foreach (var material in c.FusionMaterials)
                    if (FindByName(material) is not { Type: CardType.Minion }) Err($"融合素材不存在或不是随从：{material}");
                foreach (var rule in c.FusionRules)
                {
                    if (rule.Count <= 0) Err("融合素材规则 count 必须大于 0");
                    if (!string.IsNullOrEmpty(rule.CardName) && FindByName(rule.CardName) is not { Type: CardType.Minion })
                        Err($"融合素材不存在或不是随从：{rule.CardName}");
                    if (!string.IsNullOrEmpty(rule.Tribe) && !KnownTribes.Contains(rule.Tribe))
                        Err($"融合素材规则未知种族：{rule.Tribe}");
                }
            }
            if (c.Type == CardType.Spell)
            {
                if (c.SpellKind is null) Err("法术缺少 spellKind");
                if (c.SpellKind == Data.SpellKind.Amulet && (c.Durability ?? 0) <= 0) Err("护符缺少耐久");
                if (c.SpellKind == Data.SpellKind.Equipment)
                {
                    if ((c.Attack ?? 0) < 0) Err("装备攻击力不能为负");
                    if ((c.Durability ?? 0) <= 0) Err("装备缺少耐久");
                    if (c.Health is not null) Err("装备不应有生命字段（耐久写在 durability）");
                }
                else if (c.Attack is not null || c.Health is not null
                         || (c.Durability is not null && c.SpellKind != Data.SpellKind.Amulet))
                {
                    Err("法术不应有攻击/生命/耐久");
                }
            }
            if (c.EquipRequireTribe is { } equipTribe && !KnownTribes.Contains(equipTribe))
                Err($"装备限制未知种族 {equipTribe}");
            if (c.Synergy?.RequireTribe is { } synergyTribe && !KnownTribes.Contains(synergyTribe))
                Err($"协同限制未知种族 {synergyTribe}");
            if (c.Burst is <= 0) Err("爆裂值必须为正");
            foreach (var t in c.Tribes)
                if (!KnownTribes.Contains(t)) Err($"未知种族 {t}");
            foreach (var e in c.Effects) ValidateEffect(e, Err);
            if (c.Type == CardType.Spell && c.SpellKind == Data.SpellKind.Trap &&
                !c.Effects.Any(e => e.Trigger.Any(t => t is Trigger.TrapEnemyMinionAttacks or Trigger.TrapHeroAttacked or Trigger.TrapMinionSummoned or Trigger.TrapEnemyMinionPlayed or Trigger.TrapFriendlyMinionDestroyedByEnemy
                    or Trigger.TrapHeroDamaged or Trigger.TrapFriendlyHarpieLeftBoard or Trigger.TrapFriendlyMechSummoned)))
                Err("陷阱缺少陷阱触发器");
            if (c.Burst is not null && !c.Effects.Any(e => e.Trigger.Contains(Trigger.Burst)))
                Err("有爆裂值但没有 Burst 效果");
        }
        foreach (var h in Heroes)
            foreach (var e in h.HeroPower.Effects)
                ValidateEffect(e, msg => errors.Add($"英雄 {h.Id}: {msg}"));
        return errors;
    }

    private void ValidateEffect(EffectDef e, Action<string> err)
    {
        if (e.Trigger.Count == 0) err("效果缺少 trigger");
        bool hasChosenTarget = e.Target?.Who == Who.Chosen
            || e.Trigger.Contains(Trigger.TrapEnemyMinionPlayed)
            || e.Trigger.Contains(Trigger.TrapEnemyMinionAttacks)
            || e.Trigger.Contains(Trigger.TrapMinionSummoned);
        if (e.Trigger.Contains(Trigger.ChooseOne))
        {
            if (e.Options is not { Count: >= 2 }) err("抉择至少需要 2 个选项");
            else foreach (var o in e.Options) ValidateActions(o.Actions, hasChosenTarget, err);
        }
        else
        {
            if (e.Actions.Count == 0) err($"{string.Join("/", e.Trigger)} 效果没有动作");
            ValidateActions(e.Actions, hasChosenTarget, err);
        }
    }

    private void ValidateActions(List<ActionDef> actions, bool hasChosenTarget, Action<string> err)
    {
        foreach (var a in actions)
        {
            if (a.Target?.Who == Who.Chosen && !hasChosenTarget) err($"{a.Op} 使用了 Chosen 目标，但效果没有声明 target");
            switch (a.Op)
            {
                case ActionOp.Damage or ActionOp.SplitDamage or ActionOp.Heal or ActionOp.GainArmor when a.Amount is null:
                    err($"{a.Op} 缺少 amount"); break;
                case ActionOp.Buff when a.Atk is null && a.Hp is null:
                    err("Buff 缺少 atk/hp"); break;
                case ActionOp.GiveKeyword when a.Keyword is null:
                    err("GiveKeyword 缺少 keyword"); break;
                case ActionOp.Discover when a.From is null || a.Then is null:
                    err("Discover 缺少 from/then"); break;
                case ActionOp.Summon when a.CardId is null && a.CardName is null && a.From is null:
                    err("Summon 缺少 cardId/cardName/from"); break;
                case ActionOp.SwapWithTarget when a.Target is null:
                    err("SwapWithTarget 缺少 target"); break;
                case ActionOp.Script when string.IsNullOrEmpty(a.Name):
                    err("Script 缺少 name"); break;
                case ActionOp.CostModifier when a.Amount is null || a.Scope is null:
                    err("CostModifier 缺少 amount/scope"); break;
                case ActionOp.DisableTraps when a.Scope is null:
                    err("DisableTraps 缺少 scope"); break;
                case ActionOp.SwapAtkHp when a.Target is null:
                    err("SwapAtkHp 缺少 target"); break;
            }
            if (a.CardId != null && a.CardId != RulesConfig.CoinCardId && !_byId.ContainsKey(a.CardId))
                err($"引用了不存在的卡牌 {a.CardId}");
            if (a.ThenActions != null) ValidateActions(a.ThenActions, hasChosenTarget, err);
        }
    }
}
