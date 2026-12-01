using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class Set2MechanicTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 200)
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
        var cmd = new PlayCardCmd(0, card.Id, slot, target);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);
    }

    private static void Kill(GameEngine engine, GameState state, Entity target)
    {
        var events = new List<GameEvent>();
        target.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);
    }

    [Fact]
    public void FeatherDuster_DestroysEnemyBackrowAndEquipment_ButKeepsMinions()
    {
        var (engine, state) = Board();
        var enemyTrap = Put(engine, state, 1, "魔法筒", Zone.SpellZone, 0);
        var enemyAmulet = Put(engine, state, 1, "光之护封剑", Zone.SpellZone, 1);
        var enemyMinion = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var enemySupport = Put(engine, state, 1, "骑龙", Zone.Board, 1);
        var enemyEquip = Put(engine, state, 1, "黑项链");
        var ownSupport = Put(engine, state, 0, "骑龙", Zone.Board, 0);
        var ownMinion = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);

        state.CurrentTeam = 1; state.Players[1].TurnEnded = false;
        engine.Apply(state, new AttachSupportCmd(1, enemySupport.Id, enemyMinion.Id));
        engine.Apply(state, new PlayCardCmd(1, enemyEquip.Id, TargetId: enemyMinion.Id));
        state.CurrentTeam = 0; state.Players[0].TurnEnded = false;
        engine.Apply(state, new AttachSupportCmd(0, ownSupport.Id, ownMinion.Id));

        Play(engine, state, "鹰身女妖的羽毛扫");

        Assert.Equal(Zone.Graveyard, enemyTrap.Zone);
        Assert.Equal(Zone.Graveyard, enemyAmulet.Zone);
        Assert.Equal(Zone.Graveyard, enemySupport.Zone);
        Assert.Equal(Zone.Board, enemyMinion.Zone);
        Assert.Equal(Zone.Graveyard, enemyEquip.Zone); // 装备陈列在后援区，属于后援牌
        Assert.Equal(Zone.Attached, ownSupport.Zone);  // 我方后援不受对面羽毛扫影响
    }

    [Fact]
    public void HarpiePetDragon_Deathrattle_DrawsHarpy()
    {
        var (engine, state) = Board();
        var pet = Put(engine, state, 0, "鹰身女妖的宠物龙", Zone.Board);
        var harpy = Put(engine, state, 0, "鹰身女郎", Zone.Deck);
        Kill(engine, state, pet);
        Assert.Contains(state.Players[0].Hand, id => state.GetEntity(id).CardId == harpy.CardId);
    }

    [Fact]
    public void HarpieDancer_ReturnsHarpyAndReducesCostByTwo()
    {
        var (engine, state) = Board();
        var harpy = Put(engine, state, 0, "鹰身女郎", Zone.Board);
        Play(engine, state, "鹰身舞者", slot: 1, target: harpy.Id);

        Assert.Equal(Zone.Hand, harpy.Zone);
        Assert.Equal(1, engine.GetCost(state, harpy));

        var dragon = Put(engine, state, 0, "蓝宝石龙", Zone.Board, 2);
        Play(engine, state, "鹰身舞者", slot: 3, target: dragon.Id);
        Assert.Equal(Zone.Hand, dragon.Zone);
        Assert.Equal(4, engine.GetCost(state, dragon));
    }

    [Fact]
    public void HarpieChanneler_ShufflesUpToThreeHarpiesWithCostReduction()
    {
        var (engine, state) = Board();
        var h1 = Put(engine, state, 0, "鹰身女郎", Zone.Graveyard);
        var h2 = Put(engine, state, 0, "鹰身少女", Zone.Graveyard);
        Put(engine, state, 0, "巨斧袭击者", Zone.Graveyard);
        Play(engine, state, "鹰身通灵师", slot: 0);

        Assert.Contains(h1.Zone, new[] { Zone.Deck, Zone.Hand });
        Assert.Contains(h2.Zone, new[] { Zone.Deck, Zone.Hand });
        Assert.Equal(0, engine.GetCost(state, h1)); // 3 - 3
        Assert.Equal(0, engine.GetCost(state, h2)); // 2 - 3 -> 0
        Assert.Single(state.Players[0].Hand);
    }

    [Fact]
    public void HarpieLadySisters_Deathrattle_AddsThreeZeroCostHarpieLadies()
    {
        var (engine, state) = Board();
        var sisters = Put(engine, state, 0, "鹰身女郎三姐妹", Zone.Board);
        Kill(engine, state, sisters);

        var ladies = state.Players[0].Hand.Select(id => state.GetEntity(id))
            .Where(e => e.CardId == Db.Value.FindByName("鹰身女郎")!.Id).ToList();
        Assert.Equal(3, ladies.Count);
        Assert.All(ladies, e => Assert.Equal(0, engine.GetCost(state, e)));
    }

    [Fact]
    public void HarpieConductor_WhenHarpyEntersHand_ReturnsRandomEnemyBoardCard()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "鹰身引导者", Zone.Board, 0);
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var harpy = Put(engine, state, 0, "鹰身女郎", Zone.Deck);

        var events = new List<GameEvent>();
        engine.DrawOneCard(state, state.Players[0], events);
        engine.Effects.RunQueue(state, events);

        Assert.Contains(enemy.Id, state.Players[1].Hand);
        Assert.Equal(0, state.Players[1].MinionSlots[0]);
        Assert.Contains(harpy.Id, state.Players[0].Hand);
    }

    [Fact]
    public void HarpieOracle_DiscoversHarpyCardAtDiscountedCost()
    {
        var (engine, state) = Board();
        Play(engine, state, "鹰身先知", slot: 0);
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.All(state.PendingChoice.OptionCardIds, id => Assert.Contains("鹰身", Db.Value.Get(id).Name));
        int pick = 0;
        string pickedDefId = state.PendingChoice.OptionCardIds[pick];
        engine.Apply(state, new ChooseCmd(0, pick));
        var chosenId = state.Players[0].Hand.Last();
        int expected = Math.Max(0, Db.Value.Get(pickedDefId).Cost - 3);
        Assert.Equal(expected, engine.GetCost(state, state.GetEntity(chosenId)));
    }

    [Fact]
    public void DarknessBlackDragon_DiscardSummonsItself()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 0, "漆黑的斗龙");
        var events = new List<GameEvent>();
        engine.Effects.DiscardSpecificCard(state, state.Players[0], dragon.Id, events);
        engine.Effects.RunQueue(state, events);
        Assert.Contains(state.Players[0].MinionSlots, id => id != 0 && state.GetEntity(id).CardId == dragon.CardId);
    }

    [Fact]
    public void BlackDarkDragon_Trample_OverflowHitsEnemyHero()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 0);
        var support = Put(engine, state, 0, "漆黑的斗龙", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));
        var victim = Put(engine, state, 1, "岩石巨兵", Zone.Board, 0); // 1/6 -> use 3 hp? use 精灵剑士 2/3
        victim.BaseHp = 3; victim.Damage = 0;
        host.AttacksThisTurn = 0; host.SummonedThisTurn = false;

        engine.Apply(state, new AttackCmd(0, host.Id, victim.Id));
        Assert.Equal(Zone.Graveyard, victim.Zone);
        Assert.Equal(29, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));
    }

    [Fact]
    public void DarkWorldKnight_Deathrattle_SummonsWarrior()
    {
        var (engine, state) = Board();
        var knight = Put(engine, state, 0, "暗黑界的龙骑士 暗黑之剑", Zone.Board);
        Kill(engine, state, knight);
        Assert.Contains(state.Players[0].MinionSlots, id => id != 0 && Db.Value.Get(state.GetEntity(id).CardId).Name == "暗黑界的战士 暗黑之剑");
    }

    [Fact]
    public void DarkWorldLeviathan_OnDiscard_DestroysBoardCardAndStealsHandMinion()
    {
        var (engine, state) = Board();
        var enemyMinion = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var stolen = Put(engine, state, 1, "蓝宝石龙", Zone.Hand);
        var leviathan = Put(engine, state, 0, "暗黑界之龙神 黑拉法");

        var events = new List<GameEvent>();
        engine.Effects.DiscardSpecificCard(state, state.Players[0], leviathan.Id, events);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Graveyard, enemyMinion.Zone);
        Assert.DoesNotContain(stolen.Id, state.Players[1].Hand);
        Assert.Contains(state.Players[0].MinionSlots, id => id == stolen.Id);
    }

    [Fact]
    public void DarkWorldSnow_OnDiscard_DrawsOne()
    {
        var (engine, state) = Board();
        var snow = Put(engine, state, 0, "暗黑界的术师 丝诺");
        Put(engine, state, 0, "白骨", Zone.Deck);
        var events = new List<GameEvent>();
        engine.Effects.DiscardSpecificCard(state, state.Players[0], snow.Id, events);
        engine.Effects.RunQueue(state, events);
        Assert.Single(state.Players[0].Hand);
    }

    [Fact]
    public void DarkWorldLightning_DestroysTwoAndDiscardsForEach()
    {
        var (engine, state) = Board();
        Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        Put(engine, state, 1, "蓝宝石龙", Zone.Board, 1);
        Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "蓝宝石龙");
        Play(engine, state, "暗黑界之雷");

        Assert.All(state.Players[1].MinionSlots, id => Assert.Equal(0, id));
        Assert.Empty(state.Players[0].Hand);
    }

    [Fact]
    public void DarkWorldReinforcements_DiscardDrawAndSummonDarkWorld()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "蓝宝石龙");
        Put(engine, state, 0, "白骨", Zone.Deck);
        var dark = Put(engine, state, 0, "暗黑界的术师 丝诺", Zone.Graveyard);
        Play(engine, state, "暗黑界的援军");

        Assert.Equal(2, state.Players[0].Hand.Count); // 弃1抽1，法术本身离手
        Assert.Contains(state.Players[0].MinionSlots, id => id == dark.Id);
    }

    [Fact]
    public void HandDestruction_BothDiscardAllAndDrawSameCount()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "蓝宝石龙");
        Put(engine, state, 1, "巨斧袭击者");
        Put(engine, state, 1, "蓝宝石龙");
        Put(engine, state, 1, "精灵剑士");
        for (int i = 0; i < 10; i++) { Put(engine, state, 0, "白骨", Zone.Deck); Put(engine, state, 1, "白骨", Zone.Deck); }

        Play(engine, state, "手牌抹杀");

        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.Equal(3, state.Players[1].Hand.Count);
    }

    [Fact]
    public void MorphingJar_Deathrattle_BothDiscardAllAndDrawFive()
    {
        var (engine, state) = Board();
        var jar = Put(engine, state, 0, "变形壶", Zone.Board);
        Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "蓝宝石龙");
        Put(engine, state, 1, "巨斧袭击者");
        for (int i = 0; i < 10; i++) { Put(engine, state, 0, "白骨", Zone.Deck); Put(engine, state, 1, "白骨", Zone.Deck); }

        Kill(engine, state, jar);
        Assert.Equal(5, state.Players[0].Hand.Count);
        Assert.Equal(5, state.Players[1].Hand.Count);
    }

    [Fact]
    public void MotherHealing_HealsAllFriendlyCharacters()
    {
        var (engine, state) = Board();
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        var m = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        hero.Damage = 7; m.Damage = 2;
        Play(engine, state, "治疗之母");
        Assert.Equal(30, engine.GetHealth(state, hero));
        Assert.Equal(4, engine.GetHealth(state, m));
    }

    [Fact]
    public void Valkyrie_TurnEnd_DestroysEnemySupportAndSummonsDivine()
    {
        var (engine, state) = Board();
        var valkyrie = Put(engine, state, 0, "女武神·希格露恩", Zone.Board, 0);
        var host = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var support = Put(engine, state, 1, "骑龙", Zone.Board, 1);
        state.CurrentTeam = 1; state.Players[1].TurnEnded = false;
        engine.Apply(state, new AttachSupportCmd(1, support.Id, host.Id));
        state.CurrentTeam = 0; state.Players[0].TurnEnded = false;
        var divine = Put(engine, state, 0, "逆转的女神", Zone.Graveyard);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(Zone.Graveyard, support.Zone);
        Assert.Contains(state.Players[0].MinionSlots, id => id == divine.Id);
    }

    [Fact]
    public void Obelisk_TurnStart_DestroysAllEnemyMinions()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "欧贝利斯克之巨神兵", Zone.Board, 0);
        var e1 = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var e2 = Put(engine, state, 1, "蓝宝石龙", Zone.Board, 1);

        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));

        Assert.Equal(Zone.Graveyard, e1.Zone);
        Assert.Equal(Zone.Graveyard, e2.Zone);
    }

    [Fact]
    public void BusterBlader_CountsDragonsOnBoardsAndGraveyards()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "蓝宝石龙", Zone.Board, 0);
        Put(engine, state, 1, "电气尾龙", Zone.Board, 0);
        Put(engine, state, 0, "宝贝龙", Zone.Graveyard);
        Play(engine, state, "破坏剑士", slot: 1);
        var buster = state.GetEntity(state.Players[0].MinionSlots[1]);
        Assert.Equal(4, engine.GetAttack(state, buster));
        Assert.Equal(4, engine.GetMaxHealth(state, buster));
    }

    [Fact]
    public void InjectionAngelLily_WhenHealed_AttacksRandomEnemy()
    {
        var (engine, state) = Board();
        var lily = Put(engine, state, 0, "注射天使 莉莉", Zone.Board);
        lily.Damage = 2;
        var events = new List<GameEvent>();
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Heal, Amount = 7, Target = new SelectorDef { Who = Who.Self } },
            OwnerSeat = 0,
            SourceEntityId = lily.Id,
        });
        engine.Effects.RunQueue(state, events);
        Assert.Equal(29, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));
    }

    [Fact]
    public void XYZDragonCannon_DiscardsDestroysBackrowAndOpponentHand()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "巨斧袭击者");
        var enemyMinion = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var enemyBackrow = Put(engine, state, 1, "魔法筒", Zone.SpellZone, 0);
        var enemyHand = Put(engine, state, 1, "蓝宝石龙");
        Play(engine, state, "XYZ-神龙炮", slot: 0);

        Assert.Equal(Zone.Graveyard, enemyMinion.Zone);
        Assert.Equal(Zone.Graveyard, enemyBackrow.Zone);
        Assert.DoesNotContain(enemyHand.Id, state.Players[1].Hand);
    }

    [Fact]
    public void Synergy_MechSupport_GrantsImmunityAndMultiStrike()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, 0, "X-首领加农", Zone.Board, 0);
        var y = Put(engine, state, 0, "Y-龙头", Zone.Board, 1);
        var z = Put(engine, state, 0, "Z-金属履带", Zone.Board, 2);
        engine.Apply(state, new AttachSupportCmd(0, y.Id, host.Id));
        engine.Apply(state, new AttachSupportCmd(0, z.Id, host.Id));
        Assert.True(engine.HasImmuneWhileAttacking(state, host));
        Assert.Equal(2, engine.GetMaxAttacks(state, host));
    }
}
