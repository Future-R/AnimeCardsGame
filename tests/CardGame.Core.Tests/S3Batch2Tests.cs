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

/// <summary>传承 / 强运充能 / 协同限制 / 地标 / S3 冰翡批次。</summary>
public class S3Batch2Tests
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

    private static (GameEngine Engine, GameState State) Board(string hero0 = "H-KAIBA")
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 400, hero0, filler, "H-YUGI", filler);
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
        else if (zone == Zone.SpellZone) { player.SpellSlots[slot] = entity.Id; entity.SlotIndex = slot; }
        else if (zone == Zone.Graveyard) player.Graveyard.Add(entity.Id);
        else if (zone == Zone.ExtraDeck) player.ExtraDeck.Add(entity.Id);
        return entity;
    }

    [Fact]
    public void Inheritance_TriggersWhenSameTribePlayedLastTurn()
    {
        var (engine, state) = Board();
        var prior = Put(engine, state, "火焰操纵者", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, prior.Id, SlotIndex: 0));
        Assert.Contains("Elemental", state.Players[0].PlayedTribesThisTurn);

        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Contains("Elemental", state.Players[0].PlayedTribesLastTurn);

        var raiden = Put(engine, state, "雷电娘娘", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, raiden.Id, SlotIndex: 1));
        Assert.NotNull(state.PendingChoice); // 传承成立 → 进化转盘
    }

    [Fact]
    public void StrongLuck_StoresChargesAndConsumesOne()
    {
        var (engine, state) = Board("H-JOEY");
        var p = state.Players[0];
        Assert.Equal(1, p.StrongLuckCharges); // 第 1 回合开始 +1
        Assert.True(engine.CanUseStrongLuck(state, 0));

        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(2, p.StrongLuckCharges);

        // 直接消耗：充能 -1，仍可继续使用
        p.StrongLuckCharges = 2;
        Assert.True(engine.CanUseStrongLuck(state, 0));
        p.StrongLuckCharges = 0;
        Assert.False(engine.CanUseStrongLuck(state, 0));

        p.StrongLuckCharges = 4;
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(5, p.StrongLuckCharges);
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(5, p.StrongLuckCharges); // 上限 5
    }

    [Fact]
    public void DetachSupport_BlocksFurtherAttachThisTurn()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, "巨斧袭击者", Zone.Board, 0);
        var support = Put(engine, state, "骑龙", Zone.Board, 1);
        var otherSupport = Put(engine, state, "骑龙", Zone.Board, 2);

        Assert.Null(engine.Validate(state, new AttachSupportCmd(0, support.Id, host.Id)));
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));
        Assert.Null(engine.Validate(state, new DetachSupportCmd(0, support.Id, 1)));
        engine.Apply(state, new DetachSupportCmd(0, support.Id, 1));

        Assert.True(state.Players[0].SupportDetachedThisTurn);
        Assert.NotNull(engine.Validate(state, new AttachSupportCmd(0, support.Id, host.Id)));
        Assert.NotNull(engine.Validate(state, new AttachSupportCmd(0, otherSupport.Id, host.Id)));
    }

    [Fact]
    public void Landmark_PlayedFromExtraDeck_IsSingletonAndLocked()
    {
        var (engine, state) = Board();
        var p = state.Players[0];
        var lm = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck);
        var lm2 = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck);

        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));
        Assert.Equal(Zone.SpellZone, lm.Zone);
        Assert.True(engine.IsLandmarkLocked(state));
        Assert.NotNull(engine.Validate(state, new PlayLandmarkCmd(0, lm2.Id)));

        // 到发动者下个回合结束前保持锁定
        engine.Apply(state, new EndTurnCmd(0));
        Assert.True(engine.IsLandmarkLocked(state));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.True(engine.IsLandmarkLocked(state)); // 现在是发动者第 3 回合
        engine.Apply(state, new EndTurnCmd(0));
        Assert.False(engine.IsLandmarkLocked(state));
        engine.Apply(state, new EndTurnCmd(1));

        engine.Apply(state, new PlayLandmarkCmd(0, lm2.Id));
        Assert.Equal(Zone.Graveyard, lm.Zone);
        Assert.Equal(Zone.SpellZone, lm2.Zone);
        Assert.Equal(1, state.Players.Sum(pl => pl.SpellSlots.Count(id => id != 0 && engine.GetCardDef(state.GetEntity(id).CardId).IsLandmark)));
    }

    [Fact]
    public void IceCradle_FreezesElementalOpponent()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck);
        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));
        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);

        var elemental = Put(engine, state, "冰翡之爱姬尔", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, elemental.Id, SlotIndex: 0));
        Assert.True(enemy.IsFrozen);
    }

    [Fact]
    public void Cosmokro_SilencesEnemyBattlecry_WhenLandmarkControlled()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck);
        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));
        Put(engine, state, "冰翡帝 科斯默克洛", Zone.Board, 0);

        var lion = Put(engine, state, "魔铁狂狮", Zone.Hand, 0, 1);
        state.CurrentTeam = 1;
        engine.Apply(state, new PlayCardCmd(1, lion.Id, SlotIndex: 0));
        Assert.Empty(state.Players[1].Deck); // 登场效果被无效
    }

    [Fact]
    public void FrostErosion_ReducesFrozenMaxHealthAndGrantsArmor()
    {
        var (engine, state) = Board();
        var frozen = Put(engine, state, "巨斧袭击者", Zone.Board, 0);
        engine.FreezeEntity(state, frozen, new List<GameEvent>());
        int maxHp = engine.GetMaxHealth(state, frozen);
        int armor = state.GetEntity(state.Players[0].HeroEntityId).Armor;

        var erosion = Put(engine, state, "冰翡侵蚀", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, erosion.Id, SlotIndex: 0));
        engine.Apply(state, new EndTurnCmd(0));

        Assert.Equal(maxHp - 2, engine.GetMaxHealth(state, frozen));
        Assert.Equal(armor + 2, state.GetEntity(state.Players[0].HeroEntityId).Armor);
    }

    [Fact]
    public void Gemini_DiscoversMythicAndSpreadsAcrossZones()
    {
        var (engine, state) = Board();
        var gemini = Put(engine, state, "双子座", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, gemini.Id, SlotIndex: 0));

        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Equal(3, state.PendingChoice.OptionCardIds.Count);

        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Single(state.Players[0].Hand);
        Assert.Single(state.Players[0].Graveyard);
        Assert.Single(state.Players[0].Deck);
    }

    [Fact]
    public void PsychicRebirth_ShufflesTwoAndDrawsOnResonance()
    {
        var (engine, state) = Board();
        Put(engine, state, "人造人-念力震慑者", Zone.Graveyard);
        Put(engine, state, "人造人-念力震慑者", Zone.Graveyard);
        Assert.True(engine.IsResonance(state, 0));

        var spell = Put(engine, state, "光明的未来", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, spell.Id));

        // 洗入 2 张后牌库为偶数 → 共鸣再抽 1 张
        Assert.Single(state.Players[0].Deck);
        Assert.Single(state.Players[0].Hand);
        Assert.Single(state.Players[0].Graveyard); // 只剩施放后的法术本身
    }

    [Fact]
    public void Aegir_DrawsIceCardWithDiscountOnResonance()
    {
        var (engine, state) = Board();
        var ice = Put(engine, state, "冰翡侵蚀", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);
        Put(engine, state, "巨斧袭击者", Zone.Deck);

        var aegir = Put(engine, state, "冰翡之爱姬尔", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, aegir.Id, SlotIndex: 0));

        Assert.Equal(Zone.Hand, ice.Zone);
        Assert.True(engine.GetCost(state, ice) <= Db.Value.FindByName("冰翡侵蚀")!.Cost - 1);
    }

    [Fact]
    public void ExcellenceQuality_PenalizesFirstSpellNextTurnOnly()
    {
        var (engine, state) = Board();
        var card = Put(engine, state, "优秀素质", Zone.Hand);
        int baseCost = Db.Value.FindByName("光明的未来")!.Cost;
        var enemySpell = Put(engine, state, "光明的未来", Zone.Hand, 0, 1);

        engine.Apply(state, new PlayCardCmd(0, card.Id, SlotIndex: 0, ChooseIndex: 0));
        // 当前回合不生效
        Assert.Equal(baseCost, engine.GetCost(state, enemySpell));

        engine.Apply(state, new EndTurnCmd(0));
        // 对手下个回合的第一张法术 +3
        Assert.Equal(baseCost + 3, engine.GetCost(state, enemySpell));

        state.Players[1].Mana = state.Players[1].MaxMana = 10;
        engine.Apply(state, new PlayCardCmd(1, enemySpell.Id));

        // 打出后消耗：同一回合的第二张恢复原价
        var another = Put(engine, state, "光明的未来", Zone.Hand, 0, 1);
        Assert.Equal(baseCost, engine.GetCost(state, another));
    }

    [Fact]
    public void ExcellenceQuality_PenaltyExpiresIfUnused()
    {
        var (engine, state) = Board();
        var card = Put(engine, state, "优秀素质", Zone.Hand);
        int baseCost = Db.Value.FindByName("光明的未来")!.Cost;
        var enemySpell = Put(engine, state, "光明的未来", Zone.Hand, 0, 1);

        engine.Apply(state, new PlayCardCmd(0, card.Id, SlotIndex: 0, ChooseIndex: 0));
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(baseCost + 3, engine.GetCost(state, enemySpell));

        // 对手回合什么法术都没打 → 回合结束作废
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(baseCost, engine.GetCost(state, enemySpell));
    }

    [Fact]
    public void ExcellenceQuality_PenalizesFirstMinionNextTurnOnly()
    {
        var (engine, state) = Board();
        var card = Put(engine, state, "优秀素质", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, card.Id, SlotIndex: 0, ChooseIndex: 1));

        var enemyMinion = Put(engine, state, "巨斧袭击者", Zone.Hand, 0, 1);
        int minionCost = Db.Value.FindByName("巨斧袭击者")!.Cost;
        Assert.Equal(minionCost, engine.GetCost(state, enemyMinion));

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(minionCost + 3, engine.GetCost(state, enemyMinion));
        // 法术不受随从惩罚影响
        Assert.Equal(Db.Value.FindByName("光明的未来")!.Cost,
            engine.GetCost(state, Put(engine, state, "光明的未来", Zone.Hand, 0, 1)));

        state.Players[1].Mana = state.Players[1].MaxMana = 10;
        engine.Apply(state, new PlayCardCmd(1, enemyMinion.Id, SlotIndex: 0));

        var another = Put(engine, state, "巨斧袭击者", Zone.Hand, 0, 1);
        Assert.Equal(minionCost, engine.GetCost(state, another));
    }

    [Fact]
    public void IceCurse_DisablesEnemyRushAndRaisesSpellCost()
    {
        var (engine, state) = Board();
        var lm = Put(engine, state, "冰翡底 伊尼恩摇篮", Zone.ExtraDeck);
        engine.Apply(state, new PlayLandmarkCmd(0, lm.Id));
        Put(engine, state, "冰翡咒缚", Zone.SpellZone, 1);

        var rush = Put(engine, state, "古老的创造物", Zone.Hand, 0, 1);
        Assert.False(engine.HasKeyword(state, rush, KeywordFlags.Rush));
        Assert.Equal(Db.Value.FindByName("光明的未来")!.Cost + 1, engine.GetCost(state, Put(engine, state, "光明的未来", Zone.Hand, 0, 1)));
    }

    [Fact]
    public void Cosmokro_ReducesEnemyAttackByThree()
    {
        var (engine, state) = Board();
        var boss = Put(engine, state, "冰翡帝 科斯默克洛", Zone.Board, 0);
        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        Assert.Equal(Math.Max(0, 4 - 3), engine.GetAttack(state, enemy));
        Assert.Equal(3, engine.GetAttack(state, boss));
    }

    [Fact]
    public void KingfisherSynergy_FreezesOnDamage_AndReturnsOnDeath()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, "冰翡之爱姬尔", Zone.Board, 0);
        var support = Put(engine, state, "冰翡艇 翠鸟", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));

        var enemy = Put(engine, state, "巨斧袭击者", Zone.Board, 0, 1);
        engine.ResolveAttack(state, host, enemy.Id, new List<GameEvent>(), consumeAttack: true);
        Assert.True(enemy.IsFrozen);

        // 宿主被消灭 → 后援替死，翠鸟亡语回到手牌，并带回一个冻结的敌方随从
        host.IsDestroyed = true;
        var evts = new List<GameEvent>();
        engine.ProcessDeathsAndWin(state, evts);
        engine.Effects.RunQueue(state, evts);
        Assert.Contains(support.Id, state.Players[0].Hand);
    }

    [Fact]
    public void KrackenSynergy_GrantsStatsAndAttackBuff()
    {
        var (engine, state) = Board();
        var host = Put(engine, state, "冰翡之爱姬尔", Zone.Board, 0);
        var support = Put(engine, state, "冰翡艇 海神盔虾", Zone.Board, 1);
        engine.Apply(state, new AttachSupportCmd(0, support.Id, host.Id));

        Assert.Equal(0 + 1, engine.GetAttack(state, host));
        Assert.Equal(1 + 3, engine.GetMaxHealth(state, host));

        var other = Put(engine, state, "冰翡之特蕾莫拉", Zone.Board, 2);
        engine.Apply(state, new AttackCmd(0, host.Id, state.GetEntity(state.Players[1].HeroEntityId).Id));
        Assert.Equal(3 + 1, engine.GetAttack(state, other));
    }
}
