using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace CardGame.Core.Data;

public sealed class DeckDefinition
{
    public string Name { get; set; } = "新卡组";
    public string HeroId { get; set; } = "H-KAIBA";
    public List<string> CardIds { get; set; } = new();
    public List<string> ExtraCardIds { get; set; } = new();
}

/// <summary>
/// 卡组构筑合法性校验、预设主题卡组生成与 Base64 卡组码导入/导出（供 UI 与联机大厅共用）。
/// 格式：ACG1|英雄|名称|主卡组条目[|额外卡组条目] 的 UTF-8 Base64 串，兼容旧码。
/// </summary>
public static class DeckCodec
{
    private const string Prefix = "ACG1|";

    public static List<string> ValidateDeck(CardDatabase db, DeckDefinition deck, RulesConfig? cfg = null, bool allowMythic = false)
    {
        cfg ??= new RulesConfig();
        var errors = new List<string>();
        var heroDef = db.Heroes.FirstOrDefault(h => h.Id == deck.HeroId);
        if (heroDef == null)
            errors.Add($"未知英雄：{deck.HeroId}");
        else if (!heroDef.Selectable)
            errors.Add($"「{heroDef.Name}」是衍生物英雄，只能由卡牌效果变身获得，不能作为出战英雄");

        if (deck.CardIds.Count != cfg.DeckSize)
            errors.Add($"卡组需要 {cfg.DeckSize} 张牌（当前 {deck.CardIds.Count} 张）");

        if (deck.ExtraCardIds.Count > cfg.ExtraDeckSize)
            errors.Add($"额外卡组最多 {cfg.ExtraDeckSize} 张牌（当前 {deck.ExtraCardIds.Count} 张）");

        ValidateZone(deck.CardIds, isExtra: false);
        ValidateZone(deck.ExtraCardIds, isExtra: true);
        return errors;

        void ValidateZone(IReadOnlyList<string> ids, bool isExtra)
        {
            var counts = new Dictionary<string, (CardDef Card, int Count)>(StringComparer.Ordinal);
            foreach (var id in ids)
            {
                if (!db.TryGet(id, out var card))
                {
                    errors.Add($"未知卡牌：{id}");
                    continue;
                }
                if (!card.Collectible)
                    errors.Add($"不可收集衍生物不能放入卡组：{card.Name}");
                if (!allowMythic && card.Rarity == Rarity.Mythic)
                    errors.Add($"肉鸽专属神话牌不能放入常规对战卡组：{card.Name}");
                bool extraOnly = card.IsFusion || card.IsLandmark;
                if (extraOnly != isExtra)
                    errors.Add(extraOnly ? $"融合/地标牌只能放入额外卡组：{card.Name}" : $"额外卡组只能放入融合牌或地标牌：{card.Name}");

                counts.TryGetValue(card.Name, out var entry);
                counts[card.Name] = (card, entry.Count + 1);
            }
            foreach (var entry in counts.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value))
            {
                int max = entry.Card.Rarity is Rarity.Legendary or Rarity.Mythic ? cfg.MaxCopiesLegendary : cfg.MaxCopiesPerCard;
                if (entry.Count > max)
                    errors.Add($"「{entry.Card.Name}」最多携带 {max} 张（当前 {entry.Count} 张）");
            }
        }
    }

    public static string Encode(DeckDefinition deck)
    {
        static string EncodeZone(IEnumerable<string> ids) => string.Join(",", ids
            .GroupBy(id => id, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}:{g.Count()}"));
        string raw = $"{Prefix}{deck.HeroId}|{deck.Name.Replace('|', ' ')}|{EncodeZone(deck.CardIds)}";
        if (deck.ExtraCardIds.Count > 0) raw += $"|{EncodeZone(deck.ExtraCardIds)}";
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
    }

    public static bool TryDecode(CardDatabase db, string code, out DeckDefinition? deck, out string? error)
    {
        deck = null;
        error = null;
        if (string.IsNullOrWhiteSpace(code)) { error = "卡组码为空"; return false; }

        try
        {
            byte[] bytes = Convert.FromBase64String(code.Trim());
            string raw = Encoding.UTF8.GetString(bytes);
            if (!raw.StartsWith(Prefix, StringComparison.Ordinal))
            {
                error = "卡组码前缀无效";
                return false;
            }

            string[] parts = raw[Prefix.Length..].Split('|');
            if (parts.Length is not (3 or 4)) { error = "卡组码结构不完整"; return false; }

            string heroId = parts[0];
            string name = string.IsNullOrWhiteSpace(parts[1]) ? "导入卡组" : parts[1];
            var zones = new[] { new List<string>(), new List<string>() };
            for (int zone = 0; zone < parts.Length - 2; zone++)
            {
                foreach (var pair in parts[zone + 2].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = pair.Split(':');
                    if (kv.Length != 2 || !int.TryParse(kv[1], out int cnt) || cnt <= 0 || cnt > 30)
                    {
                        error = $"无效卡牌条目：{pair}";
                        return false;
                    }
                    if (!db.TryGet(kv[0], out var def) || !def.Collectible)
                    {
                        error = $"包含不存在或不可收集的卡牌：{kv[0]}";
                        return false;
                    }
                    for (int i = 0; i < cnt; i++) zones[zone].Add(kv[0]);
                }
            }

            var parsed = new DeckDefinition { Name = name, HeroId = heroId, CardIds = zones[0], ExtraCardIds = zones[1] };
            var errs = ValidateDeck(db, parsed);
            if (errs.Count > 0)
            {
                error = string.Join("；", errs);
                return false;
            }

            deck = parsed;
            return true;
        }
        catch (FormatException)
        {
            error = "不是有效的 Base64 卡组码";
            return false;
        }
    }

    /// <summary>从 JSON 文本加载预组卡组列表；若 JSON 为空或无效则回退到内置预组。</summary>
    public static List<DeckDefinition> LoadStarterDecks(CardDatabase db, string? starterDecksJson)
    {
        if (!string.IsNullOrWhiteSpace(starterDecksJson))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<DeckDefinition>>(starterDecksJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
                if (parsed is { Count: > 0 })
                {
                    var valid = parsed.Where(d => ValidateDeck(db, d).Count == 0).ToList();
                    if (valid.Count > 0) return valid;
                }
            }
            catch
            {
                // 回退到内置预组
            }
        }
        return CreateStarterDecks(db);
    }

    /// <summary>生成三套开箱即玩的 30 张主题预组卡组（海马濑人 / 武藤游戏 / 城之内克也，经 AI 循环对弈平衡调优）。</summary>
    public static List<DeckDefinition> CreateStarterDecks(CardDatabase db)
    {
        return new List<DeckDefinition>
        {
            BuildCountedDeck(db, "青眼龙魂", "H-KAIBA",
                mainEntries: new (string Name, int Count)[]
                {
                    ("传说的白石", 2), ("栗子球", 1),
                    ("太古的白石", 2), ("青眼的贤士", 2), ("精灵剑士", 2), ("强欲之壶", 2),
                    ("宝贝龙", 2), ("海马侠", 2), ("毁灭之爆裂疾风弹", 2),
                    ("蓝宝石龙", 2), ("飞龙战士", 2), ("狂野迅猛龙", 2), ("大风暴", 1),
                    ("诅咒之龙", 2),
                    ("电气尾龙", 1),
                    ("青眼亚白龙", 2),
                    ("青眼白龙", 1),
                },
                extraEntries: new (string Name, int Count)[]
                {
                    ("乘龙的飞龙", 2), ("青眼究极龙", 1),
                }),

            BuildCountedDeck(db, "黑魔导秘术", "H-YUGI",
                mainEntries: new (string Name, int Count)[]
                {
                    ("栗子球", 2), ("火星", 2), ("哥布林暴发户", 2),
                    ("见习魔术师", 2), ("千把刀", 1), ("落穴", 1), ("魔法石采掘", 1), ("强欲之壶", 1),
                    ("熟练的黑魔术师", 2), ("岩石巨兵", 2), ("魔法筒", 1), ("神圣防护罩-反射镜力-", 1), ("天使的施舍", 1),
                    ("王座保卫者", 2), ("暗黑骑士盖亚", 1), ("独眼巨人", 2),
                    ("光之护封剑", 1), ("毁灭咒文-死亡终极咒", 1), ("死者苏生", 1),
                    ("黑魔术少女", 1), ("恶魔的召唤", 1),
                    ("黑魔术师", 1),
                },
                extraEntries: Array.Empty<(string Name, int Count)>()),

            BuildCountedDeck(db, "强运逆转", "H-JOEY",
                mainEntries: new (string Name, int Count)[]
                {
                    ("黑龙之雏", 2), ("天使的骰子", 2),
                    ("精灵剑士", 2), ("鹰身少女", 2), ("强欲之壶", 1), ("落穴", 2),
                    ("鹰身女郎", 2), ("宝贝龙", 2), ("火焰操纵者", 2), ("战士生还", 1),
                    ("传说的剑豪", 2), ("飞龙战士", 2), ("狂野迅猛龙", 2), ("替罪羊", 1), ("大风暴", 1),
                    ("人造人-念力震慑者", 1), ("逆转的女神", 1),
                    ("真红眼黑龙", 2),
                },
                extraEntries: new (string Name, int Count)[]
                {
                    ("炎之剑士", 2), ("乘龙的飞龙", 2),
                }),
        };
    }

    public static DeckDefinition AutoCompleteDeck(CardDatabase db, DeckDefinition partial, int deckSize = 30)
    {
        var copy = new DeckDefinition
        {
            Name = partial.Name,
            HeroId = partial.HeroId,
            CardIds = new List<string>(partial.CardIds),
            ExtraCardIds = new List<string>(partial.ExtraCardIds),
        };
        var counts = copy.CardIds.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var cfg = new RulesConfig();
        // 神话牌是肉鸽专属，常规卡组不收录（否则 0 费神话牌会被当成最便宜的补位牌塞进预组）
        foreach (var c in db.All.Where(c => c.Collectible && !c.IsFusion && !c.IsLandmark && c.Rarity != Rarity.Mythic).OrderBy(c => c.Cost).ThenBy(c => c.Id, StringComparer.Ordinal))
        {
            if (copy.CardIds.Count >= deckSize) break;
            int max = c.Rarity == Rarity.Legendary ? cfg.MaxCopiesLegendary : cfg.MaxCopiesPerCard;
            counts.TryGetValue(c.Id, out int cur);
            while (cur < max && copy.CardIds.Count < deckSize)
            {
                copy.CardIds.Add(c.Id);
                cur++;
                counts[c.Id] = cur;
            }
        }
        return copy;
    }

    private static DeckDefinition BuildCountedDeck(
        CardDatabase db,
        string name,
        string heroId,
        IEnumerable<(string Name, int Count)> mainEntries,
        IEnumerable<(string Name, int Count)>? extraEntries = null)
    {
        var cfg = new RulesConfig();
        var deck = new DeckDefinition { Name = name, HeroId = heroId };
        foreach (var (cardName, want) in mainEntries)
        {
            if (deck.CardIds.Count >= cfg.DeckSize) break;
            var def = db.FindByName(cardName);
            if (def == null || !def.Collectible || def.IsFusion || def.IsLandmark) continue;
            int max = def.Rarity == Rarity.Legendary ? cfg.MaxCopiesLegendary : Math.Min(want, cfg.MaxCopiesPerCard);
            for (int i = 0; i < max && deck.CardIds.Count < cfg.DeckSize; i++)
                deck.CardIds.Add(def.Id);
        }
        if (extraEntries != null)
        {
            foreach (var (cardName, want) in extraEntries)
            {
                if (deck.ExtraCardIds.Count >= cfg.ExtraDeckSize) break;
                var def = db.FindByName(cardName);
                if (def == null || !def.Collectible || !(def.IsFusion || def.IsLandmark)) continue;
                int max = def.Rarity == Rarity.Legendary ? cfg.MaxCopiesLegendary : Math.Min(want, cfg.MaxCopiesPerCard);
                for (int i = 0; i < max && deck.ExtraCardIds.Count < cfg.ExtraDeckSize; i++)
                    deck.ExtraCardIds.Add(def.Id);
            }
        }
        return AutoCompleteDeck(db, deck, cfg.DeckSize);
    }
}
