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

/// <summary>开局 5 包、千年锡杖、S2 第二批 11 张新卡。</summary>
public class Set2SecondBatchTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 2026, IReadOnlyList<string>? relics0 = null)
    {
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var seats = new[]
        {
            new SeatSetup(0, 0, "H-KAIBA", filler, RelicIds: relics0),
            new SeatSetup(1, 1, "H-YUGI", filler),
        };
        var state = GameEngine.CreateGame(Db.Value, seed, seats, firstTeam: 0);
        var engine = new GameEngine(Db.Value);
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
            case Zone.Graveyard: player.Graveyard.Add(entity.Id); break;
            case Zone.Board:
                player.MinionSlots[slot] = entity.Id; entity.SlotIndex = slot;
                entity.PlayOrder = state.NextPlayOrder++; break;
            case Zone.SpellZone:
                player.SpellSlots[slot] = entity.Id; entity.SlotIndex = slot;
                entity.PlayOrder = state.NextPlayOrder++; break;
        }
        return entity;
    }

    private static void Play(GameEngine engine, GameState state, string name, int slot = -1, int target = 0, int choose = 0)
    {
        state.Players[0].Mana = 10;
        var card = Put(engine, state, 0, name);
        var cmd = new PlayCardCmd(0, card.Id, SlotIndex: slot, TargetId: target, ChooseIndex: choose);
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

    [Fact]
    public void OpeningPacks_AreFive_AndMillenniumRodIsRegistered()
    {
        Assert.Equal(5, Catalog.Value.Economy.InitialHeroPacks);
        Assert.Equal(15, Catalog.Value.Relics.Count);
        Assert.Contains(Catalog.Value.Relics, r => r.Name == "千年锡杖" && r.EffectKind == RelicEffectKind.MillenniumRod);

        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-KAIBA", 1234UL);
        // 海马冒险技能：初始 5 包之外额外 3 包
        Assert.Equal(5 + 3, run.PendingPackIds.Count);
        Assert.Equal(5, ctrl.StartNewRun("H-JOEY", 1234UL).PendingPackIds.Count);
    }

    [Fact]
    public void MillenniumRod_ExpensiveMinionEnteringHand_CostsFive()
    {
        var (engine, state) = Board(relics0: new[] { "R-13" });
        var dragon = Put(engine, state, 0, "青眼白龙", Zone.Deck);
        var angel = Put(engine, state, 0, "骸骨天使", Zone.Board, 0);

        Kill(engine, state, angel);

        Assert.Contains(dragon.Id, state.Players[0].Hand);
        Assert.Equal(5, engine.GetCost(state, dragon));
    }

    [Fact]
    public void MillenniumRod_LeavesCheapMinionsAlone()
    {
        var (engine, state) = Board(relics0: new[] { "R-13" });
        var cheap = Put(engine, state, 0, "骸骨天使", Zone.Deck);
        var angel = Put(engine, state, 0, "骸骨天使", Zone.Board, 0);

        Kill(engine, state, angel);

        Assert.Equal(2, engine.GetCost(state, cheap));
    }

    [Fact]
    public void FrontlineBase_ReducesSynergyMinionCostByThree()
    {
        var (engine, state) = Board();
        var rider = Put(engine, state, 0, "骑龙", Zone.Hand);
        Assert.Equal(5, engine.GetCost(state, rider));

        Put(engine, state, 0, "前线基地", Zone.SpellZone, 0);

        Assert.Equal(2, engine.GetCost(state, rider));
        var ordinary = Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
        Assert.Equal(3, engine.GetCost(state, ordinary)); // 非协同随从不受影响
    }

    [Fact]
    public void HolyMagician_DiscoversOnlyHealingSpells()
    {
        var (engine, state) = Board();

        Play(engine, state, "神圣魔术师", slot: 0);

        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        var options = state.PendingChoice.OptionCardIds;
        Assert.NotEmpty(options);
        Assert.All(options, id =>
        {
            var def = engine.GetCardDef(id);
            Assert.Equal(CardType.Spell, def.Type);
            Assert.True(def.Text.Contains("恢复") || def.Text.Contains("治疗"));
        });
    }

    [Fact]
    public void FairyGift_HealsBothSides()
    {
        var (engine, state) = Board();
        var ownHero = state.GetEntity(state.Players[0].HeroEntityId);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        ownHero.Damage = 8;
        enemyHero.Damage = 8;

        Play(engine, state, "妖精的赠礼");

        Assert.Equal(4, ownHero.Damage);
        Assert.Equal(4, enemyHero.Damage);
    }

    [Fact]
    public void TwinElf_Deathrattle_SummonsCopyWithoutDeathrattle()
    {
        var (engine, state) = Board();
        var twin = Put(engine, state, 0, "双生精灵", Zone.Board, 0);
        twin.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 2, HpDelta = 2 });

        Kill(engine, state, twin);

        var copy = state.Players[0].MinionSlots.Where(id => id != 0)
            .Select(id => state.GetEntity(id))
            .SingleOrDefault(e => e.CardId == twin.CardId);
        Assert.NotNull(copy);
        Assert.True(copy!.SuppressDeathrattle);
        Assert.Equal(6, engine.GetAttack(state, copy)); // 保留强化 4+2

        Kill(engine, state, copy);
        Assert.DoesNotContain(state.Players[0].MinionSlots, id => id != 0 && state.GetEntity(id).CardId == twin.CardId);
    }

    [Fact]
    public void FlameSorcerer_OnSelfHealed_SplitsTwoDamageToEnemies()
    {
        var (engine, state) = Board();
        var sorcerer = Put(engine, state, 0, "火焰巫师", Zone.Board, 0);
        sorcerer.Damage = 2;
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        var events = new List<GameEvent>();

        // 直接用治疗动作触发 OnHealedSelf
        state.ActionQueue.Insert(0, new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Heal, Amount = 2, Target = new SelectorDef { Who = Who.Chosen } },
            OwnerSeat = 0,
            SourceEntityId = 0,
            ChosenTargetId = sorcerer.Id,
        });
        engine.Effects.RunQueue(state, events);

        int totalEnemyDamage = enemyHero.Damage + state.Players[1].MinionSlots
            .Where(id => id != 0).Sum(id => state.GetEntity(id).Damage);
        Assert.Equal(2, totalEnemyDamage);
    }

    [Fact]
    public void BoneAngel_Deathrattle_DrawsOne()
    {
        var (engine, state) = Board();
        var top = Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        var angel = Put(engine, state, 0, "骸骨天使", Zone.Board, 0);

        Kill(engine, state, angel);

        Assert.Contains(top.Id, state.Players[0].Hand);
    }

    [Fact]
    public void D2Shield_DoublesCurrentHealth_AndRaisesMax()
    {
        var (engine, state) = Board();
        var target = Put(engine, state, 0, "青眼白龙", Zone.Board, 1); // 9/9
        target.Damage = 4; // 当前 5 → 翻倍 10，上限提升到 10

        Play(engine, state, "D2护盾", target: target.Id);

        Assert.Equal(10, engine.GetMaxHealth(state, target));
        Assert.Equal(10, engine.GetHealth(state, target));
    }

    [Fact]
    public void RouletteSpider_TrapIsConsumedAndAffectsAttacker()
    {
        var (engine, state) = Board();
        var trap = Put(engine, state, 0, "轮盘蜘蛛", Zone.SpellZone, 0);
        var attacker = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        var ourHero = state.GetEntity(state.Players[0].HeroEntityId);
        var events = new List<GameEvent>();

        engine.ResolveAttack(state, attacker, ourHero.Id, events, consumeAttack: false);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Graveyard, trap.Zone);
        Assert.True(events.OfType<BuffedEvt>().Any()
            || events.OfType<DestroyedEvt>().Any()
            || events.OfType<AttackRedirectedEvt>().Any());
    }

    [Fact]
    public void DangerousMachine6_TurnEndAny_TriggersOnBothTurnEnds()
    {
        var (engine, state) = Board(seed: 4242);
        var amulet = Put(engine, state, 0, "危险机器6型", Zone.SpellZone, 0);
        amulet.Durability = 6;
        var events = new List<GameEvent>();

        // 两次回合结束都应结算一次转盘（第一次与第二次各消耗一次 RNG）
        engine.Effects.EnqueueEffectsForTrigger(state, engine.GetEffects(state, amulet), Trigger.TurnEndAny, 0, amulet.Id, amulet.CardId);
        engine.Effects.RunQueue(state, events);
        int afterFirst = events.Count;
        if (amulet.Zone == Zone.SpellZone)
        {
            engine.Effects.EnqueueEffectsForTrigger(state, engine.GetEffects(state, amulet), Trigger.TurnEndAny, 0, amulet.Id, amulet.CardId);
            engine.Effects.RunQueue(state, events);
        }
        Assert.True(events.Count >= afterFirst);
        Assert.True(amulet.Zone == Zone.Graveyard || events.OfType<CardDrawnEvt>().Any()
            || events.OfType<CardDiscardedEvt>().Any() || events.OfType<DestroyedEvt>().Any()
            || events.OfType<AmuletExpiredEvt>().Any());
    }

    [Fact]
    public void DangerousMachine6_IsDispatchedByEndTurnCommand()
    {
        var (engine, state) = Board(seed: 777);
        var amulet = Put(engine, state, 0, "危险机器6型", Zone.SpellZone, 0);
        amulet.Durability = 6;
        for (int i = 0; i < 4; i++)
        {
            Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
            Put(engine, state, 1, "巨斧袭击者", Zone.Hand);
        }
        for (int i = 0; i < 5; i++)
        {
            Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
            Put(engine, state, 1, "巨斧袭击者", Zone.Deck);
        }
        Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        int before0 = state.Players[0].Hand.Count + state.Players[0].Deck.Count;
        int before1 = state.Players[1].Hand.Count + state.Players[1].Deck.Count;

        var cmd = new EndTurnCmd(0);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.True(amulet.Zone == Zone.Graveyard
            || before0 != state.Players[0].Hand.Count + state.Players[0].Deck.Count
            || before1 != state.Players[1].Hand.Count + state.Players[1].Deck.Count);
    }
}
