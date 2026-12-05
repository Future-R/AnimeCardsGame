using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.Rogue;

/// <summary>
/// 确定性肉鸽单局控制器：负责开局建档、3D 开包结算、8 关地图生成、4 卡组校验与智能填充、
/// 战斗构建、Tag Force 6 风格 DP 结算、奇偶战后发现奖励、牌店货架生成/购买/刷新与元进度回写。
/// </summary>
public sealed class RogueRunController
{
    public CardDatabase Db { get; }
    public RogueCatalog Catalog { get; }

    public RogueRunController(CardDatabase db, RogueCatalog catalog)
    {
        Db = db;
        Catalog = catalog;
    }

    // ======================== 开局与 RNG 同步 ========================

    public RunState StartNewRun(string heroId, ulong seed, int ascension = 0, RogueMetaProgress? meta = null)
    {
        if (ascension < 0 || ascension > (meta?.GetUnlockedAscension(heroId) ?? 0))
            throw new ArgumentOutOfRangeException(nameof(ascension), "该英雄尚未解锁此进阶。");
        var heroCfg = Catalog.GetHeroConfig(heroId);
        var rng = new DeterministicRng(seed == 0 ? 1UL : seed);
        int startingDp = RogueAscension.AdjustDp(ascension, Catalog.Economy.StartingDp + heroCfg.StartingDpBonus);

        var run = new RunState
        {
            Seed = seed == 0 ? 1UL : seed,
            HeroId = heroId,
            Ascension = ascension,
            Phase = RunPhase.OpeningInitialPacks,
            CurrentFloor = 1,
            DuelPoints = startingDp,
            TotalDpEarned = startingDp,
            ActiveDeckIndex = 0,
        };

        // 生成 8 关随机地图（第 1 关和第 8 关 1 名随机敌人，第 2~7 关 2 名不重复随机敌人二选一）
        for (int floor = 1; floor <= RunState.TotalFloors; floor++)
        {
            var pool = Catalog.GetEnemiesForFloor(floor);
            var ids = pool.Select(e => e.Id).ToList();
            rng.Shuffle(ids);
            int pickCount = (floor == 1 || floor == RunState.TotalFloors) ? 1 : Math.Min(2, ids.Count);
            run.Floors.Add(new FloorNodeState
            {
                Floor = floor,
                CandidateEnemyIds = ids.Take(pickCount).ToList(),
            });
        }

        // 4 套共享收藏卡组槽位
        for (int i = 0; i < RunState.MaxDecks; i++)
        {
            run.Decks.Add(new DeckDefinition
            {
                Name = $"冒险卡组 {i + 1}",
                HeroId = heroId,
            });
        }

        // 开局队列：5 包对应英雄的角色包，冒险技能可额外追加
        for (int i = 0; i < Catalog.Economy.InitialHeroPacks; i++)
            run.PendingPackIds.Add(heroCfg.StarterPackId);
        for (int i = 0; i < heroCfg.ExtraStartingPacks; i++)
            run.PendingPackIds.Add(heroCfg.StarterPackId);

        SaveRng(run, rng);
        return run;
    }

    private static DeterministicRng LoadRng(RunState run) =>
        new(run.RngS0, run.RngS1, run.RngS2, run.RngS3);

    private static void SaveRng(RunState run, DeterministicRng rng)
    {
        run.RngS0 = rng.S0;
        run.RngS1 = rng.S1;
        run.RngS2 = rng.S2;
        run.RngS3 = rng.S3;
    }

    public static string SerializeRun(RunState run) =>
        JsonSerializer.Serialize(run, RogueCatalog.JsonOptions);

    public static RunState? DeserializeRun(string json) =>
        JsonSerializer.Deserialize<RunState>(json, RogueCatalog.JsonOptions);

    public static string SerializeMeta(RogueMetaProgress meta) =>
        JsonSerializer.Serialize(meta, RogueCatalog.JsonOptions);

    public static RogueMetaProgress DeserializeMeta(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new RogueMetaProgress();
        return JsonSerializer.Deserialize<RogueMetaProgress>(json, RogueCatalog.JsonOptions) ?? new RogueMetaProgress();
    }

    // ======================== 收藏与 4 卡组构筑规则 ========================

    public bool HasRelic(RunState run, RelicEffectKind kind)
    {
        for (int i = 0; i < run.OwnedRelicIds.Count; i++)
        {
            if (RogueCatalog.TryMapBuiltinRelicKind(run.OwnedRelicIds[i], out var k) && k == kind)
                return true;
        }
        return false;
    }

    /// <summary>单套卡组允许携带某张卡的规则上限（普通~史诗 3、传说/神话 1；持有「扩容」各 +1）。</summary>
    public int GetRuleMaxCopies(RunState run, CardDef card)
    {
        int baseMax = card.Rarity is Rarity.Legendary or Rarity.Mythic ? 1 : 3;
        if (HasRelic(run, RelicEffectKind.ExtraDeckCopy)) baseMax += 1;
        return baseMax;
    }

    /// <summary>收藏中单卡保留上限（普通~史诗 4、传说/神话 2，兼容后续获得「扩容」神器；超出折算 DP）。</summary>
    public static int GetCollectionCap(CardDef card) =>
        card.Rarity is Rarity.Legendary or Rarity.Mythic ? 2 : 4;

    public int GetOwnedCount(RunState run, string cardId) =>
        run.Collection.TryGetValue(cardId, out int cnt) ? cnt : 0;

    /// <summary>向肉鸽收藏加入 1 张牌；若超出收藏上限则自动折算为 DP 返回。</summary>
    public (bool ConvertedToDp, int DustDp) AddCardToCollection(RunState run, string cardId)
    {
        var card = Db.Get(cardId);
        int cap = GetCollectionCap(card);
        int cur = GetOwnedCount(run, cardId);
        if (cur >= cap)
        {
            int dust = RogueAscension.AdjustDp(run.Ascension, Catalog.Economy.GetDuplicateDustDp(card.Rarity));
            run.DuelPoints += dust;
            run.TotalDpEarned += dust;
            return (true, dust);
        }
        run.Collection[cardId] = cur + 1;
        return (false, 0);
    }

