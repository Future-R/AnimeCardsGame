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

/// <summary>S3 恐龙/进化批次。</summary>
public class S3Batch4Tests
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
        var state = GameEngine.Create1v1(Db.Value, 600, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var player in state.Players)
        {
            foreach (int id in player.Hand.Concat(player.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            player.Hand.Clear(); player.Deck.Clear(); player.Mana = player.MaxMana = 10;
            player.WasResonance = true;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, string name, Zone zone = Zone.Hand, int slot = 0, int seat = 0)
    {
        var entity = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var player = state.Players[seat];
        if (zone == Zone.Board)
        {
            player.MinionSlots[slot] = entity.Id;
            entity.SlotIndex = slot;
            entity.PlayOrder = state.NextPlayOrder++;
        }
        else if (zone == Zone.Hand) player.Hand.Add(entity.Id);
        else if (zone == Zone.Deck) player.Deck.Add(entity.Id);
        else if (zone == Zone.ExtraDeck) player.ExtraDeck.Add(entity.Id);
        else if (zone == Zone.SpellZone) { player.SpellSlots[slot] = entity.Id; entity.SlotIndex = slot; }
        else if (zone == Zone.Graveyard) player.Graveyard.Add(entity.Id);
        return entity;
    }

    [Fact]
    public void JurassicWorld_BuffsDinosaursAndBeasts_AndEvolution()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "侏罗纪世界", Zone.ExtraDeck);
        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));

        var dino = Put(engine, state, "恐龙 刃棘龙", Zone.Board, 0);
        var beast = Put(engine, state, "大炮鸟", Zone.Board, 1);
        Assert.Equal(5 + 3, engine.GetAttack(state, dino));
        Assert.Equal(6 + 3, engine.GetMaxHealth(state, beast));

        int atkBefore = engine.GetAttack(state, dino);
        state.Players[0].EvolutionsThisTurn = 0;
        engine.Effects.NotifyMinionEvolved(state, dino, new List<GameEvent>());
        engine.Effects.RunQueue(state, new List<GameEvent>());
        Assert.True(engine.GetAttack(state, dino) >= atkBefore + 1);
    }

    [Fact]
    public void SuperDinoKing_SummonsHighestCostBeastAtTurnEnd()
    {
        var (engine, state) = Board();
        var small = Put(engine, state, "银牙", Zone.Graveyard);
        var big = Put(engine, state, "大炮鸟", Zone.Graveyard); // 4 费 > 银牙 3 费
        Put(engine, state, "超级恐龙王", Zone.Board, 0);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(Zone.Board, big.Zone);
        Assert.Equal(Zone.Graveyard, small.Zone);
    }

    [Fact]
    public void BigDinoKing_BattlecryDrawsGoblinThenBothDraw()
    {
        var (engine, state) = Board();
        var goblin = Put(engine, state, "哥布林暴发户", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        var enemyDeckBefore = state.Players[1].Deck.Count;
        Put(engine, state, "巨斧袭击者", Zone.Deck, 0, 1);

        var king = Put(engine, state, "暴发户恐龙王", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, king.Id, SlotIndex: 0));

        Assert.Equal(Zone.Hand, goblin.Zone);
        Assert.Equal(2, state.Players[0].Hand.Count); // 哥布林暴发户 + 双方各抽 1
        Assert.Empty(state.Players[1].Deck);
    }

    [Fact]
    public void StrictPterosaur_ShufflesEnemyHandOnlyIfEvolvedThisTurn()
    {
        var (engine, state) = Board();
        var enemyHand = Put(engine, state, "巨斧袭击者", Zone.Hand, 0, 1);
        var ptero = Put(engine, state, "恐龙 严峻翼龙", Zone.Hand);

        engine.Apply(state, new PlayCardCmd(0, ptero.Id, SlotIndex: 0));
        Assert.Equal(Zone.Hand, enemyHand.Zone); // 未进化，不触发

        var ptero2 = Put(engine, state, "恐龙 严峻翼龙", Zone.Hand);
        state.Players[0].EvolutionsThisTurn = 1;
        engine.Apply(state, new PlayCardCmd(0, ptero2.Id, SlotIndex: 1));
        Assert.Equal(Zone.Deck, enemyHand.Zone);
    }

    [Fact]
    public void ScytheRaptor_DrawsPerEvolutionThisTurn()
    {
        var (engine, state) = Board();
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        state.Players[0].EvolutionsThisTurn = 2;

        var raptor = Put(engine, state, "恐龙 机械镰刀盗龙", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, raptor.Id, SlotIndex: 0));
        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.Single(state.Players[0].Deck);
    }

    [Fact]
    public void BladeSpino_DealsThreeIfSixEvolutions()
    {
        var (engine, state) = Board();
        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        state.Players[0].EvolutionsThisGame = 6;
        var spino = Put(engine, state, "恐龙 刃棘龙", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, spino.Id, SlotIndex: 0));
        Assert.Equal(1, engine.GetHealth(state, enemy));
    }

    [Fact]
    public void DinoPressure_ReturnsThreeDinosAndDebuffsEnemyBoard()
    {
        var (engine, state) = Board();
        Put(engine, state, "恐龙 刃棘龙", Zone.Graveyard);
        Put(engine, state, "恐龙 大喷嚏河马龙", Zone.Graveyard);
        Put(engine, state, "恐龙 机械镰刀盗龙", Zone.Graveyard);
        var trap = Put(engine, state, "恐力重压", Zone.SpellZone, 0);
        trap.PlacedTurnNumber = -1;

        var attacker = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        int atk = engine.GetAttack(state, attacker);
        state.CurrentTeam = 1;
        engine.Apply(state, new AttackCmd(1, attacker.Id, state.GetEntity(state.Players[0].HeroEntityId).Id));

        Assert.Equal(3, state.Players[0].Deck.Count);
        Assert.Equal(atk - 3, engine.GetAttack(state, attacker));
        Assert.Equal(Zone.Graveyard, trap.Zone);
    }

    [Fact]
    public void EvolutionSurge_EvolvesRandomBeastThriceWhenEnemyPlaysMinion()
    {
        var (engine, state) = Board();
        var beast = Put(engine, state, "大炮鸟", Zone.Board, 0);
        var trap = Put(engine, state, "超越进化", Zone.SpellZone, 0);
        trap.PlacedTurnNumber = -1;

        var enemyMinion = Put(engine, state, "巨斧袭击者", Zone.Hand, 0, 1);
        state.CurrentTeam = 1;
        engine.Apply(state, new PlayCardCmd(1, enemyMinion.Id, SlotIndex: 0));

        Assert.Equal(3, state.Players[0].EvolutionsThisGame);
        Assert.Equal(Zone.Graveyard, trap.Zone);
    }

    [Fact]
    public void SuperTycoonDragonKing_DiscoversAndCastsGraveyardSpell()
    {
        var (engine, state) = Board();
        Put(engine, state, "哥布林暴发户", Zone.Graveyard);          // 触发条件
        var spell = Put(engine, state, "大风暴", Zone.Graveyard);     // 可发现的法术
        var enemyAmulet = Put(engine, state, "冰翡咒缚", Zone.SpellZone, 0, 1);
        var king = Put(engine, state, "特级暴发户恐龙王", Zone.Board, 0);
        king.BaseAtk = 5;
        king.BaseHp = 10; // 融合体默认 0/0，测试里给个基础生命避免直接死亡
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        int manaBefore = state.Players[0].Mana;

        var events = new List<GameEvent>();
        engine.ResolveAttack(state, king, enemyHero.Id, events, consumeAttack: true);
        engine.Effects.RunQueue(state, events);

        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Contains(spell.Id, state.PendingChoice.OptionEntityIds);

        int idx = state.PendingChoice.OptionEntityIds.IndexOf(spell.Id);
        engine.Apply(state, new ChooseCmd(0, idx));

        // 发现并施放：敌方后援被大风暴消灭，未支付法力，墓地不产生幽灵副本
        Assert.Equal(Zone.Graveyard, enemyAmulet.Zone);
        Assert.Equal(manaBefore, state.Players[0].Mana);
        Assert.Equal(1, state.Players[0].Metrics.SpellsPlayed);
        Assert.Single(state.Players[0].Graveyard.Where(id => id == spell.Id));
        Assert.Equal(2, state.Players[0].Graveyard.Count); // 哥布林暴发户 + 施放后的法术，无多余副本
    }

    [Fact]
    public void SuperTycoonDragonKing_IsFusionOfSuperAndTycoon()
    {
        var def = Db.Value.FindByName("特级暴发户恐龙王")!;
        Assert.True(def.IsFusion);
        Assert.Equal(new[] { "超级恐龙王", "暴发户恐龙王" }, def.FusionMaterials);
        Assert.Equal(2, def.GetExpandedFusionSlots().Count);
        Assert.Equal(9, def.Cost);

        // 融合素材都在卡池中，且都是野兽
        foreach (var material in def.FusionMaterials)
        {
            var m = Db.Value.FindByName(material);
            Assert.NotNull(m);
            Assert.True(m!.HasTribe("Beast"));
            Assert.False(m.IsFusion);
        }

        // 融合后可正常上场：素材 8/8 + 2/3 = 10/11
        var (engine, state) = Board();
        var fusion = Put(engine, state, "特级暴发户恐龙王", Zone.ExtraDeck);
        var a = Put(engine, state, "超级恐龙王", Zone.Board, 0);
        var b = Put(engine, state, "暴发户恐龙王", Zone.Board, 1);
        engine.Apply(state, new FusionSummonCmd(0, fusion.Id, new[] { a.Id, b.Id }, 0));
        Assert.Equal(Zone.Board, fusion.Zone);
        Assert.Equal(10, engine.GetAttack(state, fusion));
        Assert.Equal(11, engine.GetHealth(state, fusion));
        Assert.Equal(1, state.Players[0].Metrics.FusionsSummoned);
    }
}
