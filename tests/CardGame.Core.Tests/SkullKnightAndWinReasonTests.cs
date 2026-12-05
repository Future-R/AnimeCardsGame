using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>骷髅骑士保留强化回手 + 特殊胜利的死因文案。</summary>
public class SkullKnightAndWinReasonTests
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

    private static readonly Lazy<RogueCatalog> Catalog = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string rDir = Path.Combine(root!.FullName, "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    });

    private static (GameEngine Engine, GameState State) Board()
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 909, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, int seat, string name, Zone zone, int slot = 0)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var p = state.Players[seat];
        switch (zone)
        {
            case Zone.Deck: p.Deck.Add(ent.Id); break;
            case Zone.Hand: p.Hand.Add(ent.Id); break;
            case Zone.Board:
                p.MinionSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.SummonedThisTurn = false;
                break;
        }
        return ent;
    }

    [Fact]
    public void SkullKnight_ReturnsToHandWithBuffs()
    {
        var (engine, state) = Board();
        var knight = Put(engine, state, 0, "骷髅骑士", Zone.Board);
        // 强化 +2/+2（模拟场上的增益）
        knight.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, SourceCardId = "TEST", AtkDelta = 2, HpDelta = 2 });
        // 拼点：我方牌库放高费随从、对手放低费，保证胜利
        Put(engine, state, 0, "蓝宝石龙", Zone.Deck);
        Put(engine, state, 1, "白骨", Zone.Deck);

        var events = new List<GameEvent>();
        knight.IsDestroyed = true;
        knight.LastDestroyedBySeat = 1;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        var back = state.Players[0].Hand.Select(id => state.GetEntity(id)).First(e => e.CardId == knight.CardId);
        var def = Db.Value.FindByName("骷髅骑士")!;
        Assert.Equal((def.Attack ?? 0) + 2, engine.GetAttack(state, back));
        Assert.Equal((def.Health ?? 0) + 2, engine.GetHealth(state, back));
    }

    [Fact]
    public void SkullKnight_KeepsBuffsWhenKilledInCombat()
    {
        var (engine, state) = Board();
        var knight = Put(engine, state, 0, "骷髅骑士", Zone.Board);
        knight.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, SourceCardId = "TEST", AtkDelta = 2, HpDelta = 2 });
        var enemy = Put(engine, state, 1, "青眼白龙", Zone.Board); // 8/7，交换后骑士必死
        // 拼点：我方牌库高费、对手低费 → 胜出
        Put(engine, state, 0, "蓝宝石龙", Zone.Deck);
        Put(engine, state, 1, "白骨", Zone.Deck);

        state.CurrentTeam = 0;
        var events = new List<GameEvent>();
        engine.ResolveAttack(state, knight, enemy.Id, events, consumeAttack: true);
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        var back = state.Players[0].Hand.Select(id => state.GetEntity(id)).First(e => e.CardId == knight.CardId);
        var def = Db.Value.FindByName("骷髅骑士")!;
        Assert.Equal((def.Attack ?? 0) + 2, engine.GetAttack(state, back));
        Assert.Equal((def.Health ?? 0) + 2, engine.GetHealth(state, back));
    }

    [Fact]
    public void ExodiaWin_RecordsWinReason()
    {
        var (engine, state) = Board();
        foreach (var limb in new[] { "被封印者的右臂", "被封印者的左臂", "被封印者的右足", "被封印者的左足" })
            Put(engine, state, 0, limb, Zone.Hand);
        var exodia = Put(engine, state, 0, "被封印的艾克佐迪亚", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, exodia.Id, SlotIndex: 0));

        Assert.Equal(GamePhase.GameOver, state.Phase);
        Assert.Equal("被封印的艾克佐迪亚", state.WinReason);
    }

    [Fact]
    public void DefeatReport_UsesExodiaWinReasonInsteadOfZeroHp()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-KAIBA", 20261201UL);
        while (run.PendingPackIds.Count > 0)
        {
            ctrl.OpenNextPendingPack(run);
            ctrl.FinishCurrentPackReveal(run);
        }
        ctrl.AutoCompleteDeck(run, 0, floorOverride: 1);

        var (state, _) = ctrl.CreateBattleForEnemy(run, run.Floors[0].CandidateEnemyIds[0]);
        // 模拟对手用艾克佐迪亚特殊胜利：英雄血量仍然健康
        state.Phase = GamePhase.GameOver;
        state.WinningTeam = 1;
        state.WinReason = "被封印的艾克佐迪亚";
        var engine = new GameEngine(Db.Value);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        Assert.True(engine.GetHealth(state, enemyHero) > 0);

        ctrl.CompleteBattle(run, engine, state);
        Assert.Equal(RunPhase.Defeat, run.Phase);
        Assert.Contains("艾克佐迪亚", run.Defeat!.Cause);
        Assert.Contains("特殊胜利", run.Defeat.Cause);
    }
}
