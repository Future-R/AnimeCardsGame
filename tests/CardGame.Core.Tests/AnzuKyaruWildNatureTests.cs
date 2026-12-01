using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>真崎杏子（神圣庇护/治愈之光）、猫耳魔法使 凯露（换英雄）、神器「狂野凶猛的大自然」。</summary>
public class AnzuKyaruWildNatureTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        string dataDir = Path.Combine(RepoRoot(), "godot", "data");
        var files = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(files.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    });

    private static readonly Lazy<RogueCatalog> Catalog = new(() =>
    {
        string rDir = Path.Combine(RepoRoot(), "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    });

    private static (GameEngine Engine, GameState State) CleanMatch(
        string hero0 = "H-KAIBA", string hero1 = "H-KAIBA", IReadOnlyList<string>? relics0 = null, ulong seed = 20261201UL)
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("精灵剑士")!.Id, 12).ToArray();
        var seats = new[]
        {
            new SeatSetup(0, 0, hero0, filler, null, RelicIds: relics0),
            new SeatSetup(1, 1, hero1, filler, null),
        };
        var state = GameEngine.CreateGame(Db.Value, seed, seats);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Give(GameEngine engine, GameState state, int seat, string name, Zone zone = Zone.Hand, int slot = 0)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var p = state.Players[seat];
        switch (zone)
        {
            case Zone.Hand: p.Hand.Add(ent.Id); break;
            case Zone.Deck: p.Deck.Add(ent.Id); break;
            case Zone.Graveyard: p.Graveyard.Add(ent.Id); break;
            case Zone.Board:
                p.MinionSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.SummonedThisTurn = false;
                break;
        }
        return ent;
    }

    // ===================== 真崎杏子 =====================

    [Fact]
    public void AnzuHeroPower_HealsFriendlyCharacterForTwo()
    {
        var (engine, state) = CleanMatch("H-ANZU");
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        engine.DealDamage(state, hero, 5, new List<GameEvent>());
        Assert.Equal(25, engine.GetHealth(state, hero));

        state.Players[0].Mana = 10;
        engine.Apply(state, new HeroPowerCmd(0, hero.Id));
        Assert.Equal(27, engine.GetHealth(state, hero));
        Assert.Equal(8, state.Players[0].Mana);
    }

    [Fact]
    public void AnzuHeroPower_CanHealDamagedFriendlyMinion()
    {
        var (engine, state) = CleanMatch("H-ANZU");
        var minion = Give(engine, state, 0, "岩石巨兵", Zone.Board, 0);
        engine.DealDamage(state, minion, 4, new List<GameEvent>());
        Assert.Equal(2, engine.GetHealth(state, minion));

        engine.Apply(state, new HeroPowerCmd(0, minion.Id));
        Assert.Equal(4, engine.GetHealth(state, minion));
    }

    [Fact]
    public void HolySanctuary_PermanentMaxHpOnOddBattlesOnly()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-ANZU", 4321UL);
        Assert.Equal("PACK-HERO-ANZU", Catalog.Value.GetHeroConfig("H-ANZU").StarterPackId);

        for (int i = 0; i < Catalog.Value.Economy.InitialHeroPacks; i++)
        {
            ctrl.OpenNextPendingPack(run);
            ctrl.FinishCurrentPackReveal(run);
        }
        Assert.Equal(RunPhase.ChooseEnemy, run.Phase);
        // 开局不再自动填卡组，测试里手动补齐
        ctrl.AutoCompleteDeck(run, 0, floorOverride: 1);

        string enemyId = run.Floors[0].CandidateEnemyIds[0];
        int baseHp = RunState.GetHeroBaseHealth(run.CurrentFloor);

        // 第 1 场（奇数）：+5
        var (b1, _) = ctrl.CreateBattleForEnemy(run, enemyId);
        Assert.Equal(5, run.HeroHealthBonus);
        Assert.Equal(baseHp + 5, b1.GetEntity(b1.Players[0].HeroEntityId).BaseHp);

        // 第 2 场（偶数）：不加
        var (b2, _) = ctrl.CreateBattleForEnemy(run, enemyId);
        Assert.Equal(5, run.HeroHealthBonus);
        Assert.Equal(baseHp + 5, b2.GetEntity(b2.Players[0].HeroEntityId).BaseHp);

        // 第 3 场（奇数）：再 +5，永久累积
        var (b3, _) = ctrl.CreateBattleForEnemy(run, enemyId);
        Assert.Equal(10, run.HeroHealthBonus);
        Assert.Equal(baseHp + 10, b3.GetEntity(b3.Players[0].HeroEntityId).BaseHp);
    }

    [Fact]
    public void AnzuPack_IsHeartfirePriestStyle()
    {
        var pack = Catalog.Value.GetPack("PACK-HERO-ANZU");
        Assert.Equal(BoosterPackKind.Character, pack.Kind);
        Assert.True(pack.CardIds.Count >= 25, "角色包卡池过小");
        Assert.All(pack.CardIds, cid => Assert.True(Db.Value.TryGet(cid, out var c) && c.Collectible, cid));

        // 心火牧三件套：治疗、生命翻倍、交换攻血
        Assert.Contains("S2-025", pack.CardIds); // 治疗之母
        Assert.Contains("S2-085", pack.CardIds); // D2护盾
        Assert.Contains("S1-072", pack.CardIds); // 左手持剑右手持盾
    }

    // ===================== 猫耳魔法使 凯露 =====================

    [Fact]
    public void Kyaru_ReplacesHero_AndDestroysMinionsWithAtkUpToFour()
    {
        var (engine, state) = CleanMatch();
        var mySmall = Give(engine, state, 0, "岩石巨兵", Zone.Board, 0);      // 1 攻
        var enemySmall = Give(engine, state, 1, "杀手熊猫", Zone.Board, 0);   // 4 攻
        var enemyBig = Give(engine, state, 1, "青眼白龙", Zone.Board, 1);     // 9 攻
        var kyaru = Give(engine, state, 0, "猫耳魔法使 凯露");

        var events = engine.Apply(state, new PlayCardCmd(0, kyaru.Id, SlotIndex: 1));

        // 英雄替换为凯露（生命/护甲保留，技能换成闪电球）
        Assert.Equal("H-KYARU", state.Players[0].HeroId);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        Assert.Equal("H-KYARU", hero.CardId);
        Assert.Equal(30, engine.GetMaxHealth(state, hero));
        Assert.Contains(events, e => e is HeroSwappedEvt s && s.Seat == 0 && s.NewHeroId == "H-KYARU");
        var power = engine.GetHeroPower(state.Players[0]);
        Assert.Equal("闪电球", power.Name);
        Assert.Equal(1, power.Cost);

        // 攻击不大于 4 的随从全灭（含自己 4 攻与友方 1 攻），5 攻以上存活
        Assert.Equal(Zone.Graveyard, mySmall.Zone);
        Assert.Equal(Zone.Graveyard, enemySmall.Zone);
        Assert.Equal(Zone.Graveyard, kyaru.Zone);
        Assert.Equal(Zone.Board, enemyBig.Zone);
    }

    [Fact]
    public void KyaruHeroPower_DealsFiveSpellDamageToEnemyCharacter()
    {
        var (engine, state) = CleanMatch();
        var kyaru = Give(engine, state, 0, "猫耳魔法使 凯露");
        engine.Apply(state, new PlayCardCmd(0, kyaru.Id, SlotIndex: 0));

        state.Players[0].Mana = 5;
        int enemyHeroId = state.Players[1].HeroEntityId;
        engine.Apply(state, new HeroPowerCmd(0, enemyHeroId));

        Assert.Equal(25, engine.GetHealth(state, state.GetEntity(enemyHeroId)));
        Assert.Equal(4, state.Players[0].Mana);
    }

    // ===================== 神器：狂野凶猛的大自然 =====================

    [Fact]
    public void WildNature_DrawsAndBuffsDrawnBeast()
    {
        var (engine, state) = CleanMatch(relics0: new[] { "R-15" });
        var pig = Give(engine, state, 0, "野猪士兵");            // 1 费野兽
        var topBeast = Give(engine, state, 0, "杀手熊猫", Zone.Deck);

        var events = engine.Apply(state, new PlayCardCmd(0, pig.Id, SlotIndex: 0));

        Assert.Contains(events, e => e is RelicTriggeredEvt r && r.RelicId == "R-15");
        Assert.Contains(state.Players[0].Hand, id => id == topBeast.Id);
        var buffed = state.GetEntity(topBeast.Id);
        Assert.Equal(6, engine.GetAttack(state, buffed)); // 4 + 2
        Assert.Equal(3, engine.GetHealth(state, buffed)); // 1 + 2
    }

    [Fact]
    public void WildNature_DrawsButDoesNotBuffNonBeast()
    {
        var (engine, state) = CleanMatch(relics0: new[] { "R-15" });
        var pig = Give(engine, state, 0, "野猪士兵");
        var topWarrior = Give(engine, state, 0, "精灵剑士", Zone.Deck);

        engine.Apply(state, new PlayCardCmd(0, pig.Id, SlotIndex: 0));

        Assert.Contains(state.Players[0].Hand, id => id == topWarrior.Id);
        var drawn = state.GetEntity(topWarrior.Id);
        var def = Db.Value.Get("S1-025");
        Assert.Equal(def.Attack, engine.GetAttack(state, drawn));
        Assert.Equal(def.Health, engine.GetHealth(state, drawn));
    }

    [Fact]
    public void WildNature_DoesNothingWhenPlayingNonBeast()
    {
        var (engine, state) = CleanMatch(relics0: new[] { "R-15" });
        var warrior = Give(engine, state, 0, "精灵剑士");
        var topBeast = Give(engine, state, 0, "杀手熊猫", Zone.Deck);

        engine.Apply(state, new PlayCardCmd(0, warrior.Id, SlotIndex: 0));

        Assert.DoesNotContain(state.Players[0].Hand, id => id == topBeast.Id);
        Assert.Equal(Zone.Deck, state.GetEntity(topBeast.Id).Zone);
    }

    [Fact]
    public void Kyaru_IsDerivativeHero_NotSelectableInDeckBuilder()
    {
        Assert.False(Db.Value.GetHero("H-KYARU").Selectable);
        Assert.DoesNotContain(Db.Value.SelectableHeroes, h => h.Id == "H-KYARU");
        Assert.Contains(Db.Value.SelectableHeroes, h => h.Id == "H-ANZU");

        var deck = new DeckDefinition
        {
            Name = "凯露出战",
            HeroId = "H-KYARU",
            CardIds = Enumerable.Repeat(Db.Value.FindByName("精灵剑士")!.Id, 30).ToList(),
        };
        var errors = DeckCodec.ValidateDeck(Db.Value, deck);
        Assert.Contains(errors, e => e.Contains("衍生物英雄", StringComparison.Ordinal));
    }
}
