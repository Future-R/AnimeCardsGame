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

/// <summary>舞蹈妖精（S2-086）：你的随从受到溢出的治疗时，获得 +3 生命。</summary>
public class DancingFairyTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 2086)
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
            case Zone.Board: player.MinionSlots[slot] = entity.Id; entity.SlotIndex = slot; entity.PlayOrder = state.NextPlayOrder++; break;
        }
        return entity;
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
    public void Overheal_BuffsHealedFriendlyMinionByThreeHealth()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        ally.Damage = 2; // 2/4

        Heal(engine, state, ally, 6); // 实际治疗 2，溢出 4

        Assert.Equal(7, engine.GetMaxHealth(state, ally)); // 4 + 3
        Assert.Equal(7, engine.GetHealth(state, ally));
        Assert.Equal(0, ally.Damage);
    }

    [Fact]
    public void FullHealthHeal_CountsAsFullOverflow()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1); // 满血 4/4

        Heal(engine, state, ally, 3);

        Assert.Equal(7, engine.GetMaxHealth(state, ally));
        Assert.Equal(7, engine.GetHealth(state, ally));
    }

    [Fact]
    public void HealWithoutOverflow_DoesNotTrigger()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        ally.Damage = 3;

        Heal(engine, state, ally, 3); // 刚好补满，无溢出

        Assert.Equal(4, engine.GetMaxHealth(state, ally));
        Assert.Equal(4, engine.GetHealth(state, ally));
    }

    [Fact]
    public void EnemyMinionOverheal_DoesNotTrigger()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        enemy.Damage = 2;

        Heal(engine, state, enemy, 5);

        Assert.Equal(4, engine.GetMaxHealth(state, enemy));
        Assert.Equal(4, engine.GetHealth(state, enemy));
    }

    [Fact]
    public void Overheal_AlsoBuffsDancingFairyItself()
    {
        var (engine, state) = Board();
        var fairy = Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        fairy.Damage = 2; // 1/3

        Heal(engine, state, fairy, 5); // 实际治疗 2，溢出 3

        Assert.Equal(6, engine.GetMaxHealth(state, fairy)); // 3 + 3
        Assert.Equal(6, engine.GetHealth(state, fairy));
    }

    [Fact]
    public void EachOverhealedMinionGetsItsOwnBuff()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "舞蹈妖精", Zone.Board, 0);
        var a = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        var b = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 2);
        a.Damage = 1;
        b.Damage = 1;

        var events = new List<GameEvent>();
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef
            {
                Op = ActionOp.Heal,
                Amount = 4,
                Target = new SelectorDef { Who = Who.All, Side = Side.Friendly, Kind = TargetKind.Minion, Zone = ZoneFilter.Board },
            },
            OwnerSeat = 0,
        });
        engine.Effects.RunQueue(state, events);

        Assert.Equal(7, engine.GetMaxHealth(state, a));
        Assert.Equal(7, engine.GetMaxHealth(state, b));
    }
}