    public List<string> ValidateRogueDeck(RunState run, DeckDefinition deck, int? floorOverride = null)
    {
        int floor = floorOverride ?? run.CurrentFloor;
        int reqSize = RunState.GetRequiredDeckSize(floor);
        var errors = new List<string>();

        if (deck.CardIds.Count != reqSize)
            errors.Add($"第 {floor} 关主卡组需要恰好 {reqSize} 张牌（当前 {deck.CardIds.Count} 张）");
        if (deck.ExtraCardIds.Count > 10)
            errors.Add($"额外卡组最多 10 张牌（当前 {deck.ExtraCardIds.Count} 张）");

        var usedById = new Dictionary<string, int>(StringComparer.Ordinal);
        CheckZone(deck.CardIds, isExtra: false);
        CheckZone(deck.ExtraCardIds, isExtra: true);

        foreach (var kv in usedById.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            int owned = GetOwnedCount(run, kv.Key);
            if (kv.Value > owned)
            {
                string nm = Db.TryGet(kv.Key, out var c) ? c.Name : kv.Key;
                errors.Add($"「{nm}」携带 {kv.Value} 张超出收藏持有量（{owned} 张）");
            }
        }
        return errors;

        void CheckZone(IReadOnlyList<string> ids, bool isExtra)
        {
            var byName = new Dictionary<string, (CardDef Card, int Count)>(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (!Db.TryGet(id, out var card))
                {
                    errors.Add($"未知卡牌：{id}");
                    continue;
                }
                if (!card.Collectible)
                    errors.Add($"不可收集衍生物不能放入卡组：{card.Name}");
                bool extraOnly = card.IsFusion || card.IsLandmark;
                if (extraOnly != isExtra)
                    errors.Add(extraOnly ? $"融合/地标牌只能放入额外卡组：{card.Name}" : $"额外卡组只能放入融合牌或地标牌：{card.Name}");

                usedById.TryGetValue(id, out int u);
                usedById[id] = u + 1;

                byName.TryGetValue(card.Name, out var entry);
                byName[card.Name] = (card, entry.Count + 1);
            }
            foreach (var entry in byName.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Value))
            {
                int max = GetRuleMaxCopies(run, entry.Card);
                if (entry.Count > max)
                    errors.Add($"「{entry.Card.Name}」最多携带 {max} 张（当前 {entry.Count} 张）");
            }
        }
    }

    /// <summary>智能补全/整理指定卡组至当前层数合法要求（保留玩家已有选牌，只补缺口或裁剪超额）。</summary>
    public void AutoCompleteDeck(RunState run, int deckIndex, int? floorOverride = null)
    {
        int floor = floorOverride ?? run.CurrentFloor;
        int reqSize = RunState.GetRequiredDeckSize(floor);
        var deck = run.Decks[Math.Clamp(deckIndex, 0, run.Decks.Count - 1)];
        deck.HeroId = run.HeroId;

        // 先过滤掉因故不合法或超上限的牌
        var keptMain = new List<string>();
        var mainByName = new Dictionary<string, int>(StringComparer.Ordinal);
        var usedById = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in deck.CardIds)
        {
            if (!Db.TryGet(id, out var card) || !card.Collectible || card.IsFusion || card.IsLandmark) continue;
            int owned = GetOwnedCount(run, id);
            usedById.TryGetValue(id, out int u);
            mainByName.TryGetValue(card.Name, out int nmCnt);
            if (u >= owned || nmCnt >= GetRuleMaxCopies(run, card)) continue;
            if (keptMain.Count >= reqSize) break;
            keptMain.Add(id);
            usedById[id] = u + 1;
            mainByName[card.Name] = nmCnt + 1;
        }

        // 若主卡组不足目标张数，按「高稀有优先 + 合理费用曲线 + 确定性 ID」补齐
        if (keptMain.Count < reqSize)
        {
            var candidates = run.Collection
                .Where(kv => kv.Value > 0 && Db.TryGet(kv.Key, out var c) && c.Collectible && !c.IsFusion && !c.IsLandmark)
                .Select(kv => (Card: Db.Get(kv.Key), Owned: kv.Value))
                .OrderByDescending(x => x.Card.Rarity)
                .ThenBy(x => Math.Abs(x.Card.Cost - 3))
                .ThenBy(x => x.Card.Cost)
                .ThenBy(x => x.Card.Id, StringComparer.Ordinal)
                .ToList();

            foreach (var (card, owned) in candidates)
            {
                if (keptMain.Count >= reqSize) break;
                usedById.TryGetValue(card.Id, out int u);
                mainByName.TryGetValue(card.Name, out int nmCnt);
                int canAdd = Math.Min(owned - u, GetRuleMaxCopies(run, card) - nmCnt);
                for (int k = 0; k < canAdd && keptMain.Count < reqSize; k++)
                {
                    keptMain.Add(card.Id);
                    usedById[card.Id] = ++u;
                    mainByName[card.Name] = ++nmCnt;
                }
            }
        }
        deck.CardIds = keptMain;

        // 额外卡组：自动装入收藏中的融合随从（不超过 10 张）
        var keptExtra = new List<string>();
        var extraByName = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var id in deck.ExtraCardIds)
        {
            if (!Db.TryGet(id, out var card) || !card.Collectible || !(card.IsFusion || card.IsLandmark)) continue;
            int owned = GetOwnedCount(run, id);
            usedById.TryGetValue(id, out int u);
            extraByName.TryGetValue(card.Name, out int nmCnt);
            if (u >= owned || nmCnt >= GetRuleMaxCopies(run, card) || keptExtra.Count >= 10) continue;
            keptExtra.Add(id);
            usedById[id] = u + 1;
            extraByName[card.Name] = nmCnt + 1;
        }
        var extraCands = run.Collection
            .Where(kv => kv.Value > 0 && Db.TryGet(kv.Key, out var c) && c.Collectible && (c.IsFusion || c.IsLandmark))
            .Select(kv => (Card: Db.Get(kv.Key), Owned: kv.Value))
            .OrderByDescending(x => x.Card.Rarity)
            .ThenBy(x => x.Card.Id, StringComparer.Ordinal)
            .ToList();
        foreach (var (card, owned) in extraCands)
        {
            if (keptExtra.Count >= 10) break;
            usedById.TryGetValue(card.Id, out int u);
            extraByName.TryGetValue(card.Name, out int nmCnt);
            int canAdd = Math.Min(owned - u, GetRuleMaxCopies(run, card) - nmCnt);
            for (int k = 0; k < canAdd && keptExtra.Count < 10; k++)
            {
                keptExtra.Add(card.Id);
                usedById[card.Id] = ++u;
                extraByName[card.Name] = ++nmCnt;
            }
        }
        deck.ExtraCardIds = keptExtra;
    }

    // ======================== 补充包开包逻辑 ========================

    /// <summary>按确定性 RNG 开启一包补充包（5 张，全普通时末张保底为包内随机稀有牌）。</summary>
    public List<PackCardPull> RollPackCards(BoosterPackDef pack, DeterministicRng rng, bool enforceNonFusionMajority = false)
    {
        int count = Math.Max(1, pack.CardsPerPack);
        var byRarity = new Dictionary<Rarity, List<CardDef>>();
        foreach (Rarity r in new[] { Rarity.Common, Rarity.Rare, Rarity.Epic, Rarity.Legendary })
            byRarity[r] = new List<CardDef>();

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cid in pack.CardIds.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (!seenIds.Add(cid)) continue;
            if (!Db.TryGet(cid, out var c) || !c.Collectible || c.Rarity == Rarity.Mythic) continue;
            if (byRarity.TryGetValue(c.Rarity, out var bucket))
                bucket.Add(c);
        }
        var allValid = byRarity.Values.SelectMany(x => x).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        if (allValid.Count == 0) throw new InvalidOperationException($"补充包 {pack.Id} 无有效卡牌");

        var pulls = new List<PackCardPull>(count);
        for (int i = 0; i < count; i++)
        {
            Rarity targetRarity = RollRarity(rng);
            var card = PickCardOfRarity(byRarity, allValid, targetRarity, rng, preferNonFusion: enforceNonFusionMajority && i < 4);
            pulls.Add(new PackCardPull { CardId = card.Id });
        }

        // 保底规则：如果随机出来的 5 张牌都是普通稀有度，则将最后一张变为该包里随机的稀有牌
        bool allCommon = pulls.All(p => Db.Get(p.CardId).Rarity == Rarity.Common);
        if (allCommon && byRarity[Rarity.Rare].Count > 0)
        {
            var rarePool = byRarity[Rarity.Rare];
            var pickedRare = rarePool[rng.NextInt(rarePool.Count)];
            pulls[^1] = new PackCardPull { CardId = pickedRare.Id, WasGuaranteedRare = true };
        }

        return pulls;
    }

    private Rarity RollRarity(DeterministicRng rng)
    {
        var eco = Catalog.Economy;
        int total = Math.Max(1, eco.WeightCommon + eco.WeightRare + eco.WeightEpic + eco.WeightLegendary);
        int roll = rng.NextInt(total);
        if (roll < eco.WeightCommon) return Rarity.Common;
        roll -= eco.WeightCommon;
        if (roll < eco.WeightRare) return Rarity.Rare;
        roll -= eco.WeightRare;
        if (roll < eco.WeightEpic) return Rarity.Epic;
        return Rarity.Legendary;
    }

    private static CardDef PickCardOfRarity(
        Dictionary<Rarity, List<CardDef>> byRarity,
        List<CardDef> allValid,
        Rarity desired,
        DeterministicRng rng,
        bool preferNonFusion)
    {
        Rarity[] fallbackOrder = desired switch
        {
            Rarity.Legendary => new[] { Rarity.Legendary, Rarity.Epic, Rarity.Rare, Rarity.Common },
            Rarity.Epic => new[] { Rarity.Epic, Rarity.Rare, Rarity.Common, Rarity.Legendary },
            Rarity.Rare => new[] { Rarity.Rare, Rarity.Common, Rarity.Epic, Rarity.Legendary },
            _ => new[] { Rarity.Common, Rarity.Rare, Rarity.Epic, Rarity.Legendary },
        };

        foreach (var r in fallbackOrder)
        {
            var bucket = byRarity[r];
            if (bucket.Count == 0) continue;
            if (preferNonFusion)
            {
                var nonFusions = bucket.Where(c => !c.IsFusion).ToList();
                if (nonFusions.Count > 0) return nonFusions[rng.NextInt(nonFusions.Count)];
            }
            return bucket[rng.NextInt(bucket.Count)];
        }
        return allValid[rng.NextInt(allValid.Count)];
    }

    /// <summary>开启待开队列中的下一包补充包，并把卡牌写入收藏（溢出转 DP）。</summary>
    public PackOpenResult OpenNextPendingPack(RunState run)
    {
        if (run.PendingPackIds.Count == 0)
            throw new InvalidOperationException("当前没有待开启的补充包");

        string packId = run.PendingPackIds[0];
        run.PendingPackIds.RemoveAt(0);
        var pack = Catalog.GetPack(packId);
        var rng = LoadRng(run);

        bool initialGuard = run.Phase == RunPhase.OpeningInitialPacks;
        var pulls = RollPackCards(pack, rng, enforceNonFusionMajority: initialGuard);

        // 开局最后一包结束前检查：保证主牌库可编入牌数至少达到第 1 关要求的 10 张
        int totalDust = 0;
        for (int i = 0; i < pulls.Count; i++)
        {
            var (converted, dust) = AddCardToCollection(run, pulls[i].CardId);
            pulls[i].ConvertedToDp = converted;
            pulls[i].DustDp = dust;
            totalDust += dust;
        }

        if (initialGuard && run.PendingPackIds.Count == 0)
        {
            // 只保证收藏里有足够可编入的牌，不再替玩家自动填卡组：
            // 玩家必须自己进构筑界面组牌，才会意识到「开完包要组卡组」。
            EnsureMinimumUsableMainCards(run, pack, rng);
            run.ActiveDeckIndex = 0;
        }

        var result = new PackOpenResult
        {
            PackId = pack.Id,
            PackName = pack.Name,
            Kind = pack.Kind,
            CoverArt = pack.CoverArt,
            AccentColor = pack.AccentColor,
            Pulls = pulls,
            TotalDustDp = totalDust,
        };
        run.LastOpenedPack = result;
        SaveRng(run, rng);
        return result;
    }

    /// <summary>当玩家点完开包结果确认按钮后，推进到下一阶段（还有包则留在此阶段，否则按来源流转）。</summary>
    public void FinishCurrentPackReveal(RunState run)
    {
        run.LastOpenedPack = null;
        if (run.PendingPackIds.Count > 0) return;

        switch (run.Phase)
        {
            case RunPhase.OpeningInitialPacks:
                run.Phase = RunPhase.ChooseEnemy;
                break;

            case RunPhase.OpeningRewardPacks:
                if (run.CurrentFloor >= RunState.TotalFloors)
                {
                    run.Phase = RunPhase.Victory;
                }
                else
                {
                    GenerateShopForCurrentFloor(run);
                    run.Phase = RunPhase.Shop;
                }
                break;

            case RunPhase.OpeningShopPack:
                run.Phase = RunPhase.Shop;
                break;
        }
    }

    private void EnsureMinimumUsableMainCards(RunState run, BoosterPackDef pack, DeterministicRng rng)
    {
        int req = RunState.GetRequiredDeckSize(1);
        int safety = 0;
        while (CountUsableMainCards(run) < req && ++safety < 20)
        {
            var nonFusions = pack.CardIds
                .Where(id => Db.TryGet(id, out var c) && c.Collectible && !c.IsFusion && GetOwnedCount(run, id) < GetRuleMaxCopies(run, c))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            if (nonFusions.Count == 0)
                nonFusions = Db.All.Where(c => c.Collectible && !c.IsFusion && c.Rarity != Rarity.Mythic && GetOwnedCount(run, c.Id) < GetRuleMaxCopies(run, c))
                    .Select(c => c.Id).ToList();
            if (nonFusions.Count == 0) break;
            AddCardToCollection(run, nonFusions[rng.NextInt(nonFusions.Count)]);
        }
    }

    public int CountUsableMainCards(RunState run)
    {
        int total = 0;
        foreach (var kv in run.Collection)
        {
            if (kv.Value <= 0 || !Db.TryGet(kv.Key, out var c) || !c.Collectible || c.IsFusion) continue;
            total += Math.Min(kv.Value, GetRuleMaxCopies(run, c));
        }
        return total;
    }

    // ======================== 构建肉鸽战斗与战后结算 ========================

    public (GameState State, EnemyDef Enemy) CreateBattleForEnemy(RunState run, string enemyId)
    {
        var node = run.Floors[run.CurrentFloor - 1];
        if (!node.CandidateEnemyIds.Contains(enemyId))
            throw new InvalidOperationException($"敌人 {enemyId} 不在第 {run.CurrentFloor} 关候选中");

        var deck = run.Decks[Math.Clamp(run.ActiveDeckIndex, 0, run.Decks.Count - 1)];
        var errs = ValidateRogueDeck(run, deck);
        if (errs.Count > 0)
            throw new InvalidOperationException($"出战卡组不合法：{string.Join("；", errs)}");

        var enemy = Catalog.GetEnemy(enemyId);
        var rng = LoadRng(run);
        ulong battleSeed = rng.NextUlong();
        int firstTeam = rng.NextInt(2);
        run.BattleIndexCounter++;
        run.ActiveEnemyId = enemyId;
        node.ChosenEnemyId = enemyId;
        run.Phase = RunPhase.InBattle;
        SaveRng(run, rng);

        // 冒险技能「神圣庇护」：奇数场次决斗开始前，生命上限永久 +N
        var sanctuarySkill = Catalog.TryGetHeroConfig(run.HeroId);
        if (sanctuarySkill is { SkillKind: AdventureSkillKind.HolySanctuary }
            && run.BattleIndexCounter % 2 == 1
            && run.HolySanctuaryAppliedIndex != run.BattleIndexCounter)
        {
            int step = Math.Max(0, sanctuarySkill.HolySanctuaryHp);
            if (step > 0)
            {
                run.HeroHealthBonus += step;
                run.HolySanctuaryAppliedIndex = run.BattleIndexCounter;
            }
        }

        int playerBaseHp = RunState.GetHeroBaseHealth(run.CurrentFloor) + Math.Max(0, run.HeroHealthBonus);
        var cfg = new RulesConfig
        {
            HeroHealth = playerBaseHp,
            DeckSize = RunState.GetRequiredDeckSize(run.CurrentFloor),
            RogueFloor = run.CurrentFloor,
            RogueOpeningCurse = RogueAscension.AddsOpeningCurse(run.Ascension),
            // 敌人（尤其 8 关 BOSS）允许携带超过玩家上限的额外卡组
            ExtraDeckSize = Math.Max(10, enemy.ExtraDeck.Count),
        };

        var seats = new[]
        {
            new SeatSetup(
                Seat: 0,
                Team: 0,
                HeroId: run.HeroId,
                DeckCardIds: deck.CardIds,
                ExtraDeckCardIds: deck.ExtraCardIds,
                HeroHealthOverride: playerBaseHp,
                RelicIds: run.OwnedRelicIds),
            new SeatSetup(
                Seat: 1,
                Team: 1,
                HeroId: enemy.HeroId,
                DeckCardIds: enemy.Deck,
                ExtraDeckCardIds: enemy.ExtraDeck,
                HeroHealthOverride: enemy.HeroHealth + RogueAscension.GetEnemyHealthBonus(run.Ascension, run.CurrentFloor),
                RelicIds: enemy.RelicIds,
                SpecialRules: enemy.SpecialRules,
                HeroPowerOverride: enemy.HeroPower,
                DisplayNameOverride: enemy.Name,
                HeroArtOverride: enemy.AvatarArt),
        };

        var state = GameEngine.CreateGame(Db, battleSeed, seats, cfg, firstTeam: firstTeam);
        if (run.CarriedDamage > 0 && run.Ascension >= 3)
        {
            var hero = state.GetEntity(state.Players[0].HeroEntityId);
            int health = new GameEngine(Db).GetHealth(state, hero);
            hero.Damage += Math.Clamp(run.CarriedDamage, 0, Math.Max(0, health - 1));
        }
        return (state, enemy);
    }

    /// <summary>Tag Force 6 风格决斗表现 DP 评分结算。</summary>
    public DpReport CalculateBattleDp(GameEngine engine, GameState finishedState, int floor, EnemyDef enemy, int ascension = 0)
    {
        var eco = Catalog.Economy;
        var p = finishedState.Players[0];
        var hero = finishedState.GetEntity(p.HeroEntityId);
        int curHp = Math.Max(0, engine.GetHealth(finishedState, hero));
        int maxHp = Math.Max(1, engine.GetMaxHealth(finishedState, hero));

        var items = new List<DpBreakdownItem>();
        void Add(string label, int amt)
        {
            if (amt > 0) items.Add(new DpBreakdownItem { Label = label, Amount = amt });
        }

        string Fmt(string template, int floorNo, int turns, int count, int amount, int hp) =>
            (template ?? "")
                .Replace("{floor}", floorNo.ToString())
                .Replace("{turns}", turns.ToString())
                .Replace("{count}", count.ToString())
                .Replace("{amount}", amount.ToString())
                .Replace("{hp}", hp.ToString());

        Add(Fmt(eco.WinBaseLabel, floor, p.Metrics.TurnsTaken, 0, 0, curHp), eco.WinBaseDp + (floor - 1) * eco.WinFloorStepDp);

        if (p.Metrics.DamageTaken == 0)
            Add(Fmt(eco.NoDamageLabel, floor, p.Metrics.TurnsTaken, 0, 0, curHp), eco.NoDamageBonusDp);
        else if (curHp * 100 <= maxHp * 30)
            Add(Fmt(eco.ComebackLabel, floor, p.Metrics.TurnsTaken, 0, 0, curHp), eco.ComebackBonusDp);

        if (p.Metrics.TurnsTaken <= eco.QuickWinTurnLimit)
            Add(Fmt(eco.QuickWinLabel, floor, p.Metrics.TurnsTaken, 0, 0, curHp), eco.QuickWinBonusDp);

        if (p.Metrics.FusionsSummoned > 0)
            Add(Fmt(eco.FusionLabel, floor, p.Metrics.TurnsTaken, p.Metrics.FusionsSummoned, 0, curHp),
                Math.Min(eco.FusionBonusMaxDp, p.Metrics.FusionsSummoned * eco.FusionBonusPerSummonDp));

        if (p.Metrics.SpellsPlayed >= eco.SpellMasterThreshold)
            Add(Fmt(eco.SpellMasterLabel, floor, p.Metrics.TurnsTaken, p.Metrics.SpellsPlayed, 0, curHp), eco.SpellMasterBonusDp);

        if (p.Metrics.TrapsTriggered > 0)
            Add(Fmt(eco.TrapLabel, floor, p.Metrics.TurnsTaken, p.Metrics.TrapsTriggered, 0, curHp), eco.TrapTriggerBonusDp);

        if (p.Metrics.OverkillDamage > 0)
            Add(Fmt(eco.OverkillLabel, floor, p.Metrics.TurnsTaken, 0, p.Metrics.OverkillDamage, curHp),
                Math.Min(eco.OverkillBonusMaxDp, p.Metrics.OverkillDamage * eco.OverkillBonusPerDamageDp));

        if (curHp > 0 && eco.RemainingHpDpPerPoint > 0)
            Add(Fmt(eco.RemainingHpLabel, floor, p.Metrics.TurnsTaken, 0, 0, curHp), curHp * eco.RemainingHpDpPerPoint);

        int beforeAscension = items.Sum(x => x.Amount);
        int total = RogueAscension.AdjustDp(ascension, beforeAscension);
        if (total < beforeAscension)
            items.Add(new DpBreakdownItem { Label = eco.PenaltyLabel ?? "弹尽援绝", Amount = total - beforeAscension });
        return new DpReport
        {
            Floor = floor,
            EnemyName = enemy.Name,
            Items = items,
            TotalDp = total,
        };
    }

    private DefeatReport BuildDefeatReport(RunState run, GameEngine engine, GameState finishedState, EnemyDef enemy)
    {
        var p = finishedState.Players[0];
        var hero = finishedState.GetEntity(p.HeroEntityId);
        var hpDef = enemy.HeroPower ?? Db.GetHero(enemy.HeroId).HeroPower;
        int playerHp = Math.Max(0, engine.GetHealth(finishedState, hero));
        int enemyHp = finishedState.Players.Length > 1
            ? Math.Max(0, engine.GetHealth(finishedState, finishedState.GetEntity(finishedState.Players[1].HeroEntityId)))
            : 0;

        string cause;
        if (!string.IsNullOrEmpty(finishedState.WinReason))
        {
            // 特殊胜利（如被封印的艾克佐迪亚五部件）：英雄血量可能是满的，绝不能说成「生命归零」
            cause = finishedState.WinReason == "被封印的艾克佐迪亚"
                ? $"第 {finishedState.TurnNumber} 回合，对手集齐「被封印的艾克佐迪亚」五部件，达成特殊胜利。"
                : $"第 {finishedState.TurnNumber} 回合，对手通过「{finishedState.WinReason}」达成特殊胜利。";
        }
        else if (p.LastHeroDamageAmount > 0 && p.LastHeroDamageSource.Length > 0)
            cause = $"第 {p.LastHeroDamageTurn} 回合，被「{p.LastHeroDamageSource}」的 {p.LastHeroDamageAmount} 点伤害击破。";
        else if (p.LastHeroDamageAmount > 0)
            cause = $"第 {p.LastHeroDamageTurn} 回合，英雄生命被 {p.LastHeroDamageAmount} 点效果伤害耗尽。";
        else
            cause = "英雄生命归零。";

        var m = p.Metrics;
        return new DefeatReport
        {
            Floor = run.CurrentFloor,
            EnemyId = enemy.Id,
            EnemyName = enemy.Name,
            EnemyTitle = enemy.Title,
            EnemyHeroId = enemy.HeroId,
            EnemyAvatarArt = enemy.AvatarArt,
            EnemyHeroPowerName = hpDef.Name,
            EnemyHeroPowerText = hpDef.Text,
            EnemyHeroPowerPassive = hpDef.Passive,
            EnemyHeroPowerCost = hpDef.Cost,
            EnemyHpLeft = enemyHp,
            PlayerHp = playerHp,
            PlayerMaxHp = engine.GetMaxHealth(finishedState, hero),
            Cause = cause,
            TurnNumber = finishedState.TurnNumber,
            TurnsTaken = m.TurnsTaken,
            MinionsPlayed = m.MinionsPlayed,
            SpellsPlayed = m.SpellsPlayed,
            TrapsTriggered = m.TrapsTriggered,
            FusionsSummoned = m.FusionsSummoned,
            DamageDealt = m.DamageDealt,
            DamageTaken = m.DamageTaken,
            OverkillDamage = m.OverkillDamage,
            DeckCardCount = run.Decks.Count > 0 && run.ActiveDeckIndex < run.Decks.Count
                ? run.Decks[run.ActiveDeckIndex].CardIds.Count
                : 0,
        };
    }

    /// <summary>结算肉鸽战斗结果：胜利则发 DP、收「神·强夺」战利品、生成奇偶发现奖励与奖励卡包；失败则进入结算。</summary>
    public void CompleteBattle(RunState run, GameEngine engine, GameState finishedState, RogueMetaProgress? meta = null)
    {
        bool playerWon = finishedState.WinningTeam == 0;
        var enemy = Catalog.GetEnemy(run.ActiveEnemyId!);

        // 无论胜负，「神·强夺」已收入收藏的牌留存（仅胜场进入后续构筑）
        var stolen = new List<string>(finishedState.Players[0].StolenToCollectionCardIds);
        foreach (var cid in stolen)
            AddCardToCollection(run, cid);

        if (!playerWon)
        {
            run.Defeat = BuildDefeatReport(run, engine, finishedState, enemy);
            run.Phase = RunPhase.Defeat;
            if (meta != null) RecordRunToMeta(run, meta, victory: false);
            return;
        }

        var node = run.Floors[run.CurrentFloor - 1];
        node.Cleared = true;
        run.BattlesWon++;

        var hero = finishedState.GetEntity(finishedState.Players[0].HeroEntityId);
        int missingHealth = Math.Max(0, engine.GetMaxHealth(finishedState, hero) - engine.GetHealth(finishedState, hero));
        run.CarriedDamage = RogueAscension.GetCarriedDamage(run.Ascension, run.CurrentFloor, missingHealth);

        var dpReport = CalculateBattleDp(engine, finishedState, run.CurrentFloor, enemy, run.Ascension);
        run.DuelPoints += dpReport.TotalDp;
        run.TotalDpEarned += dpReport.TotalDp;

        var rng = LoadRng(run);
        var heroCfg = Catalog.GetHeroConfig(run.HeroId);
        int discoverChoices = 3 + heroCfg.RewardDiscoverBonus;

        bool isOddFloor = (run.CurrentFloor % 2) == 1;
        var offerIds = new List<string>();
        if (isOddFloor)
        {
            // 奇数关：发现一张神话牌
            var mythics = Db.All
                .Where(c => c.Collectible && c.Rarity == Rarity.Mythic)
                .Select(c => c.Id)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            // 优先未拥有的神话牌
            var unowned = mythics.Where(id => GetOwnedCount(run, id) == 0).ToList();
            var pool = unowned.Count >= discoverChoices ? unowned : mythics;
            rng.Shuffle(pool);
            offerIds.AddRange(pool.Take(discoverChoices));
        }
        else
        {
            // 偶数关：发现一个未拥有的神器
            var unownedRelics = Catalog.Relics
                .Where(r => !run.OwnedRelicIds.Contains(r.Id))
                .Select(r => r.Id)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            rng.Shuffle(unownedRelics);
            offerIds.AddRange(unownedRelics.Take(discoverChoices));
        }

        // 战后卡包：1 包角色包 + (1 + 英雄额外敌人包加成) 包敌人包
        var rewardPacks = new List<string> { heroCfg.StarterPackId };
        if (!string.IsNullOrEmpty(enemy.EnemyPackId) && Catalog.TryGetPack(enemy.EnemyPackId) != null)
        {
            int enemyPackCount = 1 + heroCfg.ExtraEnemyPacksOnWin;
            for (int i = 0; i < enemyPackCount; i++)
                rewardPacks.Add(enemy.EnemyPackId);
        }

        run.PendingReward = new PendingRewardState
        {
            Floor = run.CurrentFloor,
            EnemyId = enemy.Id,
            EnemyName = enemy.Name,
            DpReport = dpReport,
            IsMythicOffer = isOddFloor,
            OfferIds = offerIds,
            DiscoveryClaimed = offerIds.Count == 0,
            StolenCardIds = stolen,
            RewardPackIds = rewardPacks,
        };
        run.Phase = RunPhase.BattleReward;
        SaveRng(run, rng);

        if (meta != null && run.CurrentFloor > meta.HighestFloorReached)
            meta.HighestFloorReached = run.CurrentFloor;
    }

    /// <summary>在战后奖励界面选定 1 张神话牌（奇）或 1 个神器（偶），随后把战后补充包放入待开队列进入 3D 开包。</summary>
    public void ClaimBattleDiscovery(RunState run, string chosenId, RogueMetaProgress? meta = null)
    {
        var rew = run.PendingReward ?? throw new InvalidOperationException("当前没有待领取的战后奖励");
        if (!rew.DiscoveryClaimed)
        {
            if (!rew.OfferIds.Contains(chosenId))
                throw new InvalidOperationException($"无效的奖励选择：{chosenId}");

            if (rew.IsMythicOffer)
            {
                AddCardToCollection(run, chosenId);
                if (meta != null && !meta.DiscoveredMythicIds.Contains(chosenId))
                    meta.DiscoveredMythicIds.Add(chosenId);
            }
            else
            {
                if (!run.OwnedRelicIds.Contains(chosenId))
                    run.OwnedRelicIds.Add(chosenId);
                if (meta != null && !meta.DiscoveredRelicIds.Contains(chosenId))
                    meta.DiscoveredRelicIds.Add(chosenId);
            }
            rew.DiscoveryClaimed = true;
            rew.ClaimedId = chosenId;
        }

        run.PendingPackIds.AddRange(rew.RewardPackIds);
        run.PendingReward = null;
        if (run.PendingPackIds.Count > 0)
        {
            run.Phase = RunPhase.OpeningRewardPacks;
        }
        else if (run.CurrentFloor >= RunState.TotalFloors)
        {
            run.Phase = RunPhase.Victory;
            if (meta != null) RecordRunToMeta(run, meta, victory: true);
        }
        else
        {
            GenerateShopForCurrentFloor(run);
            run.Phase = RunPhase.Shop;
        }
    }

    // ======================== 中场牌店（单卡 + 3 卡包（最左 5 折） + 2 神器 + 刷新） ========================

    public int ApplyShopDiscount(RunState run, int basePrice)
    {
        var heroCfg = Catalog.GetHeroConfig(run.HeroId);
        if (heroCfg.ShopDiscountPct <= 0) return basePrice;
        return Math.Max(1, basePrice * (100 - heroCfg.ShopDiscountPct) / 100);
    }

    /// <summary>牌店最左侧补充包的限时 5 折（与英雄折扣取更低者）。</summary>
    public int ApplyHalfPriceDiscount(RunState run, int basePrice)
    {
        int half = Math.Max(1, basePrice / 2);
        int heroDiscounted = ApplyShopDiscount(run, basePrice);
        return Math.Min(half, heroDiscounted);
    }

    /// <summary>牌店活动折扣（开业酬宾 8 折等）。只作用于单卡与补充包，神器不参与，且不与最左 5 折包叠加。</summary>
    public static int ApplySaleDiscount(int price, int saleOffPct)
    {
        if (saleOffPct <= 0) return price;
        return Math.Max(1, price * (100 - saleOffPct) / 100);
    }

    public int GetShopRefreshCost(RunState run)
    {
        if (run.CurrentShop == null) return Catalog.Economy.ShopRefreshBaseCost;
        if (run.CurrentShop.FreeRefreshesRemaining > 0) return 0;
        int paidRefreshes = run.CurrentShop.RefreshCount;
        return Catalog.Economy.ShopRefreshBaseCost + paidRefreshes * Catalog.Economy.ShopRefreshStepCost;
    }

    public void GenerateShopForCurrentFloor(RunState run)
    {
        var heroCfg = Catalog.GetHeroConfig(run.HeroId);
        var shop = new ShopState
        {
            FloorAfter = run.CurrentFloor,
            RefreshCount = 0,
            FreeRefreshesRemaining = heroCfg.FreeShopRefreshes,
        };
        run.CurrentShop = shop;
        PopulateShopShelves(run, shop);
    }

    private void PopulateShopShelves(RunState run, ShopState shop)
    {
        var rng = LoadRng(run);
        shop.Cards.Clear();
        shop.Packs.Clear();
        shop.Relics.Clear();

        // 开业酬宾：打完第一关、前往第二关前的这家店，单卡与补充包 8 折
        shop.SaleOffPct = run.CurrentFloor == 1 ? Catalog.Economy.OpeningSaleOffPct : 0;

        var shopPacks = Catalog.GetPacksByKind(BoosterPackKind.Shop);
        if (shopPacks.Count == 0) shopPacks = Catalog.Packs.ToList();

        // 1. 货架单卡：从随机补充包按开包规则抽出整包（牌店包当前为 6 张），分别标价选购
        var sourcePack = shopPacks[rng.NextInt(shopPacks.Count)];
        var rolledCards = RollPackCards(sourcePack, rng);
        for (int i = 0; i < rolledCards.Count; i++)
        {
            var cDef = Db.Get(rolledCards[i].CardId);
            int baseP = Catalog.Economy.GetCardShopPrice(cDef.Rarity);
            shop.Cards.Add(new ShopCardOffer
            {
                CardId = cDef.Id,
                BasePrice = baseP,
                FinalPrice = ApplySaleDiscount(ApplyShopDiscount(run, baseP), shop.SaleOffPct),
            });
        }

        // 2. 货架补充包：3 包不重复的补充包，最左侧（第 0 位）限时 5 折（活动折扣不叠加）
        var packIds = shopPacks.Select(p => p.Id).ToList();
        rng.Shuffle(packIds);
        int packIdx = 0;
        foreach (var pid in packIds.Take(3))
        {
            var pDef = Catalog.GetPack(pid);
            bool halfOff = packIdx++ == 0;
            int baseP = pDef.Price;
            shop.Packs.Add(new ShopPackOffer
            {
                PackId = pid,
                BasePrice = baseP,
                FinalPrice = halfOff
                    ? ApplyHalfPriceDiscount(run, baseP)
                    : ApplySaleDiscount(ApplyShopDiscount(run, baseP), shop.SaleOffPct),
                HalfPrice = halfOff,
            });
        }

        // 3. 货架神器：至多 2 个不重复的未拥有神器（神器不参与活动折扣）
        var unownedRelics = Catalog.Relics
            .Where(r => !run.OwnedRelicIds.Contains(r.Id))
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
        rng.Shuffle(unownedRelics);
        foreach (var rel in unownedRelics.Take(2))
        {
            int baseP = rel.ShopPrice > 0 ? rel.ShopPrice : Catalog.Economy.ShopRelicPrice;
            shop.Relics.Add(new ShopRelicOffer
            {
                RelicId = rel.Id,
                BasePrice = baseP,
                FinalPrice = ApplyShopDiscount(run, baseP),
            });
        }

        SaveRng(run, rng);
    }

    public bool TryBuyShopCard(RunState run, int index, out string? error)
    {
        error = null;
        var shop = run.CurrentShop;
        if (run.Phase != RunPhase.Shop || shop == null || index < 0 || index >= shop.Cards.Count)
        {
            error = "无效的货架单卡";
            return false;
        }
        var offer = shop.Cards[index];
        if (offer.Sold) { error = "该单卡已售罄"; return false; }
        if (run.DuelPoints < offer.FinalPrice) { error = "决斗点不足"; return false; }

        run.DuelPoints -= offer.FinalPrice;
        offer.Sold = true;
        AddCardToCollection(run, offer.CardId);
        return true;
    }

    public bool TryBuyShopPack(RunState run, int index, out string? error)
    {
        error = null;
        var shop = run.CurrentShop;
        if (run.Phase != RunPhase.Shop || shop == null || index < 0 || index >= shop.Packs.Count)
        {
            error = "无效的货架补充包";
            return false;
        }
        var offer = shop.Packs[index];
        if (offer.Sold) { error = "该补充包已售罄"; return false; }
        if (run.DuelPoints < offer.FinalPrice) { error = "决斗点不足"; return false; }

        run.DuelPoints -= offer.FinalPrice;
        offer.Sold = true;
        run.PendingPackIds.Add(offer.PackId);
        run.Phase = RunPhase.OpeningShopPack;
        return true;
    }

    public bool TryBuyShopRelic(RunState run, int index, RogueMetaProgress? meta, out string? error)
    {
        error = null;
        var shop = run.CurrentShop;
        if (run.Phase != RunPhase.Shop || shop == null || index < 0 || index >= shop.Relics.Count)
        {
            error = "无效的货架神器";
            return false;
        }
        var offer = shop.Relics[index];
        if (offer.Sold) { error = "该神器已售罄"; return false; }
        if (run.OwnedRelicIds.Contains(offer.RelicId)) { error = "已拥有该神器"; return false; }
        if (run.DuelPoints < offer.FinalPrice) { error = "决斗点不足"; return false; }

        run.DuelPoints -= offer.FinalPrice;
        offer.Sold = true;
        run.OwnedRelicIds.Add(offer.RelicId);
        if (meta != null && !meta.DiscoveredRelicIds.Contains(offer.RelicId))
            meta.DiscoveredRelicIds.Add(offer.RelicId);
        return true;
    }

    public bool TryRefreshShop(RunState run, out string? error)
    {
        error = null;
        var shop = run.CurrentShop;
        if (run.Phase != RunPhase.Shop || shop == null)
        {
            error = "当前不在牌店中";
            return false;
        }
        int cost = GetShopRefreshCost(run);
        if (run.DuelPoints < cost)
        {
            error = $"刷新需要 {cost} DP，当前决斗点不足";
            return false;
        }
        if (shop.FreeRefreshesRemaining > 0)
            shop.FreeRefreshesRemaining--;
        else
        {
            run.DuelPoints -= cost;
            shop.RefreshCount++;
        }

        PopulateShopShelves(run, shop);
        return true;
    }

    public void LeaveShopToNextFloor(RunState run)
    {
        if (run.Phase != RunPhase.Shop) return;
        run.CurrentShop = null;
        run.CurrentFloor = Math.Min(RunState.TotalFloors, run.CurrentFloor + 1);
        run.Phase = RunPhase.ChooseEnemy;
    }

    public void RecordRunToMeta(RunState run, RogueMetaProgress meta, bool victory)
    {
        meta.TotalRuns++;
        if (victory)
        {
            meta.TotalVictories++;
            if (!meta.ClearedHeroIds.Contains(run.HeroId))
                meta.ClearedHeroIds.Add(run.HeroId);
            int nextAscension = Math.Clamp(run.Ascension + 1, 0, RogueAscension.MaxLevel);
            meta.UnlockedAscensionByHero[run.HeroId] = Math.Max(meta.GetUnlockedAscension(run.HeroId), nextAscension);
        }
        if (run.CurrentFloor > meta.HighestFloorReached)
            meta.HighestFloorReached = run.CurrentFloor;
        meta.TotalDpLifetime += run.TotalDpEarned;
        foreach (var rid in run.OwnedRelicIds)
            if (!meta.DiscoveredRelicIds.Contains(rid)) meta.DiscoveredRelicIds.Add(rid);
        foreach (var kv in run.Collection)
            if (kv.Value > 0 && Db.TryGet(kv.Key, out var c) && c.Rarity == Rarity.Mythic && !meta.DiscoveredMythicIds.Contains(kv.Key))
                meta.DiscoveredMythicIds.Add(kv.Key);
    }
}
