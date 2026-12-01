using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class Set2EffectsTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal)
            .Select(File.ReadAllText), File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) Board(ulong seed = 100)
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var player in state.Players)
        {
            foreach (int id in player.Hand.Concat(player.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            player.Hand.Clear(); player.Deck.Clear(); player.Mana = player.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, int seat, string name, Zone zone = Zone.Hand, int slot = 0)
    {
        var entity = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var player = state.Players[seat];
        switch (zone)
        {
            case Zone.Hand: player.Hand.Add(entity.Id); break;
            case Zone.Deck: player.Deck.Add(entity.Id); break;
            case Zone.ExtraDeck: player.ExtraDeck.Add(entity.Id); break;
            case Zone.Graveyard: player.Graveyard.Add(entity.Id); break;
            case Zone.Board: player.MinionSlots[slot] = entity.Id; entity.SlotIndex = slot; entity.PlayOrder = state.NextPlayOrder++; break;
            case Zone.SpellZone: player.SpellSlots[slot] = entity.Id; entity.SlotIndex = slot; entity.PlayOrder = state.NextPlayOrder++; break;
        }
        return entity;
    }

    private static void Play(GameEngine engine, GameState state, string name, int slot = -1, int target = 0)
    {
        state.Players[0].Mana = 10;
        var card = Put(engine, state, 0, name);
        var command = new PlayCardCmd(0, card.Id, slot, target);
        Assert.Null(engine.Validate(state, command));
        engine.Apply(state, command);
    }

    [Fact]
    public void Storm_DestroysBothPlayersBackrows_WithoutTriggeringTrapsOrMinionDeaths()
    {
        var (engine, state) = Board();
        var amulet = Put(engine, state, 0, "光之护封剑", Zone.SpellZone);
        var trap = Put(engine, state, 1, "激流葬", Zone.SpellZone);
        var minion = Put(engine, state, 1, "蓝宝石龙", Zone.Board);
        Play(engine, state, "大风暴");
        Assert.Equal(Zone.Graveyard, amulet.Zone);
        Assert.Equal(Zone.Graveyard, trap.Zone);
        Assert.All(state.Players, p => Assert.All(p.SpellSlots, id => Assert.Equal(0, id)));
        Assert.Equal(Zone.Board, minion.Zone);
        Assert.Equal(0, minion.Damage);
    }

    [Fact]
    public void TradeIn_UsesCurrentCostAndRoundsDown()
    {
        var (engine, state) = Board();
        var target = Put(engine, state, 0, "外星人士兵", Zone.Board);
        target.BaseCost = 7;
        for (int i = 0; i < 4; i++) Put(engine, state, 0, "蓝宝石龙", Zone.Deck);
        Play(engine, state, "抵价购物", target: target.Id);
        Assert.Equal(Zone.Graveyard, target.Zone);
        Assert.Equal(3, state.Players[0].Hand.Count);
        Assert.Single(state.Players[0].Deck);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThunderNyanNyan_ElementalChainAndOverload(bool chain)
    {
        var (engine, state) = Board();
        state.Players[0].PlayedElementalLastTurn = chain;
        Play(engine, state, "雷电娘娘", slot: 0);
        var minion = state.GetEntity(state.Players[0].MinionSlots[0]);
        if (chain)
        {
            Assert.NotNull(state.PendingChoice);
            Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
            int rolled = state.PendingChoice.RolledOptionIndex;
            var evts = engine.Apply(state, new ChooseCmd(0, 0));
            Assert.Contains(evts, e => e is MinionEvolvedEvt me && me.EntityId == minion.Id && me.OptionIndex == rolled);
        }
        else
        {
            Assert.Null(state.PendingChoice);
            Assert.Equal(5, engine.GetAttack(state, minion));
            Assert.Equal(5, engine.GetHealth(state, minion));
        }
        Assert.Equal(1, state.Players[0].OverloadNext);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Harpie_RequiresAnotherHarpie(bool hasOther)
    {
        var (engine, state) = Board();
        if (hasOther) Put(engine, state, 0, "鹰身女郎", Zone.Board, 1);
        Play(engine, state, "鹰身女郎", slot: 0);
        var harpie = state.GetEntity(state.Players[0].MinionSlots[0]);
        Assert.Equal(hasOther ? 4 : 3, engine.GetAttack(state, harpie));
        Assert.Equal(hasOther ? 4 : 3, engine.GetHealth(state, harpie));
        Assert.Equal(hasOther, engine.HasKeyword(state, harpie, KeywordFlags.Rush));
    }

    [Fact]
    public void Factory_DiscoversOnlyCheapNormalMinionsFromBothGraveyards_AndGivesTwoCopies()
    {
        var (engine, state) = Board();
        var panda = Put(engine, state, 1, "杀手熊猫", Zone.Graveyard);
        Put(engine, state, 0, "我方英雄", Zone.Graveyard);
        Put(engine, state, 1, "蓝宝石龙", Zone.Graveyard);
        Put(engine, state, 0, "鹰身女郎", Zone.Graveyard);
        Play(engine, state, "暗之量产工厂");
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(2, state.PendingChoice!.OptionCardIds.Count);
        int choice = state.PendingChoice.OptionCardIds.IndexOf(panda.CardId);
        var clone = state.Clone();
        engine.Apply(state, new ChooseCmd(0, choice));
        engine.Apply(clone, new ChooseCmd(0, choice));
        Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(clone));
        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.All(state.Players[0].Hand, id => Assert.Equal(panda.CardId, state.GetEntity(id).CardId));
        Assert.Equal(Zone.Graveyard, panda.Zone);
    }

    [Fact]
    public void Jitako_RandomlyDiscardsThenDiscoversWarriorAndSummonsThreeThreeCopy()
    {
        var (engine, state) = Board();
        var discarded = Put(engine, state, 0, "我方英雄");
        Put(engine, state, 1, "传说的剑豪", Zone.Graveyard);
        Play(engine, state, "阴阳士 姬塔子", slot: 0);
        Assert.Equal(Zone.Graveyard, discarded.Zone);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Single(state.PendingChoice.OptionCardIds);
        Assert.Equal(discarded.CardId, state.PendingChoice.OptionCardIds[0]);
        engine.Apply(state, new ChooseCmd(0, 0));
        var copy = state.GetEntity(state.Players[0].MinionSlots[1]);
        Assert.Equal(discarded.CardId, copy.CardId);
        Assert.NotEqual(discarded.Id, copy.Id);
        Assert.Equal(3, engine.GetAttack(state, copy));
        Assert.Equal(3, engine.GetHealth(state, copy));
        Assert.Equal(Zone.Graveyard, discarded.Zone);
    }

    [Fact]
    public void Jitako_NoHandDoesNotDiscover()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "我方英雄", Zone.Graveyard);
        Play(engine, state, "阴阳士 姬塔子", slot: 0);
        Assert.Null(state.PendingChoice);
        Assert.Single(state.Players[0].MinionSlots.Where(id => id != 0));
    }

    [Fact]
    public void ThunderSpirit_ShufflesThreeDiscoveredCopiesOnlyWithElementalChain()
    {
        var (engine, state) = Board();
        var card = Put(engine, state, 0, "火星", Zone.Graveyard);
        state.Players[0].PlayedElementalLastTurn = true;
        Play(engine, state, "惠雷之精灵", slot: 0);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(3, state.Players[0].Deck.Count);
        Assert.All(state.Players[0].Deck, id => Assert.Equal(card.CardId, state.GetEntity(id).CardId));
        Assert.Empty(state.Players[0].Hand);
        Assert.Equal(Zone.Graveyard, card.Zone);
    }

    [Fact]
    public void MagicalStoneExcavation_ExcludesItselfAndMinions()
    {
        var (engine, state) = Board();
        var mars = Put(engine, state, 0, "火星", Zone.Graveyard);
        Put(engine, state, 0, "魔法石采掘", Zone.Graveyard);
        Put(engine, state, 0, "我方英雄", Zone.Graveyard);
        Put(engine, state, 1, "大风暴", Zone.Graveyard);
        Play(engine, state, "魔法石采掘");
        Assert.Single(state.PendingChoice!.OptionCardIds);
        Assert.Equal(mars.CardId, state.PendingChoice.OptionCardIds[0]);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(mars.CardId, state.GetEntity(Assert.Single(state.Players[0].Hand)).CardId);
    }

    [Fact]
    public void Fissure_UsesCurrentHealthAcrossBothSides()
    {
        var (engine, state) = Board();
        var damaged = Put(engine, state, 1, "蓝宝石龙", Zone.Board);
        damaged.Damage = 2;
        var highest = Put(engine, state, 0, "王座保卫者", Zone.Board);
        Play(engine, state, "地碎");
        Assert.Equal(Zone.Graveyard, highest.Zone);
        Assert.Equal(Zone.Board, damaged.Zone);
    }

    [Fact]
    public void FireManipulator_IncreasesMarsDamage()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "火焰操纵者", Zone.Board);
        var target = Put(engine, state, 1, "蓝宝石龙", Zone.Board);
        Play(engine, state, "火星", target: target.Id);
        Assert.Equal(3, target.Damage);
    }

    [Fact]
    public void LegendarySwordsman_HealsOnlyAfterSurvivingAKill()
    {
        var (engine, state) = Board();
        var swordsman = Put(engine, state, 0, "传说的剑豪", Zone.Board);
        var victim = Put(engine, state, 1, "我方英雄", Zone.Board);
        engine.Apply(state, new AttackCmd(0, swordsman.Id, victim.Id));
        Assert.Equal(Zone.Graveyard, victim.Zone);
        Assert.Equal(0, swordsman.Damage);
        Assert.Equal(4, engine.GetHealth(state, swordsman));
    }

    [Fact]
    public void LegendarySwordsman_DoesNotHealIfDefenderSurvives()
    {
        var (engine, state) = Board();
        var swordsman = Put(engine, state, 0, "传说的剑豪", Zone.Board);
        swordsman.Damage = 1;
        var defender = Put(engine, state, 1, "护城翼龙", Zone.Board);
        defender.BaseHp = 8;
        engine.Apply(state, new AttackCmd(0, swordsman.Id, defender.Id));
        Assert.Equal(Zone.Board, defender.Zone);
        Assert.Equal(3, swordsman.Damage);
    }

    [Fact]
    public void FlameSwordsman_AddsMarsAtOwnersTurnEnd()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "炎之剑士", Zone.Board);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(Db.Value.FindByName("火星")!.Id, state.GetEntity(Assert.Single(state.Players[0].Hand)).CardId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TorrentialTribute_TriggersOnEitherSidesSummon(int summoningSeat)
    {
        var (engine, state) = Board();
        state.CurrentTeam = summoningSeat;
        var trap = Put(engine, state, 0, "激流葬", Zone.SpellZone);
        var existing = Put(engine, state, 1, "蓝宝石龙", Zone.Board, 1);
        var summoned = Put(engine, state, summoningSeat, "我方英雄");
        var events = engine.Apply(state, new PlayCardCmd(summoningSeat, summoned.Id, 0));
        Assert.Contains(events, e => e is TrapTriggeredEvt t && t.EntityId == trap.Id);
        Assert.Equal(Zone.Graveyard, trap.Zone);
        Assert.Equal(Zone.Graveyard, summoned.Zone);
        Assert.Equal(3, existing.Damage);
    }

    [Fact]
    public void TorrentialTribute_AlsoTriggersForEffectSummons()
    {
        var (engine, state) = Board();
        var trap = Put(engine, state, 1, "激流葬", Zone.SpellZone);
        var revived = Put(engine, state, 0, "我方英雄", Zone.Graveyard);
        Play(engine, state, "死者苏生");
        var events = engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Contains(events, e => e is MinionSummonedEvt m && m.EntityId == revived.Id);
        Assert.Contains(events, e => e is TrapTriggeredEvt t && t.EntityId == trap.Id);
        Assert.Equal(Zone.Graveyard, revived.Zone);
    }

    [Fact]
    public void DoubleBarrelDragon_JoustRevealsAnyCardWithoutMovingIt_AndSplitsHigherCostDamage()
    {
        var (engine, state) = Board();
        var friendly = Put(engine, state, 0, "地碎", Zone.Deck);
        var enemy = Put(engine, state, 1, "蓝宝石龙", Zone.Deck);
        Put(engine, state, 0, "蓝宝石龙", Zone.Board, 1);
        Put(engine, state, 1, "蓝宝石龙", Zone.Board);
        var dragon = Put(engine, state, 0, "双管手枪龙");
        var events = engine.Apply(state, new PlayCardCmd(0, dragon.Id, 0));
        var joust = Assert.Single(events.OfType<JoustRevealedEvt>());
        Assert.Equal(5, events.OfType<DamagedEvt>().Sum(d => d.Amount));
        // 前端拼点演出要显示双方费用
        Assert.True(joust.Won);
        Assert.True(joust.FriendlyCost > joust.EnemyCost);
        Assert.True(joust.FriendlyCost > 0 && joust.EnemyCost > 0);
        Assert.Equal(Zone.Deck, friendly.Zone);
        Assert.Equal(Zone.Deck, enemy.Zone);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BarrelDragon_WinDestroysEnemies_TieDestroysFriendlyMinions(bool win)
    {
        var (engine, state) = Board();
        Put(engine, state, 0, win ? "地碎" : "蓝宝石龙", Zone.Deck);
        Put(engine, state, 1, "蓝宝石龙", Zone.Deck);
        Put(engine, state, 0, "蓝宝石龙", Zone.Board, 1);
        Put(engine, state, 0, "蓝宝石龙", Zone.Board, 2);
        for (int i = 0; i < 3; i++) Put(engine, state, 1, "蓝宝石龙", Zone.Board, i);
        Play(engine, state, "左轮手枪龙", slot: 0);
        Assert.All(state.Players[win ? 1 : 0].MinionSlots, id => Assert.Equal(0, id));
        Assert.Equal(3, state.Players[win ? 0 : 1].MinionSlots.Count(id => id != 0));
    }

    [Theory]
    [InlineData("双管手枪龙")]
    [InlineData("左轮手枪龙")]
    public void Joust_EmptyDeckDoesNotTrigger(string name)
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "地碎", Zone.Deck);
        var target = Put(engine, state, 1, "蓝宝石龙", Zone.Board);
        var card = Put(engine, state, 0, name);
        var events = engine.Apply(state, new PlayCardCmd(0, card.Id, 0));
        Assert.Empty(events.OfType<JoustRevealedEvt>());
        Assert.Equal(Zone.Board, target.Zone);
        Assert.Equal(0, target.Damage);
        Assert.Equal(Zone.Board, card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OneEyedWhiteTiger_EvolvesOnlyWhenControllingNoOtherMinions(bool hasFriendlyMinion)
    {
        var (engine, state) = Board();
        Put(engine, state, 1, "蓝宝石龙", Zone.Board, 0); // 敌方有随从不影响“自己没有其他随从”
        if (hasFriendlyMinion) Put(engine, state, 0, "白骨", Zone.Board, 1);

        Play(engine, state, "独眼白虎", slot: 0);
        var tiger = state.GetEntity(state.Players[0].MinionSlots[0]);
        if (!hasFriendlyMinion)
        {
            Assert.NotNull(state.PendingChoice);
            Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
            int rolled = state.PendingChoice.RolledOptionIndex;
            var evts = engine.Apply(state, new ChooseCmd(0, 0));
            Assert.Contains(evts, e => e is MinionEvolvedEvt me && me.EntityId == tiger.Id && me.OptionIndex == rolled);
        }
        else
        {
            Assert.Null(state.PendingChoice);
            Assert.Empty(tiger.Enchantments);
        }
    }

    [Fact]
    public void RedMedicine_Amulet1_HealsHeroAtTurnEndAndExpiresNextTurnStart()
    {
        var (engine, state) = Board();
        for (int i = 0; i < 4; i++)
        {
            Put(engine, state, 0, "白骨", Zone.Deck);
            Put(engine, state, 1, "白骨", Zone.Deck);
        }
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 20;

        Play(engine, state, "红色药剂", slot: 0);
        var amulet = state.GetEntity(state.Players[0].SpellSlots[0]);
        Assert.Equal(1, amulet.Durability);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(10, hero.Damage); // 恢复 10 点生命（护符1）

        engine.Apply(state, new EndTurnCmd(1)); // 回到我方回合开始，耐久减为 0 进墓地
        Assert.Equal(Zone.Graveyard, amulet.Zone);
        Assert.Equal(0, state.Players[0].SpellSlots[0]);
    }

    [Fact]
    public void BlueMedicine_HealsRandomDamagedFriendlyCharacterEachTurnEnd()
    {
        var (engine, state) = Board();
        for (int i = 0; i < 12; i++)
        {
            Put(engine, state, 0, "白骨", Zone.Deck);
            Put(engine, state, 1, "白骨", Zone.Deck);
        }

        // 我方英雄满血、蓝宝石龙满血，仅宝贝龙受 2 点伤害 → 必定精准治疗受伤的宝贝龙！
        Put(engine, state, 0, "蓝宝石龙", Zone.Board, 0);
        var injuredBaby = Put(engine, state, 0, "宝贝龙", Zone.Board, 1);
        injuredBaby.Damage = 2;

        Play(engine, state, "蓝色药剂", slot: 0);
        var amulet = state.GetEntity(state.Players[0].SpellSlots[0]);
        Assert.Equal(Db.Value.FindByName("蓝色药剂")!.Durability, amulet.Durability);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(1, injuredBaby.Damage);

        // 之后每个回合结束继续治疗受伤角色，直到耐久耗尽但不会早于耐久数
        for (int cycle = 0; cycle < 20 && amulet.Zone == Zone.SpellZone; cycle++)
        {
            engine.Apply(state, new EndTurnCmd(1));
            engine.Apply(state, new EndTurnCmd(0));
        }
        Assert.Equal(Zone.Graveyard, amulet.Zone);
        Assert.Equal(0, state.Players[0].SpellSlots[0]);
    }

    [Fact]
    public void BabyDragon_And_SkullServant_CompleteFusionAndNormalMinionSynergies()
    {
        var (engine, state) = Board();
        var baby = Put(engine, state, 0, "宝贝龙", Zone.Board, 0); // 3/4
        var warrior = Put(engine, state, 0, "飞龙战士", Zone.Board, 1); // 5/4
        var mounted = Put(engine, state, 0, "乘龙的飞龙", Zone.ExtraDeck);

        state.Players[0].Mana = 0;
        engine.Apply(state, new FusionSummonCmd(0, mounted.Id, new[] { baby.Id, warrior.Id }, 0));
        Assert.Equal(8, engine.GetAttack(state, mounted));
        Assert.Equal(8, engine.GetHealth(state, mounted));
        Assert.True(engine.HasKeyword(state, mounted, KeywordFlags.Charge));

        var skull = Put(engine, state, 0, "白骨", Zone.Graveyard);
        Play(engine, state, "暗之量产工厂");
        Assert.Contains(skull.CardId, state.PendingChoice!.OptionCardIds);
    }
}
