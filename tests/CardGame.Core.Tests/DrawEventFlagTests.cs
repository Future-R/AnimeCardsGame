using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>抽牌事件要能区分「从牌库抽」和「效果塞进手牌」，前端只给前者播抽牌动画。</summary>
public class DrawEventFlagTests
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
        var filler = Enumerable.Repeat(Db.Value.FindByName("白骨")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 7, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    [Fact]
    public void DrawOneCard_FlagsFromDeck()
    {
        var (engine, state) = Board();
        var events = new List<GameEvent>();
        engine.DrawOneCard(state, state.Players[0], events);

        var drawn = Assert.Single(events.OfType<CardDrawnEvt>());
        Assert.True(drawn.FromDeck);
    }

    [Fact]
    public void DrawAction_ThroughDrawOneCard_IsFlaggedFromDeck()
    {
        var (engine, state) = Board();
        var events = engine.Apply(state, new EndTurnCmd(0));
        Assert.Contains(events.OfType<CardDrawnEvt>(), e => e.Seat == 1 && e.FromDeck);
    }
}
