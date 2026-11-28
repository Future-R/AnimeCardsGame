using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.AI;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.Tests;

/// <summary>
/// M2 验收测试：覆盖第一批全部 36 张卡（及绵羊衍生物、2 名英雄技能）的规则结算，以及 GreedyAgent 1000 局自对弈。
/// </summary>
public class Set1CardsAndAiTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        string dataDir = Path.Combine(RepoRoot(), "godot", "data");
        var cardFiles = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(cardFiles.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) BlankBoard(ulong seed = 100)
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        // 用巨斧袭击者填充牌库防止开局疲劳，随后清空手牌供单卡精确断言
        var filler = Enumerable.Repeat(db.FindByName("巨斧袭击者")!.Id, 20).ToList();
        var state = GameEngine.Create1v1(db, seed, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        state.Players[0].Hand.Clear();
        state.Players[1].Hand.Clear();
        state.Players[0].Deck.Clear();
        state.Players[1].Deck.Clear();
        state.Players[0].Mana = 10; state.Players[0].MaxMana = 10;
        state.Players[1].Mana = 10; state.Players[1].MaxMana = 10;
        return (engine, state);
    }

    private static Entity GiveHand(GameEngine engine, GameState state, int seat, string cardName)
    {
        var def = Db.Value.FindByName(cardName) ?? throw new KeyNotFoundException(cardName);
        var e = engine.CreateCardEntity(state, def, seat, Zone.Hand);
        state.Players[seat].Hand.Add(e.Id);
        return e;
    }

    private static Entity GiveDeck(GameEngine engine, GameState state, int seat, string cardName)
    {
        var def = Db.Value.FindByName(cardName) ?? throw new KeyNotFoundException(cardName);
        var e = engine.CreateCardEntity(state, def, seat, Zone.Deck);
        state.Players[seat].Deck.Add(e.Id);
        return e;
    }

    private static Entity PutBoard(GameEngine engine, GameState state, int seat, string cardName, int slot)
    {
        var def = Db.Value.FindByName(cardName) ?? throw new KeyNotFoundException(cardName);
        var e = engine.CreateCardEntity(state, def, seat, Zone.Board);
        e.SlotIndex = slot;
        e.SummonedThisTurn = false;
        e.PlayOrder = state.NextPlayOrder++;
        state.Players[seat].MinionSlots[slot] = e.Id;
        return e;
    }

    [Fact]
    public void BlueEyes_Burst_Alternative_CurseOfDragon_And_Wattaildragon()
    {
        var (engine, state) = BlankBoard();

        // 1. 青眼白龙：爆裂 10 获得圣盾与 +3/+3（变为 12/12 突袭+圣盾）
        var bewd = GiveHand(engine, state, 0, "青眼白龙");
        engine.Apply(state, new PlayCardCmd(0, bewd.Id, SlotIndex: 0, UseBurst: true));
        Assert.Equal(12, engine.GetAttack(state, bewd));
        Assert.Equal(12, engine.GetHealth(state, bewd));
        Assert.True(engine.HasKeyword(state, bewd, KeywordFlags.DivineShield));
        Assert.True(engine.HasKeyword(state, bewd, KeywordFlags.Rush));

        // 2. 青眼亚白龙 + 电气尾龙(手牌龙)：手牌有龙时获得突袭与圣盾
        state.Players[0].Mana = 10;
        var alt = GiveHand(engine, state, 0, "青眼亚白龙");
        var watt = GiveHand(engine, state, 0, "电气尾龙");
        engine.Apply(state, new PlayCardCmd(0, alt.Id, SlotIndex: 1));
        Assert.True(engine.HasKeyword(state, alt, KeywordFlags.Rush));
        Assert.True(engine.HasKeyword(state, alt, KeywordFlags.DivineShield));

        // 3. 诅咒之龙：手牌仍有电气尾龙，登场按卡表数值获得 Buff
        state.Players[0].Mana = 10;
        var curseDef = Db.Value.FindByName("诅咒之龙")!;
        var curseBuff = curseDef.Effects[0].Actions[0];
        var curse = GiveHand(engine, state, 0, "诅咒之龙");
        engine.Apply(state, new PlayCardCmd(0, curse.Id, SlotIndex: 2));
        Assert.Equal((curseDef.Attack ?? 0) + (curseBuff.Atk ?? 0), engine.GetAttack(state, curse));
        Assert.Equal((curseDef.Health ?? 0) + (curseBuff.Hp ?? 0), engine.GetHealth(state, curse));

        // 打出白板电气尾龙 (7/6)
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, watt.Id, SlotIndex: 3));
        Assert.Equal(7, engine.GetAttack(state, watt));
        Assert.Equal(6, engine.GetHealth(state, watt));
    }

    [Fact]
    public void WhiteStones_CardsOfConsonance_Sage_And_Maiden()
    {
        var (engine, state) = BlankBoard();

        // 牌库前两张放普通随从供调和的宝牌抽走，后面放青眼白龙与真红眼黑龙供白石检索
        GiveDeck(engine, state, 0, "巨斧袭击者");
        GiveDeck(engine, state, 0, "岩石巨兵");
        var deckBewd = GiveDeck(engine, state, 0, "青眼白龙");
        GiveDeck(engine, state, 0, "真红眼黑龙");

        // 手牌放入传说的白石(1费) + 调和的宝牌(3费)：弃最低费的传说白石并抽2，随后触发白石弃置发现龙复制
        var legendStone = GiveHand(engine, state, 0, "传说的白石");
        var consonance = GiveHand(engine, state, 0, "调和的宝牌");
        engine.Apply(state, new PlayCardCmd(0, consonance.Id));

        Assert.Equal(Zone.Graveyard, legendStone.Zone);
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, state.PendingChoice!.Kind);
        int bewdOpt = state.PendingChoice.OptionCardIds.IndexOf(deckBewd.CardId);
        Assert.True(bewdOpt >= 0);
        engine.Apply(state, new ChooseCmd(0, bewdOpt));
        // 原青眼白龙仍在牌库，手牌多了一张复制
        Assert.Equal(Zone.Deck, deckBewd.Zone);
        Assert.Contains(state.Players[0].Hand, id => id != deckBewd.Id && state.GetEntity(id).CardId == deckBewd.CardId);

        // 太古的白石亡语：抽牌库顶的青眼白龙并使其获得 +2 生命与嘲讽；血腥魔兽人消灭友方随从后触发进化转盘
        var ancientStone = PutBoard(engine, state, 0, "太古的白石", 0);
        var orc = GiveHand(engine, state, 0, "血腥魔兽人");
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, orc.Id, SlotIndex: 1, TargetId: ancientStone.Id));

        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        int rolledIdx = state.PendingChoice.RolledOptionIndex;
        Assert.InRange(rolledIdx, 0, EvolveWheel.OptionCount - 1);
        var orcEvents = engine.Apply(state, new ChooseCmd(0, 0)); // 确认随机落格结果
        Assert.Null(state.PendingChoice);
        Assert.Contains(orcEvents, e => e is MinionEvolvedEvt me && me.EntityId == orc.Id && me.OptionIndex == rolledIdx);

        Assert.Equal(Zone.Hand, deckBewd.Zone);
        Assert.Equal(11, engine.GetMaxHealth(state, deckBewd)); // 9 + 2
        Assert.True(engine.HasKeyword(state, deckBewd, KeywordFlags.Taunt));

        // 青眼的贤士抉择 1：使所有位置的「青眼白龙」+2/+2（刚抽到手里的两张青眼白龙均受加成）
        var sage = GiveHand(engine, state, 0, "青眼的贤士");
        engine.Apply(state, new PlayCardCmd(0, sage.Id, SlotIndex: 2, ChooseIndex: 1));
        Assert.Equal(11, engine.GetAttack(state, deckBewd));
        Assert.Equal(13, engine.GetMaxHealth(state, deckBewd));

        // 青眼的少女亡语：从手牌召唤一张龙牌
        state.Players[0].Hand.Clear();
        state.Players[0].Hand.Add(deckBewd.Id);
        var maiden = PutBoard(engine, state, 0, "青眼的少女", 3);
        var enemyKill = GiveHand(engine, state, 0, "毁灭咒文-死亡终极咒");
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, enemyKill.Id, TargetId: maiden.Id));
        Assert.Equal(Zone.Board, deckBewd.Zone);
        Assert.Equal(3, deckBewd.SlotIndex); // 优先继承亡语随从的原槽位
    }

    [Fact]
    public void RedEyes_BurstStream_Kaibaman_PotOfGreed_GracefulCharity_And_AncientRules()
    {
        var (engine, state) = BlankBoard();

        // 强欲之壶：抽 2 过载 1
        GiveDeck(engine, state, 0, "青眼白龙");
        GiveDeck(engine, state, 0, "真红眼黑龙");
        var pot = GiveHand(engine, state, 0, "强欲之壶");
        engine.Apply(state, new PlayCardCmd(0, pot.Id));
        Assert.Equal(2, state.Players[0].Hand.Count);
        Assert.Equal(1, state.Players[0].OverloadNext);

        // 古之规则：随机召唤手牌中 1 张费用 > 4 的随从（待确认 #5）
        state.Players[0].Mana = 10;
        var rules = GiveHand(engine, state, 0, "古之规则");
        engine.Apply(state, new PlayCardCmd(0, rules.Id));
        Assert.Equal(1, state.Players[0].MinionSlots.Count(id => id != 0));
        Assert.Single(state.Players[0].Hand); // 另一张高费龙仍留在手牌

        // 真红眼黑龙登场：造成 6 点伤害
        state.Players[0].Mana = 10;
        var redEyes = GiveHand(engine, state, 0, "真红眼黑龙");
        engine.Apply(state, new PlayCardCmd(0, redEyes.Id, SlotIndex: 2, TargetId: state.Players[1].HeroEntityId));
        Assert.Equal(24, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));

        // 毁灭之爆裂疾风弹：控制龙随从时对所有敌人造成 1+2=3 点伤害
        var enemyAxe = PutBoard(engine, state, 1, "巨斧袭击者", 0);
        var stream = GiveHand(engine, state, 0, "毁灭之爆裂疾风弹");
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, stream.Id));
        Assert.Equal(1, engine.GetHealth(state, enemyAxe));
        Assert.Equal(21, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));

        // 海马侠攻击后抽一张龙牌
        var deckDragon = GiveDeck(engine, state, 0, "电气尾龙");
        var kaibaman = PutBoard(engine, state, 0, "海马侠", 3);
        engine.Apply(state, new AttackCmd(0, kaibaman.Id, enemyAxe.Id));
        Assert.Equal(Zone.Hand, deckDragon.Zone);

        // 天使的施舍：抽 3 张，选弃 2 张
        GiveDeck(engine, state, 0, "栗子球");
        GiveDeck(engine, state, 0, "精灵剑士");
        GiveDeck(engine, state, 0, "岩石巨兵");
        state.Players[0].Mana = 10;
        var charity = GiveHand(engine, state, 0, "天使的施舍");
        int handBefore = state.Players[0].Hand.Count - 1; // 扣除施舍自身
        engine.Apply(state, new PlayCardCmd(0, charity.Id));
        Assert.Equal(ChoiceKind.DiscardFromHand, state.PendingChoice!.Kind);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(ChoiceKind.DiscardFromHand, state.PendingChoice!.Kind);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Null(state.PendingChoice);
        Assert.Equal(handBefore + 3 - 2, state.Players[0].Hand.Count);
    }

    [Fact]
    public void SpellcasterPackage_ThousandKnives_DeathFinalSpell_And_Apprentice()
    {
        var (engine, state) = BlankBoard();

        // 黑魔术师(法伤+3) + 黑魔术少女(法术-2) + 熟练的黑魔术师(施法+1/+1)
        var dm = PutBoard(engine, state, 0, "黑魔术师", 0);
        var dmg = PutBoard(engine, state, 0, "黑魔术少女", 1);
        var skilled = PutBoard(engine, state, 0, "熟练的黑魔术师", 2);
        Assert.NotNull(dm); Assert.NotNull(dmg);

        var e1 = PutBoard(engine, state, 1, "岩石巨兵", 0); // 1/6
        var e2 = PutBoard(engine, state, 1, "精灵剑士", 1); // 2/3 圣盾

        // 千把刀：2费被少女减为0费；4 + 法伤3 = 7 点随机分配（破精灵剑士圣盾1 + 打死精灵剑士3 + 打岩石巨兵3 → 剩3血），且因控制魔法使获得回响复制
        var knives = GiveHand(engine, state, 0, "千把刀");
        Assert.Equal(0, engine.GetCost(state, knives));
        engine.Apply(state, new PlayCardCmd(0, knives.Id));

        Assert.Equal(3, engine.GetAttack(state, skilled)); // 熟练黑魔术师 +1/+1
        Assert.Equal(Zone.Graveyard, e2.Zone);
        Assert.Equal(3, engine.GetHealth(state, e1));
        Assert.Single(state.Players[0].Hand);
        Assert.True(state.GetEntity(state.Players[0].Hand[0]).IsEchoCopy);

        // 毁灭咒文-死亡终极咒：对剩 3 血的岩石巨兵造成 10+3=13 点伤害，溢出 10 点由敌方英雄承受
        var finalSpell = GiveHand(engine, state, 0, "毁灭咒文-死亡终极咒");
        engine.Apply(state, new PlayCardCmd(0, finalSpell.Id, TargetId: e1.Id));
        Assert.Equal(Zone.Graveyard, e1.Zone);
        Assert.Equal(20, engine.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId))); // 30 - 10 = 20

        // 见习魔术师：发现一张施放过的法术加入手牌
        var apprentice = GiveHand(engine, state, 0, "见习魔术师");
        engine.Apply(state, new PlayCardCmd(0, apprentice.Id, SlotIndex: 3));
        Assert.NotNull(state.PendingChoice);
        Assert.Contains(knives.CardId, state.PendingChoice!.OptionCardIds);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Null(state.PendingChoice);
    }

    [Fact]
    public void SkullKnight_Gaia_LightningStorm_ChangeOfHeart_MonsterReborn_Scapegoat_Kuriboh_Jinzo()
    {
        var (engine, state) = BlankBoard();

        // 1. 骷髅骑士亡语拼点：我方牌库青眼白龙(8费) > 敌方牌库栗子球(1费) → 骷髅骑士移回我方手牌
        GiveDeck(engine, state, 0, "青眼白龙");
        GiveDeck(engine, state, 1, "栗子球");
        var skull = PutBoard(engine, state, 0, "骷髅骑士", 0);
        var enemyKuriboh = PutBoard(engine, state, 1, "栗子球", 0); // 1/1 嘲讽，亡语 +3 护甲

        // 2. 暗黑骑士盖亚：登场消灭具有嘲讽的栗子球（触发栗子球亡语给敌方英雄 +3 护甲）
        var gaia = GiveHand(engine, state, 0, "暗黑骑士盖亚");
        engine.Apply(state, new PlayCardCmd(0, gaia.Id, SlotIndex: 1, TargetId: enemyKuriboh.Id));
        Assert.Equal(Zone.Graveyard, enemyKuriboh.Zone);
        Assert.Equal(3, state.GetEntity(state.Players[1].HeroEntityId).Armor);

        // 让骷髅骑士与敌方高攻同归于尽触发拼点回手
        var enemyBig = PutBoard(engine, state, 1, "电气尾龙", 1); // 7/6
        engine.Apply(state, new AttackCmd(0, skull.Id, enemyBig.Id));
        Assert.Equal(Zone.Hand, skull.Zone); // 拼点获胜移回手牌
        Assert.Equal(Zone.Graveyard, enemyBig.Zone);

        // 3. 闪电风暴 + 人造人-念力震慑者（超能）：测试全体 3 伤、双方法术 +1 费光环以及禁陷阱光环
        var jinzo = PutBoard(engine, state, 1, "人造人-念力震慑者", 2); // 5/6 嘲讽 超能，双方法术+1费，不能发动陷阱
        Assert.Contains("Psychic", Db.Value.FindByName("人造人-念力震慑者")!.Tribes);
        Assert.True(engine.AreTrapsDisabled(state, 0));
        Assert.True(engine.AreTrapsDisabled(state, 1));
        int jinzoTax = Db.Value.FindByName("人造人-念力震慑者")!.Effects[0].Actions[0].Amount!.Base;
        int jinzoHpBefore = engine.GetHealth(state, jinzo);
        var storm = GiveHand(engine, state, 0, "闪电风暴");
        Assert.Equal(3 + jinzoTax, engine.GetCost(state, storm));
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, storm.Id));
        Assert.Equal(jinzoHpBefore - 3, engine.GetHealth(state, jinzo));

        // 4. 心变：夺取敌方人造人的控制权
        state.Players[0].Mana = 10 + jinzoTax;
        var coh = GiveHand(engine, state, 0, "心变");
        engine.Apply(state, new PlayCardCmd(0, coh.Id, TargetId: jinzo.Id));
        Assert.Equal(0, jinzo.OwnerSeat);
        Assert.Equal(0, state.Players[1].MinionSlots[2]);

        // 5. 死者苏生：发现本局阵亡随从召唤并赋予突袭
        state.Players[0].Mana = 10;
        var reborn = GiveHand(engine, state, 0, "死者苏生");
        engine.Apply(state, new PlayCardCmd(0, reborn.Id));
        Assert.NotNull(state.PendingChoice);
        engine.Apply(state, new ChooseCmd(0, 0));
        int revivedId = state.Players[0].MinionSlots.First(id => id != 0 && id != gaia.Id && id != jinzo.Id);
        Assert.True(engine.HasKeyword(state, state.GetEntity(revivedId), KeywordFlags.Rush));

        // 6. 替罪羊：清空我方场地后召唤 4 只 1/1 嘲讽绵羊
        for (int i = 0; i < 5; i++) state.Players[0].MinionSlots[i] = 0;
        state.Players[0].Mana = 10;
        var scapegoat = GiveHand(engine, state, 0, "替罪羊");
        engine.Apply(state, new PlayCardCmd(0, scapegoat.Id));
        Assert.Equal(4, state.Players[0].MinionSlots.Count(id => id != 0));

        // 7. 待确认 #6：己方 5 个随从槽已满时仍可打出「心变」，目标随从归属我方后因槽满被消灭，亡语归我方触发！
        PutBoard(engine, state, 0, "岩石巨兵", 4); // 填满第 5 个槽
        var enemyKuriboh2 = PutBoard(engine, state, 1, "栗子球", 0); // 亡语：+3 护甲
        int myArmorBefore = state.GetEntity(state.Players[0].HeroEntityId).Armor;
        state.Players[0].Mana = 10;
        var cohFull = GiveHand(engine, state, 0, "心变");
        engine.Apply(state, new PlayCardCmd(0, cohFull.Id, TargetId: enemyKuriboh2.Id));
        Assert.Equal(Zone.Graveyard, enemyKuriboh2.Zone);
        Assert.Equal(0, enemyKuriboh2.OwnerSeat); // 控制权归属转移后的玩家
        Assert.Equal(myArmorBefore + 3, state.GetEntity(state.Players[0].HeroEntityId).Armor); // 栗子球亡语给我方加了 3 护甲！

        // 8. 强化流转规则：青眼的贤士可强化墓地中的青眼白龙(11/11)；死者苏生为「墓地→战场」逆向移动且未写明“保留强化”，复活时清除旧强化并获得突袭
        state.Players[0].Graveyard.Clear();
        state.Players[1].Graveyard.Clear();
        var deadBewd = engine.CreateCardEntity(state, Db.Value.FindByName("青眼白龙")!, 0, Zone.Graveyard);
        deadBewd.Damage = 9;
        state.Players[0].Graveyard.Add(deadBewd.Id);

        state.Players[0].MinionSlots[4] = 0; // 腾出 1 个空槽放贤士
        state.Players[0].Mana = 10;
        var sage = GiveHand(engine, state, 0, "青眼的贤士");
        engine.Apply(state, new PlayCardCmd(0, sage.Id, SlotIndex: 4, ChooseIndex: 1));
        Assert.Equal(11, engine.GetAttack(state, deadBewd)); // 墓地中的青眼白龙已获得 +2/+2！

        state.Players[0].MinionSlots[0] = 0; // 腾出 1 个空槽供复活
        state.Players[0].Mana = 10;
        var reborn2 = GiveHand(engine, state, 0, "死者苏生");
        engine.Apply(state, new PlayCardCmd(0, reborn2.Id));
        Assert.Single(state.PendingChoice!.OptionEntityIds);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Equal(Zone.Board, deadBewd.Zone);
        Assert.Equal(9, engine.GetAttack(state, deadBewd)); // 逆向移动清除墓地旧强化，回归 9/9 + 突袭
        Assert.Equal(9, engine.GetHealth(state, deadBewd));
        Assert.True(engine.HasKeyword(state, deadBewd, KeywordFlags.Rush));
    }

    [Fact]
    public void Traps_And_SwordsOfRevealingLight_And_HeroPowers()
    {
        var (engine, state) = BlankBoard();
        GiveDeck(engine, state, 0, "巨斧袭击者");
        GiveDeck(engine, state, 1, "巨斧袭击者");
        GiveDeck(engine, state, 0, "巨斧袭击者");
        GiveDeck(engine, state, 1, "巨斧袭击者");

        // 1. 海马新英雄技能：直到回合结束，所有友方随从 +1 攻击（无目标）；武藤游戏新英雄技能：造成 1 点法术伤害（受法术伤害加成）
        var myDragon = PutBoard(engine, state, 0, "电气尾龙", 0); // 7/6 龙
        var myWarrior = PutBoard(engine, state, 0, "巨斧袭击者", 1); // 4/4 战士
        Assert.NotNull(engine.Validate(state, new HeroPowerCmd(0, myWarrior.Id))); // 群体技能不指定目标
        engine.Apply(state, new HeroPowerCmd(0, 0));
        Assert.Equal(8, engine.GetAttack(state, myDragon));
        Assert.Equal(5, engine.GetAttack(state, myWarrior));
        state.Players[0].MinionSlots[1] = 0;
        myWarrior.Zone = Zone.Removed;

        // 我方埋伏「魔法筒」与「神圣防护罩-反射镜力-」，并挂上「光之护封剑」
        state.Players[0].Mana = 10;
        var cylinder = GiveHand(engine, state, 0, "魔法筒");
        var mirror = GiveHand(engine, state, 0, "神圣防护罩-反射镜力-");
        var swords = GiveHand(engine, state, 0, "光之护封剑");
        engine.Apply(state, new PlayCardCmd(0, cylinder.Id, SlotIndex: 0));
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, mirror.Id, SlotIndex: 1));
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, swords.Id, SlotIndex: 2));

        // 结束回合：海马的本回合 +1 攻击到期（8 → 7），轮到敌方（武藤游戏）回合
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(7, engine.GetAttack(state, myDragon));
        // 敌方回合才到场，避免被刚结束的我方回合触发的护封剑冻结。
        var enemyM1 = PutBoard(engine, state, 1, "巨斧袭击者", 0); // 4/4
        var enemyM2 = PutBoard(engine, state, 1, "电气尾龙", 1);   // 7/6
        var enemyDm = PutBoard(engine, state, 1, "黑魔术师", 3);   // 法术伤害 +3，验证武藤游戏技能造成 1+3=4 点法术伤害！

        // 武藤游戏对我方电气尾龙(7/6)使用英雄技能：造成 1 + 法强 3 = 4 点法术伤害（6 → 2）
        state.Players[1].Mana = 10;
        engine.Apply(state, new HeroPowerCmd(1, myDragon.Id));
        Assert.Equal(2, engine.GetHealth(state, myDragon));
        state.Players[1].MinionSlots[3] = 0;
        enemyDm.Zone = Zone.Removed;

        // 敌方第 1 次攻击我方英雄：先触发先入场的「魔法筒」，重定向到敌方自身阵营（不浪费反射镜力！）
        engine.Apply(state, new AttackCmd(1, enemyM1.Id, state.Players[0].HeroEntityId));
        Assert.Equal(Zone.Graveyard, cylinder.Zone);
        Assert.Equal(Zone.SpellZone, mirror.Zone); // 反射镜力保留！
        Assert.Equal(30, engine.GetHealth(state, state.GetEntity(state.Players[0].HeroEntityId)));

        // 敌方第 2 个随从 (7/6) 攻击我方英雄：触发「反射镜力」，我方英雄免伤，敌方全体随从受 7 点伤害全灭！
        if (enemyM2.Zone == Zone.Board && engine.GetHealth(state, enemyM2) > 0)
        {
            engine.Apply(state, new AttackCmd(1, enemyM2.Id, state.Players[0].HeroEntityId));
            Assert.Equal(Zone.Graveyard, mirror.Zone);
            Assert.Equal(30, engine.GetHealth(state, state.GetEntity(state.Players[0].HeroEntityId)));
            Assert.Equal(Zone.Graveyard, enemyM2.Zone);
        }

        // 掉耐久不冻结；仅拥有者回合结束时冻结。
        var enemyM3 = PutBoard(engine, state, 1, "岩石巨兵", 2);
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(2, swords.Durability);
        Assert.False(enemyM3.IsFrozen);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.True(enemyM3.IsFrozen);
    }

    [Fact]
    public void GreedyAgent_1000SelfPlayGames_CompleteCleanlyAndDeterministically()
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var agent = new GreedyAgent();

        var pool = db.All.Where(c => c.Collectible && !c.IsFusion).ToList();
        List<string> MakeDeck(int s)
        {
            var rng = new DeterministicRng((ulong)s);
            var d = new List<string>(30);
            var cnt = new Dictionary<string, int>(StringComparer.Ordinal);
            while (d.Count < 30)
            {
                var c = pool[rng.NextInt(pool.Count)];
                int max = c.Rarity == Rarity.Legendary ? 1 : 2;
                cnt.TryGetValue(c.Id, out int cur);
                if (cur >= max) continue;
                cnt[c.Id] = cur + 1;
                d.Add(c.Id);
            }
            return d;
        }

        var heroes = new[] { "H-KAIBA", "H-YUGI", "H-JOEY" };
        const int games = 1000;
        for (int g = 0; g < games; g++)
        {
            ulong seed = (ulong)(g + 1) * 0xBF58476D1CE4E5B9UL;
            var d0 = MakeDeck(g * 2 + 1);
            var d1 = MakeDeck(g * 2 + 2);
            string h0 = heroes[g % heroes.Length];
            string h1 = heroes[(g + 1) % heroes.Length];
            var state = GameEngine.Create1v1(db, seed, h0, d0, h1, d1);

            // 第 0 局验证完整对局同种子复跑哈希百分百一致
            GameState? replay = g == 0 ? state.Clone() : null;
            int steps = 0;

            while (state.Phase != GamePhase.GameOver)
            {
                Assert.True(++steps < 2500, $"AI 第 {g} 局超过 2500 步未结束");

                int actingSeat;
                if (state.Phase == GamePhase.Mulligan)
                    actingSeat = !state.Players[0].MulliganDone ? 0 : 1;
                else if (state.PendingChoice != null)
                    actingSeat = state.PendingChoice.Seat;
                else
                    actingSeat = state.CurrentTeam; // 1v1 下 team == seat

                var cmd = agent.Decide(engine, state, actingSeat);
                engine.Apply(state, cmd);

                if (replay != null)
                {
                    var replayCmd = agent.Decide(engine, replay, actingSeat);
                    Assert.Equal(
                        System.Text.Json.JsonSerializer.Serialize(cmd),
                        System.Text.Json.JsonSerializer.Serialize(replayCmd));
                    engine.Apply(replay, replayCmd);
                    Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(replay));
                }
            }

            Assert.NotNull(state.WinningTeam);
        }
    }
}
