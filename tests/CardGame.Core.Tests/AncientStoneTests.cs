using System;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>太古的白石：弃置/亡语抽龙牌，青眼牌获得 +2 生命与守护（含打出后仍保留）。</summary>
public class AncientStoneTests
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

    private static (GameEngine Engine, GameState State) Board()
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 200, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var player in state.Players)
        {
            foreach (int id in player.Hand.Concat(player.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            player.Hand.Clear(); player.Deck.Clear(); player.Mana = player.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, string name, Zone zone = Zone.Hand, int slot = 0)
    {
        var entity = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, 0, zone);
        var player = state.Players[0];
        if (zone == Zone.Board)
        {
            player.MinionSlots[slot] = entity.Id;
            entity.SlotIndex = slot;
            entity.PlayOrder = state.NextPlayOrder++;
        }
        else if (zone == Zone.Hand) player.Hand.Add(entity.Id);
        else if (zone == Zone.Deck) player.Deck.Add(entity.Id);
        return entity;
    }

    [Fact]
    public void Deathrattle_DrawsBlueEyes_GrantsTauntThatSurvivesPlay()
    {
        var (engine, state) = Board();
        var stone = Put(engine, state, "太古的白石", Zone.Board, 0);
        var dragon = Put(engine, state, "青眼白龙", Zone.Deck);

        var events = new List<GameEvent>();
        stone.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Hand, dragon.Zone);
        Assert.Equal(11, engine.GetMaxHealth(state, dragon));
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Taunt));

        state.Players[0].Mana = 10;
        var cmd = new PlayCardCmd(0, dragon.Id, SlotIndex: 1);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.Equal(Zone.Board, dragon.Zone);
        Assert.Equal(11, engine.GetMaxHealth(state, dragon));
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Taunt));

        // 守护实际生效：敌方随从不能越过它攻击英雄
        var enemy = engine.CreateCardEntity(state, Db.Value.FindByName("巨斧袭击者")!, 1, Zone.Board);
        state.Players[1].MinionSlots[0] = enemy.Id;
        enemy.SlotIndex = 0;
        enemy.PlayOrder = state.NextPlayOrder++;
        state.CurrentTeam = 1;
        Assert.NotNull(engine.Validate(state, new AttackCmd(1, enemy.Id, state.Players[0].HeroEntityId)));
        Assert.Null(engine.Validate(state, new AttackCmd(1, enemy.Id, dragon.Id)));
    }

    [Fact]
    public void Discard_DrawsBlueEyes_GrantsTaunt()
    {
        var (engine, state) = Board();
        var stone = Put(engine, state, "太古的白石");
        var dragon = Put(engine, state, "青眼白龙", Zone.Deck);

        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef
            {
                Op = ActionOp.Discard,
                Count = 1,
                Pick = Pick.Chosen,
            },
            OwnerSeat = 0,
            SourceEntityId = 0,
            SourceCardId = "TEST",
        });
        // 选择弃掉白石
        var events = new List<GameEvent>();
        engine.Effects.RunQueue(state, events);
        Assert.NotNull(state.PendingChoice);
        int opt = state.PendingChoice!.OptionEntityIds.IndexOf(stone.Id);
        Assert.True(opt >= 0);
        engine.Apply(state, new ChooseCmd(0, opt));

        Assert.Equal(Zone.Graveyard, stone.Zone);
        Assert.Equal(Zone.Hand, dragon.Zone);
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Taunt));
        Assert.Equal(11, engine.GetMaxHealth(state, dragon));
    }
}
