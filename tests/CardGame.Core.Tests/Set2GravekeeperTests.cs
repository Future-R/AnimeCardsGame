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

public class Set2GravekeeperTests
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

    private static void Heal(GameEngine engine, GameState state, Entity target, int amount)
    {
        var events = new List<GameEvent>();
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Heal, Amount = amount, Target = new SelectorDef { Who = Who.Self } },
            OwnerSeat = target.OwnerSeat,
            SourceEntityId = target.Id,
        });
        engine.Effects.RunQueue(state, events);
    }

    [Fact]
    public void HarpieChanneler_ReturnsThreeRandomHarpiesFromGraveyard()
    {
        var (engine, state) = Board();
        var harpies = new[]
        {
            Put(engine, state, 0, "鹰身女郎", Zone.Graveyard),
            Put(engine, state, 0, "鹰身女郎", Zone.Graveyard),
            Put(engine, state, 0, "鹰身女郎", Zone.Graveyard),
            Put(engine, state, 0, "鹰身女郎", Zone.Graveyard),
        };
        var bystander = Put(engine, state, 0, "巨斧袭击者", Zone.Graveyard);

        Play(engine, state, "鹰身通灵师", slot: 0);

        // 洗回牌库的 3 张中可能有一张随后被抽到手牌，两者都算“已离开墓地”
        Assert.Equal(3, harpies.Count(h => h.Zone is Zone.Deck or Zone.Hand));
        Assert.Equal(1, harpies.Count(h => h.Zone == Zone.Graveyard));
        Assert.All(harpies.Where(h => h.Zone is Zone.Deck or Zone.Hand), h => Assert.Equal(0, engine.GetCost(state, h)));
        Assert.Equal(Zone.Graveyard, bystander.Zone);
        Assert.Single(state.Players[0].Hand);
    }

    [Fact]
    public void GravekeeperApostle_Deathrattle_SummonsAnotherGravekeeperFromDeck()
    {
        var (engine, state) = Board();
        var apostle = Put(engine, state, 0, "守墓的使徒", Zone.Board, 0);
        var medium = Put(engine, state, 0, "守墓的灵术师", Zone.Deck);
        var other = Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, apostle);

        Assert.Equal(Zone.Board, medium.Zone);
        Assert.Contains(medium.Id, state.Players[0].MinionSlots);
        Assert.Equal(Zone.Deck, other.Zone);
    }

    [Fact]
    public void GravekeeperApostle_WithNoOtherGravekeeper_DoesNothing()
    {
        var (engine, state) = Board();
        var apostle = Put(engine, state, 0, "守墓的使徒", Zone.Board, 0);
        var other = Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, apostle);

        Assert.Equal(Zone.Deck, other.Zone);
        Assert.DoesNotContain(state.Players[0].MinionSlots, id => id != 0);
    }

    [Fact]
    public void GravekeeperMedium_CopiesMaterialsAfterFriendlyFusion()
    {
        var (engine, state) = Board();
        var medium = Put(engine, state, 0, "守墓的灵术师", Zone.Board, 4);
        var first = Put(engine, state, 0, "火焰操纵者", Zone.Board, 0);
        var second = Put(engine, state, 0, "传说的剑豪", Zone.Board, 1);
        var fusion = Put(engine, state, 0, "炎之剑士", Zone.ExtraDeck);
        first.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 2, HpDelta = 2 });

        state.Players[0].Mana = 10;
        var cmd = new FusionSummonCmd(0, fusion.Id, new[] { first.Id, second.Id }, 2);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        var handCards = state.Players[0].Hand.Select(id => state.GetEntity(id)).ToList();
        Assert.Contains(Db.Value.FindByName("火焰操纵者")!.Id, handCards.Select(c => c.CardId));
        Assert.Contains(Db.Value.FindByName("传说的剑豪")!.Id, handCards.Select(c => c.CardId));
        Assert.Equal(2, handCards.Count);
        // 复制继承素材身上的强化
        var copied = handCards.First(c => c.CardId == Db.Value.FindByName("火焰操纵者")!.Id);
        Assert.Equal(3, engine.GetAttack(state, copied));
        Assert.Equal(7, engine.GetMaxHealth(state, copied));
    }

    [Fact]
    public void GravekeeperMedium_TriggersOnEnemyFusionButCopiesToOwnHand()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "守墓的灵术师", Zone.Board, 4);
        var first = Put(engine, state, 1, "火焰操纵者", Zone.Board, 0);
        var second = Put(engine, state, 1, "传说的剑豪", Zone.Board, 1);
        var fusion = Put(engine, state, 1, "炎之剑士", Zone.ExtraDeck);

        state.Players[1].Mana = 10;
        state.CurrentTeam = 1;
        var cmd = new FusionSummonCmd(1, fusion.Id, new[] { first.Id, second.Id }, 2);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.Empty(state.Players[1].Hand);
    }

    [Fact]
    public void GravekeeperShrineMaiden_AuraBuffsOtherFriendlyMinionsOnly()
    {
        var (engine, state) = Board();
        var shrine = Put(engine, state, 0, "守墓的巫女", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);

        Assert.Equal(1, engine.GetAttack(state, shrine));
        Assert.Equal(5, engine.GetMaxHealth(state, shrine));
        Assert.Equal(5, engine.GetAttack(state, ally));
        Assert.Equal(6, engine.GetMaxHealth(state, ally));
        Assert.Equal(4, engine.GetAttack(state, enemy));
        Assert.Equal(4, engine.GetMaxHealth(state, enemy));
    }

    [Fact]
    public void GravekeeperShrineMaiden_LeavingCanKillMinionThatLostMaxHealth()
    {
        var (engine, state) = Board();
        var shrine = Put(engine, state, 0, "守墓的巫女", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        ally.Damage = 5; // 光环下 6 血，剩 1

        Kill(engine, state, shrine);

        Assert.Equal(Zone.Graveyard, ally.Zone);
    }

    [Fact]
    public void SaintElf_DrawsWhenAnyMinionIsHealed()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "圣精灵", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        ally.Damage = 2;
        enemy.Damage = 2;

        Heal(engine, state, ally, 2);
        Assert.Single(state.Players[0].Hand);

        Heal(engine, state, enemy, 2);
        Assert.Equal(2, state.Players[0].Hand.Count);
    }

    [Fact]
    public void SaintElf_DoesNotTriggerOnHeroHeal()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "圣精灵", Zone.Board, 0);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 5;

        Heal(engine, state, hero, 3);

        Assert.Empty(state.Players[0].Hand);
    }
}
