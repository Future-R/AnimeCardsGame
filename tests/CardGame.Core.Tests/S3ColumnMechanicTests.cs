using System;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>S3 机界骑士 / 列机制批次。</summary>
public class S3ColumnMechanicTests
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
        var state = GameEngine.Create1v1(Db.Value, 4242, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
            p.WasResonance = true;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, string name, Zone zone = Zone.Hand, int slot = 0, int seat = 0)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var p = state.Players[seat];
        switch (zone)
        {
            case Zone.Board:
                p.MinionSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                break;
            case Zone.Hand: p.Hand.Add(ent.Id); break;
            case Zone.Deck: p.Deck.Add(ent.Id); break;
            case Zone.ExtraDeck: p.ExtraDeck.Add(ent.Id); break;
            case Zone.SpellZone:
                p.SpellSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                break;
            case Zone.Graveyard: p.Graveyard.Add(ent.Id); break;
        }
        return ent;
    }

    private static Entity Play(GameEngine engine, GameState state, string name, int slot, int choose = 0, int target = 0)
    {
        var ent = Put(engine, state, name, Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, ent.Id, SlotIndex: slot, TargetId: target, ChooseIndex: choose));
        return ent;
    }

    [Fact]
    public void AzureKnight_PushesAdjacentFriendlyMinionsOneSlotOutward()
    {
        var (engine, state) = Board();
        var left = Put(engine, state, "巨斧袭击者", Zone.Board, 1);
        var right = Put(engine, state, "巨斧袭击者", Zone.Board, 3);

        var knight = Play(engine, state, "绀碧之机界骑士", slot: 2);

        Assert.Equal(0, left.SlotIndex);
        Assert.Equal(left.Id, state.Players[0].MinionSlots[0]);
        Assert.Equal(4, right.SlotIndex);
        Assert.Equal(right.Id, state.Players[0].MinionSlots[4]);
        Assert.Equal(knight.Id, state.Players[0].MinionSlots[2]);
    }

    [Fact]
    public void CrimsonKnight_DamagesFacingColumnMinion_AndDestroysUnderResonance()
    {
        var (engine, state) = Board();
        var victim = Put(engine, state, "青眼白龙", Zone.Board, 2, 1); // 9/9，对面同列
        state.Players[1].Mana = state.Players[1].MaxMana = 10;

        Play(engine, state, "红莲之机界骑士", slot: 2); // 共鸣（牌库 0 张为偶数）→ 直接消灭
        Assert.Equal(Zone.Graveyard, victim.Zone);

        var (engine2, state2) = Board();
        var victim2 = Put(engine2, state2, "青眼白龙", Zone.Board, 2, 1);
        Put(engine2, state2, "巨斧袭击者", Zone.Deck); // 牌库奇数 → 非共鸣
        Play(engine2, state2, "红莲之机界骑士", slot: 2);
        Assert.Equal(Zone.Board, victim2.Zone);
        Assert.Equal(9 - 4, engine2.GetHealth(state2, victim2));
    }

    [Fact]
    public void SkyKnight_GainsManaFromFacingColumn_AndDrawsDifferentCostKnightOnResonance()
    {
        var (engine, state) = Board();
        Put(engine, state, "冰翡咒缚", Zone.SpellZone, 1, 1); // 对面同列有敌方后场牌
        var otherKnight = Put(engine, state, "红莲之机界骑士", Zone.Deck); // 5 费 ≠ 4 费
        Put(engine, state, "巨斧袭击者", Zone.Deck); // 牌库 2 张 → 偶数（共鸣）
        state.Players[0].Mana = 5;

        Play(engine, state, "苍穹之机界骑士", slot: 1);

        Assert.Equal(5 - 4 + 2, state.Players[0].Mana);
        Assert.Contains(otherKnight.Id, state.Players[0].Hand);
    }

    [Fact]
    public void NightingaleKnight_GainsManaPerEnemyCardInFacingColumn()
    {
        var (engine, state) = Board();
        Put(engine, state, "巨斧袭击者", Zone.Board, 2, 1);
        Put(engine, state, "冰翡咒缚", Zone.SpellZone, 2, 1); // 同列 2 张敌方卡牌
        state.Players[0].Mana = 5;

        Play(engine, state, "宵星之自鸣天琴・机界骑士", slot: 2);

        Assert.Equal(5 - 3 + 2, state.Players[0].Mana);
    }

    [Fact]
    public void VioletKnight_BouncesChosenFriendlyPsychicAndDrawsUnderResonance()
    {
        var (engine, state) = Board();
        Put(engine, state, "巨斧袭击者", Zone.Board, 2, 1);      // 对面列有敌方随从
        var psychic = Put(engine, state, "苍穹之机界骑士", Zone.Board, 0);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);              // 牌库偶数 → 共鸣
        state.Players[0].Mana = 6;

        Play(engine, state, "紫宵之机界骑士", slot: 2, target: psychic.Id);

        Assert.Equal(6 - 5 + 2, state.Players[0].Mana);
        Assert.Equal(Zone.Hand, psychic.Zone);
        Assert.Contains(psychic.Id, state.Players[0].Hand);
        Assert.Equal(Db.Value.FindByName("苍穹之机界骑士")!.Cost - 2, engine.GetCost(state, psychic));
        Assert.Single(state.Players[0].Deck); // 抽走 1 张
    }

    [Fact]
    public void VioletKnight_CanBounceEnemyPsychicToEnemyHand()
    {
        var (engine, state) = Board();
        var enemyPsychic = Put(engine, state, "苍穹之机界骑士", Zone.Board, 2, 1); // 对面同列
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        state.Players[0].Mana = 6;

        Play(engine, state, "紫宵之机界骑士", slot: 2, target: enemyPsychic.Id);

        Assert.Equal(6 - 5 + 2, state.Players[0].Mana);
        Assert.Equal(Zone.Hand, enemyPsychic.Zone);
        Assert.Contains(enemyPsychic.Id, state.Players[1].Hand);
        Assert.Empty(state.Players[0].Hand.Where(id => id == enemyPsychic.Id));
        Assert.Equal(Db.Value.FindByName("苍穹之机界骑士")!.Cost - 2, engine.GetCost(state, enemyPsychic));
    }

    [Fact]
    public void StarMemory_SummonsThreeThreePsychicCopy_AndReturnsAtTurnEnd()
    {
        var (engine, state) = Board();
        var source = Put(engine, state, "苍穹之机界骑士", Zone.Deck); // 3/5 → 复制为 3/3
        var spell = Put(engine, state, "星遗物的机忆", Zone.Hand);

        engine.Apply(state, new PlayCardCmd(0, spell.Id));

        var copy = state.Players[0].MinionSlots.Select(id => state.GetEntity(id)).First(e => e != null && e.CardId == source.CardId);
        Assert.Equal(3, engine.GetAttack(state, copy));
        Assert.Equal(3, engine.GetHealth(state, copy));

        engine.Apply(state, new EndTurnCmd(0));
        // 自己回合结束不返回
        Assert.Equal(Zone.Board, copy.Zone);

        engine.Apply(state, new EndTurnCmd(1));
        // 对方回合结束时才返回手牌
        Assert.Equal(Zone.Hand, copy.Zone);
        Assert.Contains(copy.Id, state.Players[0].Hand);
    }

    [Fact]
    public void StarshineLandmark_BuffsPsychicAura_AndColumnEntry_AndDebuffsEnemyOnResonance()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "星遗物刻印的伤痕", Zone.ExtraDeck);
        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));

        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 1, 1);
        var psychicOnBoard = Put(engine, state, "苍穹之机界骑士", Zone.Board, 0);
        // 双方超能 +1/+1 光环
        Assert.Equal(3 + 1, engine.GetAttack(state, psychicOnBoard));
        Assert.Equal(5 + 1, engine.GetHealth(state, psychicOnBoard));

        var newcomer = Play(engine, state, "红莲之机界骑士", slot: 1);
        // 光环 +1/+1 + 列内登场 +1/+1
        Assert.Equal(4 + 1 + 1, engine.GetAttack(state, newcomer));
        Assert.Equal(4 + 1 + 1, engine.GetHealth(state, newcomer));
        // 共鸣（牌库 0 张偶数）→ 对面列敌方随从 -1/-1
        Assert.Equal(4 - 1, engine.GetAttack(state, enemy));
        Assert.Equal(4 - 1, engine.GetHealth(state, enemy));
    }
}
