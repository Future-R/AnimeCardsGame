using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class FusionMechanicTests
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

    private static (GameEngine Engine, GameState State) Board(CardDatabase? db = null)
    {
        db ??= Db.Value;
        var players = new[]
        {
            new PlayerState { Seat = 0, Team = 0, HeroId = "H-KAIBA", Mana = 10, MaxMana = 10, MulliganDone = true },
            new PlayerState { Seat = 1, Team = 1, HeroId = "H-YUGI", Mana = 10, MaxMana = 10, MulliganDone = true },
        };
        var state = new GameState(new RulesConfig(), 123, players) { Phase = GamePhase.Main, CurrentTeam = 0 };
        foreach (var player in players)
        {
            var hero = state.CreateEntity(player.HeroId, player.Seat, Zone.HeroZone);
            hero.BaseHp = 30;
            player.HeroEntityId = hero.Id;
        }
        return (new GameEngine(db), state);
    }

    private static Entity Put(GameEngine engine, GameState state, string name, Zone zone, int slot = 0, int seat = 0)
    {
        var entity = engine.CreateCardEntity(state, engine.Db.FindByName(name)!, seat, zone);
        var player = state.Players[seat];
        if (zone == Zone.Board)
        {
            player.MinionSlots[slot] = entity.Id;
            entity.SlotIndex = slot;
            entity.PlayOrder = state.NextPlayOrder++;
        }
        else if (zone == Zone.ExtraDeck) player.ExtraDeck.Add(entity.Id);
        else if (zone == Zone.Hand) player.Hand.Add(entity.Id);
        return entity;
    }

    private static CardDatabase WithExtraCards(params CardDef[] cards) => CardDatabase.Load(
        new[] { JsonSerializer.Serialize(Db.Value.All.Concat(cards), CardDatabase.JsonOptions) },
        JsonSerializer.Serialize(Db.Value.Heroes, CardDatabase.JsonOptions));

    private static Entity Fuse(GameEngine engine, GameState state, Entity fusion, int slot, params Entity[] materials)
    {
        var command = new FusionSummonCmd(0, fusion.Id, materials.Select(m => m.Id).ToArray(), slot);
        Assert.Null(engine.Validate(state, command));
        engine.Apply(state, command);
        Assert.Equal(Zone.Board, fusion.Zone);
        return fusion;
    }

    [Theory]
    [InlineData("同胞英雄", "我方英雄", "我方英雄")]
    [InlineData("炎之剑士", "火焰操纵者", "传说的剑豪")]
    public void RealRecipes_AreFree_AndInheritMaterialsStats(string name, string first, string second)
    {
        var (engine, state) = Board();
        state.Players[0].Mana = 0;
        var material1 = Put(engine, state, first, Zone.Board, 0);
        var material2 = Put(engine, state, second, Zone.Board, 1);
        int expectedAttack = engine.GetAttack(state, material1) + engine.GetAttack(state, material2);
        int expectedHealth = engine.GetHealth(state, material1) + engine.GetHealth(state, material2);
        var fusion = Put(engine, state, name, Zone.ExtraDeck);
        Fuse(engine, state, fusion, 0, material1, material2);
        Assert.Equal(expectedAttack, engine.GetAttack(state, fusion));
        Assert.Equal(expectedHealth, engine.GetHealth(state, fusion));
        Assert.Equal(0, state.Players[0].Mana);
        Assert.DoesNotContain(fusion.Id, state.Players[0].ExtraDeck);
        Assert.All(new[] { material1, material2 }, m => Assert.Equal(Zone.Graveyard, m.Zone));
        if (name == "同胞英雄")
        {
            Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.Taunt));
            Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.DivineShield));
        }
        else Assert.Equal(1, engine.GetSpellDamage(state, 0));
    }

    [Fact]
    public void MountedDragon_CombinesBabyDragonAndDragonWarrior_AndHasCharge()
    {
        // 宝贝龙尚未提供数据时，仅给本测试补一张素材夹具，不向正式卡池补造数据。
        var db = Db.Value.FindByName("宝贝龙") == null
            ? WithExtraCards(new CardDef { Id = "F-BABY", Name = "宝贝龙", Type = CardType.Minion, Cost = 1, Attack = 1, Health = 2 })
            : Db.Value;
        var (engine, state) = Board(db);
        state.Players[0].Mana = 0;
        var baby = Put(engine, state, "宝贝龙", Zone.Board, 0);
        var warrior = Put(engine, state, "飞龙战士", Zone.Board, 1);
        int attack = engine.GetAttack(state, baby) + engine.GetAttack(state, warrior);
        int health = engine.GetHealth(state, baby) + engine.GetHealth(state, warrior);
        var fusion = Put(engine, state, "乘龙的飞龙", Zone.ExtraDeck);
        Fuse(engine, state, fusion, 0, baby, warrior);
        Assert.Equal(attack, engine.GetAttack(state, fusion));
        Assert.Equal(health, engine.GetHealth(state, fusion));
        Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.Charge));
        Assert.Null(engine.Validate(state, new AttackCmd(0, fusion.Id, state.Players[1].HeroEntityId)));
    }

    [Fact]
    public void FullBoard_CanFuseIntoASlotFreedByMaterials()
    {
        var (engine, state) = Board();
        var first = Put(engine, state, "我方英雄", Zone.Board, 0);
        var second = Put(engine, state, "我方英雄", Zone.Board, 1);
        for (int i = 2; i < 5; i++) Put(engine, state, "蓝宝石龙", Zone.Board, i);
        var fusion = Put(engine, state, "同胞英雄", Zone.ExtraDeck);
        Assert.NotNull(engine.Validate(state, new FusionSummonCmd(0, fusion.Id, new[] { first.Id, second.Id }, 2)));
        Assert.Contains(engine.GetLegalCommands(state, 0), command => command is FusionSummonCmd f && f.SlotIndex == 0);
        Fuse(engine, state, fusion, 0, first, second);
        Assert.Equal(4, state.Players[0].MinionSlots.Count(id => id != 0));
        Assert.Equal(0, state.Players[0].MinionSlots[1]);
    }

    [Fact]
    public void Fusion_UsesBuffedAttackAndCurrentHealthAsItsNewMaximum()
    {
        var (engine, state) = Board();
        var fire = Put(engine, state, "火焰操纵者", Zone.Board, 0);
        fire.Enchantments.Add(new Enchantment { AtkDelta = 2, HpDelta = 3 });
        fire.Damage = 2;
        fire.Keywords |= KeywordFlags.Windfury;
        var sword = Put(engine, state, "传说的剑豪", Zone.Board, 1);
        sword.Damage = 1;
        int expectedAtk = engine.GetAttack(state, fire) + engine.GetAttack(state, sword);
        int expectedHp = engine.GetHealth(state, fire) + engine.GetHealth(state, sword);
        var fusion = Put(engine, state, "炎之剑士", Zone.ExtraDeck);
        Fuse(engine, state, fusion, 0, fire, sword);
        Assert.Equal(expectedAtk, engine.GetAttack(state, fusion));
        Assert.Equal(expectedHp, engine.GetMaxHealth(state, fusion));
        Assert.Equal(0, fusion.Damage);
        Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.Windfury));
        Assert.Equal(1, engine.GetSpellDamage(state, 0));
    }

    [Fact]
    public void IdenticalMaterials_RequireDistinctEntities_AndEnumerateCombinationsOnce()
    {
        var (engine, state) = Board();
        var heroes = Enumerable.Range(0, 3).Select(slot => Put(engine, state, "我方英雄", Zone.Board, slot)).ToArray();
        var fusion = Put(engine, state, "同胞英雄", Zone.ExtraDeck);
        Assert.NotNull(engine.Validate(state, new FusionSummonCmd(0, fusion.Id, new[] { heroes[0].Id, heroes[0].Id }, 0)));
        var commands = engine.GetLegalCommands(state, 0).OfType<FusionSummonCmd>().ToArray();
        // 三种素材组合，各有材料槽位2个与原空槽2个，共4种落点。
        Assert.Equal(12, commands.Length);
        Assert.Equal(3, commands.Select(c => string.Join(",", c.MaterialIds.OrderBy(id => id))).Distinct().Count());
        Assert.All(commands, c => Assert.True(c.MaterialIds[0] < c.MaterialIds[1]));
    }

    [Fact]
    public void ThreeMaterials_TransferAllKeywords_AndDoNotTriggerDeathrattlesUntilFusionDies()
    {
        var material = new CardDef
        {
            Id = "F-MAT", Name = "测试融合素材", Type = CardType.Minion, Cost = 2, Attack = 1, Health = 3,
            Keywords = new() { Keyword.Rush }, SpellDamage = 1,
            Effects = new()
            {
                new EffectDef { Trigger = new() { Trigger.Battlecry }, Actions = new() { new ActionDef { Op = ActionOp.GainArmor, Amount = 2 } } },
                new EffectDef { Trigger = new() { Trigger.Deathrattle }, Actions = new() { new ActionDef { Op = ActionOp.GainArmor, Amount = 3 } } },
            },
        };
        var definition = new CardDef
        {
            Id = "F-FUSION", Name = "测试三素材融合", Type = CardType.Minion, Cost = 9,
            FusionMaterials = new() { material.Name, material.Name, material.Name },
        };
        var (engine, state) = Board(WithExtraCards(material, definition));
        state.Players[0].Mana = 0;
        var materials = Enumerable.Range(0, 3).Select(slot => Put(engine, state, material.Name, Zone.Board, slot)).ToArray();
        var fusion = Put(engine, state, definition.Name, Zone.ExtraDeck);
        var command = new FusionSummonCmd(0, fusion.Id, materials.Select(m => m.Id).ToArray(), 0);
        var events = engine.Apply(state, command);
        Assert.Equal(3, engine.GetAttack(state, fusion));
        Assert.Equal(9, engine.GetHealth(state, fusion));
        Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.Rush));
        Assert.Equal(3, engine.GetSpellDamage(state, 0));
        Assert.Equal(6, state.GetEntity(state.Players[0].HeroEntityId).Armor);
        Assert.Equal(3, events.OfType<FusionMaterialUsedEvt>().Count());
        Assert.Empty(events.OfType<EntityDiedEvt>());
        Assert.Empty(state.DeadMinionCardIds);
        fusion.IsDestroyed = true;
        engine.Effects.RunQueue(state, new List<GameEvent>());
        Assert.Equal(15, state.GetEntity(state.Players[0].HeroEntityId).Armor);
        Assert.Equal(new[] { fusion.CardId }, state.DeadMinionCardIds);
    }

    [Fact]
    public void FusionCloneAndHash_PreserveInheritedEffectsAndIndependentLists()
    {
        var (engine, state) = Board();
        var first = Put(engine, state, "火焰操纵者", Zone.Board, 0);
        var second = Put(engine, state, "传说的剑豪", Zone.Board, 1);
        var fusion = Put(engine, state, "炎之剑士", Zone.ExtraDeck);
        var before = state.Clone();
        var command = new FusionSummonCmd(0, fusion.Id, new[] { first.Id, second.Id }, 0);
        engine.Apply(state, command);
        engine.Apply(before, command);
        Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(before));
        before.GetEntity(fusion.Id).InheritedCardIds.Clear();
        Assert.Equal(2, fusion.InheritedCardIds.Count);
        Assert.NotEqual(StateHasher.Hash(state), StateHasher.Hash(before));
    }

    [Fact]
    public void ReturnedFusion_PaysItsPrintedCostAndKeepsMaterialStatsKeywordsAndEffects()
    {
        var (engine, state) = Board();
        var fire = Put(engine, state, "火焰操纵者", Zone.Board, 0);
        fire.Keywords |= KeywordFlags.Rush;
        var sword = Put(engine, state, "传说的剑豪", Zone.Board, 1);
        int expectedBaseAtk = engine.GetAttack(state, fire) + engine.GetAttack(state, sword);
        int expectedBaseHp = engine.GetHealth(state, fire) + engine.GetHealth(state, sword);
        var fusion = Put(engine, state, "炎之剑士", Zone.ExtraDeck);
        Fuse(engine, state, fusion, 0, fire, sword);
        fusion.Enchantments.Add(new Enchantment { AtkDelta = 7, HpDelta = 7 });
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.ReturnToHand, Target = new SelectorDef { Who = Who.Self } },
            OwnerSeat = 0, SourceEntityId = fusion.Id, SourceCardId = fusion.CardId,
        });
        engine.Effects.RunQueue(state, new List<GameEvent>());
        Assert.Equal(Zone.Hand, fusion.Zone);
        Assert.Equal(4, engine.GetCost(state, fusion));
        Assert.Equal(expectedBaseAtk, engine.GetAttack(state, fusion));
        Assert.Equal(expectedBaseHp, engine.GetMaxHealth(state, fusion));
        Assert.True(engine.HasKeyword(state, fusion, KeywordFlags.Rush));
        state.Players[0].Mana = 3;
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, fusion.Id, 0)));
        state.Players[0].Mana = 4;
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, fusion.Id, 0)));
        engine.Apply(state, new PlayCardCmd(0, fusion.Id, 0));
        Assert.Equal(0, state.Players[0].Mana);
        Assert.Equal(1, engine.GetSpellDamage(state, 0));
        Assert.Contains(engine.GetEffects(state, fusion), effect => effect.Trigger.Contains(Trigger.AfterSelfAttack));
        Assert.DoesNotContain(fusion.Id, state.Players[0].ExtraDeck);
    }
}
