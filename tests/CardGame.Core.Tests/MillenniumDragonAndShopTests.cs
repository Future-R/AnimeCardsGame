using System;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>千年龙「只能被伤害消灭」+ 牌店特价包 / 神器货架数量。</summary>
public class MillenniumDragonAndShopTests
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
        var state = GameEngine.Create1v1(Db.Value, 99, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var player in state.Players)
        {
            foreach (int id in player.Hand.Concat(player.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            player.Hand.Clear(); player.Deck.Clear(); player.Mana = player.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, int seat, string name, int slot = 0)
    {
        var entity = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, Zone.Board);
        var player = state.Players[seat];
        player.MinionSlots[slot] = entity.Id;
        entity.SlotIndex = slot;
        entity.PlayOrder = state.NextPlayOrder++;
        return entity;
    }

    [Fact]
    public void MillenniumDragon_DataHasOnlyDiedByDamage()
    {
        var def = Db.Value.FindByName("千年龙")!;
        Assert.True(def.OnlyDiedByDamage);
        Assert.Contains("只能被伤害消灭", def.Text);
    }

    [Fact]
    public void MillenniumDragon_SurvivesEffectDestroy()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 1, "千年龙");
        var events = new List<GameEvent>();

        dragon.IsDestroyed = true;
        dragon.LastDestroyedBySeat = 0;
        engine.ProcessDeathsAndWin(state, events);

        Assert.Equal(dragon.Id, state.Players[1].MinionSlots[0]);
        Assert.False(dragon.IsDestroyed);
        Assert.Contains(events, e => e is DestroyPreventedEvt dp && dp.EntityId == dragon.Id);
        Assert.DoesNotContain(events, e => e is EntityDiedEvt ed && ed.EntityId == dragon.Id);
    }

    [Fact]
    public void MillenniumDragon_DiesToLethalDamage()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 1, "千年龙");
        var events = new List<GameEvent>();

        engine.DealDamage(state, dragon, 8, events, sourceOwnerSeat: 0);
        engine.ProcessDeathsAndWin(state, events);

        Assert.Equal(0, state.Players[1].MinionSlots[0]);
        Assert.Contains(events, e => e is EntityDiedEvt ed && ed.EntityId == dragon.Id);
    }

    [Fact]
    public void MillenniumDragon_SurvivesNonLethalDestroyButStillTakesDamage()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 1, "千年龙");
        var events = new List<GameEvent>();

        engine.DealDamage(state, dragon, 3, events, sourceOwnerSeat: 0);
        dragon.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);

        Assert.Equal(dragon.Id, state.Players[1].MinionSlots[0]);
        Assert.Equal(5, engine.GetHealth(state, dragon));
    }

    [Fact]
    public void Shop_LeftmostPackIsHalfPrice_AndOnlyTwoRelics()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string rDir = Path.Combine(root!.FullName, "godot", "data", "rogue");
        var catalog = RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));

        var ctrl = new RogueRunController(Db.Value, catalog);
        var run = ctrl.StartNewRun("H-KAIBA", 12345);
        ctrl.GenerateShopForCurrentFloor(run);

        var shop = run.CurrentShop!;
        Assert.Equal(3, shop.Packs.Count);
        Assert.True(shop.Packs[0].HalfPrice);
        Assert.Equal(shop.Packs[0].BasePrice / 2, shop.Packs[0].FinalPrice);
        Assert.False(shop.Packs[1].HalfPrice);
        Assert.False(shop.Packs[2].HalfPrice);
        Assert.True(shop.Relics.Count <= 2);

        // 第一关打完 → 前往第二关前的牌店开业酬宾：单卡与补充包 8 折，神器不打折，最左 5 折包不叠加
        Assert.Equal(20, shop.SaleOffPct);
        Assert.All(shop.Cards, c => Assert.Equal(Math.Max(1, c.BasePrice * 80 / 100), c.FinalPrice));
        Assert.Equal(shop.Packs[1].BasePrice * 80 / 100, shop.Packs[1].FinalPrice);
        Assert.Equal(shop.Packs[0].BasePrice / 2, shop.Packs[0].FinalPrice);
        Assert.All(shop.Relics, r => Assert.Equal(r.BasePrice, r.FinalPrice));

        // 之后的牌店恢复原价（最左那包永远是限时 5 折）
        run.CurrentFloor = 2;
        run.CurrentShop = null;
        ctrl.GenerateShopForCurrentFloor(run);
        var later = run.CurrentShop!;
        Assert.Equal(0, later.SaleOffPct);
        Assert.All(later.Cards, c => Assert.Equal(c.BasePrice, c.FinalPrice));
        Assert.Equal(later.Packs[0].BasePrice / 2, later.Packs[0].FinalPrice);
        Assert.Equal(later.Packs[1].BasePrice, later.Packs[1].FinalPrice);
        Assert.Equal(later.Packs[2].BasePrice, later.Packs[2].FinalPrice);
    }
}
