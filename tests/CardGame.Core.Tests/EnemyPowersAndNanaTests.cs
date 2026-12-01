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

/// <summary>四个肉鸽敌人新被动（长眠诅咒 / 暴走 / 挽歌 / 超融合）+ 死灵女仆娜娜的新亡语。</summary>
public class EnemyPowersAndNanaTests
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
        var state = GameEngine.Create1v1(Db.Value, 31415, "H-KAIBA", filler, "H-YUGI", filler);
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
            case Zone.Graveyard: p.Graveyard.Add(ent.Id); break;
            case Zone.Board:
                p.MinionSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.SummonedThisTurn = false;
                break;
            case Zone.ExtraDeck:
                p.ExtraDeck.Add(ent.Id);
                break;
        }
        return ent;
    }

    private static void GrantEnemyPower(GameState state, string enemyId, int seat = 1)
    {
        var power = Catalog.Value.GetEnemy(enemyId).HeroPower;
        Assert.NotNull(power);
        state.Players[seat].CustomHeroPower = power;
    }

    [Fact]
    public void EnemyPowerData_MatchesDesign()
    {
        var e3 = Catalog.Value.GetEnemy("E-03-B").HeroPower!;
        Assert.Equal("长眠诅咒", e3.Name);
        Assert.True(e3.Passive);
        Assert.Equal("LongSleepCurse", e3.PassiveId);

        var e4 = Catalog.Value.GetEnemy("E-04-B").HeroPower!;
        Assert.Equal("暴走", e4.Name);
        Assert.Contains(Trigger.OnAnyMinionSummoned, e4.Effects[0].Trigger);

        var e7 = Catalog.Value.GetEnemy("E-07-C").HeroPower!;
        Assert.Equal("挽歌", e7.Name);
        Assert.Contains(Trigger.OnAnyMinionDied, e7.Effects[0].Trigger);

        var e8 = Catalog.Value.GetEnemy("E-08-A").HeroPower!;
        Assert.Equal("超融合", e8.Name);
        Assert.Equal("SuperFusion", e8.PassiveId);
    }

    [Fact]
    public void LongSleepCurse_DisablesOpponentDeathrattle()
    {
        var (engine, state) = Board();
        GrantEnemyPower(state, "E-03-B");

        // 骷髅骑士的亡语是拼点；亡语被封锁时不应产生 JoustRevealedEvt，也不会回手
        var knight = Put(engine, state, 0, "骷髅骑士", Zone.Board);
        Put(engine, state, 0, "蓝宝石龙", Zone.Deck);
        Put(engine, state, 1, "白骨", Zone.Deck);

        var events = new List<GameEvent>();
        knight.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        Assert.DoesNotContain(events, e => e is JoustRevealedEvt);
        Assert.DoesNotContain(state.Players[0].Hand, id => state.GetEntity(id).CardId == knight.CardId);
    }

    [Fact]
    public void Rampage_DamagesEverySummonedMinion()
    {
        var (engine, state) = Board();
        GrantEnemyPower(state, "E-04-B");
        var card = Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
        state.Players[0].Hand.Add(card.Id);
        var cmd = new PlayCardCmd(0, card.Id, SlotIndex: 0);
        engine.Apply(state, cmd);

        int summonedId = state.Players[0].MinionSlots[0];
        Assert.NotEqual(0, summonedId);
        Assert.Equal(1, state.GetEntity(summonedId).Damage);
    }

    [Fact]
    public void Elegy_TriggersEvolveChoiceWhenAnyMinionDies()
    {
        var (engine, state) = Board();
        GrantEnemyPower(state, "E-07-C");
        Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0); // 敌方自己的随从，用于进化
        var victim = Put(engine, state, 0, "白骨", Zone.Board, 0);

        var events = new List<GameEvent>();
        victim.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        Assert.True(state.PendingChoice != null,
            $"queue={state.ActionQueue.Count} events={string.Join(",", events.Select(e => e.GetType().Name))} enemyMinions={state.Players[1].MinionSlots.Count(x => x != 0)} power={state.Players[1].CustomHeroPower?.PassiveId} eff={state.Players[1].CustomHeroPower?.Effects.Count} phase={state.Phase} pending={state.PendingChoice?.Kind} firstOp={state.ActionQueue.FirstOrDefault()?.Action.Op} firstOwner={state.ActionQueue.FirstOrDefault()?.OwnerSeat}");
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        Assert.Equal(1, state.PendingChoice.Seat);
    }

    [Fact]
    public void SuperFusion_AllowsEnemyMinionAsFusionMaterial()
    {
        var (engine, state) = Board();
        GrantEnemyPower(state, "E-08-A", seat: 0); // 超融合属于发动融合的一方
        var fusion = Put(engine, state, 0, "千年龙", Zone.ExtraDeck);
        var mine = Put(engine, state, 0, "时间魔术师", Zone.Board, 0);
        var enemyMat = Put(engine, state, 1, "宝贝龙", Zone.Board, 0);

        var cmd = new FusionSummonCmd(0, fusion.Id, new[] { mine.Id, enemyMat.Id }, 0, 0, 0);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.Equal(Zone.Graveyard, enemyMat.Zone);           // 敌方素材进的是敌方墓地
        Assert.Contains(enemyMat.Id, state.Players[1].Graveyard);
        Assert.NotEqual(0, state.Players[0].MinionSlots[0]);    // 融合随从落在我方空槽
    }

    [Fact]
    public void SuperFusion_WithoutPassive_EnemyMinionIsIllegal()
    {
        var (engine, state) = Board();
        var fusion = Put(engine, state, 0, "千年龙", Zone.ExtraDeck);
        var mine = Put(engine, state, 0, "时间魔术师", Zone.Board, 0);
        var enemyMat = Put(engine, state, 1, "宝贝龙", Zone.Board, 0);

        var cmd = new FusionSummonCmd(0, fusion.Id, new[] { mine.Id, enemyMat.Id }, 0, 0, 0);
        Assert.NotNull(engine.Validate(state, cmd));
    }

    [Fact]
    public void Nana_DiscoversCost4MinionFromGraveyard_KeepsBuffsAndDraws()
    {
        var (engine, state) = Board();
        var nana = Put(engine, state, 0, "死灵女仆 娜娜", Zone.Board, 0);
        var target = Put(engine, state, 0, "蓝宝石龙", Zone.Graveyard); // 正好 4 费
        target.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, SourceCardId = "TEST", AtkDelta = 2, HpDelta = 2 });
        Put(engine, state, 0, "白骨", Zone.Deck);

        var events = new List<GameEvent>();
        nana.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);

        Assert.NotNull(state.PendingChoice);
        var pick = state.PendingChoice!.OptionCardIds.IndexOf(target.CardId);
        Assert.True(pick >= 0, "4 费随从必须出现在发现池里");
        int handBefore = state.Players[0].Hand.Count;
        engine.Apply(state, new ChooseCmd(0, pick));

        // 洗回牌库的是原实体（保留 +2/+2）；随后抽的那张可能正好是它，所以牌库和手牌都要找
        var p0 = state.Players[0];
        var back = p0.Deck.Concat(p0.Hand).Select(id => state.GetEntity(id)).First(e => e.Id == target.Id);
        var def = Db.Value.FindByName("蓝宝石龙")!;
        Assert.Equal((def.Attack ?? 0) + 2, engine.GetAttack(state, back));
        Assert.Equal((def.Health ?? 0) + 2, engine.GetHealth(state, back));
        Assert.True(state.Players[0].Hand.Count >= handBefore, "亡语最后要抽一张牌");
    }
}
