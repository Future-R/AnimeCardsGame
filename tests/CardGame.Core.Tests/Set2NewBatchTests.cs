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

/// <summary>S2-041 ~ S2-074 新批次（时间魔术师 / 鹰身 / 小工具 / 铁堡垒等）。</summary>
public class Set2NewBatchTests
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

    private static (GameEngine Engine, GameState State) Board(ulong seed = 2024, string hero0 = "H-KAIBA")
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, hero0, filler, "H-YUGI", filler);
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

    /// <summary>让刚打出的陷阱可以立即发动（规则上陷阱在设置回合不能发动）。</summary>
    private static void ArmTraps(GameState state, int seat)
    {
        foreach (int id in state.Players[seat].SpellSlots)
            if (id != 0) state.GetEntity(id).PlacedTurnNumber = -1;
    }

    private static void Kill(GameEngine engine, GameState state, Entity target)
    {
        var events = new List<GameEvent>();
        target.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        engine.Effects.RunQueue(state, events);
    }

    [Fact]
    public void NewBatch_CardData_MatchesDesign()
    {
        Assert.Equal(2, Db.Value.FindByName("时间魔术师")!.Cost);
        Assert.Equal("S2-042", Db.Value.FindByName("千年龙")!.Id);
        var fusion = Db.Value.FindByName("千年龙")!;
        Assert.Equal(new[] { "时间魔术师", "宝贝龙" }, fusion.FusionMaterials);
        Assert.Equal(new[] { "时间魔术师", "黑魔术师" }, Db.Value.FindByName("黑衣大贤者")!.FusionMaterials);

        var diamond = Db.Value.FindByName("钻石龙")!;
        Assert.Equal(2, diamond.GetExpandedFusionSlots().Count);
        Assert.Equal("Rock", diamond.GetExpandedFusionSlots()[0].Tribe);
        Assert.Equal("Dragon", diamond.GetExpandedFusionSlots()[1].Tribe);

        var dragonWarrior = Db.Value.FindByName("龙战士")!;
        Assert.Contains(Keyword.Spellproof, dragonWarrior.Keywords);
        Assert.True(dragonWarrior.TrapProof);

        var marshal = Db.Value.FindByName("魔导电子巨人")!;
        Assert.Equal(1, marshal.CostPerEnemyMinion);

        Assert.Equal(1, Db.Value.FindByName("野猪士兵")!.Cost);
        Assert.Contains(Keyword.Rush, Db.Value.FindByName("野猪士兵")!.Keywords);
        Assert.Contains(Keyword.Stealth, Db.Value.FindByName("死亡潜行者")!.Keywords);
        Assert.Contains(Keyword.Deathtouch, Db.Value.FindByName("死亡潜行者")!.Keywords);
    }

    [Fact]
    public void TimeMagician_WinJoust_DestroysEnemyBoard()
    {
        var (engine, state) = Board();
        var myMinion = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 0);
        var enemyMinion = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        Put(engine, state, 0, "青眼白龙", Zone.Deck);   // 我的牌费用更高
        Put(engine, state, 1, "野猪士兵", Zone.Deck);

        Play(engine, state, "时间魔术师", slot: 1);

        Assert.Equal(Zone.Graveyard, enemyMinion.Zone);
        Assert.Equal(Zone.Board, myMinion.Zone);
    }

    [Fact]
    public void TimeMagician_LoseJoust_DestroysOwnBoard()
    {
        var (engine, state) = Board();
        var myMinion = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 0);
        var enemyMinion = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        Put(engine, state, 0, "野猪士兵", Zone.Deck);
        Put(engine, state, 1, "青眼白龙", Zone.Deck);

        Play(engine, state, "时间魔术师", slot: 1);

        Assert.Equal(Zone.Graveyard, myMinion.Zone);
        Assert.Equal(Zone.Board, enemyMinion.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    public void TimeMagician_WithAnEmptyDeck_DoesNotPauseForStrongLuck(int nonEmptySeat)
    {
        var (engine, state) = Board(hero0: "H-JOEY");
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);
        if (nonEmptySeat >= 0) Put(engine, state, nonEmptySeat, "青眼白龙", Zone.Deck);
        var magician = Put(engine, state, 0, "时间魔术师");
        var events = engine.Apply(state, new PlayCardCmd(0, magician.Id, SlotIndex: 0));

        Assert.Equal(Zone.Board, magician.Zone);
        Assert.Equal(Zone.Board, enemy.Zone);
        Assert.Null(state.PendingChoice);
        Assert.DoesNotContain(events, gameEvent => gameEvent is JoustRevealedEvt);
        Assert.Null(engine.Validate(state, new EndTurnCmd(0)));
    }

    [Fact]
    public void Marshmallow_PopsShieldThenRegainsItAfterDamage()
    {
        var (engine, state) = Board();
        var marshmallow = Put(engine, state, 0, "棉花糖", Zone.Board, 0);
        var events = new List<GameEvent>();

        engine.DealDamage(state, marshmallow, 1, events);
        Assert.False(engine.HasKeyword(state, marshmallow, KeywordFlags.DivineShield)); // 屏障被打掉

        engine.DealDamage(state, marshmallow, 1, events);
        engine.Effects.RunQueue(state, events);
        Assert.True(engine.HasKeyword(state, marshmallow, KeywordFlags.DivineShield)); // 受伤后重新获得
        Assert.Equal(2, engine.GetHealth(state, marshmallow));
    }

    [Fact]
    public void HarpieChanter_ChooseOne_HealsChosenCharacter()
    {
        var (engine, state) = Board();
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 5;

        var chanter = Put(engine, state, 0, "鹰身调香师");
        var command = new PlayCardCmd(0, chanter.Id, SlotIndex: 0, TargetId: hero.Id, ChooseIndex: 1);
        Assert.True(engine.NeedsManualTargetForCard(state, 0, chanter, chooseIndex: 1));
        Assert.NotNull(engine.Validate(state, command with { TargetId = 0 }));
        Assert.Contains(command, engine.GetLegalCommands(state, 0));
        engine.Apply(state, command);

        Assert.Equal(2, hero.Damage);
    }

    [Fact]
    public void HarpieChanter_ChooseOne_DrawsBeast()
    {
        var (engine, state) = Board();
        var beast = Put(engine, state, 0, "野猪士兵", Zone.Deck);
        var chanter = Put(engine, state, 0, "鹰身调香师");
        var command = new PlayCardCmd(0, chanter.Id, SlotIndex: 0);

        Assert.False(engine.NeedsManualTargetForCard(state, 0, chanter, chooseIndex: 0));
        Assert.NotNull(engine.Validate(state, command with { TargetId = state.Players[0].HeroEntityId }));
        Assert.Contains(command, engine.GetLegalCommands(state, 0));
        engine.Apply(state, command);

        Assert.Contains(beast.Id, state.Players[0].Hand);
    }

    [Fact]
    public void HarpieChanter_WithOverloadRelic_HealsBothHeroesWithoutManualTarget()
    {
        var (engine, state) = Board();
        state.Players[0].RelicIds.Add("R-05");
        var friendly = state.GetEntity(state.Players[0].HeroEntityId);
        var enemy = state.GetEntity(state.Players[1].HeroEntityId);
        friendly.Damage = enemy.Damage = 5;
        var chanter = Put(engine, state, 0, "鹰身调香师");
        var command = new PlayCardCmd(0, chanter.Id, SlotIndex: 0, ChooseIndex: 1);

        Assert.False(engine.NeedsManualTargetForCard(state, 0, chanter, chooseIndex: 1));
        Assert.Contains(command, engine.GetLegalCommands(state, 0));
        engine.Apply(state, command);

        Assert.Equal(2, friendly.Damage);
        Assert.Equal(2, enemy.Damage);
    }

    [Fact]
    public void Fusion_InheritedChooseOne_EnumeratesTargetsPerBranch()
    {
        var (engine, state) = Board();
        var rock = Put(engine, state, 0, "岩石巨兵", Zone.Board, 0);
        var dragon = Put(engine, state, 0, "青眼白龙", Zone.Board, 1);
        rock.InheritedCardIds.Add(Db.Value.FindByName("青眼的贤士")!.Id);
        dragon.InheritedCardIds.Add(Db.Value.FindByName("鹰身调香师")!.Id);
        var fusion = Put(engine, state, 0, "钻石龙", Zone.ExtraDeck);
        state.Players[0].ExtraDeck.Add(fusion.Id);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 5;

        var legal = engine.GetLegalCommands(state, 0).OfType<FusionSummonCmd>()
            .Where(command => command.EntityId == fusion.Id && command.SlotIndex == 0).ToList();

        Assert.Contains(legal, command => command.ChooseIndex == 0 && command.TargetId == 0);
        Assert.DoesNotContain(legal, command => command.ChooseIndex == 0 && command.TargetId != 0);
        Assert.DoesNotContain(legal, command => command.ChooseIndex == 1
            && (command.TargetId == 0 || command.MaterialIds.Contains(command.TargetId)));
        var heal = Assert.Single(legal, command => command.ChooseIndex == 1 && command.TargetId == hero.Id);
        engine.Apply(state, heal);

        Assert.Equal(2, hero.Damage);
    }

    [Fact]
    public void HarpieHarpist_ReturnsChosenHarpyAndOppositeColumn()
    {
        var (engine, state) = Board();
        var harpy = Put(engine, state, 0, "鹰身女郎", Zone.Board, 0);
        var enemyColumn = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 1);
        var enemyOther = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 0);

        Play(engine, state, "鹰身竖琴师", slot: 1, target: harpy.Id);

        Assert.Equal(Zone.Hand, harpy.Zone);
        Assert.Equal(Zone.Hand, enemyColumn.Zone);   // 同列（槽位 1）对面被弹回
        Assert.Equal(Zone.Board, enemyOther.Zone);   // 其他列不受影响
    }

    [Fact]
    public void ElegantHarpie_TriggersWhenHarpyLeavesBoard()
    {
        var (engine, state) = Board();
        Play(engine, state, "华丽的鹰身女妖", slot: 0); // 陷阱进入法术区
        ArmTraps(state, 0);
        var harpy = Put(engine, state, 0, "鹰身女郎", Zone.Board, 0);
        var fromDeck = Put(engine, state, 0, "鹰身女郎", Zone.Deck);
        var fromHand = Put(engine, state, 0, "鹰身女郎", Zone.Hand);

        Kill(engine, state, harpy);

        Assert.Contains(fromDeck.Id, state.Players[0].MinionSlots);
        Assert.Contains(fromHand.Id, state.Players[0].MinionSlots);
    }

    [Fact]
    public void DragonWarrior_TrapProof_DoesNotTriggerTraps()
    {
        var (engine, state) = Board();
        var trap = Put(engine, state, 1, "魔法筒", Zone.SpellZone, 0);
        var dragonWarrior = Put(engine, state, 0, "龙战士", Zone.Board, 0);
        var enemy = Put(engine, state, 1, "巨斧袭击者", Zone.Board, 1);
        var events = new List<GameEvent>();

        engine.ResolveAttack(state, dragonWarrior, enemy.Id, events, consumeAttack: false);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.SpellZone, trap.Zone); // 陷阱未被触发
    }

    [Fact]
    public void MightyPterosaur_HealsToFullAfterKill()
    {
        var (engine, state) = Board();
        var ptero = Put(engine, state, 0, "强袭翼龙", Zone.Board, 0);
        var prey = Put(engine, state, 1, "野猪士兵", Zone.Board, 1);
        var events = new List<GameEvent>();

        engine.ResolveAttack(state, ptero, prey.Id, events, consumeAttack: false);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Graveyard, prey.Zone);
        Assert.Equal(0, ptero.Damage); // 反击伤害被治愈
    }

    [Fact]
    public void VengefulSwordstalker_BuffsWhenFriendlyMinionDies()
    {
        var (engine, state) = Board();
        var stalker = Put(engine, state, 0, "复仇的潜行剑士", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);

        Kill(engine, state, ally);

        Assert.Equal(4, engine.GetAttack(state, stalker));
        Assert.Equal(3, engine.GetMaxHealth(state, stalker));
    }

    [Fact]
    public void MagicianProtection_ReducesHeroDamage()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "魔术师防护", Zone.SpellZone, 0);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        var events = new List<GameEvent>();

        engine.DealDamage(state, hero, 5, events);

        Assert.Equal(1, hero.Damage); // 5 - 4
    }

    [Fact]
    public void MagicianProtection_ImmuneWhileControllingSpellcaster()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "魔术师防护", Zone.SpellZone, 0);
        Put(engine, state, 0, "水魔道士", Zone.Board, 0);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        var events = new List<GameEvent>();

        engine.DealDamage(state, hero, 5, events);

        Assert.Equal(0, hero.Damage);
    }

    [Fact]
    public void FortressTrap_SacrificesMechsIntoSingleToken()
    {
        var (engine, state) = Board();
        Play(engine, state, "机动要塞铁堡垒", slot: 0);
        ArmTraps(state, 0);
        var mech = Put(engine, state, 0, "红色小工具", Zone.Board, 1);

        Play(engine, state, "绿色小工具", slot: 2);

        var token = state.Players[0].MinionSlots
            .Where(id => id != 0)
            .Select(id => state.GetEntity(id))
            .FirstOrDefault(e => e.CardId == "S2-T01");
        Assert.NotNull(token);
        Assert.Equal(Zone.Graveyard, mech.Zone);
        Assert.True(engine.HasKeyword(state, token!, KeywordFlags.Rush));
        Assert.True(engine.HasKeyword(state, token!, KeywordFlags.Taunt));
    }

    [Fact]
    public void GuardianGiant_CostsLessPerEnemyMinion()
    {
        var (engine, state) = Board();
        for (int i = 0; i < 3; i++) Put(engine, state, 1, "巨斧袭击者", Zone.Board, i);
        var giant = Put(engine, state, 0, "魔导电子巨人", Zone.Hand);
        Assert.Equal(3, engine.GetCost(state, giant));
    }

    [Fact]
    public void Gilford_DamagesAllOtherCharactersButNotSelf()
    {
        var (engine, state) = Board();
        var ownHero = state.GetEntity(state.Players[0].HeroEntityId);
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        var ownMinion = Put(engine, state, 0, "青眼白龙", Zone.Board, 1);
        var enemyMinion = Put(engine, state, 1, "青眼白龙", Zone.Board, 0);

        Play(engine, state, "闪电战士吉尔福德", slot: 0);
        var gilford = state.GetEntity(state.Players[0].MinionSlots[0]);

        Assert.Equal(7, ownHero.Damage);
        Assert.Equal(7, enemyHero.Damage);
        Assert.Equal(7, ownMinion.Damage);
        Assert.Equal(7, enemyMinion.Damage);
        // 自身不受伤害
        Assert.Equal(0, gilford.Damage);
        Assert.Equal(Zone.Board, gilford.Zone);
    }

    [Fact]
    public void CostReduction_DiscardsThenReducesHandMinions()
    {
        var (engine, state) = Board();
        for (int i = 0; i < 4; i++) Put(engine, state, 0, "巨斧袭击者", Zone.Hand);

        Play(engine, state, "代价降低");

        var hand = state.Players[0].Hand.Select(id => state.GetEntity(id)).ToList();
        Assert.Equal(3, hand.Count); // 4 张随从 - 弃 1
        Assert.All(state.Players[0].Hand, id =>
        {
            var ent = state.GetEntity(id);
            if (engine.GetCardDef(ent.CardId).Type == CardType.Minion)
                Assert.Equal(1, engine.GetCost(state, ent));
        });
    }

    [Fact]
    public void Paracide_ShufflesThreeCopiesIntoEnemyDeck()
    {
        var (engine, state) = Board();
        var paracide = Put(engine, state, 0, "寄生虫帕拉赛德", Zone.Board, 0);

        Kill(engine, state, paracide);

        Assert.Equal(3, state.Players[1].Deck.Count(id => state.GetEntity(id).CardId == paracide.CardId));
    }

    [Fact]
    public void Gadgets_DrawNextGadget()
    {
        var (engine, state) = Board();
        var yellow = Put(engine, state, 0, "黄色小工具", Zone.Deck);

        Play(engine, state, "红色小工具", slot: 0);

        Assert.Contains(yellow.Id, state.Players[0].Hand);
    }

    [Fact]
    public void SilverGadget_ReducesMechCostInHand_GoldGadget_BuffsMechsInHand()
    {
        var (engine, state) = Board();
        var mechInHand = Put(engine, state, 0, "金色小工具", Zone.Hand);

        var plainMech = Put(engine, state, 0, "加农炮兵", Zone.Hand); // 2 费机械，非「小工具」

        Play(engine, state, "银色小工具", slot: 0);
        Assert.Equal(1, engine.GetCost(state, mechInHand));   // 3 - 1 - 1
        Assert.Equal(1, engine.GetCost(state, plainMech));    // 2 - 1

        var (engine2, state2) = Board(seed: 99);
        var mech = Put(engine2, state2, 0, "红色小工具", Zone.Hand);
        Play(engine2, state2, "金色小工具", slot: 0);
        Assert.Equal(5, engine2.GetAttack(state2, mech));
        Assert.Equal(6, engine2.GetMaxHealth(state2, mech));
    }

    [Fact]
    public void DarkSage_DiscoversTwoSpells()
    {
        var (engine, state) = Board();
        var sage = Put(engine, state, 0, "黑衣大贤者", Zone.Board, 0);
        var events = new List<GameEvent>();

        engine.Effects.EnqueueEffectsForTrigger(state, engine.GetEffects(state, sage), Trigger.Battlecry, 0, sage.Id, sage.CardId);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind); // 第二次发现
        engine.Apply(state, new ChooseCmd(0, 0));

        var spells = state.Players[0].Hand.Select(id => state.GetEntity(id))
            .Count(e => engine.GetCardDef(e.CardId).Type == CardType.Spell);
        Assert.Equal(2, spells);
    }

    [Fact]
    public void PantherWarrior_EndTurn_AttacksRandomAlly()
    {
        var (engine, state) = Board();
        var cat = Put(engine, state, 0, "漆黑的豹战士", Zone.Board, 0);
        var ally = Put(engine, state, 0, "巨斧袭击者", Zone.Board, 1);
        var events = new List<GameEvent>();

        engine.Effects.EnqueueEffectsForTrigger(state, engine.GetEffects(state, cat), Trigger.TurnEndSelf, 0, cat.Id, cat.CardId);
        engine.Effects.RunQueue(state, events);

        Assert.True(ally.Damage > 0 || ally.Zone == Zone.Graveyard);
    }

    [Fact]
    public void SoulDragon_EndTurn_DiscardsAndGrows()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 0, "灵魂龙", Zone.Board, 0);
        Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
        var events = new List<GameEvent>();

        engine.Effects.EnqueueEffectsForTrigger(state, engine.GetEffects(state, dragon), Trigger.TurnEndSelf, 0, dragon.Id, dragon.CardId);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(1, engine.GetAttack(state, dragon));
        Assert.Equal(3, engine.GetMaxHealth(state, dragon));
        Assert.Empty(state.Players[0].Hand);
    }
}
