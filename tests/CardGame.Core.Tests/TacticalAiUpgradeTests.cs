using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.AI;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using Xunit;

namespace CardGame.Core.Tests;

public class TacticalAiUpgradeTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static CardDatabase LoadFullDb()
    {
        string dataDir = Path.Combine(RepoRoot(), "godot", "data");
        var files = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(files.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    }

    private static GameState CreateEmptyMainBoard(CardDatabase db, out GameEngine eng, string hero0 = "H-KAIBA", string hero1 = "H-YUGI", ulong seed = 42UL)
    {
        eng = new GameEngine(db);
        var filler = Enumerable.Repeat("S1-039", 30).ToList();
        var st = GameEngine.Create1v1(db, seed, hero0, filler, hero1, filler, firstTeam: 0);
        eng.Apply(st, new MulliganCmd(0));
        eng.Apply(st, new MulliganCmd(1));
        st.Players[0].Hand.Clear();
        st.Players[1].Hand.Clear();
        st.Players[0].Mana = 10;
        st.Players[0].MaxMana = 10;
        st.Players[0].HeroPowerUsedThisTurn = true;
        return st;
    }

    [Fact]
    public void GracefulDice_NeverTargetsEnemyMinion_EvenWithHighMistakeRateAndNoFriendlyMinions()
    {
        var db = LoadFullDb();
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var st = CreateEmptyMainBoard(db, out var eng, seed: seed);
            // 敌方站场 1 只怪，我方空场且手握「天使的骰子」与「D2护盾」
            var enemyMinion = eng.CreateCardEntity(st, db.FindByName("精灵剑士")!, 1, Zone.Board);
            enemyMinion.SlotIndex = 2;
            st.Players[1].MinionSlots[2] = enemyMinion.Id;

            var dice = eng.CreateCardEntity(st, db.FindByName("天使的骰子")!, 0, Zone.Hand);
            var d2 = eng.CreateCardEntity(st, db.FindByName("D2护盾")!, 0, Zone.Hand);
            st.Players[0].Hand.Add(dice.Id);
            st.Players[0].Hand.Add(d2.Id);

            // 即使失误率拉高到 80%，也绝不允许把天使的骰子或 D2护盾贴给对手随从！
            var clumsyAi = new RogueAiAgent(new AiProfile { MistakePercent = 80 }, seed * 997UL);
            var cmd = clumsyAi.Decide(eng, st, 0);
            Assert.IsType<EndTurnCmd>(cmd);
        }
    }

    [Fact]
    public void GracefulDice_TargetsFriendlyMinion_WhenBothSidesHaveMinions()
    {
        var db = LoadFullDb();
        var st = CreateEmptyMainBoard(db, out var eng, seed: 2026UL);

        var myMinion = eng.CreateCardEntity(st, db.FindByName("宝贝龙")!, 0, Zone.Board);
        myMinion.SlotIndex = 2;
        myMinion.SummonedThisTurn = true;
        st.Players[0].MinionSlots[2] = myMinion.Id;

        var enemyMinion = eng.CreateCardEntity(st, db.FindByName("蓝宝石龙")!, 1, Zone.Board);
        enemyMinion.SlotIndex = 2;
        st.Players[1].MinionSlots[2] = enemyMinion.Id;

        var dice = eng.CreateCardEntity(st, db.FindByName("天使的骰子")!, 0, Zone.Hand);
        st.Players[0].Hand.Add(dice.Id);

        var ai = new GreedyAgent();
        var cmd = ai.Decide(eng, st, 0);
        var play = Assert.IsType<PlayCardCmd>(cmd);
        Assert.Equal(dice.Id, play.EntityId);
        Assert.Equal(myMinion.Id, play.TargetId);
    }

    [Fact]
    public void KuribohOnEnemyBoard_AiClearsTauntInsteadOfFreezingUp()
    {
        var db = LoadFullDb();
        var st = CreateEmptyMainBoard(db, out var eng, seed: 77UL);

        // 敌方站场 1/1 栗子球（甚至还带着「华丽谢幕」亡语翻倍 = +6 护甲！）
        st.Players[1].RelicIds.Add("R-02");
        var kuriboh = eng.CreateCardEntity(st, db.FindByName("栗子球")!, 1, Zone.Board);
        kuriboh.SlotIndex = 2;
        st.Players[1].MinionSlots[2] = kuriboh.Id;

        // 我方站场 4/1 杀手熊猫 + 5/5 蓝宝石龙（旧版 AI 因心疼 4/1 换 1/1 且嫌弃对方加甲，会直接按结束回合发呆！）
        var panda = eng.CreateCardEntity(st, db.FindByName("杀手熊猫")!, 0, Zone.Board);
        panda.SlotIndex = 1;
        panda.SummonedThisTurn = false;
        st.Players[0].MinionSlots[1] = panda.Id;

        var dragon = eng.CreateCardEntity(st, db.FindByName("蓝宝石龙")!, 0, Zone.Board);
        dragon.SlotIndex = 3;
        dragon.SummonedThisTurn = false;
        st.Players[0].MinionSlots[3] = dragon.Id;

        var ai = new GreedyAgent();
        int safety = 0;
        while (st.Phase == GamePhase.Main && st.CurrentTeam == 0 && ++safety < 6)
        {
            var cmd = ai.Decide(eng, st, 0);
            if (cmd is EndTurnCmd) break;
            eng.Apply(st, cmd);
        }

        // 栗子球必须被当回合解掉，且剩余攻击力成功打到敌方英雄脸上！
        Assert.Equal(0, st.Players[1].MinionSlots[2]);
        Assert.True(panda.AttacksThisTurn > 0 && dragon.AttacksThisTurn > 0);
    }

    [Fact]
    public void ExodiaAi_NeverPlaysMorphingJarOrOverdraws_AndWinsCleanly()
    {
        var db = LoadFullDb();
        var st = CreateEmptyMainBoard(db, out var eng, hero0: "H-YUGI", seed: 888UL);

        // 模拟第 8 关法老王：每回合额外抽 1 张牌（共抽 2 张），1 费抽 1 技能可用
        st.Players[0].SpecialRules.Add(new BattleSpecialRule { Kind = BattleSpecialRuleKind.ExtraDrawPerTurn, Amount = 1 });
        st.Players[0].CustomHeroPower = new HeroPowerDef
        {
            Name = "千年智慧",
            Cost = 1,
            Passive = false,
            Text = "抽1张牌。",
            Effects = new()
            {
                new Effects.EffectDef
                {
                    Trigger = new() { Effects.Trigger.HeroPower },
                    Actions = new() { new Effects.ActionDef { Op = Effects.ActionOp.Draw, Count = 1 } },
                },
            },
        };
        st.Players[0].HeroPowerUsedThisTurn = false;

        // 牌库顶是最后一块缺件「左足」；手牌已有头 + 三肢 + 变形壶 + 手牌抹杀 + 3 张高费牌（共 9 张手牌！）
        st.Players[0].Deck.Clear();
        var leftLeg = eng.CreateCardEntity(st, db.FindByName("被封印者的左足")!, 0, Zone.Deck);
        st.Players[0].Deck.Add(leftLeg.Id);
        for (int i = 0; i < 5; i++)
            st.Players[0].Deck.Add(eng.CreateCardEntity(st, db.FindByName("岩石巨兵")!, 0, Zone.Deck).Id);

        string[] handNames =
        {
            "被封印的艾克佐迪亚",
            "被封印者的右臂",
            "被封印者的左臂",
            "被封印者的右足",
            "变形壶",
            "手牌抹杀",
            "光之护封剑",
            "光之护封剑",
            "千年盾",
        };
        foreach (var nm in handNames)
            st.Players[0].Hand.Add(eng.CreateCardEntity(st, db.FindByName(nm)!, 0, Zone.Hand).Id);

        var ai = new GreedyAgent();
        int step = 0;
        while (st.Phase == GamePhase.Main && st.CurrentTeam == 0 && ++step < 8)
        {
            var cmd = ai.Decide(eng, st, 0);
            if (cmd is PlayCardCmd pc)
            {
                string playedName = eng.GetCardDef(st.GetEntity(pc.EntityId).CardId).Name;
                Assert.NotEqual("变形壶", playedName);
                Assert.NotEqual("手牌抹杀", playedName);
            }
            if (cmd is EndTurnCmd) break;
            eng.Apply(st, cmd);
        }

        // AI 应先腾出手牌再抽左足并拍下艾克佐迪亚直接本回合获胜！
        Assert.Equal(GamePhase.GameOver, st.Phase);
        Assert.Equal(0, st.WinningTeam);
    }

    [Fact]
    public void HarpieHarpist_ChoosesColumnOppositeEnemyBossMinion()
    {
        var db = LoadFullDb();
        var st = CreateEmptyMainBoard(db, out var eng, seed: 314UL);

        // 敌方 0 号边角列站着 12/12 巨神兵 + 1 张盖伏陷阱；我方 2 号列有 1 只鹰身女郎可回手
        var obelisk = eng.CreateCardEntity(st, db.FindByName("欧贝利斯克之巨神兵")!, 1, Zone.Board);
        obelisk.SlotIndex = 0;
        st.Players[1].MinionSlots[0] = obelisk.Id;

        var myHarpie = eng.CreateCardEntity(st, db.FindByName("鹰身女郎")!, 0, Zone.Board);
        myHarpie.SlotIndex = 2;
        myHarpie.SummonedThisTurn = true;
        st.Players[0].MinionSlots[2] = myHarpie.Id;

        var harpist = eng.CreateCardEntity(st, db.FindByName("鹰身竖琴师")!, 0, Zone.Hand);
        st.Players[0].Hand.Add(harpist.Id);

        var ai = new GreedyAgent();
        var cmd = ai.Decide(eng, st, 0);
        var play = Assert.IsType<PlayCardCmd>(cmd);
        Assert.Equal(harpist.Id, play.EntityId);
        // 必须精准落位在 0 号槽（对准巨神兵所在列），而非死板固定在 2 号中心槽！
        Assert.Equal(0, play.SlotIndex);
    }

    private static RogueCatalog LoadRogueCatalog()
    {
        string rDir = Path.Combine(RepoRoot(), "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    }

    [Fact]
    public void PassiveHeroPowers_And_ConditionalHeroPowers_ExecuteExactlyAsDesigned()
    {
        var db = LoadFullDb();
        var cat = LoadRogueCatalog();
        Assert.Empty(cat.Validate(db));

        // 1. E-06-A 念力封魔统帅·索加：敌方法术+2费，且敌方无法发动陷阱
        {
            var jinzoBoss = cat.GetEnemy("E-06-A");
            var st = CreateEmptyMainBoard(db, out var eng);
            st.Players[1].CustomHeroPower = jinzoBoss.HeroPower;
            var pot = eng.CreateCardEntity(st, db.FindByName("强欲之壶")!, 0, Zone.Hand);
            st.Players[0].Hand.Add(pot.Id);
            Assert.Equal(pot.BaseCost + 2, eng.GetCost(st, pot));
            Assert.True(eng.AreTrapsDisabled(st, 0));
            Assert.False(eng.AreTrapsDisabled(st, 1));
        }

        // 2. E-04-B 暴走：双方随从登场时受到 1 点伤害
        {
            var rampageBoss = cat.GetEnemy("E-04-B");
            var st = CreateEmptyMainBoard(db, out var eng);
            st.Players[1].CustomHeroPower = rampageBoss.HeroPower;
            var summoned = eng.CreateCardEntity(st, db.FindByName("巨斧袭击者")!, 0, Zone.Board);
            summoned.SlotIndex = 0;
            st.Players[0].MinionSlots[0] = summoned.Id;
            var summonEvts = new List<GameEvent>();
            eng.Effects.OnMinionSummoned(st, summoned, summonEvts);
            eng.Effects.RunQueue(st, summonEvts);
            Assert.Equal(1, summoned.Damage);
        }

        // 3. E-03-B 长眠诅咒：对手（我方）的亡语无效，自己的亡语不受影响
        {
            var curseBoss = cat.GetEnemy("E-03-B");
            var st = CreateEmptyMainBoard(db, out var eng);
            st.Players[1].CustomHeroPower = curseBoss.HeroPower;
            Assert.True(eng.IsDeathrattleSuppressed(st, 0));
            Assert.False(eng.IsDeathrattleSuppressed(st, 1));
        }

        // 4. E-07-C 挽歌：被动技能，不能主动发动；任意一方随从死亡时触发进化
        {
            var elegyBoss = cat.GetEnemy("E-07-C");
            var st = CreateEmptyMainBoard(db, out var eng, hero0: elegyBoss.HeroId);
            st.Players[0].CustomHeroPower = elegyBoss.HeroPower;
            st.CurrentTeam = 0;
            st.Players[0].TurnEnded = false;
            Assert.True(elegyBoss.HeroPower!.Passive);
            Assert.NotNull(eng.Validate(st, new HeroPowerCmd(0)));
        }

        // 5. E-08-A 超融合：允许把对手场上的随从当融合素材
        {
            var fusionBoss = cat.GetEnemy("E-08-A");
            var st = CreateEmptyMainBoard(db, out var eng);
            st.Players[1].CustomHeroPower = fusionBoss.HeroPower;
            st.CurrentTeam = 1;
            st.Players[1].TurnEnded = false;
            var mine = eng.CreateCardEntity(st, db.FindByName("时间魔术师")!, 1, Zone.Board);
            mine.SlotIndex = 0;
            st.Players[1].MinionSlots[0] = mine.Id;
            var enemyMat = eng.CreateCardEntity(st, db.FindByName("宝贝龙")!, 0, Zone.Board);
            enemyMat.SlotIndex = 0;
            st.Players[0].MinionSlots[0] = enemyMat.Id;
            var fusionCard = eng.CreateCardEntity(st, db.FindByName("千年龙")!, 1, Zone.ExtraDeck);
            st.Players[1].ExtraDeck.Add(fusionCard.Id);
            Assert.Null(eng.Validate(st, new FusionSummonCmd(1, fusionCard.Id, new[] { mine.Id, enemyMat.Id }, 0, 0, 0)));
        }
    }

    [Fact]
    public void All24S2RogueEnemies_FullBattleSimulations_ZeroIllegalMovesOrCrashes()
    {
        var db = LoadFullDb();
        var cat = LoadRogueCatalog();
        Assert.Equal(24, cat.Enemies.Count);

        // 验证「尽量少用开局站怪」设计约束：24 名敌人中仅终焉海马自带 1 只 0/2 白石龙蛋
        int startWithMinionEnemies = cat.Enemies.Count(e => e.SpecialRules.Any(r => r.Kind == BattleSpecialRuleKind.StartWithMinion));
        Assert.Equal(1, startWithMinionEnemies);
        Assert.Equal("E-08-A", cat.Enemies.Single(e => e.SpecialRules.Any(r => r.Kind == BattleSpecialRuleKind.StartWithMinion)).Id);

        string[] samplePlayerCards =
        {
            "精灵剑士", "鹰身少女", "强袭翼龙", "冲锋陷阵的队长", "火焰操纵者",
            "岩石巨兵", "水魔道士", "传说的剑豪", "蓝宝石龙", "强欲之壶",
            "闪电风暴", "火球", "落穴", "炸裂装甲", "诅咒之龙"
        };

        var eng = new GameEngine(db);
        int idx = 0;
        foreach (var enemy in cat.Enemies)
        {
            idx++;
            int playerDeckSize = enemy.Deck.Count;
            var playerDeck = Enumerable.Range(0, playerDeckSize)
                .Select(i => db.FindByName(samplePlayerCards[i % samplePlayerCards.Length])!.Id)
                .ToList();
            var playerExtra = new[] { db.FindByName("炎之剑士")!.Id };
            int[] floorHp = { 0, 12, 16, 20, 26, 30, 34, 38, 42 };
            int playerHp = floorHp[enemy.Floor];

            ulong seed = 9000UL + (ulong)(idx * 37);
            var st = GameEngine.CreateGame(db, seed, new[]
            {
                new SeatSetup(0, 0, "H-KAIBA", playerDeck, playerExtra, HeroHealthOverride: playerHp),
                new SeatSetup(1, 1, enemy.HeroId, enemy.Deck, enemy.ExtraDeck,
                    HeroHealthOverride: enemy.HeroHealth,
                    HeroPowerOverride: enemy.HeroPower,
                    SpecialRules: enemy.SpecialRules,
                    RelicIds: enemy.RelicIds),
            }, new RulesConfig { ExtraDeckSize = Math.Max(10, enemy.ExtraDeck.Count) });

            var pAgent = new GreedyAgent();
            var eAgent = new RogueAiAgent(enemy.AiProfile, seed ^ 0x55AA55AAUL);
            int steps = 0;
            while (st.Phase != GamePhase.GameOver && ++steps < 600)
            {
                if (st.PendingChoice is { } pendingPick)
                {
                    eng.Apply(st, new ChooseCmd(pendingPick.Seat, 0));
                    continue;
                }
                int seat = st.Phase == GamePhase.Mulligan ? (st.Players[0].MulliganDone ? 1 : 0) : st.CurrentTeam;
                var cmd = seat == 0
                    ? pAgent.Decide(eng, st, seat)
                    : eAgent.Decide(eng, st, seat);
                eng.Apply(st, cmd);
            }

            Assert.True(st.Phase == GamePhase.GameOver, $"敌人 {enemy.Id}({enemy.Name}) 对局在 600 步内未正常结束");
        }
    }

    [Fact]
    public void Floor8ExodiaBoss_GenuinelyAssemblesExodiaInFullGames()
    {
        var db = LoadFullDb();
        var cat = LoadRogueCatalog();
        var exodiaBoss = cat.GetEnemy("E-08-C");

        string[] midrangeDeckNames =
        {
            "精灵剑士", "精灵剑士", "见习魔术师", "见习魔术师", "岩石巨兵", "岩石巨兵",
            "熟练的黑魔术师", "熟练的黑魔术师", "宝贝龙", "宝贝龙", "水魔道士", "水魔道士",
            "魔术女武神", "魔术女武神", "蓝宝石龙", "蓝宝石龙", "传说的剑豪", "传说的剑豪",
            "千年盾", "千年盾", "诅咒之龙", "诅咒之龙", "强欲之壶", "强欲之壶",
            "落穴", "落穴", "炸裂装甲", "炸裂装甲", "光之护封剑", "死者苏生"
        };
        var playerDeck = midrangeDeckNames.Select(n => db.FindByName(n)!.Id).ToList();
        var eng = new GameEngine(db);
        int exodiaOtkWins = 0;

        for (ulong seed = 101; seed <= 108; seed++)
        {
            var st = GameEngine.CreateGame(db, seed, new[]
            {
                new SeatSetup(0, 0, "H-YUGI", playerDeck, null, HeroHealthOverride: 40),
                new SeatSetup(1, 1, exodiaBoss.HeroId, exodiaBoss.Deck, exodiaBoss.ExtraDeck,
                    HeroHealthOverride: exodiaBoss.HeroHealth,
                    HeroPowerOverride: exodiaBoss.HeroPower,
                    SpecialRules: exodiaBoss.SpecialRules,
                    RelicIds: exodiaBoss.RelicIds),
            }, new RulesConfig { ExtraDeckSize = Math.Max(10, exodiaBoss.ExtraDeck.Count) });

            var pAgent = new GreedyAgent();
            var eAgent = new RogueAiAgent(exodiaBoss.AiProfile, seed * 131UL);
            int steps = 0;
            while (st.Phase != GamePhase.GameOver && ++steps < 600)
            {
                if (st.PendingChoice is { } pendingPick)
                {
                    eng.Apply(st, new ChooseCmd(pendingPick.Seat, 0));
                    continue;
                }
                int seat = st.Phase == GamePhase.Mulligan ? (st.Players[0].MulliganDone ? 1 : 0) : st.CurrentTeam;
                var cmd = seat == 0 ? pAgent.Decide(eng, st, seat) : eAgent.Decide(eng, st, seat);
                eng.Apply(st, cmd);
            }

            Assert.Equal(GamePhase.GameOver, st.Phase);
            int p0Hp = eng.GetHealth(st, st.GetEntity(st.Players[0].HeroEntityId));
            if (st.WinningTeam == 1 && p0Hp > 0)
                exodiaOtkWins++;
        }

        // 在 8 局标准中速对抗中，老艾 Boss 必须稳定打出多局真正的「五尸块齐聚特殊胜利」！
        Assert.True(exodiaOtkWins >= 4, $"第 8 关艾克佐迪亚在 8 局测试中仅特殊获胜 {exodiaOtkWins} 局，未达预期威胁度");
    }
}
