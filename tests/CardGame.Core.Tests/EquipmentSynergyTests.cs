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

public class EquipmentSynergyTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 100, string hero0 = "H-KAIBA")
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, hero0, filler, "H-YUGI", filler);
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

    [Fact]
    public void EquipmentOnHero_GrantsAttackAndConsumesDurability()
    {
        var (engine, state) = Board();
        var weapon = Put(engine, state, 0, "黑项链");
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);

        engine.Apply(state, new PlayCardCmd(0, weapon.Id, TargetId: hero.Id));
        Assert.Equal(Zone.Attached, weapon.Zone);
        Assert.Equal(hero.Id, weapon.AttachedToId);
        Assert.Equal(1, engine.GetAttack(state, hero));

        for (int i = 0; i < 5; i++)
        {
            hero.AttacksThisTurn = 0;
            engine.Apply(state, new AttackCmd(0, hero.Id, enemyHero.Id));
        }

        Assert.Equal(Zone.Graveyard, weapon.Zone);
        Assert.Equal(0, hero.EquipmentId);
        // 5 次 1 点攻击 + 装备亡语 3 点
        Assert.Equal(22, engine.GetHealth(state, enemyHero));
    }

    [Fact]
    public void HeroAttack_DoesNotTriggerEnemyMinionAttackTraps()
    {
        var (engine, state) = Board();
        var weapon = Put(engine, state, 0, "黑项链");
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        engine.Apply(state, new PlayCardCmd(0, weapon.Id, TargetId: hero.Id));

        var trap = Put(engine, state, 1, "魔法筒", Zone.SpellZone);
        trap.PlacedTurnNumber = state.TurnNumber - 1;
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);

        engine.Apply(state, new AttackCmd(0, hero.Id, enemyHero.Id));
        Assert.Equal(Zone.SpellZone, trap.Zone);
        Assert.Equal(29, engine.GetHealth(state, enemyHero));
    }

    [Fact]
    public void EquipmentOnMinion_BuffsStatsAndDoesNotLoseDurability()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        var weapon = Put(engine, state, 0, "黑项链");
        engine.Apply(state, new PlayCardCmd(0, weapon.Id, TargetId: host.Id));

        Assert.Equal(5, engine.GetAttack(state, host));
        Assert.Equal(9, engine.GetMaxHealth(state, host));
        Assert.Equal(5, weapon.Durability);

        host.AttacksThisTurn = 0;
        engine.Apply(state, new AttackCmd(0, host.Id, state.Players[1].HeroEntityId));
        Assert.Equal(5, weapon.Durability);

        var events = new List<GameEvent>();
        engine.DealDamage(state, host, 99, events);
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);
        Assert.Equal(Zone.Graveyard, weapon.Zone);
        Assert.Equal(22, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));
    }

    [Fact]
    public void PhoenixSword_OnlyEquipsWarriorMinion_AndReturnsCopyOnDeath()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 0, "蓝宝石龙", Zone.Board);
        var warrior = Put(engine, state, 0, "精灵剑士", Zone.Board, 1);
        var sword = Put(engine, state, 0, "神剑 不死鸟之剑");

        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, sword.Id, TargetId: dragon.Id)));
        engine.Apply(state, new PlayCardCmd(0, sword.Id, TargetId: warrior.Id));
        Assert.Equal(5, engine.GetAttack(state, warrior));      // 精灵剑士 2/2 + 神剑 +3/+3
        Assert.Equal(5, engine.GetMaxHealth(state, warrior));

        var events = new List<GameEvent>();
        warrior.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);
        Assert.Equal(Zone.Graveyard, sword.Zone);
        Assert.Contains(state.Players[0].Hand, id => state.GetEntity(id).CardId == sword.CardId);
    }

    [Fact]
    public void Synergy_AttachAndDetach_GrantsChargeAndFreesSlot()
    {
        var (engine, state) = Board();
        var support = Put(engine, state, 0, "骑龙", Zone.Board, 0);
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        support.Damage = 2;
        support.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 2, HpDelta = 3, GrantedKeywords = KeywordFlags.DivineShield });
        support.InheritedCardIds.Add(Db.Value.FindByName("鹰身先知")!.Id);

        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));
        Assert.Equal(Zone.Attached, support.Zone);
        Assert.Equal(0, state.Players[0].MinionSlots[0]);
        Assert.Contains(support.Id, host.SupportIds);
        Assert.True(engine.HasKeyword(state, host, KeywordFlags.Charge));
        Assert.True(engine.HasIgnoreTaunt(state, host));

        Assert.NotNull(engine.Validate(state, new DetachSupportCmd(0, support.Id, SlotIndex: 1)));
        var events = engine.Apply(state, new DetachSupportCmd(0, support.Id, SlotIndex: 4));
        Assert.Equal(Zone.Board, support.Zone);
        Assert.Equal(support.Id, state.Players[0].MinionSlots[4]);
        Assert.Equal(5, engine.GetAttack(state, support));
        Assert.Equal(4, engine.GetHealth(state, support));
        Assert.True(engine.HasKeyword(state, support, KeywordFlags.DivineShield));
        Assert.Null(state.PendingChoice);
        Assert.DoesNotContain(events, gameEvent => gameEvent is MinionSummonedEvt);
        Assert.False(engine.HasKeyword(state, host, KeywordFlags.Charge));
    }

    [Fact]
    public void Synergy_DetachSameTurn_KeepsSummoningSickness()
    {
        var (engine, state) = Board();
        var support = Put(engine, state, 0, "骑龙", Zone.Board, 0);
        support.SummonedThisTurn = true;
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));
        engine.Apply(state, new DetachSupportCmd(0, support.Id));

        var attack = new AttackCmd(0, support.Id, state.Players[1].HeroEntityId);
        Assert.NotNull(engine.Validate(state, attack));
    }

    [Fact]
    public void Synergy_LethalDamage_SacrificesSupportAndLeavesHostAtOneHp()
    {
        var (engine, state) = Board();
        var support = Put(engine, state, 0, "骑龙", Zone.Board, 0);
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));

        var events = new List<GameEvent>();
        engine.DealDamage(state, host, 10, events);
        engine.ProcessDeathsAndWin(state, events);

        Assert.Equal(Zone.Board, host.Zone);
        Assert.Equal(1, engine.GetHealth(state, host));
        Assert.Equal(Zone.Graveyard, support.Zone);
    }

    [Fact]
    public void Synergy_DestroyEffect_SacrificesSupportWithoutDamagingHost()
    {
        var (engine, state) = Board();
        var support = Put(engine, state, 0, "骑龙", Zone.Board, 0);
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));

        var events = new List<GameEvent>();
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Destroy, Target = new SelectorDef { Who = Who.Chosen } },
            OwnerSeat = 1,
            ChosenTargetId = host.Id,
        });
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Board, host.Zone);
        Assert.Equal(4, engine.GetHealth(state, host));
        Assert.Equal(Zone.Graveyard, support.Zone);
    }

    [Fact]
    public void FusionStats_AreSummedFromMaterials()
    {
        var (engine, state) = Board();
        var sisters = Put(engine, state, 0, "鹰身女郎三姐妹", Zone.ExtraDeck);
        var m0 = Put(engine, state, 0, "鹰身女郎", Zone.Board, 0);
        var m1 = Put(engine, state, 0, "鹰身女郎", Zone.Board, 1);
        var m2 = Put(engine, state, 0, "鹰身女郎", Zone.Board, 2);

        engine.Apply(state, new FusionSummonCmd(0, sisters.Id, new[] { m0.Id, m1.Id, m2.Id }, 0));
        var fusion = state.GetEntity(state.Players[0].MinionSlots[0]);
        Assert.Equal(9, engine.GetAttack(state, fusion));
        Assert.Equal(9, engine.GetMaxHealth(state, fusion));
    }

    [Fact]
    public void MoonFiend_SwapsStatsWithAnyMinion()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        var moon = Put(engine, state, 0, "月魔将 夜目流奈");
        engine.Apply(state, new PlayCardCmd(0, moon.Id, SlotIndex: 1, TargetId: host.Id));

        var played = state.GetEntity(state.Players[0].MinionSlots[1]);
        Assert.Equal(4, engine.GetAttack(state, played));
        Assert.Equal(4, engine.GetMaxHealth(state, played));
        Assert.Equal(5, engine.GetAttack(state, host));
        Assert.Equal(1, engine.GetMaxHealth(state, host));
    }

    [Fact]
    public void Fireball_UsesSpellDamage()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "火焰操纵者", Zone.Board, 0);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        var fireball = Put(engine, state, 0, "火球");
        engine.Apply(state, new PlayCardCmd(0, fireball.Id, TargetId: enemyHero.Id));
        Assert.Equal(23, engine.GetHealth(state, enemyHero));
    }

    [Fact]
    public void Exodia_WinsWhenAllFourLimbsAreInHand()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "被封印者的右臂");
        Put(engine, state, 0, "被封印者的左臂");
        Put(engine, state, 0, "被封印者的右足");
        Put(engine, state, 0, "被封印者的左足");
        var exodia = Put(engine, state, 0, "被封印的艾克佐迪亚");
        var events = engine.Apply(state, new PlayCardCmd(0, exodia.Id, SlotIndex: 0));
        Assert.Equal(GamePhase.GameOver, state.Phase);
        Assert.Equal(0, state.WinningTeam);
        Assert.Contains(events, e => e is GameOverEvt);
    }

    [Fact]
    public void HolyGrail_RequestsWheelChoice_WithJoeyReroll()
    {
        var (engine, state) = Board(hero0: "H-JOEY");
        var grail = Put(engine, state, 0, "圣杯A");
        engine.Apply(state, new PlayCardCmd(0, grail.Id));
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.SpinWheel, state.PendingChoice!.Kind);
        Assert.Equal(2, state.PendingChoice.OptionCount);

        var events = engine.Apply(state, new ChooseCmd(0, 1));
        Assert.NotNull(state.PendingChoice);
        Assert.True(state.PendingChoice!.IsRerolled);
        Assert.Contains(events, e => e is StrongLuckUsedEvt);
    }
}
