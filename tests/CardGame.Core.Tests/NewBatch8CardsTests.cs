using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class NewBatch8CardsTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(
            Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
                .Where(p => !p.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(File.ReadAllText),
            File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) NewGame(ulong seed = 2026)
    {
        var filler = Enumerable.Repeat(Db.Value.FindByName("白骨")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, "H-YUGI", filler, "H-KAIBA", filler);
        var engine = new GameEngine(Db.Value);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        state.Players[0].Mana = 10;
        state.Players[0].MaxMana = 10;
        state.Players[1].Mana = 10;
        state.Players[1].MaxMana = 10;
        return (engine, state);
    }

    private static Entity GiveHand(GameEngine engine, GameState state, int seat, string name)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, Zone.Hand);
        state.Players[seat].Hand.Add(ent.Id);
        return ent;
    }

    private static Entity PutBoard(GameEngine engine, GameState state, int seat, string name, int slot)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, Zone.Board);
        state.Players[seat].MinionSlots[slot] = ent.Id;
        ent.SlotIndex = slot;
        ent.PlayOrder = state.NextPlayOrder++;
        ent.SummonedThisTurn = false;
        return ent;
    }

    private static Entity PutBackrow(GameEngine engine, GameState state, int seat, string name, int slot, int placedTurn = 0)
    {
        var def = Db.Value.FindByName(name)!;
        var ent = engine.CreateCardEntity(state, def, seat, Zone.SpellZone);
        state.Players[seat].SpellSlots[slot] = ent.Id;
        ent.SlotIndex = slot;
        ent.PlayOrder = state.NextPlayOrder++;
        ent.PlacedTurnNumber = placedTurn;
        if (def.SpellKind == SpellKind.Amulet) ent.Durability = def.Durability ?? 1;
        return ent;
    }

    [Fact]
    public void All8NewCards_HaveExpectedMetadataAndKeywords()
    {
        var g = Db.Value.FindByName("戈兰林")!;
        Assert.Equal("S1", g.Set);
        Assert.Equal(Rarity.Common, g.Rarity);
        Assert.Equal(2, g.Cost);
        Assert.Equal(2, g.Attack);
        Assert.Equal(2, g.Health);
        Assert.Contains("Demon", g.Tribes);
        Assert.Contains(Keyword.Stealth, g.Keywords);

        var z = Db.Value.FindByName("青眼银僵尸")!;
        Assert.Equal(Rarity.Common, z.Rarity);
        Assert.Equal(1, z.Cost);
        Assert.Equal(1, z.Attack);
        Assert.Equal(1, z.Health);
        Assert.Contains("Undead", z.Tribes);
        Assert.Contains(Keyword.Lifesteal, z.Keywords);

        var cyc = Db.Value.FindByName("旋风")!;
        Assert.Equal(Rarity.Rare, cyc.Rarity);
        Assert.Equal(CardType.Spell, cyc.Type);
        Assert.Equal(SpellKind.Normal, cyc.SpellKind);
        Assert.Equal(3, cyc.Cost);
        Assert.Contains(Keyword.Echo, cyc.Keywords);

        var rota = Db.Value.FindByName("增援")!;
        Assert.Equal(Rarity.Rare, rota.Rarity);
        Assert.Equal(CardType.Spell, rota.Type);
        Assert.Equal(2, rota.Cost);

        var shield = Db.Value.FindByName("千年盾")!;
        Assert.Equal(Rarity.Common, shield.Rarity);
        Assert.Equal(5, shield.Cost);
        Assert.Equal(1, shield.Attack);
        Assert.Equal(10, shield.Health);
        Assert.Contains("Rock", shield.Tribes);
        Assert.Contains(Keyword.Taunt, shield.Keywords);

        var lady = Db.Value.FindByName("多面手女郎")!;
        Assert.Equal(Rarity.Rare, lady.Rarity);
        Assert.Equal(7, lady.Cost);
        Assert.Equal(3, lady.Attack);
        Assert.Equal(3, lady.Health);
        Assert.Empty(lady.Tribes);

        var creator = Db.Value.FindByName("创世神")!;
        Assert.Equal(Rarity.Legendary, creator.Rarity);
        Assert.Equal(8, creator.Cost);
        Assert.Equal(8, creator.Attack);
        Assert.Equal(8, creator.Health);
        Assert.Contains("Divine", creator.Tribes);
        Assert.Contains(Keyword.Taunt, creator.Keywords);
        Assert.Contains(Keyword.Spellproof, creator.Keywords);

        var trap = Db.Value.FindByName("天之冥福")!;
        Assert.Equal(Rarity.Rare, trap.Rarity);
        Assert.Equal(CardType.Spell, trap.Type);
        Assert.Equal(SpellKind.Trap, trap.SpellKind);
        Assert.Equal(1, trap.Cost);
    }

    [Fact]
    public void Golanlin_BlueEyesSilverZombie_MillenniumShield_KeywordsWork()
    {
        var (engine, state) = NewGame();
        var golan = PutBoard(engine, state, 1, "戈兰林", 0);
        var zombie = PutBoard(engine, state, 0, "青眼银僵尸", 0);
        var shield = PutBoard(engine, state, 1, "千年盾", 1);

        // 潜行随从不能被攻击
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, zombie.Id, golan.Id)));
        // 守护随从阻挡对敌方英雄的攻击
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, zombie.Id, state.Players[1].HeroEntityId)));

        // 青眼银僵尸具有汲取，攻击千年盾造成 1 点伤害并为己方受伤英雄恢复 1 点生命
        var hero0 = state.GetEntity(state.Players[0].HeroEntityId);
        hero0.Damage = 5;
        engine.Apply(state, new AttackCmd(0, zombie.Id, shield.Id));
        Assert.Equal(4, hero0.Damage);
        Assert.Equal(9, engine.GetHealth(state, shield));
    }

    [Fact]
    public void Cyclone_DestroysBackrow_EchoCopyMinCostIsOne_AndExpiresAtTurnEnd()
    {
        var (engine, state) = NewGame();
        var enemyTrap = PutBackrow(engine, state, 1, "魔法筒", 0);
        var enemyAmulet = PutBackrow(engine, state, 1, "光之护封剑", 1);
        var cyclone = GiveHand(engine, state, 0, "旋风");

        // 第一次打出旋风消灭魔法筒，并获得 1 张回响复制
        var ev1 = engine.Apply(state, new PlayCardCmd(0, cyclone.Id, TargetId: enemyTrap.Id));
        Assert.Equal(Zone.Graveyard, enemyTrap.Zone);
        Assert.Equal(0, state.Players[1].SpellSlots[0]);

        var echoCreated = Assert.Single(ev1.OfType<EchoCreatedEvt>());
        var echoCopy = state.GetEntity(echoCreated.CopyEntityId);
        Assert.True(echoCopy.IsEchoCopy);
        Assert.Contains(echoCopy.Id, state.Players[0].Hand);
        Assert.Equal(3, engine.GetCost(state, echoCopy));

        // 即使被减费 -5，回响复制的费用仍不能低于 1
        echoCopy.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, SourceCardId = "TEST", CostDelta = -5 });
        Assert.Equal(1, engine.GetCost(state, echoCopy));

        // 即使是 0 费牌的回响复制，其费用也不得低于 1
        var skullEcho = GiveHand(engine, state, 0, "白骨");
        skullEcho.IsEchoCopy = true;
        Assert.Equal(1, engine.GetCost(state, skullEcho));

        // 再次打出回响复制消灭敌方第二个后援卡
        engine.Apply(state, new PlayCardCmd(0, echoCopy.Id, TargetId: enemyAmulet.Id));
        Assert.Equal(Zone.Graveyard, enemyAmulet.Zone);
        Assert.Equal(Zone.Removed, echoCopy.Zone);

        // 结束回合时，手中残留的回响复制全部消失
        var evEnd = engine.Apply(state, new EndTurnCmd(0));
        Assert.Contains(evEnd.OfType<EchoExpiredEvt>(), e => e.EntityId == skullEcho.Id);
        Assert.Equal(Zone.Removed, skullEcho.Zone);
        Assert.DoesNotContain(state.Players[0].Hand, id => state.GetEntity(id).IsEchoCopy);
    }

    [Fact]
    public void ReinforcementOfTheArmy_PullsWarriorFromDeck_AndGivesPlus1Plus1()
    {
        var (engine, state) = NewGame();
        state.Players[0].Deck.Clear();
        var w1 = engine.CreateCardEntity(state, Db.Value.FindByName("精灵剑士")!, 0, Zone.Deck);
        var w2 = engine.CreateCardEntity(state, Db.Value.FindByName("传说的剑豪")!, 0, Zone.Deck);
        var dragon = engine.CreateCardEntity(state, Db.Value.FindByName("宝贝龙")!, 0, Zone.Deck);
        state.Players[0].Deck.AddRange(new[] { w1.Id, w2.Id, dragon.Id });

        var rota = GiveHand(engine, state, 0, "增援");
        int handBefore = state.Players[0].Hand.Count;
        engine.Apply(state, new PlayCardCmd(0, rota.Id));

        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Equal(2, state.PendingChoice.OptionEntityIds.Count);
        Assert.DoesNotContain(dragon.Id, state.PendingChoice.OptionEntityIds);

        int pickedId = state.PendingChoice.OptionEntityIds[0];
        var picked = state.GetEntity(pickedId);
        int baseAtk = picked.BaseAtk;
        int baseHp = picked.BaseHp;

        engine.Apply(state, new ChooseCmd(0, 0));

        Assert.Null(state.PendingChoice);
        Assert.Equal(Zone.Hand, picked.Zone);
        Assert.Contains(picked.Id, state.Players[0].Hand);
        Assert.DoesNotContain(picked.Id, state.Players[0].Deck);
        Assert.Equal(2, state.Players[0].Deck.Count);
        Assert.Equal(handBefore, state.Players[0].Hand.Count); // -1 增援 +1 战士
        Assert.Equal(baseAtk + 1, engine.GetAttack(state, picked));
        Assert.Equal(baseHp + 1, engine.GetHealth(state, picked));
    }

    [Fact]
    public void VersatileLady_EvolvesFourTimesConsecutively_Deterministically()
    {
        ulong RunOnce()
        {
            var (engine, state) = NewGame(seed: 9981);
            var lady = GiveHand(engine, state, 0, "多面手女郎");
            engine.Apply(state, new PlayCardCmd(0, lady.Id, SlotIndex: 0));

            int spins = 0;
            while (state.PendingChoice != null)
            {
                Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice.Kind);
                Assert.Equal(lady.Id, state.PendingChoice.TargetEntityId);
                engine.Apply(state, new ChooseCmd(0, 0));
                spins++;
                Assert.True(spins <= 4);
            }

            Assert.Equal(4, spins);
            Assert.Equal(4, lady.Enchantments.Count);
            return StateHasher.Hash(state);
        }

        ulong h1 = RunOnce();
        ulong h2 = RunOnce();
        Assert.Equal(h1, h2);
    }

    [Fact]
    public void TheCreator_SpellproofTaunt_TurnEndDiscoverSummon_RespectsEmptySlotRequirement()
    {
        var (engine, state) = NewGame();
        var creator = PutBoard(engine, state, 0, "创世神", 0);

        // 魔免：敌方指向性法术不能指定创世神
        state.CurrentTeam = 1;
        state.Players[1].TurnEnded = false;
        var spell = GiveHand(engine, state, 1, "千把刀");
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(1, spell.Id, TargetId: creator.Id)));

        // 切回 0 号玩家，墓地放入 1 张青眼白龙，但场上 5 个随从槽位全满 -> 回合结束不触发发现，直接切回合
        state.CurrentTeam = 0;
        state.Players[0].TurnEnded = false;
        var deadDragon = engine.CreateCardEntity(state, Db.Value.FindByName("青眼白龙")!, 0, Zone.Graveyard);
        state.Players[0].Graveyard.Add(deadDragon.Id);
        PutBoard(engine, state, 0, "白骨", 1);
        PutBoard(engine, state, 0, "白骨", 2);
        PutBoard(engine, state, 0, "白骨", 3);
        PutBoard(engine, state, 0, "白骨", 4);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Null(state.PendingChoice);
        Assert.Equal(1, state.CurrentTeam);
        Assert.Equal(Zone.Graveyard, deadDragon.Zone);

        // 回到 0 号玩家，腾出 1 个随从槽位 -> 回合结束触发墓地发现，选择后召唤入场并切到对手回合
        engine.Apply(state, new EndTurnCmd(1));
        state.Players[0].MinionSlots[4] = 0;

        engine.Apply(state, new EndTurnCmd(0));
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        Assert.Contains(deadDragon.Id, state.PendingChoice.OptionEntityIds);
        Assert.Equal(0, state.CurrentTeam); // 尚未切回合，等待选择完成

        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Null(state.PendingChoice);
        Assert.Equal(Zone.Board, deadDragon.Zone);
        Assert.Equal(deadDragon.Id, state.Players[0].MinionSlots[4]);
        Assert.Equal(1, state.CurrentTeam); // 结算完毕后正常推进到对手回合
    }

    [Fact]
    public void HeavenlyBlessing_TriggersOnlyWhenEnemyDestroysFriendlyMinion_AndRespectsSameTurnBan()
    {
        var (engine, state) = NewGame();

        // 1. 盖伏当回合不发动
        var trap = GiveHand(engine, state, 0, "天之冥福");
        engine.Apply(state, new PlayCardCmd(0, trap.Id, SlotIndex: 0));
        var myMinion1 = PutBoard(engine, state, 0, "白骨", 0);
        var enemyMinion = PutBoard(engine, state, 1, "巨斧袭击者", 0);
        var enemySupport = PutBackrow(engine, state, 1, "光之护封剑", 0);

        // 当回合自杀撞击敌方随从导致被对手消灭：因为是设置当回合，不能发动
        engine.Apply(state, new AttackCmd(0, myMinion1.Id, enemyMinion.Id));
        Assert.Equal(Zone.Graveyard, myMinion1.Zone);
        Assert.Equal(Zone.SpellZone, trap.Zone);
        Assert.Equal(Zone.Board, enemyMinion.Zone);
        Assert.Equal(Zone.SpellZone, enemySupport.Zone);

        // 2. 推进回合后，己方主动献祭（血腥魔兽人消灭友方随从）不应触发天之冥福
        engine.Apply(state, new EndTurnCmd(0));
        engine.Apply(state, new EndTurnCmd(1));
        state.Players[0].Mana = 10;

        var sacrifice = PutBoard(engine, state, 0, "白骨", 0);
        var orc = GiveHand(engine, state, 0, "血腥魔兽人");
        engine.Apply(state, new PlayCardCmd(0, orc.Id, SlotIndex: 1, TargetId: sacrifice.Id));
        // 确认血腥魔兽人的进化转盘
        if (state.PendingChoice != null) engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(Zone.Graveyard, sacrifice.Zone);
        Assert.Equal(Zone.SpellZone, trap.Zone); // 自毁不触发
        Assert.Equal(Zone.Board, enemyMinion.Zone);
        Assert.Equal(Zone.SpellZone, enemySupport.Zone);

        // 3. 切到对手回合，对手用法术消灭我方随从 -> 触发天之冥福，随机消灭对手1个随从和1个支援卡！
        engine.Apply(state, new EndTurnCmd(0));
        state.Players[1].Mana = 10;
        var enemyKillSpell = GiveHand(engine, state, 1, "火星");
        var victim = PutBoard(engine, state, 0, "白骨", 2);

        var ev = engine.Apply(state, new PlayCardCmd(1, enemyKillSpell.Id, TargetId: victim.Id));
        Assert.Contains(ev.OfType<TrapTriggeredEvt>(), t => t.EntityId == trap.Id);
        Assert.Equal(Zone.Graveyard, trap.Zone);
        Assert.Equal(Zone.Graveyard, enemyMinion.Zone);
        Assert.Equal(Zone.Graveyard, enemySupport.Zone);
        Assert.Equal(0, state.Players[1].MinionSlots[0]);
        Assert.Equal(0, state.Players[1].SpellSlots[0]);
    }
}
