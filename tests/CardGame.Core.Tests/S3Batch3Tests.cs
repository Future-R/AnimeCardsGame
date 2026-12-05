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

/// <summary>S3 第三批：抉择体系 / 地标被后援效果命中 / 萝乐娜。</summary>
public class S3Batch3Tests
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
        var state = GameEngine.Create1v1(Db.Value, 500, "H-KAIBA", filler, "H-YUGI", filler);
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
    public void BackrowDestroy_AlsoDestroysLandmark()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck, 0, 1);
        var lmOwner = state.Players[1];
        lm.Zone = Zone.SpellZone; lm.SlotIndex = 0; lmOwner.SpellSlots[0] = lm.Id;

        var sweep = Put(engine, state, "鹰身女妖的羽毛扫", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, sweep.Id));

        Assert.Equal(Zone.Graveyard, lm.Zone);
        Assert.Equal(0, lmOwner.SpellSlots[0]);
        Assert.Null(engine.FindLandmark(state));
    }

    [Fact]
    public void Machikane_ReplaysLastChoiceThisTurn()
    {
        var (engine, state) = Board();
        var digital = Put(engine, state, "爱丽数码", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, digital.Id, SlotIndex: 0, ChooseIndex: 1)); // 两张幸运币
        Assert.Equal(3, state.Players[0].Hand.Count(id => engine.GetCardDef(state.GetEntity(id).CardId).Name == "幸运币"));

        var poem = Put(engine, state, "待兼诗歌剧", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, poem.Id, SlotIndex: 1, ChooseIndex: 0)); // 重放上一个抉择
        Assert.Equal(6, state.Players[0].Hand.Count(id => engine.GetCardDef(state.GetEntity(id).CardId).Name == "幸运币"));
    }

    [Fact]
    public void RiceBath_ChooseDamageOrHeal()
    {
        var (engine, state) = Board();
        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        var rice = Put(engine, state, "米浴", Zone.Hand);
        var cmd = new PlayCardCmd(0, rice.Id, SlotIndex: 0, TargetId: enemy.Id, ChooseIndex: 0);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);
        // 死触：1 点伤害直接消灭该随从
        Assert.Equal(Zone.Graveyard, enemy.Zone);

        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 5;
        var rice2 = Put(engine, state, "米浴", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, rice2.Id, SlotIndex: 1, ChooseIndex: 1));
        Assert.Equal(engine.GetMaxHealth(state, hero), engine.GetHealth(state, hero));
        Assert.Equal(4, engine.GetHealth(state, enemy));
    }

    [Fact]
    public void DigitalSummon_PutsOneOneCopyWithoutRemovingOriginal()
    {
        var (engine, state) = Board();
        var src = Put(engine, state, "巨斧袭击者", Zone.Deck);
        var digital = Put(engine, state, "爱丽数码", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, digital.Id, SlotIndex: 0, ChooseIndex: 0));

        Assert.Contains(src.Id, state.Players[0].Deck);
        var copy = state.Players[0].MinionSlots.Select(id => state.GetEntity(id))
            .FirstOrDefault(e => e.CardId == src.CardId);
        Assert.NotNull(copy);
        Assert.Equal(1, engine.GetAttack(state, copy!));
        Assert.Equal(1, engine.GetMaxHealth(state, copy!));
    }

    [Fact]
    public void Teio_ChooseChargeOrDoubleStrike()
    {
        var (engine, state) = Board();
        var teio = Put(engine, state, "东海帝王", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, teio.Id, SlotIndex: 0, ChooseIndex: 1));
        Assert.Equal(2, engine.GetMaxAttacks(state, teio));
    }

    [Fact]
    public void TresenAcademy_DrawsOnlyChoiceCards()
    {
        var (engine, state) = Board();
        Put(engine, state, "待兼诗歌剧", Zone.Deck);
        Put(engine, state, "米浴", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);

        var spell = Put(engine, state, "欢迎来到特雷森学园", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, spell.Id, ChooseIndex: 0));
        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.All(state.Players[0].Hand, id => Assert.True(EffectExecutor.HasChooseOne(engine.GetCardDef(state.GetEntity(id).CardId))));
    }

    [Fact]
    public void HeatPush_GainsCrystalAndLosesDurabilityOnChoose()
    {
        var (engine, state) = Board();
        state.Players[0].MaxMana = 5;
        state.Players[0].Mana = 5;
        var amulet = Put(engine, state, "热量推动", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, amulet.Id, SlotIndex: 0));
        Assert.Equal(4, amulet.Durability);

        var teio = Put(engine, state, "东海帝王", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, teio.Id, SlotIndex: 0, ChooseIndex: 0));
        Assert.Equal(6, state.Players[0].MaxMana);
        Assert.Equal(3, amulet.Durability);
    }

    [Fact]
    public void DawnReturns_ChoiceMinionReturnsWithDiscount()
    {
        var (engine, state) = Board();
        var amulet = Put(engine, state, "黎明将至", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, amulet.Id, SlotIndex: 0));

        var poem = Put(engine, state, "待兼诗歌剧", Zone.Board, 0);
        poem.IsDestroyed = true;
        var evts = new List<GameEvent>();
        engine.ProcessDeathsAndWin(state, evts);
        engine.Effects.RunQueue(state, evts);

        Assert.Contains(poem.Id, state.Players[0].Hand);
        Assert.Equal(Db.Value.FindByName("待兼诗歌剧")!.Cost - 2, engine.GetCost(state, poem));
    }

    [Fact]
    public void Rorona_FillsHandWithZeroCostPotionsOnlyIfNoOddCostInDeck()
    {
        var (engine, state) = Board();
        Put(engine, state, "米浴", Zone.Deck);
        Put(engine, state, "米浴", Zone.Deck);
        var rorona = Put(engine, state, "炼金术士 萝乐娜", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, rorona.Id, SlotIndex: 0));

        Assert.Equal(10, state.Players[0].Hand.Count);
        Assert.All(state.Players[0].Hand, id =>
        {
            var def = engine.GetCardDef(state.GetEntity(id).CardId);
            Assert.Contains("药水", def.Name, StringComparison.Ordinal);
            Assert.Equal(0, engine.GetCost(state, state.GetEntity(id)));
        });

        var (engine2, state2) = Board();
        Put(engine2, state2, "巨斧袭击者", Zone.Deck); // 3 费奇数
        var rorona2 = Put(engine2, state2, "炼金术士 萝乐娜", Zone.Hand);
        engine2.Apply(state2, new PlayCardCmd(0, rorona2.Id, SlotIndex: 0));
        Assert.Empty(state2.Players[0].Hand);
    }
}
