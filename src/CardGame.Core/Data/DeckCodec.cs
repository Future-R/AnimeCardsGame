using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CardGame.Core.Data;

public sealed class DeckDefinition
{
    public string Name { get; set; } = "新卡组";
    public string HeroId { get; set; } = "H-KAIBA";
    public List<string> CardIds { get; set; } = new();
}

/// <summary>
/// 卡组构筑合法性校验、预设主题卡组生成与 Base64 卡组码导入/导出（供 UI 与联机大厅共用）。
/// 格式：ACG1|{heroId}|{cardId}:{count},... 的 UTF-8 Base64 串。
/// </summary>
public static class DeckCodec
{
    private const string Prefix = "ACG1|";

    public static List<string> ValidateDeck(CardDatabase db, DeckDefinition deck, RulesConfig? cfg = null)
    {
        cfg ??= new RulesConfig();
        var errors = new List<string>();
        if (!db.Heroes.Any(h => h.Id == deck.HeroId))
            errors.Add($"未知英雄：{deck.HeroId}");

        if (deck.CardIds.Count != cfg.DeckSize)
            errors.Add($"卡组需要 {cfg.DeckSize} 张牌（当前 {deck.CardIds.Count} 张）");

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in deck.CardIds)
        {
            if (!db.TryGet(id, out var card))
            {
                errors.Add($"未知卡牌：{id}");
                continue;
            }
            if (!card.Collectible)
                errors.Add($"不可收集衍生物不能放入卡组：{card.Name}");

            counts.TryGetValue(id, out int c);
            counts[id] = c + 1;
        }

        foreach (var (id, count) in counts)
        {
            if (!db.TryGet(id, out var card)) continue;
            int max = card.Rarity == Rarity.Legendary ? cfg.MaxCopiesLegendary : cfg.MaxCopiesPerCard;
            if (count > max)
                errors.Add($"「{card.Name}」最多携带 {max} 张（当前 {count} 张）");
        }

        return errors;
    }

    public static string Encode(DeckDefinition deck)
    {
        var groups = deck.CardIds
            .GroupBy(id => id, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}:{g.Count()}");
        string raw = $"{Prefix}{deck.HeroId}|{deck.Name.Replace('|', ' ')}|{string.Join(",", groups)}";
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
            if (parts.Length < 3) { error = "卡组码结构不完整"; return false; }

            string heroId = parts[0];
            string name = string.IsNullOrWhiteSpace(parts[1]) ? "导入卡组" : parts[1];
            var cards = new List<string>();
            if (!string.IsNullOrWhiteSpace(parts[2]))
            {
                foreach (var pair in parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries))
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
                    for (int i = 0; i < cnt; i++) cards.Add(kv[0]);
                }
            }

            var parsed = new DeckDefinition { Name = name, HeroId = heroId, CardIds = cards };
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

    /// <summary>生成两套开箱即玩的 30 张主题预组卡组（海马青眼龙卡组 & 游戏黑魔导控制卡组）。</summary>
    public static List<DeckDefinition> CreateStarterDecks(CardDatabase db)
    {
        return new List<DeckDefinition>
        {
            BuildThemeDeck(db, "青眼龙魂", "H-KAIBA", new[]
            {
                "传说的白石", "太古的白石", "青眼的贤士", "青眼的少女", "海马侠",
                "调和的宝牌", "诅咒之龙", "电气尾龙", "真红眼黑龙", "青眼亚白龙",
                "青眼白龙", "毁灭之爆裂疾风弹", "古之规则", "强欲之壶", "栗子球",
                "精灵剑士", "死者苏生", "暗黑骑士盖亚",
            }),
            BuildThemeDeck(db, "黑魔导秘术", "H-YUGI", new[]
            {
                "见习魔术师", "熟练的黑魔术师", "黑魔术少女", "黑魔术师", "千把刀",
                "毁灭咒文-死亡终极咒", "光之护封剑", "魔法筒", "神圣防护罩-反射镜力-", "强欲之壶",
                "天使的施舍", "闪电风暴", "替罪羊", "栗子球", "精灵剑士",
                "岩石巨兵", "巨斧袭击者", "死者苏生", "人造人-念力震慑者", "心变",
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
        };
        var counts = copy.CardIds.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var c in db.All.Where(c => c.Collectible).OrderBy(c => c.Cost).ThenBy(c => c.Id, StringComparer.Ordinal))
        {
            if (copy.CardIds.Count >= deckSize) break;
            int max = c.Rarity == Rarity.Legendary ? 1 : 2;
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

    private static DeckDefinition BuildThemeDeck(CardDatabase db, string name, string heroId, IEnumerable<string> preferredNames)
    {
        var deck = new DeckDefinition { Name = name, HeroId = heroId };
        foreach (var cardName in preferredNames)
        {
            if (deck.CardIds.Count >= 30) break;
            var def = db.FindByName(cardName);
            if (def == null || !def.Collectible) continue;
            int max = def.Rarity == Rarity.Legendary ? 1 : 2;
            for (int i = 0; i < max && deck.CardIds.Count < 30; i++)
                deck.CardIds.Add(def.Id);
        }
        return AutoCompleteDeck(db, deck, 30);
    }
}
