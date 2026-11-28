using System.Text.Json;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class NewMechanicTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
            .Where(p => !p.EndsWith(".effects.json")).OrderBy(p => p, StringComparer.Ordinal).Select(File.ReadAllText),
            File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) NewGame()
    {
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 77, "H-KAIBA", filler, "H-YUGI", filler);
        var engine = new GameEngine(Db.Value);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        state.Players[0].Mana = 10;
        return (engine, state);
    }

    private static Entity Board(GameEngine engine, GameState state, int seat, string name, int slot)
    {
        var entity = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, Zone.Board);
        state.Players[seat].MinionSlots[slot] = entity.Id;
        entity.SlotIndex = slot;
        entity.PlayOrder = state.NextPlayOrder++;
        return entity;
    }

    [Fact]
    public void Deathtouch_OnlyKillsAfterUnpreventedMinionDamage()
    {
        var (engine, state) = NewGame();
        var source = Board(engine, state, 0, "深渊士兵", 0);
        var target = Board(engine, state, 1, "蓝宝石龙", 0);
        var events = new List<GameEvent>();
        target.Keywords |= KeywordFlags.DivineShield;
        engine.DealDamage(state, target, 1, events, source);
        Assert.False(target.IsDestroyed);
        Assert.Equal(5, engine.GetHealth(state, target));
        target.Keywords |= KeywordFlags.Immune;
        engine.DealDamage(state, target, 1, events, source);
        Assert.False(target.IsDestroyed);
        target.Keywords &= ~KeywordFlags.Immune;
        engine.DealDamage(state, target, 0, events, source);
        Assert.False(target.IsDestroyed);
        engine.DealDamage(state, target, 1, events, source);
        engine.ProcessDeathsAndWin(state, events);
        Assert.Equal(Zone.Graveyard, target.Zone);
        var hero = state.GetEntity(state.Players[1].HeroEntityId);
        engine.DealDamage(state, hero, 1, events, source);
        Assert.False(hero.IsDestroyed);
        Assert.Equal(29, engine.GetHealth(state, hero));
    }

    [Fact]
    public void Stealth_BlocksEnemyAttacksAndTargetedSpellsButEndsOnAttack()
    {
        var (engine, state) = NewGame();
        var source = Board(engine, state, 0, "深渊士兵", 0);
        var target = Board(engine, state, 1, "深渊士兵", 0);
        source.Keywords |= KeywordFlags.Taunt;
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, source.Id, target.Id)));
        var spell = engine.CreateCardEntity(state, Db.Value.FindByName("火星")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(spell.Id);
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, spell.Id, TargetId: target.Id)));
        engine.Apply(state, new AttackCmd(0, source.Id, state.Players[1].HeroEntityId));
        Assert.False(engine.HasKeyword(state, source, KeywordFlags.Stealth));
    }

    [Fact]
    public void Lifesteal_HealsCombatDamageIncludingCounterattackButNotShieldedDamage()
    {
        var (engine, state) = NewGame();
        var source = Board(engine, state, 0, "逆转的女神", 0);
        var target = Board(engine, state, 1, "蓝宝石龙", 0);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 12;
        target.Keywords |= KeywordFlags.DivineShield;
        var events = new List<GameEvent>();
        engine.DealDamage(state, target, 5, events, source);
        Assert.Equal(12, hero.Damage);
        engine.Apply(state, new AttackCmd(0, source.Id, target.Id));
        Assert.Equal(7, hero.Damage);
        Assert.Equal(Zone.Graveyard, source.Zone);

        var defender = Board(engine, state, 1, "逆转的女神", 1);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        enemyHero.Damage = 10;
        var attacker = Board(engine, state, 0, "蓝宝石龙", 1);
        engine.Apply(state, new AttackCmd(0, attacker.Id, defender.Id));
        Assert.Equal(5, enemyHero.Damage);
    }

    [Fact]
    public void ElementalChain_TracksPreviousOwnTurnAndResetsAfterAnEmptyTurn()
    {
        var (engine, state) = NewGame();
        Entity Play(string name, int slot)
        {
            state.Players[0].Mana = 10;
            var card = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, 0, Zone.Hand);
            state.Players[0].Hand.Add(card.Id);
            engine.Apply(state, new PlayCardCmd(0, card.Id, slot));
            return card;
        }
        var first = Play("雷电娘娘", 0);
        Assert.Equal(5, engine.GetAttack(state, first));
        Assert.Equal(1, state.Players[0].OverloadNext);
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(1, state.Players[0].OverloadLocked);
        var chained = Play("雷电娘娘", 1);
        Assert.Equal(7, engine.GetAttack(state, chained));
        Assert.Equal(7, engine.GetHealth(state, chained));
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        var afterGap = Play("雷电娘娘", 2);
        Assert.Equal(5, engine.GetAttack(state, afterGap));
    }

    [Fact]
    public void SwordsOfLight_FreezesAtOwnTurnEndAndDoesNotFreezeOnDurabilityLoss()
    {
        var (engine, state) = NewGame();
        var sword = engine.CreateCardEntity(state, Db.Value.FindByName("光之护封剑")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(sword.Id);
        var first = Board(engine, state, 1, "蓝宝石龙", 0);
        engine.Apply(state, new PlayCardCmd(0, sword.Id, SlotIndex: 0));
        Assert.False(first.IsFrozen);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.True(first.IsFrozen);
        Assert.Equal(3, sword.Durability);
        var second = Board(engine, state, 1, "蓝宝石龙", 1);
        engine.Apply(state, new EndTurnCmd(1));
        Assert.False(second.IsFrozen);
        Assert.Equal(2, sword.Durability);
    }

    [Fact]
    public void NewState_CloneAndHashCoverMechanicState()
    {
        var (engine, state) = NewGame();
        var source = Board(engine, state, 0, "我方英雄", 0);
        source.InheritedCardIds.Add(Db.Value.FindByName("栗子球")!.Id);
        state.Players[0].PlayedElementalThisTurn = true;
        var fusion = engine.CreateCardEntity(state, Db.Value.FindByName("同胞英雄")!, 0, Zone.ExtraDeck);
        state.Players[0].ExtraDeck.Add(fusion.Id);
        var clone = state.Clone();
        Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(clone));
        clone.Players[0].PlayedElementalLastTurn = true;
        Assert.NotEqual(StateHasher.Hash(state), StateHasher.Hash(clone));
        clone = state.Clone();
        clone.GetEntity(source.Id).InheritedCardIds.Clear();
        Assert.Single(source.InheritedCardIds);
        Assert.NotEqual(StateHasher.Hash(state), StateHasher.Hash(clone));
        GameCommand command = new FusionSummonCmd(0, fusion.Id, new[] { source.Id }, 0);
        var roundtrip = JsonSerializer.Deserialize<GameCommand>(JsonSerializer.Serialize(command, CardDatabase.JsonOptions), CardDatabase.JsonOptions);
        Assert.Equal(((FusionSummonCmd)command).MaterialIds, Assert.IsType<FusionSummonCmd>(roundtrip).MaterialIds);
    }
}
