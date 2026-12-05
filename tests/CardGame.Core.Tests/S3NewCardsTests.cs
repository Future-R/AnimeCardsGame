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

/// <summary>第三赛季新卡（进化药水系列 / 药水与陷阱 / 弃牌与洗牌体系）的行为测试。</summary>
public class S3NewCardsTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
                .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(File.ReadAllText),
            File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) Board(ulong seed = 20261203)
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck).Concat(p.ExtraDeck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Put(GameEngine engine, GameState state, int seat, string name, Zone zone = Zone.Hand,
        int slot = 0, int cost = -1)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        if (cost >= 0) ent.BaseCost = cost;
        var p = state.Players[seat];
        switch (zone)
        {
            case Zone.Hand: p.Hand.Add(ent.Id); break;
            case Zone.Deck: p.Deck.Add(ent.Id); break;
            case Zone.Graveyard: p.Graveyard.Add(ent.Id); break;
            case Zone.Board:
                p.MinionSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.SummonedThisTurn = false;
                break;
            case Zone.SpellZone:
                p.SpellSlots[slot] = ent.Id;
                ent.SlotIndex = slot;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.PlacedTurnNumber = -1;
                break;
        }
        return ent;
    }

    private static void Play(GameEngine engine, GameState state, string name, int slot = -1, int target = 0, int seat = 0)
    {
        state.Players[seat].Mana = 10;
        var card = Put(engine, state, seat, name);
        var cmd = new PlayCardCmd(seat, card.Id, slot, target);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);
    }

    /// <summary>反复确认进化转盘，返回一共转了几次。</summary>
    private static int ResolveEvolveSpins(GameEngine engine, GameState state, int seat = 0)
    {
        int spins = 0;
        while (state.PendingChoice is { Kind: ChoiceKind.EvolveWheel } pc)
        {
            Assert.Equal(seat, pc.Seat);
            engine.Apply(state, new ChooseCmd(seat, 0));
            Assert.True(++spins < 20, "进化转盘次数异常");
        }
        return spins;
    }

    // ---------------- 恐龙并入野兽 ----------------
    [Fact]
    public void DinosaurTribe_IsMergedIntoBeast()
    {
        Assert.DoesNotContain("Dinosaur", CardDatabase.KnownTribes);
        var raptor = Db.Value.Get("S1-071");
        Assert.Contains("Beast", raptor.Tribes);
        Assert.DoesNotContain("Dinosaur", raptor.Tribes);
    }

    // ---------------- 进化药水 ----------------
    [Fact]
    public void BigEvolutionPotion_GivesTwoEvolveSpins_AndShufflesSuperPotion()
    {
        var (engine, state) = Board();
        var minion = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        Play(engine, state, "大进化药", target: minion.Id);

        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        Assert.Equal(2, ResolveEvolveSpins(engine, state));
        Assert.Equal(2, minion.Enchantments.Count); // 两次转盘各留下一个强化
        Assert.Contains(state.Players[0].Deck, id => state.GetEntity(id).CardId == Db.Value.FindByName("超进化药")!.Id);
    }

    [Fact]
    public void SuperEvolutionPotion_GivesFourSpins_AndShufflesUltimatePotion()
    {
        var (engine, state) = Board();
        var minion = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        Play(engine, state, "超进化药", target: minion.Id);

        Assert.Equal(4, ResolveEvolveSpins(engine, state));
        Assert.Equal(4, minion.Enchantments.Count);
        Assert.Contains(state.Players[0].Deck, id => state.GetEntity(id).CardId == Db.Value.FindByName("究极进化药")!.Id);
    }

    [Fact]
    public void UltimateEvolutionPotion_GivesEightSpins()
    {
        var (engine, state) = Board();
        var minion = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        Play(engine, state, "究极进化药", target: minion.Id);

        Assert.Equal(8, ResolveEvolveSpins(engine, state));
        Assert.Equal(8, minion.Enchantments.Count);
    }

    // ---------------- 血之代偿 ----------------
    [Fact]
    public void BloodPayment_SummonsWithHealthInsteadOfMana()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "血之代偿", Zone.SpellZone);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        int damageBefore = hero.Damage;

        state.Players[0].Mana = 0; // 完全没有法力也能召唤
        var orc = Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
        int cost = engine.GetCost(state, orc);
        var cmd = new PlayCardCmd(0, orc.Id, SlotIndex: 0);
        Assert.Null(engine.Validate(state, cmd));
        engine.Apply(state, cmd);

        Assert.Equal(0, state.Players[0].Mana);
        Assert.Equal(damageBefore + cost, hero.Damage);
        Assert.Equal(Zone.Board, orc.Zone);
    }

    [Fact]
    public void BloodPayment_RejectedWhenHealthTooLow()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "血之代偿", Zone.SpellZone);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        state.Players[0].Mana = 0;
        var orc = Put(engine, state, 0, "巨斧袭击者", Zone.Hand);
        // 生命刚好等于消耗：支付后必死，因此不允许打出
        hero.Damage = engine.GetMaxHealth(state, hero) - engine.GetCost(state, orc);
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, orc.Id, SlotIndex: 0)));
    }

    // ---------------- 女看守 迦南 ----------------
    [Fact]
    public void Canaan_CannotAttackWhileDamaged()
    {
        var (engine, state) = Board();
        var canaan = Put(engine, state, 0, "女看守 迦南", Zone.Board);
        var victim = Put(engine, state, 1, "巨斧袭击者", Zone.Board);

        Assert.Null(engine.Validate(state, new AttackCmd(0, canaan.Id, victim.Id)));

        canaan.Damage = 1;
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, canaan.Id, victim.Id)));
    }

    // ---------------- 混沌法球 ----------------
    [Fact]
    public void ChaosOrb_OnDiscard_DestroysRandomEnemyCards()
    {
        var (engine, state) = Board();
        var orb = Put(engine, state, 0, "混沌法球");
        var victim = Put(engine, state, 1, "巨斧袭击者", Zone.Board);
        var enemyTrap = Put(engine, state, 1, "激流葬", Zone.SpellZone);

        var events = new List<GameEvent>();
        engine.Effects.DiscardSpecificCard(state, state.Players[0], orb.Id, events);
        engine.Effects.RunQueue(state, events);

        Assert.Contains(events, e => e is WheelSpunEvt wheel && wheel.Source == "混沌法球");
        int destroyed = (victim.Zone == Zone.Graveyard ? 1 : 0) + (enemyTrap.Zone == Zone.Graveyard ? 1 : 0);
        Assert.InRange(destroyed, 1, 2);
    }

    [Fact]
    public void ChaosOrb_OnPlay_DestroysRandomEnemyCards()
    {
        var (engine, state) = Board();
        var victim = Put(engine, state, 1, "巨斧袭击者", Zone.Board);

        Play(engine, state, "混沌法球");

        Assert.Equal(Zone.Graveyard, victim.Zone);
        Assert.Equal(10 - Db.Value.FindByName("混沌法球")!.Cost, state.Players[0].Mana); // 起始 10 法力
    }

    // ---------------- 真言术：盾 ----------------
    [Fact]
    public void PowerWordShield_BuffsHealthAndDraws()
    {
        var (engine, state) = Board();
        var minion = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        Play(engine, state, "真言术：盾", target: minion.Id);

        Assert.Equal(4 + 2, engine.GetMaxHealth(state, minion));
        Assert.Single(state.Players[0].Hand);
    }

    // ---------------- 强效治疗药水 ----------------
    [Fact]
    public void GreaterHealingPotion_RestoresTwelveHealth()
    {
        var (engine, state) = Board();
        var minion = Put(engine, state, 0, "巨斧袭击者", Zone.Board);
        minion.Damage = 3;

        Play(engine, state, "强效治疗药水", target: minion.Id);

        Assert.Equal(0, minion.Damage);
    }

    // ---------------- 爆晶药水 ----------------
    [Fact]
    public void CrystalPotion_DestroysMinionAndOneManaCrystal()
    {
        var (engine, state) = Board();
        var victim = Put(engine, state, 1, "巨斧袭击者", Zone.Board);
        var player = state.Players[0];

        Play(engine, state, "爆晶药水", target: victim.Id);

        Assert.Equal(Zone.Graveyard, victim.Zone);
        Assert.Equal(9, player.MaxMana);
        Assert.True(player.Mana <= player.MaxMana);
    }

    // ---------------- 幻觉药水 ----------------
    [Fact]
    public void IllusionPotion_PutsOneOneCopiesInHandAtCostOne()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "巨斧袭击者", Zone.Board, slot: 0);
        Put(engine, state, 0, "青眼白龙", Zone.Board, slot: 1);

        Play(engine, state, "幻觉药水");

        var hand = state.Players[0].Hand;
        Assert.Equal(2, hand.Count);
        Assert.All(hand, id =>
        {
            var copy = state.GetEntity(id);
            Assert.Equal(1, copy.BaseAtk);
            Assert.Equal(1, copy.BaseHp);
            Assert.Equal(1, engine.GetCost(state, copy));
        });
        // 复制体保留原卡（青眼白龙仍是龙）
        Assert.Contains(hand, id => engine.GetCardDef(state.GetEntity(id).CardId).HasTribe("Dragon"));
    }

    // ---------------- 龙息药水 ----------------
    [Fact]
    public void DragonfirePotion_HitsNonDragonsOnly()
    {
        var (engine, state) = Board();
        var dragon = Put(engine, state, 0, "蓝宝石龙", Zone.Board, slot: 0);
        var enemyGuard = Put(engine, state, 1, "女看守 迦南", Zone.Board, slot: 0);
        var ownGuard = Put(engine, state, 0, "女看守 迦南", Zone.Board, slot: 1);

        Play(engine, state, "龙息药水");

        Assert.Equal(0, dragon.Damage);
        Assert.Equal(6, enemyGuard.Damage);
        Assert.Equal(6, ownGuard.Damage);
    }

    // ---------------- 血怒药水 ----------------
    [Fact]
    public void BloodFuryPotion_GivesPlusFourAttack_AndPlusFourHealthOnlyToDemons()
    {
        var (engine, state) = Board();
        var orc = Put(engine, state, 0, "巨斧袭击者", Zone.Board, slot: 0);
        var imp = Put(engine, state, 0, "玛克扎尔的小鬼", Zone.Board, slot: 1);

        Play(engine, state, "血怒药水", target: orc.Id);
        Play(engine, state, "血怒药水", target: imp.Id);

        Assert.Equal(4 + 4, engine.GetAttack(state, orc));
        Assert.Equal(4, engine.GetMaxHealth(state, orc)); // 非恶魔不加生命
        Assert.Equal(1 + 4, engine.GetAttack(state, imp));
        Assert.Equal(3 + 4, engine.GetMaxHealth(state, imp)); // 恶魔 +4 生命
    }

    // ---------------- 变形药水 ----------------
    [Fact]
    public void PolymorphPotion_TurnsPlayedMinionIntoOneOneSheep()
    {
        var (engine, state) = Board();
        Put(engine, state, 1, "变形药水", Zone.SpellZone);

        var dragon = Put(engine, state, 0, "青眼白龙", Zone.Hand);
        state.Players[0].Mana = 10;
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, dragon.Id, SlotIndex: 0)));
        engine.Apply(state, new PlayCardCmd(0, dragon.Id, SlotIndex: 0));

        Assert.Equal(Zone.Graveyard, dragon.Zone);
        int sheepId = state.Players[0].MinionSlots[0];
        Assert.NotEqual(0, sheepId);
        var sheep = state.GetEntity(sheepId);
        Assert.Equal("绵羊", engine.GetCardDef(sheep.CardId).Name);
        Assert.Equal(1, engine.GetAttack(state, sheep));
        Assert.Equal(1, engine.GetMaxHealth(state, sheep));
    }

    // ---------------- 堕天使护士 蕾菲库儿 ----------------
    [Fact]
    public void FallenAngelNurse_TurnsHealingIntoDamage()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "堕天使护士 蕾菲库儿", Zone.Board);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        hero.Damage = 5;

        Play(engine, state, "强效治疗药水", target: hero.Id);

        Assert.Equal(5 + 12, hero.Damage); // 治疗 12 变成造成 12 伤害
    }

    // ---------------- 玛克扎尔的小鬼 ----------------
    [Fact]
    public void MakkzarsImp_DrawsWhenYouDiscard()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "玛克扎尔的小鬼", Zone.Board);
        var fodder = Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);

        var events = new List<GameEvent>();
        engine.Effects.DiscardSpecificCard(state, state.Players[0], fodder.Id, events);
        engine.Effects.RunQueue(state, events);

        Assert.Single(state.Players[0].Hand);
        Assert.Empty(state.Players[0].Deck);
    }

    // ---------------- 过期货物专卖商 ----------------
    [Fact]
    public void ExpiredGoodsDealer_DiscardsHighestCost_ThenReturnsTwoCopies()
    {
        var (engine, state) = Board();
        var dealer = Put(engine, state, 0, "过期货物专卖商");
        Put(engine, state, 0, "青眼白龙", cost: 8);
        Put(engine, state, 0, "巨斧袭击者", cost: 4);

        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, dealer.Id, SlotIndex: 0));

        Assert.Single(state.Players[0].Hand); // 白龙被弃掉，只剩巨斧袭击者
        Assert.Equal("巨斧袭击者", engine.GetCardDef(state.GetEntity(state.Players[0].Hand[0]).CardId).Name);

        var events = new List<GameEvent>();
        engine.DealDamage(state, dealer, 99, events);
        engine.Effects.RunQueue(state, events);

        Assert.Equal(Zone.Graveyard, dealer.Zone);
        Assert.Equal(3, state.Players[0].Hand.Count); // 巨斧袭击者 + 两张青眼白龙复制
        Assert.Equal(2, state.Players[0].Hand.Count(id => engine.GetCardDef(state.GetEntity(id).CardId).Name == "青眼白龙"));
    }

    // ---------------- 暗黑界的交易 ----------------
    [Fact]
    public void DarkWorldDeal_DiscoversFromHandThenDiscardsAndDraws()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "巨斧袭击者");
        Put(engine, state, 0, "青眼白龙");
        Put(engine, state, 0, "巨斧袭击者", Zone.Deck);
        var deal = Put(engine, state, 0, "暗黑界的交易");

        state.Players[0].Mana = 10;
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, deal.Id)));
        engine.Apply(state, new PlayCardCmd(0, deal.Id));

        var pc = Assert.IsType<PendingChoice>(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, pc.Kind);
        int chosenEntity = pc.OptionEntityIds[0];
        string chosenCardId = state.GetEntity(chosenEntity).CardId;

        engine.Apply(state, new ChooseCmd(0, 0));

        Assert.Null(state.PendingChoice);
        Assert.Contains(state.Players[0].Graveyard, id => state.GetEntity(id).CardId == chosenCardId);
        Assert.Equal(2, state.Players[0].Hand.Count); // 3 张手牌 → 打出 -1、弃 -1、抽 +1
        Assert.Empty(state.Players[0].Deck);
    }

    // ---------------- 强能雷象 ----------------
    [Fact]
    public void PowerfulElephant_AddsOneToShuffleCount()
    {
        var (engine, state) = Board();
        Put(engine, state, 0, "强能雷象", Zone.Board);

        Play(engine, state, "创造术"); // 洗一张「解析的创造物」入牌库

        Assert.Equal(2, state.Players[0].Deck.Count);
        Assert.All(state.Players[0].Deck,
            id => Assert.Equal("解析的创造物", engine.GetCardDef(state.GetEntity(id).CardId).Name));
    }

    // ---------------- 大主教本尼迪塔斯 ----------------
    [Fact]
    public void ArchbishopBenedictus_CopiesOpponentDeck()
    {
        var (engine, state) = Board();
        Put(engine, state, 1, "青眼白龙", Zone.Deck);
        Put(engine, state, 1, "巨斧袭击者", Zone.Deck);
        Put(engine, state, 1, "巨斧袭击者", Zone.Deck);
        var archbishop = Put(engine, state, 0, "大主教本尼迪塔斯");

        state.Players[0].Mana = 10;
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, archbishop.Id, SlotIndex: 0)));
        engine.Apply(state, new PlayCardCmd(0, archbishop.Id, SlotIndex: 0));

        Assert.Equal(3, state.Players[0].Deck.Count);
        Assert.Equal(3, state.Players[1].Deck.Count); // 对手牌库不受影响
    }
}
