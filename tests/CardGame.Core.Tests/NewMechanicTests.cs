using System.Text.Json;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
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
        // 逆转的女神自带屏障，反击伤害被屏障抵挡，因此仍留在场上且失去屏障
        Assert.Equal(Zone.Board, source.Zone);
        Assert.False(engine.HasKeyword(state, source, KeywordFlags.DivineShield));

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
        Assert.Null(state.PendingChoice);
        Assert.Equal(5, engine.GetAttack(state, first));
        Assert.Equal(1, state.Players[0].OverloadNext);
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(1, state.Players[0].OverloadLocked);
        var chained = Play("雷电娘娘", 1);
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        int rolled = state.PendingChoice.RolledOptionIndex;
        var evoEvts = engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Contains(evoEvts, e => e is MinionEvolvedEvt me && me.EntityId == chained.Id && me.OptionIndex == rolled);
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        var afterGap = Play("雷电娘娘", 2);
        Assert.Null(state.PendingChoice);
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

    [Fact]
    public void EnchantmentFlow_ForwardAndLateralMoves_PreserveBothBuffsAndDebuffs()
    {
        var (engine, state) = NewGame();
        state.Players[0].Deck.Clear();
        state.Players[0].Hand.Clear();

        // 牌库中的宝贝龙 (3/4)：同时挂载增益(+4/+3, 突袭)与减益(-2/-1, 费用+1) → 净属性 5/6、费用 4
        var dragon = engine.CreateCardEntity(state, Db.Value.FindByName("宝贝龙")!, 0, Zone.Deck);
        dragon.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 4, HpDelta = 3, GrantedKeywords = KeywordFlags.Rush });
        dragon.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = -2, HpDelta = -1, CostDelta = 1 });
        state.Players[0].Deck.Add(dragon.Id);

        // 1. 牌库 → 手牌（正向）：增益与减益均完整保留
        var events = new List<GameEvent>();
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Draw, Amount = 1 },
            OwnerSeat = 0,
        });
        engine.Effects.RunQueue(state, events);
        Assert.Equal(Zone.Hand, dragon.Zone);
        Assert.Equal(4, engine.GetCost(state, dragon));
        Assert.Equal(5, engine.GetAttack(state, dragon));
        Assert.Equal(6, engine.GetMaxHealth(state, dragon));
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Rush));

        // 2. 手牌 → 战场（正向）：增益与减益均完整保留
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, dragon.Id, SlotIndex: 0));
        Assert.Equal(Zone.Board, dragon.Zone);
        Assert.Equal(5, engine.GetAttack(state, dragon));
        Assert.Equal(6, engine.GetHealth(state, dragon));
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Rush));

        // 造成 2 点战斗伤害（剩 4 血），再由敌方施放心变（战场 → 战场，平级移动）：强化与伤势均完整保留
        dragon.Damage = 2;
        engine.Apply(state, new EndTurnCmd(0));
        state.Players[1].Mana = 10;
        var coh = engine.CreateCardEntity(state, Db.Value.FindByName("心变")!, 1, Zone.Hand);
        state.Players[1].Hand.Add(coh.Id);
        engine.Apply(state, new PlayCardCmd(1, coh.Id, TargetId: dragon.Id));
        Assert.Equal(1, dragon.OwnerSeat);
        Assert.Equal(5, engine.GetAttack(state, dragon));
        Assert.Equal(4, engine.GetHealth(state, dragon));
        Assert.Equal(6, engine.GetMaxHealth(state, dragon));

        // 3. 战场 → 墓地（正向）：阵亡进入墓地后，增益与减益仍完整保留（仅清除战斗伤势）
        dragon.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, events);
        Assert.Equal(Zone.Graveyard, dragon.Zone);
        Assert.Equal(0, dragon.Damage);
        Assert.Equal(5, engine.GetAttack(state, dragon));
        Assert.Equal(6, engine.GetMaxHealth(state, dragon));
        Assert.True(engine.HasKeyword(state, dragon, KeywordFlags.Rush));
    }

    [Fact]
    public void EnchantmentFlow_BackwardMoves_ClearEnchantmentsUnlessKeepEnchantmentsIsTrue()
    {
        var (engine, state) = NewGame();
        state.Players[0].Hand.Clear();
        state.Players[0].Deck.Clear();

        // 1. 手牌 → 牌库（可交易逆向移动）：清除费用与攻血强化
        GiveDeckCard("白骨");
        var tradeCard = engine.CreateCardEntity(state, Db.Value.FindByName("暗黑骑士盖亚")!, 0, Zone.Hand);
        tradeCard.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 2, HpDelta = 2, CostDelta = 2 });
        state.Players[0].Hand.Add(tradeCard.Id);
        Assert.Equal(6, engine.GetCost(state, tradeCard));
        Assert.Equal(6, engine.GetAttack(state, tradeCard));
        engine.Apply(state, new TradeCmd(0, tradeCard.Id));
        Assert.Equal(Zone.Deck, tradeCard.Zone);
        Assert.Empty(tradeCard.Enchantments);
        Assert.Equal(4, engine.GetCost(state, tradeCard));
        Assert.Equal(4, engine.GetAttack(state, tradeCard));

        // 2. 战场 → 手牌（默认不保留强化 vs KeepEnchantments = true 保留强化）
        var m1 = Board(engine, state, 0, "宝贝龙", 0);
        m1.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 3, HpDelta = 2 });
        m1.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = -1, HpDelta = -1 });
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.ReturnToHand, Target = new SelectorDef { Who = Who.Self } },
            OwnerSeat = 0, SourceEntityId = m1.Id, SourceCardId = m1.CardId,
        });
        engine.Effects.RunQueue(state, new List<GameEvent>());
        Assert.Equal(Zone.Hand, m1.Zone);
        Assert.Equal(3, engine.GetAttack(state, m1));
        Assert.Equal(4, engine.GetMaxHealth(state, m1));

        var m2 = Board(engine, state, 0, "宝贝龙", 1);
        m2.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 3, HpDelta = 2 });
        m2.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = -1, HpDelta = -1 });
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.ReturnToHand, KeepEnchantments = true, Target = new SelectorDef { Who = Who.Self } },
            OwnerSeat = 0, SourceEntityId = m2.Id, SourceCardId = m2.CardId,
        });
        engine.Effects.RunQueue(state, new List<GameEvent>());
        Assert.Equal(Zone.Hand, m2.Zone);
        Assert.Equal(5, engine.GetAttack(state, m2));
        Assert.Equal(5, engine.GetMaxHealth(state, m2));

        void GiveDeckCard(string cardName)
        {
            var c = engine.CreateCardEntity(state, Db.Value.FindByName(cardName)!, 0, Zone.Deck);
            state.Players[0].Deck.Add(c.Id);
        }
    }

    [Fact]
    public void EnchantmentFlow_CopiesInheritAllEnchantments()
    {
        var (engine, state) = NewGame();
        state.Players[0].Hand.Clear();
        state.Players[0].Deck.Clear();
        state.Players[0].Graveyard.Clear();
        state.Players[1].Graveyard.Clear();

        // 1. 墓地中的普通随从「白骨」(0-1-1) 带有 +3/+2 与 -1/-0（净 3/3 + 魔免），用「暗之量产工厂」复制 2 张到手牌
        var skull = engine.CreateCardEntity(state, Db.Value.FindByName("白骨")!, 0, Zone.Graveyard);
        skull.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 3, HpDelta = 2, GrantedKeywords = KeywordFlags.Spellproof });
        skull.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = -1, HpDelta = 0 });
        state.Players[0].Graveyard.Add(skull.Id);

        var factory = engine.CreateCardEntity(state, Db.Value.FindByName("暗之量产工厂")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(factory.Id);
        engine.Apply(state, new PlayCardCmd(0, factory.Id));
        engine.Apply(state, new ChooseCmd(0, 0));

        Assert.Equal(2, state.Players[0].Hand.Count);
        foreach (int copyId in state.Players[0].Hand)
        {
            var copy = state.GetEntity(copyId);
            Assert.NotEqual(skull.Id, copy.Id);
            Assert.Equal(3, engine.GetAttack(state, copy));
            Assert.Equal(3, engine.GetMaxHealth(state, copy));
            Assert.True(engine.HasKeyword(state, copy, KeywordFlags.Spellproof));
        }

        // 2. 牌库中的龙牌「宝贝龙」(3/4) 带 +2/+2，触发「传说的白石」弃置发现复制，手牌复制同样继承 5/6
        state.Players[0].Hand.Clear();
        var deckBaby = engine.CreateCardEntity(state, Db.Value.FindByName("宝贝龙")!, 0, Zone.Deck);
        deckBaby.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 2, HpDelta = 2 });
        state.Players[0].Deck.Add(deckBaby.Id);
        GiveExtraDeckFiller(2);

        var stone = engine.CreateCardEntity(state, Db.Value.FindByName("传说的白石")!, 0, Zone.Hand);
        var consonance = engine.CreateCardEntity(state, Db.Value.FindByName("调和的宝牌")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(stone.Id);
        state.Players[0].Hand.Add(consonance.Id);
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, consonance.Id));
        engine.Apply(state, new ChooseCmd(0, 0));

        var copiedBaby = state.Players[0].Hand.Select(state.GetEntity).Single(e => e.CardId == deckBaby.CardId && e.Id != deckBaby.Id);
        Assert.Equal(5, engine.GetAttack(state, copiedBaby));
        Assert.Equal(6, engine.GetMaxHealth(state, copiedBaby));

        void GiveExtraDeckFiller(int count)
        {
            for (int i = 0; i < count; i++)
            {
                var f = engine.CreateCardEntity(state, Db.Value.FindByName("白骨")!, 0, Zone.Deck);
                state.Players[0].Deck.Insert(0, f.Id);
            }
        }
    }

    [Fact]
    public void Spellproof_BlocksSpellsAndHeroPowers_ButAllowsAttacksBattlecriesAndAoE()
    {
        var (engine, state) = NewGame();
        state.Players[0].Hand.Clear();
        state.Players[1].Hand.Clear();

        var myProof = Board(engine, state, 0, "宝贝龙", 0);
        myProof.SummonedThisTurn = false;
        myProof.Keywords |= KeywordFlags.Spellproof;

        var enemyProof = Board(engine, state, 1, "蓝宝石龙", 0);
        enemyProof.SummonedThisTurn = false;
        enemyProof.Keywords |= KeywordFlags.Spellproof;

        // 1. 友方与敌方指向法术均无法选中魔免随从
        var tradeIn = engine.CreateCardEntity(state, Db.Value.FindByName("抵价购物")!, 0, Zone.Hand);
        var mars = engine.CreateCardEntity(state, Db.Value.FindByName("火星")!, 0, Zone.Hand);
        var coh = engine.CreateCardEntity(state, Db.Value.FindByName("心变")!, 0, Zone.Hand);
        state.Players[0].Hand.AddRange(new[] { tradeIn.Id, mars.Id, coh.Id });

        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, tradeIn.Id, TargetId: myProof.Id)));
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, mars.Id, TargetId: enemyProof.Id)));
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, mars.Id, TargetId: myProof.Id)));
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, coh.Id, TargetId: enemyProof.Id)));

        // 2. 随从登场效果（真红眼黑龙造成6点伤害）不受魔免阻挡，可直接击杀5血蓝宝石龙；非指向全体法术（闪电风暴）同样能命中魔免随从
        var enemyProof2 = Board(engine, state, 1, "青眼白龙", 1);
        enemyProof2.SummonedThisTurn = false;
        enemyProof2.Keywords |= KeywordFlags.Spellproof;

        var redEyes = engine.CreateCardEntity(state, Db.Value.FindByName("真红眼黑龙")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(redEyes.Id);
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, redEyes.Id, SlotIndex: 1, TargetId: enemyProof2.Id)));
        engine.Apply(state, new PlayCardCmd(0, redEyes.Id, SlotIndex: 1, TargetId: enemyProof2.Id));
        Assert.Equal(3, engine.GetHealth(state, enemyProof2));

        Assert.Null(engine.Validate(state, new AttackCmd(0, myProof.Id, enemyProof.Id)));

        // 3. 非指向全体法术（闪电风暴）仍能正常伤害魔免随从
        state.Players[0].Mana = 10;
        var storm = engine.CreateCardEntity(state, Db.Value.FindByName("闪电风暴")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(storm.Id);
        engine.Apply(state, new PlayCardCmd(0, storm.Id));
        Assert.Equal(Zone.Graveyard, enemyProof2.Zone);

        // 4. 切到敌方武藤游戏回合，验证伤害型英雄技能同样无法点魔免随从，但可点普通随从
        engine.Apply(state, new EndTurnCmd(0));
        state.Players[1].Mana = 10;
        Assert.NotNull(engine.Validate(state, new HeroPowerCmd(1, myProof.Id)));
        Assert.Null(engine.Validate(state, new HeroPowerCmd(1, redEyes.Id)));
    }

    [Fact]
    public void MultiStrike_AllowsXAttacks_AndTakesHighestValueOnly()
    {
        var (engine, state) = NewGame();
        var attacker = Board(engine, state, 0, "宝贝龙", 0);
        attacker.SummonedThisTurn = false;
        int enemyHeroId = state.Players[1].HeroEntityId;

        // 同时拥有 2连击 + 3连击 + 风怒(2) 时，只取最高值 3，绝不叠加为 5 或 7
        attacker.Keywords |= KeywordFlags.Windfury;
        attacker.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, MultiStrike = 2 });
        attacker.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, MultiStrike = 3 });
        Assert.Equal(3, engine.GetMaxAttacks(state, attacker));

        for (int i = 0; i < 3; i++)
        {
            Assert.Null(engine.Validate(state, new AttackCmd(0, attacker.Id, enemyHeroId)));
            engine.Apply(state, new AttackCmd(0, attacker.Id, enemyHeroId));
        }
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, attacker.Id, enemyHeroId)));
    }

    [Fact]
    public void EvolveWheel_CoversAll11Slices_AndDuplicateSingleInstanceKeywordsDoNotStack()
    {
        Assert.Equal(
            new[] { "潜行", "死触", "+1/+1", "+3攻击", "+3生命", "魔免", "守护", "2连击", "屏障", "汲取", "突袭" },
            EvolveWheel.Labels);

        // 逐一验证全部 11 个转盘扇区的落地效果与随机转盘同种子确定性
        for (int idx = 0; idx < EvolveWheel.Labels.Count; idx++)
        {
            var (engine, state) = NewGame();
            var tiger = Board(engine, state, 0, "独眼白虎", 0); // 3-5-1
            var ev = new List<GameEvent>();
            EvolveWheel.ApplyOption(state, tiger, idx, tiger.CardId, ev);

            switch (idx)
            {
                case 0: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Stealth)); break;
                case 1: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Deathtouch)); break;
                case 2: Assert.Equal(6, engine.GetAttack(state, tiger)); Assert.Equal(2, engine.GetHealth(state, tiger)); break;
                case 3: Assert.Equal(8, engine.GetAttack(state, tiger)); Assert.Equal(1, engine.GetHealth(state, tiger)); break;
                case 4: Assert.Equal(5, engine.GetAttack(state, tiger)); Assert.Equal(4, engine.GetHealth(state, tiger)); break;
                case 5: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Spellproof)); break;
                case 6: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Taunt)); break;
                case 7: Assert.Equal(2, engine.GetMaxAttacks(state, tiger)); break;
                case 8: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.DivineShield)); break;
                case 9: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Lifesteal)); break;
                case 10: Assert.True(engine.HasKeyword(state, tiger, KeywordFlags.Rush)); break;
            }
        }

        // 验证随机进化转盘 PendingChoice 在克隆重放中 100% 确定性一致
        var (engDet, stDet) = NewGame();
        stDet.Players[0].Hand.Clear();
        var tHand = engDet.CreateCardEntity(stDet, Db.Value.FindByName("独眼白虎")!, 0, Zone.Hand);
        stDet.Players[0].Hand.Add(tHand.Id);
        engDet.Apply(stDet, new PlayCardCmd(0, tHand.Id, SlotIndex: 0));
        Assert.Equal(ChoiceKind.EvolveWheel, stDet.PendingChoice!.Kind);
        Assert.Equal(1, stDet.PendingChoice.OptionCount); // 非城之内仅含确认选项
        var cloneDet = stDet.Clone();
        engDet.Apply(stDet, new ChooseCmd(0, 0));
        engDet.Apply(cloneDet, new ChooseCmd(0, 0));
        Assert.Equal(StateHasher.Hash(stDet), StateHasher.Hash(cloneDet));

        // 验证重复抽中单实例词条（屏障、2连击）叠加无效，而数值增益可正常累加
        var (eng2, st2) = NewGame();
        var elf = Board(eng2, st2, 0, "精灵剑士", 0); // 自带屏障
        var evts = new List<GameEvent>();
        EvolveWheel.ApplyOption(st2, elf, 8, elf.CardId, evts); // 再次进化出屏障
        Assert.True(eng2.HasKeyword(st2, elf, KeywordFlags.DivineShield));
        eng2.DealDamage(st2, elf, 1, evts); // 1 次伤害即完全击破屏障
        Assert.False(eng2.HasKeyword(st2, elf, KeywordFlags.DivineShield));

        EvolveWheel.ApplyOption(st2, elf, 7, elf.CardId, evts); // 2连击
        EvolveWheel.ApplyOption(st2, elf, 7, elf.CardId, evts); // 再次 2连击
        Assert.Equal(2, eng2.GetMaxAttacks(st2, elf));

        EvolveWheel.ApplyOption(st2, elf, 3, elf.CardId, evts); // +3攻击
        EvolveWheel.ApplyOption(st2, elf, 3, elf.CardId, evts); // 再次 +3攻击
        Assert.Equal(8, eng2.GetAttack(st2, elf)); // 2 + 3 + 3 = 8
    }
}
