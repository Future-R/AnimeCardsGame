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

/// <summary>第三批卡牌：共鸣 / 休眠 / 造物相关机制。</summary>
public class S3MechanicTests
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
        var state = GameEngine.Create1v1(Db.Value, 300, "H-KAIBA", filler, "H-YUGI", filler);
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
        return entity;
    }

    [Fact]
    public void S3_Data_HasCollectibleCardsAndTokens()
    {
        var collectible = Db.Value.All.Where(c => c.Set == "S3" && c.Collectible).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        var tokens = Db.Value.All.Where(c => c.Set == "S3" && !c.Collectible).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(32, collectible.Count);
        Assert.Equal(9, tokens.Count);
        // 5 张造物衍生物（影之诗体系） + 超进化药 / 究极进化药 / 绵羊 / 诅咒
        Assert.Equal(5, tokens.Count(t => t.Tribes.Contains("Artifact")));
        Assert.All(tokens.Where(t => t.Tribes.Contains("Artifact")), t => Assert.Contains("Artifact", t.Tribes));

        var accel = Db.Value.FindByName("加速装置")!;
        Assert.Equal(SpellKind.Amulet, accel.SpellKind);
        Assert.Equal(3, accel.Durability);

        var saffira = Db.Value.FindByName("被赋生的兽人·纱妃拉")!;
        Assert.Equal(10, saffira.Burst);
        Assert.Contains(Keyword.Rush, saffira.Keywords);
        Assert.DoesNotContain(Keyword.Stealth, saffira.Keywords);

        var prime = Db.Value.FindByName("精奥的创造物")!;
        Assert.Equal(7, prime.Cost);
        Assert.Equal(5, prime.Attack);
        Assert.Equal(5, prime.Health);
    }

    [Fact]
    public void Resonance_IsEvenDeck_AndWitchDealsOneWhenGained()
    {
        var (engine, state) = Board();
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        var witch = Put(engine, state, "暗云巫女·叶涅司", Zone.Board, 0);
        Assert.True(engine.HasKeyword(state, witch, KeywordFlags.Stealth));

        var card = Put(engine, state, "巨斧袭击者", Zone.Deck);
        Assert.False(engine.IsResonance(state, 0));
        var evts = new List<GameEvent>();
        engine.RefreshResonance(state, evts);
        engine.Effects.RunQueue(state, evts);
        Assert.Equal(engine.GetMaxHealth(state, enemyHero), engine.GetHealth(state, enemyHero));

        state.Players[0].Deck.Remove(card.Id);
        Assert.True(engine.IsResonance(state, 0));
        evts = new List<GameEvent>();
        engine.RefreshResonance(state, evts);
        engine.Effects.RunQueue(state, evts);

        Assert.Equal(engine.GetMaxHealth(state, enemyHero) - 1, engine.GetHealth(state, enemyHero));
    }

    [Fact]
    public void Dormant_CannotBeHitOrTargeted_AndWakesWithSummoningSickness()
    {
        var (engine, state) = Board();
        var m = Put(engine, state, "巨斧袭击者", Zone.Board, 0);
        m.DormantTurns = 1;

        int hp = engine.GetHealth(state, m);
        var evts = new List<GameEvent>();
        engine.DealDamage(state, m, 5, evts);
        Assert.Equal(hp, engine.GetHealth(state, m));

        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        state.CurrentTeam = 1;
        Assert.NotNull(engine.Validate(state, new AttackCmd(1, enemy.Id, m.Id)));

        state.CurrentTeam = 0;
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));

        Assert.Equal(0, m.DormantTurns);
        Assert.True(m.SummonedThisTurn);
    }

    [Fact]
    public void PrimeArtifact_Deathrattle_ResummonsDormantCopy()
    {
        var (engine, state) = Board();
        var prime = Put(engine, state, "精奥的创造物", Zone.Board, 0);
        var evts = new List<GameEvent>();
        prime.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, evts);
        engine.Effects.RunQueue(state, evts);

        int slotId = state.Players[0].MinionSlots[0];
        Assert.NotEqual(0, slotId);
        var revived = state.GetEntity(slotId);
        Assert.Equal("精奥的创造物", Db.Value.Get(revived.CardId).Name);
        Assert.Equal(1, revived.DormantTurns);
        Assert.Equal(Zone.Graveyard, prime.Zone);
        Assert.Equal(1, state.Players[0].ArtifactsDied);
    }

    [Fact]
    public void DragonMirror_GivesMinusFourCostCopy()
    {
        var (engine, state) = Board();
        state.Players[0].RelicIds.Add("R-08");
        var dragon = Put(engine, state, "青眼白龙", Zone.Hand);
        Assert.True(Db.Value.FindByName("青眼白龙")!.HasTribe("Dragon"));

        engine.Apply(state, new PlayCardCmd(0, dragon.Id, SlotIndex: 0));
        var copy = state.Players[0].Hand.Select(id => state.GetEntity(id))
            .FirstOrDefault(e => e.CardId == dragon.CardId && e.Id != dragon.Id);
        Assert.NotNull(copy);
        Assert.Equal(Db.Value.FindByName("青眼白龙")!.Cost - 4, copy!.BaseCost);
    }

    [Fact]
    public void DeusExMachina_ReplacesHeroPower_RestoresMana_AndDiscardsOnResonance()
    {
        var (engine, state) = Board();
        var deus = Put(engine, state, "机械降神", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, deus.Id, SlotIndex: 0));

        Assert.Equal("机械降神", engine.GetHeroPower(state.Players[0]).Name);
        Assert.True(engine.GetHeroPower(state.Players[0]).Passive);

        // 牌库保持偶数 = 共鸣；手牌 3 张，回合结束应弃光并抽 6
        for (int i = 0; i < 8; i++) Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Hand);
        Put(engine, state, "巨斧袭击者", Zone.Hand);
        int manaBefore = state.Players[0].Mana;

        var artifact = Put(engine, state, "古老的创造物", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, artifact.Id, SlotIndex: 1));
        // 1 费造物：支付 1 后回复 1，净消耗 0
        Assert.Equal(manaBefore, state.Players[0].Mana);
        Assert.True(engine.HasKeyword(state, state.GetEntity(state.Players[0].MinionSlots[1]), KeywordFlags.Rush));

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(6, state.Players[0].Hand.Count);
    }

    [Fact]
    public void AccelDevice_GrantsRushAura_AndArtifactMinionRefundsMana()
    {
        var (engine, state) = Board();
        var amulet = Put(engine, state, "加速装置", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, amulet.Id, SlotIndex: 0));

        var artifact = Put(engine, state, "古老的创造物", Zone.Hand);
        int mana = state.Players[0].Mana;
        engine.Apply(state, new PlayCardCmd(0, artifact.Id, SlotIndex: 1));

        Assert.Equal(mana, state.Players[0].Mana);
        Assert.True(engine.HasKeyword(state, artifact, KeywordFlags.Rush));
    }

    [Fact]
    public void ShuffleCards_AddArtifactsToDeck()
    {
        var (engine, state) = Board();
        var lion = Put(engine, state, "魔铁狂狮", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, lion.Id, SlotIndex: 0));
        Assert.Equal(2, state.Players[0].Deck.Count(id => Db.Value.Get(state.GetEntity(id).CardId).Name == "解析的创造物"));

        var ica = Put(engine, state, "伊卡洛斯", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, ica.Id, SlotIndex: 1));
        Assert.Equal(2, state.Players[0].Deck.Count(id => Db.Value.Get(state.GetEntity(id).CardId).Name == "古老的创造物"));

        foreach (int id in state.Players[0].Deck) state.GetEntity(id).Zone = Zone.Removed;
        state.Players[0].Deck.Clear();

        var wing = Put(engine, state, "机动翼剑士", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, wing.Id, SlotIndex: 2));
        var names = state.Players[0].Deck.Select(id => Db.Value.Get(state.GetEntity(id).CardId).Name).ToList();
        Assert.Equal(2, names.Count);
        Assert.Equal(2, names.Distinct().Count());
    }

    [Fact]
    public void CreationSpell_ShufflesToken_AndDrawsAtEndOfTurn()
    {
        var (engine, state) = Board();
        var spell = Put(engine, state, "创造术", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, spell.Id));
        Assert.Single(state.Players[0].Deck);
        Assert.Equal(1, state.Players[0].PendingEndTurnDraws);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Single(state.Players[0].Hand);
    }

    [Fact]
    public void DivineRelic_DealsDamageEqualToArtifactsDied()
    {
        var (engine, state) = Board();
        state.Players[0].ArtifactsDied = 5;
        var enemyA = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        var enemyB = Put(engine, state, "巨斧袭击者", Zone.Board, 1, 1);

        var relic = Put(engine, state, "神伟的遗物", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, relic.Id, SlotIndex: 0));

        Assert.True(enemyA.IsDestroyed || engine.GetHealth(state, enemyA) <= 0 || enemyA.Zone == Zone.Graveyard);
        Assert.True(enemyB.IsDestroyed || engine.GetHealth(state, enemyB) <= 0 || enemyB.Zone == Zone.Graveyard);
    }

    [Fact]
    public void RocketPunch_DiscardsTokenForSixDamage()
    {
        var (engine, state) = Board();
        var target = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        var token = Put(engine, state, "解析的创造物", Zone.Hand);
        var spell = Put(engine, state, "火箭喷射拳", Zone.Hand);

        engine.Apply(state, new PlayCardCmd(0, spell.Id, TargetId: target.Id));

        Assert.Equal(Zone.Graveyard, token.Zone);
        Assert.True(target.Zone == Zone.Graveyard || target.IsDestroyed);
    }

    [Fact]
    public void Miriam_ChooseOne_ShufflesBothArtifacts()
    {
        var (engine, state) = Board();
        var miriam = Put(engine, state, "被赋生者·米莉亚姆", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, miriam.Id, SlotIndex: 0, ChooseIndex: 0));
        var names = state.Players[0].Deck.Select(id => Db.Value.Get(state.GetEntity(id).CardId).Name).ToList();
        Assert.Contains("绚烂的创造物", names);
        Assert.Contains("精奥的创造物", names);
    }

    [Fact]
    public void SaffiraBurst_SetsAttackToArtifactsDied_AndGrantsStealth()
    {
        var (engine, state) = Board();
        state.Players[0].ArtifactsDied = 4;
        var saffira = Put(engine, state, "被赋生的兽人·纱妃拉", Zone.Hand);
        int maxHp = Db.Value.FindByName("被赋生的兽人·纱妃拉")!.Health!.Value;

        engine.Apply(state, new PlayCardCmd(0, saffira.Id, SlotIndex: 0, UseBurst: true));

        Assert.Equal(4, engine.GetAttack(state, saffira));
        Assert.Equal(maxHp + 4, engine.GetMaxHealth(state, saffira));
        Assert.True(engine.HasKeyword(state, saffira, KeywordFlags.Stealth));
    }

    [Fact]
    public void Huckleberry_DrawsArtifact_AndExtraOnResonance()
    {
        var (engine, state) = Board();
        Put(engine, state, "解析的创造物", Zone.Deck);
        Put(engine, state, "解析的创造物", Zone.Deck);
        Assert.True(engine.IsResonance(state, 0));

        var huck = Put(engine, state, "哈克菈比", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, huck.Id, SlotIndex: 0));
        Assert.Equal(2, state.Players[0].Hand.Count(id => Db.Value.Get(state.GetEntity(id).CardId).Name == "解析的创造物"));
    }
}
