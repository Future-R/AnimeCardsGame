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

/// <summary>「后援牌」目标范围：装备牌陈列在后援区槽位，应能被旋风/大风暴等后援牌效果指定。</summary>
public class BackrowEquipmentTargetingTests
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

    private static (GameEngine Engine, GameState State) NewGame()
    {
        var filler = Enumerable.Repeat(Db.Value.FindByName("白骨")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 4242, "H-YUGI", filler, "H-KAIBA", filler);
        var engine = new GameEngine(Db.Value);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        for (int s = 0; s < state.Players.Length; s++)
        {
            state.Players[s].Mana = 10;
            state.Players[s].MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity GiveHand(GameEngine engine, GameState state, int seat, string name)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, Zone.Hand);
        state.Players[seat].Hand.Add(ent.Id);
        return ent;
    }

    /// <summary>用完当前回合并把法力补满，交给指定座位行动。</summary>
    private static void PassTurnTo(GameEngine engine, GameState state, int seat)
    {
        while (state.CurrentTeam != seat && state.Phase == GamePhase.Main)
            engine.Apply(state, new EndTurnCmd(state.CurrentTeam));
        state.Players[seat].Mana = 10;
        state.Players[seat].MaxMana = 10;
    }

    [Fact]
    public void Cyclone_CanDestroyEnemyEquippedCard_AndTriggersItsDeathrattle()
    {
        var (engine, state) = NewGame();
        var myHero = state.GetEntity(state.Players[0].HeroEntityId);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);

        PassTurnTo(engine, state, 1);
        var necklace = GiveHand(engine, state, 1, "黑项链");
        engine.Apply(state, new PlayCardCmd(1, necklace.Id, TargetId: enemyHero.Id));
        Assert.Equal(Zone.Attached, necklace.Zone);
        Assert.Equal(AttachmentKind.Equipment, necklace.AttachmentKind);

        PassTurnTo(engine, state, 0);
        int myHpBefore = engine.GetHealth(state, myHero);

        var cyclone = GiveHand(engine, state, 0, "旋风");
        var cmd = new PlayCardCmd(0, cyclone.Id, TargetId: necklace.Id);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.Equal(Zone.Graveyard, necklace.Zone);
        Assert.Equal(0, enemyHero.EquipmentId);
        // 黑项链亡语：对敌方英雄（即我方）造成 3 点法术伤害
        Assert.Equal(myHpBefore - 3, engine.GetHealth(state, myHero));
    }

    [Fact]
    public void GreatStorm_DestroysEquipmentOnBothSides()
    {
        var (engine, state) = NewGame();
        var myHero = state.GetEntity(state.Players[0].HeroEntityId);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);

        var myNecklace = GiveHand(engine, state, 0, "黑项链");
        engine.Apply(state, new PlayCardCmd(0, myNecklace.Id, TargetId: myHero.Id));

        PassTurnTo(engine, state, 1);
        var enemyNecklace = GiveHand(engine, state, 1, "黑项链");
        engine.Apply(state, new PlayCardCmd(1, enemyNecklace.Id, TargetId: enemyHero.Id));
        Assert.Equal(Zone.Attached, myNecklace.Zone);
        Assert.Equal(Zone.Attached, enemyNecklace.Zone);

        PassTurnTo(engine, state, 0);
        var storm = GiveHand(engine, state, 0, "大风暴");
        engine.Apply(state, new PlayCardCmd(0, storm.Id));

        Assert.Equal(Zone.Graveyard, myNecklace.Zone);
        Assert.Equal(Zone.Graveyard, enemyNecklace.Zone);
    }
}
