using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.AI;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.Tests;

public class RogueModeTests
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
        var files = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(files.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    });

    private static readonly Lazy<RogueCatalog> Catalog = new(() =>
    {
        string rDir = Path.Combine(RepoRoot(), "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    });

    private static (GameEngine Engine, GameState State) SetupBoard(
        IReadOnlyList<string>? relics0 = null,
        IReadOnlyList<string>? relics1 = null,
        int hp0 = 30,
        int hp1 = 30,
        string hero0 = "H-YUGI",
        string hero1 = "H-KAIBA",
        IReadOnlyList<string>? extra0 = null,
        int firstTeam = 0,
        bool startInMain = true)
    {
        var filler = Enumerable.Repeat(Db.Value.FindByName("精灵剑士")!.Id, 10).ToArray();
        var seats = new[]
        {
            new SeatSetup(0, 0, hero0, filler, extra0, HeroHealthOverride: hp0, RelicIds: relics0),
            new SeatSetup(1, 1, hero1, filler, null, HeroHealthOverride: hp1, RelicIds: relics1),
        };
        var state = GameEngine.CreateGame(Db.Value, 20261129UL, seats, firstTeam: firstTeam);
        var engine = new GameEngine(Db.Value);
        if (startInMain)
        {
            engine.Apply(state, new MulliganCmd(0));
            engine.Apply(state, new MulliganCmd(1));
            state.Players[0].Mana = 10;
            state.Players[0].MaxMana = 10;
            state.Players[1].Mana = 10;
            state.Players[1].MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity GiveHand(GameEngine eng, GameState st, int seat, string name)
    {
        var ent = eng.CreateCardEntity(st, eng.Db.FindByName(name)!, seat, Zone.Hand);
        st.Players[seat].Hand.Add(ent.Id);
        return ent;
    }

    private static Entity PutBoard(GameEngine eng, GameState st, int seat, string name, int slot)
    {
        var ent = eng.CreateCardEntity(st, eng.Db.FindByName(name)!, seat, Zone.Board);
        st.Players[seat].MinionSlots[slot] = ent.Id;
        ent.SlotIndex = slot;
        ent.PlayOrder = st.NextPlayOrder++;
        ent.SummonedThisTurn = false;
        return ent;
    }

    [Fact]
    public void AscensionUnlocksPerHero_AndRecognizesPreviousClears()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var meta = RogueRunController.DeserializeMeta("""{"clearedHeroIds":["H-YUGI"]}""");
        Assert.Equal(1, meta.GetUnlockedAscension("H-YUGI"));
        Assert.Equal(0, meta.GetUnlockedAscension("H-KAIBA"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.StartNewRun("H-KAIBA", 42, 1, meta));

        for (int level = 0; level <= 4; level++)
        {
            var run = ctrl.StartNewRun("H-KAIBA", 42, level, meta);
            Assert.Equal(level, RogueRunController.DeserializeRun(RogueRunController.SerializeRun(run))!.Ascension);
            ctrl.RecordRunToMeta(run, meta, victory: false);
            Assert.Equal(level, meta.GetUnlockedAscension("H-KAIBA"));
            ctrl.RecordRunToMeta(run, meta, victory: true);
            Assert.Equal(Math.Min(level + 1, 4), meta.GetUnlockedAscension("H-KAIBA"));
            Assert.Equal(1, meta.GetUnlockedAscension("H-YUGI"));
        }
        ctrl.RecordRunToMeta(ctrl.StartNewRun("H-KAIBA", 42), meta, victory: true);
        meta = RogueRunController.DeserializeMeta(RogueRunController.SerializeMeta(meta));
        Assert.Equal(4, meta.GetUnlockedAscension("H-KAIBA"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ctrl.StartNewRun("H-KAIBA", 42, 5, meta));
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(4, 5)]
    [InlineData(5, 10)]
    [InlineData(8, 10)]
    public void AscensionEnemyHealthUsesCurrentFloorAndStacksWithHigherLevels(int floor, int bonus)
    {
        var (ctrl, run) = PrepareAscensionRun(4);
        var (state, enemy) = PrepareAscensionBattle(ctrl, run, floor);
        var engine = new GameEngine(Db.Value);
        var hero = state.GetEntity(state.Players[1].HeroEntityId);
        Assert.Equal(enemy.HeroHealth + bonus, engine.GetMaxHealth(state, hero));
        Assert.Equal(enemy.HeroHealth + bonus, engine.GetHealth(state, hero));
        Assert.True(state.Config.RogueOpeningCurse);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 7)]
    public void OpeningCurseCannotBeMulliganed_AndDamagesOnlyWhileInHand(int firstTeam, int floor)
    {
        var db = Db.Value;
        var starter = Db.Value.All.Where(card => card.Collectible && !card.IsFusion).Take(10).Select(card => card.Id).ToArray();
        var config = new RulesConfig { RogueFloor = floor, RogueOpeningCurse = true };
        var state = GameEngine.Create1v1(db, 42, "H-KAIBA", starter, "H-YUGI", starter, config, firstTeam: firstTeam);
        var engine = new GameEngine(db);
        const string curseId = RogueAscension.CurseCardId;
        var definition = db.Get(curseId);
        Assert.Equal(0, definition.Cost);
        Assert.Equal(SpellKind.Normal, definition.SpellKind);
        Assert.False(definition.Collectible);
        Assert.DoesNotContain(state.Entities, entity => entity.CardId == curseId);
        engine.Apply(state, new MulliganCmd(0));
        Assert.DoesNotContain(state.Entities, entity => entity.CardId == curseId);
        engine.Apply(state, new MulliganCmd(1));
        Assert.Equal(1, state.TurnNumber);
        var player = state.Players[0];
        var curse = Assert.Single(player.Hand.Select(state.GetEntity), entity => entity.CardId == curseId);
        Assert.Equal(floor, engine.GetCost(state, curse));
        var hero = state.GetEntity(player.HeroEntityId);
        int initialHealth = engine.GetHealth(state, hero);
        if (firstTeam == 1) engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(initialHealth, engine.GetHealth(state, hero));

        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(initialHealth - 3, engine.GetHealth(state, hero));
        engine.Apply(state, new EndTurnCmd(1));
        Assert.Equal(initialHealth - 3, engine.GetHealth(state, hero));
        player.Mana = floor - 1;
        Assert.NotNull(engine.Validate(state, new PlayCardCmd(0, curse.Id)));
        player.Mana = floor;
        engine.Apply(state, new PlayCardCmd(0, curse.Id));
        Assert.Equal(0, player.Mana);
        Assert.Equal(Zone.Graveyard, curse.Zone);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(initialHealth - 3, engine.GetHealth(state, hero));
        Assert.Single(state.Entities, entity => entity.CardId == curseId);
    }

    [Theory]
    [InlineData(3, 2, 0)]
    [InlineData(2, 3, 0)]
    [InlineData(3, 3, 5)]
    public void AscensionRecoveryPreservesUnhealedDamageIntoNextBattle(int level, int floor, int carry)
    {
        var (ctrl, run) = PrepareAscensionRun(level);
        run.OwnedRelicIds.Add("R-06"); // 健壮在伤害带入之前增加新一局生命上限。
        var (state, _) = PrepareAscensionBattle(ctrl, run, floor);
        var engine = new GameEngine(Db.Value);
        state.GetEntity(state.Players[0].HeroEntityId).Damage = 11;
        engine.Apply(state, new ConcedeCmd(1));
        ctrl.CompleteBattle(run, engine, state);
        Assert.Equal(carry, run.CarriedDamage);
        run = RogueRunController.DeserializeRun(RogueRunController.SerializeRun(run))!;
        var (next, _) = PrepareAscensionBattle(ctrl, run, floor + 1);
        var nextHero = next.GetEntity(next.Players[0].HeroEntityId);
        int max = RunState.GetHeroBaseHealth(floor + 1) * 2;
        Assert.Equal(max, engine.GetMaxHealth(next, nextHero));
        Assert.Equal(max - carry, engine.GetHealth(next, nextHero));
    }

    [Fact]
    public void AscensionFourReducesStartingDuplicateAndVictoryDp()
    {
        var (ctrl, run) = PrepareAscensionRun(4);
        var normal = ctrl.StartNewRun(run.HeroId, run.Seed);
        Assert.Equal(normal.DuelPoints * 3 / 4, run.DuelPoints);
        var duplicate = Db.Value.All.First(card => card.Collectible && card.Rarity == Rarity.Common);
        run.Collection[duplicate.Id] = RogueRunController.GetCollectionCap(duplicate);
        var (converted, dust) = ctrl.AddCardToCollection(run, duplicate.Id);
        Assert.True(converted);
        Assert.Equal(Catalog.Value.Economy.GetDuplicateDustDp(duplicate.Rarity) * 3 / 4, dust);
        int before = run.DuelPoints;

        var (state, enemy) = PrepareAscensionBattle(ctrl, run, 1);
        var engine = new GameEngine(Db.Value);
        engine.Apply(state, new ConcedeCmd(1));
        int unadjusted = ctrl.CalculateBattleDp(engine, state, 1, enemy).TotalDp;
        ctrl.CompleteBattle(run, engine, state);
        var report = run.PendingReward!.DpReport;
        Assert.Equal(unadjusted * 3 / 4, report.TotalDp);
        Assert.Equal(report.TotalDp, report.Items.Sum(item => item.Amount));
        Assert.Equal(before + report.TotalDp, run.DuelPoints);
        Assert.Equal(run.DuelPoints, run.TotalDpEarned);
    }

    private static (RogueRunController Controller, RunState Run) PrepareAscensionRun(int level)
    {
        var controller = new RogueRunController(Db.Value, Catalog.Value);
        var meta = new RogueMetaProgress();
        meta.UnlockedAscensionByHero["H-KAIBA"] = level;
        return (controller, controller.StartNewRun("H-KAIBA", 42, level, meta));
    }

    private static (GameState State, EnemyDef Enemy) PrepareAscensionBattle(RogueRunController ctrl, RunState run, int floor)
    {
        run.CurrentFloor = floor;
        var cards = Db.Value.All.Where(card => card.Collectible && !card.IsFusion)
            .DistinctBy(card => card.Name).Take(RunState.GetRequiredDeckSize(floor)).Select(card => card.Id).ToList();
        foreach (string id in cards) run.Collection[id] = Math.Max(1, ctrl.GetOwnedCount(run, id));
        run.Decks[0].CardIds = cards;
        return ctrl.CreateBattleForEnemy(run, run.Floors[floor - 1].CandidateEnemyIds[0]);
    }

    [Fact]
    public void RogueCatalog_And_MythicCards_ValidateCleanly()
    {
        Assert.Empty(Db.Value.Validate());
        Assert.Empty(Catalog.Value.Validate(Db.Value));
        Assert.Equal(15, Catalog.Value.Relics.Count);
        Assert.Equal(24, Catalog.Value.Enemies.Count);
        for (int f = 1; f <= 8; f++)
            Assert.Equal(3, Catalog.Value.GetEnemiesForFloor(f).Count);

        var mythics = Db.Value.All.Where(c => c.Rarity == Rarity.Mythic).ToList();
        Assert.Equal(12, mythics.Count); // 11 可收集神话牌（含黑莲花） + 1 衍生圣剑湖中剑
        Assert.Equal(11, mythics.Count(c => c.Collectible));
        Assert.Single(mythics, c => !c.Collectible && c.Name == "圣剑 湖中剑");
    }

    [Fact]
    public void Relic01_DoubleBattlecry_And_Relic02_DoubleDeathrattle_And_Relic12_CallOfTheHaunted()
    {
        // R-01 华丽登场：加农炮兵(登场消灭友方随从打4) 或 宝贝龙/岩石等；这里测 R-01 + R-02 + R-12 联动
        var (eng, st) = SetupBoard(relics0: new[] { "R-01", "R-02", "R-12" });
        // 栗子球：亡语获得 3 点护甲。
        // 持有 R-12(打出随从触发亡语) + R-02(亡语额外触发一次) → 打出栗子球立刻触发 2 次亡语 = +6 护甲！
        var kuriboh = GiveHand(eng, st, 0, "栗子球");
        eng.Apply(st, new PlayCardCmd(0, kuriboh.Id, SlotIndex: 0));
        var hero0 = st.GetEntity(st.Players[0].HeroEntityId);
        Assert.Equal(6, hero0.Armor);

        // R-01 华丽登场：破坏剑士（登场：场上与墓地每有一只龙获得 +1/+1），场上有 2 只龙 → 触发 2 次 = +4/+4！
        var (eng2, st2) = SetupBoard(relics0: new[] { "R-01" });
        PutBoard(eng2, st2, 0, "青眼白龙", 0);
        PutBoard(eng2, st2, 1, "蓝宝石龙", 0);
        var buster = GiveHand(eng2, st2, 0, "破坏剑士");
        int baseAtk = buster.BaseAtk;
        eng2.Apply(st2, new PlayCardCmd(0, buster.Id, SlotIndex: 1));
        Assert.Equal(baseAtk + 4, eng2.GetAttack(st2, buster));
    }

    [Fact]
    public void Relic04_CrimsonKing_SkipsEnemyFirstTurn_BothFirstAndSecond()
    {
        // 场景 A：玩家先手(firstTeam=0) 拥有 R-04 绯红之王
        var (engA, stA) = SetupBoard(relics0: new[] { "R-04" }, firstTeam: 0, startInMain: false);
        engA.Apply(stA, new MulliganCmd(0));
        engA.Apply(stA, new MulliganCmd(1));
        Assert.Equal(0, stA.CurrentTeam);
        Assert.Equal(1, stA.Players[0].MaxMana);

        // 玩家结束第 1 回合 → 敌方第 1 回合被跳过 → 直接回到玩家第 2 回合 (2 费)！
        var evtsA = engA.Apply(stA, new EndTurnCmd(0));
        Assert.Contains(evtsA, e => e is TurnSkippedEvt ts && ts.SkippedTeam == 1);
        Assert.Equal(0, stA.CurrentTeam);
        Assert.Equal(2, stA.Players[0].MaxMana);
        Assert.Equal(0, stA.Players[1].TurnsStarted);

        // 玩家结束第 2 回合 → 敌方真正开始自己的首个回合，法力从 1 费起步
        engA.Apply(stA, new EndTurnCmd(0));
        Assert.Equal(1, stA.CurrentTeam);
        Assert.Equal(1, stA.Players[1].MaxMana);

        // 场景 B：敌方先手(firstTeam=1)，玩家后手拥有 R-04 绯红之王
        var (engB, stB) = SetupBoard(relics0: new[] { "R-04" }, firstTeam: 1, startInMain: false);
        engB.Apply(stB, new MulliganCmd(0));
        var evtsB = engB.Apply(stB, new MulliganCmd(1));
        Assert.Contains(evtsB, e => e is TurnSkippedEvt ts && ts.SkippedTeam == 1);
        Assert.Equal(0, stB.CurrentTeam);
        Assert.Equal(1, stB.Players[0].MaxMana);
        Assert.Contains(stB.Players[0].Hand, id => stB.GetEntity(id).CardId == RulesConfig.CoinCardId);
    }

    [Fact]
    public void Relic05_Overload_AppliesTargetedSpellsHeroPowerAndEquipmentToAllValidTargets()
    {
        var (eng, st) = SetupBoard(relics0: new[] { "R-05" }, hero0: "H-YUGI");
        var e1 = PutBoard(eng, st, 1, "岩石巨兵", 0);
        var e2 = PutBoard(eng, st, 1, "岩石巨兵", 1);
        var m1 = PutBoard(eng, st, 0, "精灵剑士", 0);
        var m2 = PutBoard(eng, st, 0, "精灵剑士", 1);

        // 1. 英雄技能「魔导冲击」（选任意角色打1）在超载下免选目标，命中全部合法角色（两只岩石巨兵各吃1伤；两只精灵剑士的屏障被同时击破）
        Assert.False(eng.NeedsManualTargetForHeroPower(st, 0));
        eng.Apply(st, new HeroPowerCmd(0, TargetId: 0));
        Assert.Equal(1, e1.Damage);
        Assert.Equal(1, e2.Damage);
        Assert.False(eng.HasKeyword(st, m1, KeywordFlags.DivineShield));
        Assert.False(eng.HasKeyword(st, m2, KeywordFlags.DivineShield));

        // 2. 指向性法术「千把刀」（无魔法使时打 2）在超载下免选目标，命中全部敌方随从（累计 1+2 = 3 伤）
        var knives = GiveHand(eng, st, 0, "千把刀");
        Assert.False(eng.NeedsManualTargetForCard(st, 0, knives));
        eng.Apply(st, new PlayCardCmd(0, knives.Id, TargetId: 0));
        Assert.Equal(3, e1.Damage);
        Assert.Equal(3, e2.Damage);

        // 3. 装备牌「圣剑 石中剑」在超载下免选目标，为英雄与全部友方随从各装备一件！
        var excalibur = GiveHand(eng, st, 0, "圣剑 石中剑");
        eng.Apply(st, new PlayCardCmd(0, excalibur.Id, TargetId: 0));
        Assert.True(st.GetEntity(st.Players[0].HeroEntityId).EquipmentId > 0);
        Assert.True(m1.EquipmentId > 0);
        Assert.True(m2.EquipmentId > 0);
    }

    [Fact]
    public void Relic06_07_08_09_10_11_AllWorkDeterministically()
    {
        // R-06 健壮（血量翻倍）+ R-07 凡人的意志（通常随从+3/+3）+ R-08 龙之镜 + R-09 黑魔导 + R-10 千年眼
        var (eng, st) = SetupBoard(
            relics0: new[] { "R-06", "R-07", "R-08", "R-09", "R-10" },
            hp0: 10,
            hp1: 10);

        Assert.Equal(20, eng.GetMaxHealth(st, st.GetEntity(st.Players[0].HeroEntityId))); // R-06 10→20
        Assert.True(eng.CanSeeEnemyHiddenZones(st, 0)); // R-10 千年眼
        Assert.False(eng.CanSeeEnemyHiddenZones(st, 1));
        Assert.Equal(1, eng.GetSpellDamage(st, 0)); // R-09 法强 +1

        var fire = GiveHand(eng, st, 0, "火球"); // 4费 → 3费
        Assert.Equal(3, eng.GetCost(st, fire));

        // R-07 凡人的意志：白骨(1/1 通常随从)变 4/4；青眼白龙(9/9 通常随从)变 12/12
        var skull = GiveHand(eng, st, 0, "白骨");
        Assert.Equal(4, eng.GetAttack(st, skull));
        Assert.Equal(4, eng.GetMaxHealth(st, skull));

        // R-08 龙之镜：本回合第一次打龙随从，置入 0 费复制；第二次不触发
        var baby1 = GiveHand(eng, st, 0, "宝贝龙");
        int handBefore = st.Players[0].Hand.Count;
        eng.Apply(st, new PlayCardCmd(0, baby1.Id, SlotIndex: 0));
        Assert.Equal(handBefore, st.Players[0].Hand.Count); // -1打出 +1复制
        var copy = st.GetEntity(st.Players[0].Hand[^1]);
        Assert.Equal(baby1.CardId, copy.CardId);
        Assert.Equal(0, eng.GetCost(st, copy));

        // 打出 0 费复制（本回合第 2 次打龙），不再触发龙之镜
        int handBefore2 = st.Players[0].Hand.Count;
        eng.Apply(st, new PlayCardCmd(0, copy.Id, SlotIndex: 1));
        Assert.Equal(handBefore2 - 1, st.Players[0].Hand.Count);

        // R-11 千年天平：额外牌库有「炎之剑士」，回合开始自动发现素材（火焰操纵者 / 传说的剑豪）且费用 -1
        var flameFusionId = Db.Value.FindByName("炎之剑士")!.Id;
        var (eng11, st11) = SetupBoard(relics0: new[] { "R-11" }, extra0: new[] { flameFusionId }, startInMain: false);
        eng11.Apply(st11, new MulliganCmd(0));
        eng11.Apply(st11, new MulliganCmd(1));
        Assert.NotNull(st11.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, st11.PendingChoice!.Kind);
        Assert.All(st11.PendingChoice.OptionCardIds, cid =>
        {
            string nm = Db.Value.Get(cid).Name;
            Assert.True(nm is "火焰操纵者" or "传说的剑豪");
        });
        int chosenBaseCost = Db.Value.Get(st11.PendingChoice.OptionCardIds[0]).Cost;
        eng11.Apply(st11, new ChooseCmd(0, 0));
        var gained = st11.GetEntity(st11.Players[0].Hand[^1]);
        Assert.Equal(chosenBaseCost - 1, eng11.GetCost(st11, gained));
    }

    [Fact]
    public void TrapMasterRelic_DiscoversAndSetsTrap_BeforeMulligan()
    {
        var (eng, st) = SetupBoard(relics0: new[] { "R-14" }, startInMain: false);

        // 决斗开始时（决定先后手后、起手换牌前）弹出发现
        Assert.NotNull(st.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, st.PendingChoice!.Kind);
        Assert.Equal(0, st.PendingChoice.Seat);
        Assert.Equal(3, st.PendingChoice.OptionCount);
        Assert.All(st.PendingChoice.OptionCardIds, cid => Assert.Equal(SpellKind.Trap, Db.Value.Get(cid).SpellKind));

        // 发现未完成前不能换牌
        Assert.NotNull(eng.Validate(st, new MulliganCmd(0)));

        string chosenId = st.PendingChoice.OptionCardIds[0];
        eng.Apply(st, new ChooseCmd(0, 0));

        int trapEntId = st.Players[0].SpellSlots.First(id => id != 0);
        var trapEnt = st.GetEntity(trapEntId);
        Assert.Equal(chosenId, trapEnt.CardId);
        Assert.Equal(Zone.SpellZone, trapEnt.Zone);
        Assert.Equal(-1, trapEnt.PlacedTurnNumber); // 开局设置，不受"同回合不能发动"限制

        // 之后正常进入起手换牌
        eng.Apply(st, new MulliganCmd(0));
        eng.Apply(st, new MulliganCmd(1));
        Assert.Equal(GamePhase.Main, st.Phase);
    }

    [Fact]
    public void TrapMasterBoss_ChoosesTrapBeforeBothPlayersMulligan()
    {
        var db = Db.Value;
        var boss = Catalog.Value.GetEnemy("E-08-C");
        var filler = Enumerable.Repeat(db.FindByName("精灵剑士")!.Id, 30).ToArray();
        var state = GameEngine.CreateGame(db, 1001UL, new[]
        {
            new SeatSetup(0, 0, "H-KAIBA", filler),
            new SeatSetup(1, 1, boss.HeroId, boss.Deck, boss.ExtraDeck, HeroHealthOverride: boss.HeroHealth,
                RelicIds: boss.RelicIds, SpecialRules: boss.SpecialRules, HeroPowerOverride: boss.HeroPower),
        }, firstTeam: 1);
        var session = new LocalBattleSession(new GameEngine(db), state, localSeat: 0);
        var ai = new RogueAiAgent(boss.AiProfile, seed: 42UL);

        Assert.Equal(GamePhase.Mulligan, state.Phase);
        var pendingChoice = Assert.IsType<PendingChoice>(state.PendingChoice);
        Assert.Equal(1, pendingChoice.Seat);
        Assert.Equal(DiscoverThen.SetTrap, pendingChoice.DiscoverAction);
        var mulligan = new MulliganCmd(0, state.Players[0].Hand.Take(2).ToArray());
        Assert.NotNull(session.Submit(mulligan));

        var choose = Assert.IsType<ChooseCmd>(ai.Decide(session.Engine, state, 1));
        Assert.Null(session.Submit(choose));
        Assert.Null(state.PendingChoice);
        var trap = state.GetEntity(Assert.Single(state.Players[1].SpellSlots, id => id != 0));
        Assert.Equal(pendingChoice.OptionCardIds[choose.OptionIndex], trap.CardId);

        Assert.Null(session.Submit(mulligan));
        Assert.Null(session.Submit(Assert.IsType<MulliganCmd>(ai.Decide(session.Engine, state, 1))));
        Assert.Equal(GamePhase.Main, state.Phase);
    }

    [Fact]
    public void TrapMasterRelic_DealsThreeSpellDamageToRandomEnemy_WhenOwnTrapTriggers()
    {
        var (eng, st) = SetupBoard(relics0: new[] { "R-14" }, startInMain: false);
        eng.Apply(st, new ChooseCmd(0, 0));

        // 清掉开局随机设置的陷阱，避免干扰本次断言
        var p0 = st.Players[0];
        for (int s = 0; s < p0.SpellSlots.Length; s++)
        {
            if (p0.SpellSlots[s] == 0) continue;
            st.GetEntity(p0.SpellSlots[s]).Zone = Zone.Graveyard;
            p0.Graveyard.Add(p0.SpellSlots[s]);
            p0.SpellSlots[s] = 0;
        }

        eng.Apply(st, new MulliganCmd(0));
        eng.Apply(st, new MulliganCmd(1));
        st.Players[0].Mana = st.Players[0].MaxMana = 10;
        st.Players[1].Mana = st.Players[1].MaxMana = 10;

        var torrential = GiveHand(eng, st, 0, "激流葬");
        eng.Apply(st, new PlayCardCmd(0, torrential.Id, SlotIndex: 0));
        eng.Apply(st, new EndTurnCmd(0));
        eng.Apply(st, new EndTurnCmd(1));

        var enemyHero = st.GetEntity(st.Players[1].HeroEntityId);
        int hpBefore = eng.GetHealth(st, enemyHero);

        // 我方召唤随从触发激流葬 → 陷阱大师对随机敌人（此时敌方只有英雄）造成 3 点法术伤害
        var fodder = GiveHand(eng, st, 0, "白骨");
        var evts = eng.Apply(st, new PlayCardCmd(0, fodder.Id, SlotIndex: 0));

        Assert.Contains(evts, e => e is TrapTriggeredEvt t && t.EntityId == torrential.Id);
        Assert.Contains(evts, e => e is RelicTriggeredEvt r && r.Seat == 0 && r.RelicId == "R-14");
        Assert.Equal(hpBefore - 3, eng.GetHealth(st, enemyHero));
    }

    [Fact]
    public void AllNineMythicCards_And_Derivative_WorkAsDesigned()
    {
        var (eng, st) = SetupBoard();

        // MY-001 神·强夺：从对手牌库发现一张牌，这张牌加入你的收藏
        var snatch = GiveHand(eng, st, 0, "神·强夺");
        eng.Apply(st, new PlayCardCmd(0, snatch.Id));
        Assert.NotNull(st.PendingChoice);
        Assert.Equal(ChoiceKind.Discover, st.PendingChoice!.Kind);
        Assert.Equal(3, st.PendingChoice.OptionCount);
        Assert.All(st.PendingChoice.OptionEntityIds, eid => Assert.Equal(Zone.Deck, st.GetEntity(eid).Zone));

        string snatchCardId = st.PendingChoice.OptionCardIds[0];
        int snatchEntityId = st.PendingChoice.OptionEntityIds[0];
        int enemyDeckBefore = st.Players[1].Deck.Count;
        eng.Apply(st, new ChooseCmd(0, 0));
        Assert.Contains(snatchCardId, st.Players[0].StolenToCollectionCardIds);
        Assert.Equal(snatchEntityId, st.Players[0].Hand[^1]);
        Assert.DoesNotContain(snatchEntityId, st.Players[1].Deck);
        Assert.Equal(enemyDeckBefore - 1, st.Players[1].Deck.Count);

        // MY-005 圣剑 石中剑 → 亡语给 MY-010 圣剑 湖中剑（装备者魔免）
        var excal = GiveHand(eng, st, 0, "圣剑 石中剑");
        eng.Apply(st, new PlayCardCmd(0, excal.Id, TargetId: st.Players[0].HeroEntityId));
        var hero0 = st.GetEntity(st.Players[0].HeroEntityId);
        Assert.Equal(3, eng.GetAttack(st, hero0));
        eng.DestroyEquipment(st, hero0, new List<GameEvent>(), "测试破坏");
        eng.Effects.RunQueue(st, new List<GameEvent>());
        var lakeSword = st.GetEntity(st.Players[0].Hand[^1]);
        Assert.Equal("圣剑 湖中剑", Db.Value.Get(lakeSword.CardId).Name);
        eng.Apply(st, new PlayCardCmd(0, lakeSword.Id, TargetId: hero0.Id));
        Assert.Equal(5, eng.GetAttack(st, hero0));
        Assert.True(eng.HasKeyword(st, hero0, KeywordFlags.Spellproof));

        // MY-007 狮子男巫：死亡后亡语召唤新的狮子男巫
        var leo = PutBoard(eng, st, 0, "狮子男巫", 0);
        leo.IsDestroyed = true;
        eng.Effects.RunQueue(st, new List<GameEvent>());
        Assert.NotEqual(0, st.Players[0].MinionSlots[0]);
        Assert.Equal("狮子男巫", Db.Value.Get(st.GetEntity(st.Players[0].MinionSlots[0]).CardId).Name);

        // MY-008 圣骑士 阿尔托莉雅（4费 8/8 战士 通常随从，吃凡人的意志）
        var artoria = Db.Value.FindByName("圣骑士 阿尔托莉雅")!;
        Assert.True(EffectExecutor.IsNormalMinion(artoria));
        Assert.Equal(8, artoria.Attack);
        Assert.Equal(8, artoria.Health);

        // MY-009 龙女仆 托尔（屏障、守护、突袭、系命、2连击）
        var tohru = PutBoard(eng, st, 0, "龙女仆 托尔", 1);
        Assert.True(eng.HasKeyword(st, tohru, KeywordFlags.DivineShield));
        Assert.True(eng.HasKeyword(st, tohru, KeywordFlags.Taunt));
        Assert.True(eng.HasKeyword(st, tohru, KeywordFlags.Rush));
        Assert.True(eng.HasKeyword(st, tohru, KeywordFlags.Lifesteal));
        Assert.Equal(2, eng.GetMaxAttacks(st, tohru));

        // MY-006 万华镜 华丽的分身：填满所有剩余空槽
        var kaleido = GiveHand(eng, st, 0, "万华镜 华丽的分身");
        eng.Apply(st, new PlayCardCmd(0, kaleido.Id, TargetId: tohru.Id));
        Assert.Equal(5, st.Players[0].MinionSlots.Count(id => id != 0));
        Assert.Equal(4, st.Players[0].MinionSlots.Count(id => id != 0 && Db.Value.Get(st.GetEntity(id).CardId).Name == "龙女仆 托尔"));

        // MY-002 神·死者苏生 & MY-003 神·天使的施舍 & MY-004 天降宝牌
        var (eng2, st2) = SetupBoard();
        var d1 = eng2.CreateCardEntity(st2, Db.Value.FindByName("青眼白龙")!, 0, Zone.Graveyard);
        var d2 = eng2.CreateCardEntity(st2, Db.Value.FindByName("黑魔术师")!, 1, Zone.Graveyard);
        st2.Players[0].Graveyard.Add(d1.Id);
        st2.Players[1].Graveyard.Add(d2.Id);
        var reborn = GiveHand(eng2, st2, 0, "神·死者苏生");
        eng2.Apply(st2, new PlayCardCmd(0, reborn.Id));
        Assert.Equal(2, st2.Players[0].MinionSlots.Count(id => id != 0));
        foreach (int mid in st2.Players[0].MinionSlots.Where(id => id != 0))
            Assert.True(eng2.HasKeyword(st2, st2.GetEntity(mid), KeywordFlags.Charge));

        var charity = GiveHand(eng2, st2, 0, "神·天使的施舍");
        eng2.Apply(st2, new PlayCardCmd(0, charity.Id));
        // 最后抽的 3 张法力消耗都为 0
        for (int i = st2.Players[0].Hand.Count - 3; i < st2.Players[0].Hand.Count; i++)
            Assert.Equal(0, eng2.GetCost(st2, st2.GetEntity(st2.Players[0].Hand[i])));

        // MY-004 天降宝牌：抽至手牌上限（且不会牌库空时死循环）
        var sanctity = GiveHand(eng2, st2, 0, "天降宝牌");
        eng2.Apply(st2, new PlayCardCmd(0, sanctity.Id));
        Assert.True(st2.Players[0].Hand.Count <= st2.Config.MaxHandSize);
    }

    [Fact]
    public void Defeat_CreatesReviewReport_WithEnemyCauseStatsAndPersistence()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-KAIBA", 777UL);
        run.Phase = RunPhase.InBattle;
        run.CurrentFloor = 1;
        string enemyId = run.Floors[0].CandidateEnemyIds[0];
        run.ActiveEnemyId = enemyId;
        var enemy = Catalog.Value.GetEnemy(enemyId);

        var filler = Enumerable.Repeat(Db.Value.FindByName("精灵剑士")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 123UL, "H-KAIBA", filler, "H-YUGI", filler);
        var engine = new GameEngine(Db.Value);
        var p0 = state.Players[0];
        p0.Metrics.TurnsTaken = 7;
        p0.Metrics.MinionsPlayed = 11;
        p0.Metrics.SpellsPlayed = 4;
        p0.Metrics.TrapsTriggered = 2;
        p0.Metrics.FusionsSummoned = 1;
        p0.Metrics.DamageDealt = 22;
        p0.Metrics.DamageTaken = 30;
        p0.Metrics.OverkillDamage = 3;
        p0.LastHeroDamageSource = "青眼白龙";
        p0.LastHeroDamageAmount = 9;
        p0.LastHeroDamageTurn = 7;
        var hero = state.GetEntity(p0.HeroEntityId);
        hero.Damage = engine.GetMaxHealth(state, hero);
        state.WinningTeam = 1;
        state.Phase = GamePhase.GameOver;

        ctrl.CompleteBattle(run, engine, state, null);

        Assert.Equal(RunPhase.Defeat, run.Phase);
        var d = run.Defeat;
        Assert.NotNull(d);
        Assert.Equal(1, d!.Floor);
        Assert.Equal(enemyId, d.EnemyId);
        Assert.Equal(enemy.Name, d.EnemyName);
        Assert.Equal(enemy.HeroId, d.EnemyHeroId);
        Assert.False(string.IsNullOrWhiteSpace(d.EnemyHeroPowerName));
        Assert.Contains("青眼白龙", d.Cause);
        Assert.Equal(0, d.PlayerHp);
        Assert.Equal(7, d.TurnsTaken);
        Assert.Equal(11, d.MinionsPlayed);
        Assert.Equal(4, d.SpellsPlayed);
        Assert.Equal(2, d.TrapsTriggered);
        Assert.Equal(1, d.FusionsSummoned);
        Assert.Equal(22, d.DamageDealt);
        Assert.Equal(30, d.DamageTaken);
        Assert.Equal(3, d.OverkillDamage);

        // 复盘快照可随 run.json 持久化
        var roundTrip = RogueRunController.DeserializeRun(RogueRunController.SerializeRun(run));
        Assert.NotNull(roundTrip);
        Assert.NotNull(roundTrip!.Defeat);
        Assert.Equal(d.Cause, roundTrip.Defeat!.Cause);
        Assert.Equal(d.EnemyName, roundTrip.Defeat.EnemyName);
    }

    [Fact]
    public void RogueFullRunLifecycle_PackGuarantee_Shop_Heroes_And_AiBattle_AreDeterministic()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);

        // 1. 验证开包 5 普通保底稀有机制
        var testPack = Catalog.Value.GetPack("PACK-HERO-KAIBA");
        var rng = new DeterministicRng(12345UL);
        for (int i = 0; i < 60; i++)
        {
            var pulls = ctrl.RollPackCards(testPack, rng);
            Assert.Equal(5, pulls.Count);
            Assert.Contains(pulls, p => Db.Value.Get(p.CardId).Rarity != Rarity.Common);
        }

        // 2. 验证三位英雄特性（海马额外 3 包 + 200DP、游戏免费刷新+4选1、城之内双敌人包）
        var kaibaRun = ctrl.StartNewRun("H-KAIBA", 9001UL);
        var yugiRun = ctrl.StartNewRun("H-YUGI", 9001UL);
        var joeyRun = ctrl.StartNewRun("H-JOEY", 9001UL);
        Assert.Equal(Catalog.Value.Economy.StartingDp + 200, kaibaRun.DuelPoints);
        Assert.Equal(Catalog.Value.Economy.InitialHeroPacks + 3, kaibaRun.PendingPackIds.Count);
        Assert.All(kaibaRun.PendingPackIds, id => Assert.Equal("PACK-HERO-KAIBA", id));
        Assert.Equal(8, kaibaRun.Floors.Count);
        Assert.Single(kaibaRun.Floors[0].CandidateEnemyIds);
        Assert.Single(kaibaRun.Floors[7].CandidateEnemyIds);
        for (int f = 1; f <= 6; f++)
            Assert.Equal(2, kaibaRun.Floors[f].CandidateEnemyIds.Count);

        // 开完开局角色包（由经济配置决定，当前为 5 包）→ 进入 ChooseEnemy，但不再自动填卡组
        for (int i = 0; i < Catalog.Value.Economy.InitialHeroPacks; i++)
        {
            var opened = ctrl.OpenNextPendingPack(joeyRun);
            Assert.Equal(5, opened.Pulls.Count);
            ctrl.FinishCurrentPackReveal(joeyRun);
        }
        Assert.Equal(RunPhase.ChooseEnemy, joeyRun.Phase);
        Assert.Empty(joeyRun.Decks[0].CardIds);
        Assert.NotEmpty(ctrl.ValidateRogueDeck(joeyRun, joeyRun.Decks[0]));
        // 玩家自己组牌（这里用一键补齐模拟玩家操作）
        ctrl.AutoCompleteDeck(joeyRun, 0, floorOverride: 1);
        Assert.Empty(ctrl.ValidateRogueDeck(joeyRun, joeyRun.Decks[0]));

        // 3. 实战模拟第 1 关：用 RogueAiAgent 完整打一局，验证确定性与零异常
        string enemyId = joeyRun.Floors[0].CandidateEnemyIds[0];
        var (battleState, enemyDef) = ctrl.CreateBattleForEnemy(joeyRun, enemyId);
        var engine = new GameEngine(Db.Value);
        var playerAgent = new GreedyAgent();
        var enemyAgent = new RogueAiAgent(enemyDef.AiProfile, 777UL);
        int steps = 0;
        while (battleState.Phase != GamePhase.GameOver && ++steps < 400)
        {
            int seat = battleState.Phase == GamePhase.Mulligan
                ? (battleState.Players[0].MulliganDone ? 1 : 0)
                : (battleState.PendingChoice?.Seat ?? battleState.CurrentTeam);
            var cmd = seat == 0
                ? playerAgent.Decide(engine, battleState, seat)
                : enemyAgent.Decide(engine, battleState, seat);
            engine.Apply(battleState, cmd);
        }
        Assert.Equal(GamePhase.GameOver, battleState.Phase);
        Assert.NotEqual(0UL, StateHasher.Hash(battleState));

        // 强制判定第 1 关胜利以验证战后奖励（奇数关神话牌 + 城之内 1 角色包 + 2 敌人包）
        battleState.WinningTeam = 0;
        var meta = new RogueMetaProgress();
        ctrl.CompleteBattle(joeyRun, engine, battleState, meta);
        Assert.Equal(RunPhase.BattleReward, joeyRun.Phase);
        Assert.True(joeyRun.PendingReward!.IsMythicOffer);
        Assert.Equal(3, joeyRun.PendingReward.OfferIds.Count);
        Assert.Equal(3, joeyRun.PendingReward.RewardPackIds.Count); // 1 角色包 + 2 敌人包（城之内！）
        Assert.True(joeyRun.PendingReward.DpReport.TotalDp >= Catalog.Value.Economy.WinBaseDp);

        ctrl.ClaimBattleDiscovery(joeyRun, joeyRun.PendingReward.OfferIds[0], meta);
        Assert.Equal(RunPhase.OpeningRewardPacks, joeyRun.Phase);
        while (joeyRun.PendingPackIds.Count > 0)
        {
            ctrl.OpenNextPendingPack(joeyRun);
            ctrl.FinishCurrentPackReveal(joeyRun);
        }

        // 进入中场牌店：整包单卡（牌店包每包张数，现为 6） + 3 卡包（最左 5 折） + 2 神器
        Assert.Equal(RunPhase.Shop, joeyRun.Phase);
        Assert.NotNull(joeyRun.CurrentShop);
        int shopPackSize = Catalog.Value.GetPacksByKind(BoosterPackKind.Shop)
            .Select(p => p.CardsPerPack).Distinct().Single();
        Assert.Equal(shopPackSize, joeyRun.CurrentShop!.Cards.Count);
        Assert.Equal(3, joeyRun.CurrentShop.Packs.Count);
        Assert.Equal(2, joeyRun.CurrentShop.Relics.Count);

        // 存档序列化/反序列化后完全保留状态
        string savedJson = RogueRunController.SerializeRun(joeyRun);
        var restored = RogueRunController.DeserializeRun(savedJson);
        Assert.NotNull(restored);
        Assert.Equal(joeyRun.DuelPoints, restored!.DuelPoints);
        Assert.Equal(joeyRun.RngS0, restored.RngS0);

        // 验证武藤游戏免费刷新与 4 选 1 奖励
        for (int i = 0; i < 4; i++) { ctrl.OpenNextPendingPack(yugiRun); ctrl.FinishCurrentPackReveal(yugiRun); }
        ctrl.GenerateShopForCurrentFloor(yugiRun);
        yugiRun.Phase = RunPhase.Shop;
        Assert.Equal(0, ctrl.GetShopRefreshCost(yugiRun));
        Assert.True(ctrl.TryRefreshShop(yugiRun, out _));
        Assert.Equal(Catalog.Value.Economy.ShopRefreshBaseCost, ctrl.GetShopRefreshCost(yugiRun));

        // 神器基础价格档位：常规 500 DP，强力档 600 DP（价格在 relic 编辑器里手工调，此处只守下限）
        Assert.All(Catalog.Value.Relics, r => Assert.True(r.ShopPrice >= 500, $"{r.Name} 价格 {r.ShopPrice} 低于基础档位"));
    }

    [Fact]
    public void TacticalAi_ExodiaDeck_HoldsLimbsAvoidsRiskyDiscardDrawsAndWins()
    {
        var db = Db.Value;
        var eng = new GameEngine(db);
        var boss = Catalog.Value.GetEnemy("E-08-C");
        var filler = Enumerable.Repeat(db.FindByName("栗子球")!.Id, 20).ToList();
        var st = GameEngine.CreateGame(db, 1001UL, new[]
        {
            new SeatSetup(0, 0, "H-KAIBA", filler, null, HeroHealthOverride: 30),
            new SeatSetup(1, 1, boss.HeroId, boss.Deck, boss.ExtraDeck, HeroHealthOverride: 38, HeroPowerOverride: boss.HeroPower),
        });

        // 跳过换牌，手动构造 AI(座位1) 持有 3 个肢体 + 艾克佐迪亚本体 + 强欲之壶 + 天使的施舍，牌库顶为第 4 个肢体
        eng.Apply(st, new MulliganCmd(0));
        eng.Apply(st, new MulliganCmd(1));
        if (st.CurrentTeam == 0) eng.Apply(st, new EndTurnCmd(0));

        var p1 = st.Players[1];
        p1.Hand.Clear();
        p1.Deck.Clear();
        p1.Mana = 10;
        p1.MaxMana = 10;

        string[] keepInHand = { "被封印的艾克佐迪亚", "被封印者的右臂", "被封印者的左臂", "被封印者的右足", "强欲之壶", "天使的施舍" };
        foreach (var n in keepInHand)
        {
            var e = eng.CreateCardEntity(st, db.FindByName(n)!, 1, Zone.Hand);
            p1.Hand.Add(e.Id);
        }
        var lastLimb = eng.CreateCardEntity(st, db.FindByName("被封印者的左足")!, 1, Zone.Deck);
        p1.Deck.Add(lastLimb.Id);
        var extraDeckCard = eng.CreateCardEntity(st, db.FindByName("栗子球")!, 1, Zone.Deck);
        p1.Deck.Add(extraDeckCard.Id);

        var ai = new RogueAiAgent(boss.AiProfile, seed: 42UL);
        int safety = 0;
        while (st.Phase == GamePhase.Main && st.CurrentTeam == 1 && ++safety < 12)
        {
            var cmd = ai.Decide(eng, st, 1);
            // AI 绝对不应在凑齐前乱拍四肢或打随机弃牌的天使的施舍
            if (cmd is PlayCardCmd pc)
            {
                string playedName = eng.GetCardDef(st.GetEntity(pc.EntityId).CardId).Name;
                Assert.NotEqual("天使的施舍", playedName);
                Assert.True(TacticalAi.GetExodiaLimbIndex(playedName) < 0, $"AI 不应将艾克佐迪亚肢体 {playedName} 拍到场上！");
            }
            eng.Apply(st, cmd);
        }

        // AI 应通过强欲之壶/抽牌技能抽到左足，并在同回合立刻拍下被封印的艾克佐迪亚直接获胜！
        Assert.Equal(GamePhase.GameOver, st.Phase);
        Assert.Equal(1, st.WinningTeam);
    }

    [Fact]
    public void TacticalAi_MultiStepLookahead_UsesHeroPowerBuffBeforeAttackForLethal()
    {
        var db = Db.Value;
        var eng = new GameEngine(db);
        var filler = Enumerable.Repeat(db.FindByName("栗子球")!.Id, 15).ToList();
        var st = GameEngine.CreateGame(db, 2002UL, new[]
        {
            new SeatSetup(0, 0, "H-KAIBA", filler, null, HeroHealthOverride: 30),
            new SeatSetup(1, 1, "H-YUGI", filler, null, HeroHealthOverride: 8),
        });
        eng.Apply(st, new MulliganCmd(0));
        eng.Apply(st, new MulliganCmd(1));
        if (st.CurrentTeam != 0) eng.Apply(st, new EndTurnCmd(1));

        var p0 = st.Players[0];
        p0.Hand.Clear();
        p0.Mana = 2;
        p0.MaxMana = 2;
        // 2 个 3/3 随从：若先攻击再开技能只能打 3+4=7 无法斩杀 8 血英雄；必须先开海马 2 费技能全体 +1 攻再双攻 4+4=8 斩杀！
        for (int s = 0; s < 2; s++)
        {
            var m = eng.CreateCardEntity(st, db.FindByName("精灵剑士")!, 0, Zone.Board);
            m.BaseAtk = 3; m.BaseHp = 3; m.SlotIndex = s; m.SummonedThisTurn = false;
            p0.MinionSlots[s] = m.Id;
        }

        var ai = new GreedyAgent();
        var firstCmd = ai.Decide(eng, st, 0);
        Assert.IsType<HeroPowerCmd>(firstCmd);
        eng.Apply(st, firstCmd);

        int safety = 0;
        while (st.Phase == GamePhase.Main && st.CurrentTeam == 0 && ++safety < 6)
            eng.Apply(st, ai.Decide(eng, st, 0));

        Assert.Equal(GamePhase.GameOver, st.Phase);
        Assert.Equal(0, st.WinningTeam);
    }
}
