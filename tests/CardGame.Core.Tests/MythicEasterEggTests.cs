using System;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>神话牌隐藏联动（彩蛋）与神·死者苏生关键词测试。</summary>
public class MythicEasterEggTests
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
        return entity;
    }

    private static void Equip(GameEngine engine, GameState state, Entity artoria, string equipmentName)
    {
        state.Players[0].Mana = 10;
        var equipment = Put(engine, state, equipmentName);
        var cmd = new PlayCardCmd(0, equipment.Id, TargetId: artoria.Id);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);
        Assert.Equal(equipment.Id, artoria.EquipmentId);
    }

    [Fact]
    public void Artoria_WithExcalibur_GainsTaunt()
    {
        var (engine, state) = Board();
        var artoria = Put(engine, state, "圣骑士 阿尔托莉雅", Zone.Board);

        Assert.False(engine.HasKeyword(state, artoria, KeywordFlags.Taunt));
        Equip(engine, state, artoria, "圣剑 石中剑");
        Assert.True(engine.HasKeyword(state, artoria, KeywordFlags.Taunt));
    }

    [Fact]
    public void Artoria_WithLakeSword_GainsDoubleStrike_WithoutTaunt()
    {
        var (engine, state) = Board();
        var artoria = Put(engine, state, "圣骑士 阿尔托莉雅", Zone.Board);

        Assert.Equal(1, engine.GetMaxAttacks(state, artoria));
        Equip(engine, state, artoria, "圣剑 湖中剑");
        Assert.Equal(2, engine.GetMaxAttacks(state, artoria));
        Assert.False(engine.HasKeyword(state, artoria, KeywordFlags.Taunt));
    }

    [Fact]
    public void OtherMinion_WithExcalibur_DoesNotGainTaunt()
    {
        var (engine, state) = Board();
        var other = Put(engine, state, "巨斧袭击者", Zone.Board);

        Equip(engine, state, other, "圣剑 石中剑");
        Assert.False(engine.HasKeyword(state, other, KeywordFlags.Taunt));
        Assert.Equal(1, engine.GetMaxAttacks(state, other));
    }

    [Fact]
    public void HiddenSynergy_IsNotWrittenIntoTooltips()
    {
        Assert.Equal("", Db.Value.FindByName("圣骑士 阿尔托莉雅")!.Text);
        Assert.DoesNotContain("守护", Db.Value.FindByName("圣剑 石中剑")!.Text);
        Assert.DoesNotContain("连击", Db.Value.FindByName("圣剑 湖中剑")!.Text);
    }

    [Fact]
    public void MonsterReborn_GrantsCharge()
    {
        var (engine, state) = Board();
        var dead = engine.CreateCardEntity(state, Db.Value.FindByName("青眼白龙")!, 0, Zone.Graveyard);
        state.Players[0].Graveyard.Add(dead.Id);
        state.Players[0].Mana = 10;
        var reborn = Put(engine, state, "神·死者苏生");
        engine.Apply(state, new PlayCardCmd(0, reborn.Id));

        Assert.Equal(Zone.Board, dead.Zone);
        Assert.True(engine.HasKeyword(state, dead, KeywordFlags.Charge));
    }
}
