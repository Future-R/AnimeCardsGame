using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>S2 第四批：火山弹（亡语抽同名）、火山利刃（无法攻击 + 回合开始按攻击力打随机敌人）、
/// 死灵女仆 娜娜（亡语发现墓地高费随从洗回牌库再抽牌）、真红眼飞龙（亡语从墓地召唤真红眼黑龙）。</summary>
public class NewS2VolcanicAndRedEyesTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 2090)
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, "H-KAIBA", filler, "H-YUGI", filler);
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
            case Zone.Board: player.MinionSlots[slot] = entity.Id; entity.SlotIndex = slot; entity.PlayOrder = state.NextPlayOrder++; break;
        }
        return entity;
    }

    private static void Kill(GameEngine engine, GameState state, Entity target)
    {
        var events = new List<GameEvent>();
        target.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);
    }

    private static string CardId(string name) => Db.Value.FindByName(name)!.Id;

    // =================== 火山弹 ===================

    [Fact]
    public void VolcanoBomb_DeathrattleDrawsAnotherCopyOfItself()
    {
        var (engine, state) = Board();
        var bomb = Put(engine, state, 0, "火山弹", Zone.Board, 0);
        var another = Put(engine, state, 0, "火山弹", Zone.Deck);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, bomb);

        Assert.Contains(state.Players[0].Hand, id => id == another.Id);
        Assert.Equal(Zone.Hand, another.Zone);
    }

    [Fact]
    public void VolcanoBomb_DeathrattleDoesNothingWhenNoCopyLeft()
    {
        var (engine, state) = Board();
        var bomb = Put(engine, state, 0, "火山弹", Zone.Board, 0);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, bomb);

        Assert.Empty(state.Players[0].Hand);
        Assert.Single(state.Players[0].Deck);
    }

    // =================== 火山利刃 ===================

    [Fact]
    public void VolcanoBlade_CannotAttack()
    {
        var (engine, state) = Board();
        var blade = Put(engine, state, 0, "火山利刃", Zone.Board, 0);
        int enemyHero = state.Players[1].HeroEntityId;

        Assert.True(engine.HasKeyword(state, blade, KeywordFlags.CannotAttack));
        var error = engine.Validate(state, new AttackCmd(0, blade.Id, enemyHero));
        Assert.NotNull(error);
        Assert.Contains("无法攻击", error!, StringComparison.Ordinal);

        // 合法命令里也不该出现它的攻击指令
        Assert.DoesNotContain(engine.GetLegalCommands(state, 0), c => c is AttackCmd a && a.AttackerId == blade.Id);
    }

    [Fact]
    public void VolcanoBlade_DealsItsAttackToRandomEnemyAtTurnStart()
    {
        var (engine, state) = Board();
        var blade = Put(engine, state, 0, "火山利刃", Zone.Board, 0);
        var hero = state.GetEntity(state.Players[1].HeroEntityId);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        Put(engine, state, 1, "巨斧袭击者", Zone.Deck);

        // 跳过对手回合，回到我方的下一个回合开始
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));

        Assert.Equal(5, hero.Damage);
        Assert.Equal(5, engine.GetAttack(state, blade));
    }

    [Fact]
    public void VolcanoBlade_TurnStartDamageFollowsCurrentAttack()
    {
        var (engine, state) = Board();
        var blade = Put(engine, state, 0, "火山利刃", Zone.Board, 0);
        blade.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, SourceCardId = "TEST", AtkDelta = 3 });
        var hero = state.GetEntity(state.Players[1].HeroEntityId);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        Put(engine, state, 1, "巨斧袭击者", Zone.Deck);

        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));

        Assert.Equal(8, hero.Damage); // 5 + 3 攻击
    }

    // =================== 死灵女仆 娜娜 ===================

    [Fact]
    public void Nana_DiscoversHighCostGraveyardMinion_ShufflesItIntoDeckThenDraws()
    {
        var (engine, state) = Board();
        var nana = Put(engine, state, 0, "死灵女仆 娜娜", Zone.Board, 0);
        var dragon = Put(engine, state, 0, "真红眼黑龙", Zone.Graveyard);        // 7 费，合格
        Put(engine, state, 0, "巨斧袭击者", Zone.Graveyard);                     // 3 费，不合格
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, nana);

        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Contains(state.PendingChoice.OptionCardIds, id => id == CardId("真红眼黑龙"));
        Assert.DoesNotContain(state.PendingChoice.OptionCardIds, id => id == CardId("巨斧袭击者"));

        engine.Apply(state, new ChooseCmd(0, 0));

        // 洗回牌库后再抽一张：抽到的可能是它自己，所以只断言「离开了墓地、在牌库或手牌」
        Assert.True(dragon.Zone is Zone.Deck or Zone.Hand, $"实际区域：{dragon.Zone}");
        Assert.DoesNotContain(state.Players[0].Graveyard, id => id == dragon.Id);
        Assert.Single(state.Players[0].Hand);
        Assert.Equal(2, state.Players[0].Deck.Count + state.Players[0].Hand.Count);
    }

    [Fact]
    public void Nana_DoesNothingWhenGraveyardHasNoSevenCostMinion()
    {
        var (engine, state) = Board();
        var nana = Put(engine, state, 0, "死灵女仆 娜娜", Zone.Board, 0);
        Put(engine, state, 0, "巨斧袭击者", Zone.Graveyard);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Kill(engine, state, nana);

        Assert.Null(state.PendingChoice);
        Assert.Empty(state.Players[0].Hand);
    }

    // =================== 真红眼飞龙 ===================

    [Fact]
    public void RedEyesWyvern_DeathrattleSummonsRedEyesBlackDragonFromGraveyard()
    {
        var (engine, state) = Board();
        var wyvern = Put(engine, state, 0, "真红眼飞龙", Zone.Board, 0);
        var dragon = Put(engine, state, 0, "真红眼黑龙", Zone.Graveyard);

        Kill(engine, state, wyvern);

        Assert.Equal(Zone.Board, dragon.Zone);
        Assert.Contains(state.Players[0].MinionSlots, id => id == dragon.Id);
        Assert.DoesNotContain(state.Players[0].Graveyard, id => id == dragon.Id);
    }

    [Fact]
    public void RedEyesWyvern_DoesNothingWhenNoDragonInGraveyard()
    {
        var (engine, state) = Board();
        var wyvern = Put(engine, state, 0, "真红眼飞龙", Zone.Board, 0);

        Kill(engine, state, wyvern);

        Assert.All(state.Players[0].MinionSlots, id => Assert.Equal(0, id));
    }
}
