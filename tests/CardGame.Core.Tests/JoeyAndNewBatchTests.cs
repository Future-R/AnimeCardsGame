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
using CardGame.Core.Rules;
using Xunit.Abstractions;

namespace CardGame.Core.Tests;

public class JoeyAndNewBatchTests
{
    private readonly ITestOutputHelper _output;

    public JoeyAndNewBatchTests(ITestOutputHelper output)
    {
        _output = output;
    }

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

    private static (GameEngine Engine, GameState State) NewCleanMatch(string hero0 = "H-JOEY", string hero1 = "H-YUGI", ulong seed = 2026)
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("独眼巨人")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, seed, hero0, filler, hero1, filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Give(GameEngine engine, GameState state, int seat, string name, Zone zone = Zone.Hand, int slot = 0)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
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
                break;
        }
        return ent;
    }

    [Fact]
    public void Trap_CannotActivateOnTheTurnItWasSet_ButActivatesFromNextTurn()
    {
        var (engine, state) = NewCleanMatch("H-KAIBA", "H-YUGI");
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 1, "白骨", Zone.Deck);
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 1, "白骨", Zone.Deck);

        // 我方在当前回合盖伏「激流葬」，紧接着同回合拍下「宝贝龙」：规则要求同回合不能发动陷阱！
        var torrential = Give(engine, state, 0, "激流葬", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, torrential.Id, SlotIndex: 0));
        Assert.Equal(state.TurnNumber, torrential.PlacedTurnNumber);

        var baby = Give(engine, state, 0, "宝贝龙", Zone.Hand);
        var sameTurnEvts = engine.Apply(state, new PlayCardCmd(0, baby.Id, SlotIndex: 0));
        Assert.Empty(sameTurnEvts.OfType<TrapTriggeredEvt>());
        Assert.Equal(Zone.SpellZone, torrential.Zone);
        Assert.Equal(0, baby.Damage);

        // 进入下一回合（对手回合），对手召唤随从：此时已非设置回合，激流葬正常发动！
        engine.Apply(state, new EndTurnCmd(0));
        state.Players[1].Mana = 10;
        var oppMinion = Give(engine, state, 1, "独眼巨人", Zone.Hand);
        var nextTurnEvts = engine.Apply(state, new PlayCardCmd(1, oppMinion.Id, SlotIndex: 0));
        Assert.Contains(nextTurnEvts, e => e is TrapTriggeredEvt t && t.EntityId == torrential.Id);
        Assert.Equal(Zone.Graveyard, torrential.Zone);
        Assert.Equal(3, oppMinion.Damage);
        Assert.Equal(3, baby.Damage);
    }

    [Fact]
    public void Jinzo_IncreasesSpellCostBy1_AndDisablesAllTrapsWhileAlive()
    {
        var (engine, state) = NewCleanMatch("H-KAIBA", "H-YUGI");
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 1, "白骨", Zone.Deck);

        // 先盖伏落穴与魔法筒，并进入下一回合使其满足“非设置回合”条件
        var trapHole = Give(engine, state, 0, "落穴", Zone.Hand);
        var cylinder = Give(engine, state, 0, "魔法筒", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, trapHole.Id, SlotIndex: 0));
        engine.Apply(state, new PlayCardCmd(0, cylinder.Id, SlotIndex: 1));
        engine.Apply(state, new EndTurnCmd(0));

        // 敌方打出「人造人-念力震慑者」（6费 5/6 超能）：落穴在随从进场后结算时看到人造人已在场，不能发动！
        state.Players[1].Mana = 10;
        var jinzo = Give(engine, state, 1, "人造人-念力震慑者", Zone.Hand);
        var playJinzoEvts = engine.Apply(state, new PlayCardCmd(1, jinzo.Id, SlotIndex: 0));
        Assert.Empty(playJinzoEvts.OfType<TrapTriggeredEvt>());
        Assert.Equal(Zone.SpellZone, trapHole.Zone);
        Assert.Equal(0, jinzo.Damage);

        // 人造人在场期间，双方法术消耗增加对应数值，且攻击时「魔法筒」也不能发动
        int jinzoTax = Db.Value.FindByName("人造人-念力震慑者")!.Effects[0].Actions[0].Amount!.Base;
        var mars = Give(engine, state, 1, "火星", Zone.Hand);
        Assert.Equal(1 + jinzoTax, engine.GetCost(state, mars));

        var attacker = Give(engine, state, 1, "独眼巨人", Zone.Board, slot: 1);
        engine.Apply(state, new AttackCmd(1, attacker.Id, state.Players[0].HeroEntityId));
        Assert.Equal(Zone.SpellZone, cylinder.Zone); // 魔法筒被压制未触发
        Assert.Equal(26, engine.GetHealth(state, state.GetEntity(state.Players[0].HeroEntityId)));

        // 一旦人造人离场，陷阱立即恢复可发动状态！
        jinzo.IsDestroyed = true;
        engine.ProcessDeathsAndWin(state, new List<GameEvent>());
        Assert.False(engine.AreTrapsDisabled(state, 0));

        var victim = Give(engine, state, 1, "独眼巨人", Zone.Hand);
        state.Players[1].Mana = 10;
        var afterJinzoDeadEvts = engine.Apply(state, new PlayCardCmd(1, victim.Id, SlotIndex: 2));
        Assert.Contains(afterJinzoDeadEvts, e => e is TrapTriggeredEvt t && t.EntityId == trapHole.Id);
        Assert.Equal(4, victim.Damage);
    }

    [Fact]
    public void Joey_StrongLuck_AllowsOncePerTurnRerollForEvolveWheelAndJoust()
    {
        var (engine, state) = NewCleanMatch("H-JOEY", "H-KAIBA", seed: 42);
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 1, "白骨", Zone.Deck);

        // 1. 被动技能不可通过 HeroPowerCmd 主动点击
        Assert.NotNull(engine.Validate(state, new HeroPowerCmd(0, 0)));

        // 2. 发起转盘（天使的骰子）：城之内未用强运时提供 [确认, 强运重转] 两个选项
        var cyclops = Give(engine, state, 0, "独眼巨人", Zone.Board, slot: 0);
        var dice1 = Give(engine, state, 0, "天使的骰子", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, dice1.Id, TargetId: cyclops.Id));
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        Assert.Equal(2, state.PendingChoice.OptionCount); // 0=确认, 1=强运重转

        // 选择 1（强运重转）：消耗本回合强运，立刻重抽一次转盘且重转后只剩确认选项
        var rerollEvts = engine.Apply(state, new ChooseCmd(0, 1));
        Assert.True(state.Players[0].PassiveUsedThisTurn);
        Assert.Contains(rerollEvts, e => e is StrongLuckUsedEvt sl && sl.Seat == 0);
        Assert.NotNull(state.PendingChoice);
        Assert.True(state.PendingChoice!.IsRerolled);
        Assert.Equal(1, state.PendingChoice.OptionCount);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Null(state.PendingChoice);

        // 3. 同一回合内再次使用天使的骰子：强运已用过，不再出现重转选项（OptionCount == 1）
        var dice2 = Give(engine, state, 0, "天使的骰子", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, dice2.Id, TargetId: cyclops.Id));
        Assert.Equal(1, state.PendingChoice!.OptionCount);
        engine.Apply(state, new ChooseCmd(0, 0));

        // 4. 推进到下一回合（对手回合再回我方回合），强运刷新！测试拼点重掷（双管手枪龙）
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 0, "青眼白龙", Zone.Deck);
        Give(engine, state, 1, "独眼巨人", Zone.Deck);
        Give(engine, state, 1, "宝贝龙", Zone.Deck);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.False(state.Players[0].PassiveUsedThisTurn); // 对手回合开始即已刷新每回合一次！
        engine.Apply(state, new EndTurnCmd(1));
        Assert.False(state.Players[0].PassiveUsedThisTurn);

        state.Players[0].Mana = 10;
        var twinBarrel = Give(engine, state, 0, "双管手枪龙", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, twinBarrel.Id, SlotIndex: 1));
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.JoustReroll, state.PendingChoice!.Kind);
        Assert.Equal(2, state.PendingChoice.OptionCount);

        // 发动强运重掷拼点
        var joustRerollEvts = engine.Apply(state, new ChooseCmd(0, 1));
        Assert.True(state.Players[0].PassiveUsedThisTurn);
        Assert.Contains(joustRerollEvts, e => e is StrongLuckUsedEvt);
        Assert.Contains(joustRerollEvts, e => e is JoustRevealedEvt);
        Assert.Null(state.PendingChoice);
    }

    [Fact]
    public void TenNewCards_WorkAccordingToExactSpecifications()
    {
        var (engine, state) = NewCleanMatch("H-KAIBA", "H-YUGI", seed: 99);

        // 1. 战士生还：从友方墓地召唤费用 ≤ 5 的战士（忽略 6 费亡灵骷髅骑士，且清除墓地旧强化）
        var deadSword = Give(engine, state, 0, "传说的剑豪", Zone.Graveyard); // 4费 5/4 战士
        deadSword.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, AtkDelta = 3, HpDelta = 3 });
        Give(engine, state, 0, "骷髅骑士", Zone.Graveyard); // 6费 亡灵
        var returning = Give(engine, state, 0, "战士生还", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, returning.Id));
        Assert.Equal(Zone.Board, deadSword.Zone);
        Assert.Equal(5, engine.GetAttack(state, deadSword)); // 逆向移动清除墓地强化
        Assert.Equal(4, engine.GetHealth(state, deadSword));

        // 2. 哥布林暴发户：抽 1 张牌，为对方英雄恢复 5 点生命
        var oppHero = state.GetEntity(state.Players[1].HeroEntityId);
        oppHero.Damage = 9;
        var deckSummonedSkull = Give(engine, state, 0, "恶魔的召唤", Zone.Deck);
        var upstart = Give(engine, state, 0, "哥布林暴发户", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, upstart.Id));
        Assert.Equal(Zone.Hand, deckSummonedSkull.Zone);
        Assert.Equal(4, oppHero.Damage);

        // 3. 恶魔的召唤：6-6-4 恶魔，潜行
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, deckSummonedSkull.Id, SlotIndex: 1));
        Assert.True(engine.HasKeyword(state, deckSummonedSkull, KeywordFlags.Stealth));

        // 4. 狂野迅猛龙：4-3-4 野兽 突袭，对手每比我方多 1 个随从减 1 费
        for (int s = 0; s < 5; s++) state.Players[0].MinionSlots[s] = 0;
        Give(engine, state, 1, "独眼巨人", Zone.Board, slot: 0);
        Give(engine, state, 1, "独眼巨人", Zone.Board, slot: 1);
        Give(engine, state, 1, "独眼巨人", Zone.Board, slot: 2);
        var raptor = Give(engine, state, 0, "恐龙 狂野迅猛龙", Zone.Hand);
        Assert.Equal(1, engine.GetCost(state, raptor)); // 敌方3个 - 我方0个 = 减3费 → 1费！
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, raptor.Id, SlotIndex: 0));
        Assert.True(engine.HasKeyword(state, raptor, KeywordFlags.Rush));

        // 5. 左手持剑右手持盾：交换随从当前攻血；对 0 攻随从使用时变为 0 血立即死亡并触发亡语！
        var injuredCyclops = state.GetEntity(state.Players[1].MinionSlots[0]); // 4/5
        injuredCyclops.Damage = 2; // 当前 4/3
        var shieldSword1 = Give(engine, state, 0, "左手持剑右手持盾", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, shieldSword1.Id, TargetId: injuredCyclops.Id));
        Assert.Equal(3, engine.GetAttack(state, injuredCyclops));
        Assert.Equal(4, engine.GetHealth(state, injuredCyclops));

        var stone = Give(engine, state, 0, "太古的白石", Zone.Board, slot: 1); // 0/3
        var dragonInDeck = Give(engine, state, 0, "青眼白龙", Zone.Deck);
        var shieldSword2 = Give(engine, state, 0, "左手持剑右手持盾", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, shieldSword2.Id, TargetId: stone.Id));
        Assert.Equal(Zone.Graveyard, stone.Zone); // 变为 3/0 死亡
        Assert.Equal(Zone.Hand, dragonInDeck.Zone); // 触发亡语抽出青眼白龙！

        // 6. 鹰身少女：抽一张野兽牌，若是「鹰身」牌则使其在手牌中获得进化，打出后保留进化效果
        state.Players[0].Deck.Clear();
        var harpieLady = Give(engine, state, 0, "鹰身女郎", Zone.Deck);
        var harpieGirl = Give(engine, state, 0, "鹰身少女", Zone.Hand);
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, harpieGirl.Id, SlotIndex: 1));
        Assert.Equal(Zone.Hand, harpieLady.Zone);
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice!.Kind);
        Assert.Equal(harpieLady.Id, state.PendingChoice.TargetEntityId);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Single(harpieLady.Enchantments); // 手牌中的鹰身女郎已获得进化附魔！

        // 打出手牌中已进化的鹰身女郎（正向移动 手牌→战场，完整保留手牌进化附魔，且场上已有鹰身少女再获 +1/+1 与突袭）
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, harpieLady.Id, SlotIndex: 2));
        Assert.True(harpieLady.Enchantments.Count >= 3);

        // 7. 黑龙之雏：亡语抽一张「真红眼」牌并使其获得手牌进化（即使在对手回合死亡也能向我方请求转盘！）
        var redEyesInDeck = Give(engine, state, 0, "真红眼黑龙", Zone.Deck);
        var chick = Give(engine, state, 0, "黑龙之雏", Zone.Board, slot: 3);
        Give(engine, state, 1, "白骨", Zone.Deck);
        var trapHole = Give(engine, state, 0, "落穴", Zone.Hand);
        state.Players[0].Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, trapHole.Id, SlotIndex: 0));
        engine.Apply(state, new EndTurnCmd(0));

        // 敌方回合用英雄技能点死黑龙之雏 → 触发我方（座位0）的亡语转盘！
        state.Players[1].Mana = 10;
        engine.Apply(state, new HeroPowerCmd(1, chick.Id));
        Assert.Equal(Zone.Graveyard, chick.Zone);
        Assert.Equal(Zone.Hand, redEyesInDeck.Zone);
        Assert.NotNull(state.PendingChoice);
        Assert.Equal(0, state.PendingChoice!.Seat);
        Assert.Equal(ChoiceKind.EvolveWheel, state.PendingChoice.Kind);
        engine.Apply(state, new ChooseCmd(0, 0));
        Assert.Single(redEyesInDeck.Enchantments);

        // 8. 落穴：对手随后从手牌打出「独眼巨人」(4/5)，触发我方上一回合埋伏的「落穴」造成 4 点伤害（剩 1 血）！
        var oppPlayed = Give(engine, state, 1, "独眼巨人", Zone.Hand);
        var trapEvts = engine.Apply(state, new PlayCardCmd(1, oppPlayed.Id, SlotIndex: 3));
        Assert.Contains(trapEvts, e => e is TrapTriggeredEvt t && t.EntityId == trapHole.Id);
        Assert.Equal(1, engine.GetHealth(state, oppPlayed));
    }

    [Fact]
    public void SakuretsuArmor_Doriado_And_CoinArt_WorkAsDesigned()
    {
        var (engine, state) = NewCleanMatch("H-KAIBA", "H-YUGI", seed: 123);
        Give(engine, state, 0, "白骨", Zone.Deck);
        Give(engine, state, 1, "白骨", Zone.Deck);

        // 0. 幸运币卡图已配置
        Assert.Equal("res://assets/cards/COIN.webp", engine.GetCardDef(RulesConfig.CoinCardId).Art);

        // 1. 炸裂装甲：当敌方随从攻击时，对其造成 1 点伤害 4 次（可先破屏障再打 3 点！）
        var sakuretsu = Give(engine, state, 0, "炸裂装甲", Zone.Hand);
        engine.Apply(state, new PlayCardCmd(0, sakuretsu.Id, SlotIndex: 0));
        engine.Apply(state, new EndTurnCmd(0));

        var shieldedAttacker = Give(engine, state, 1, "精灵剑士", Zone.Board, slot: 0); // 2/3 屏障
        var myTarget = Give(engine, state, 0, "独眼巨人", Zone.Board, slot: 0); // 4/5
        var atkEvts = engine.Apply(state, new AttackCmd(1, shieldedAttacker.Id, myTarget.Id));
        Assert.Contains(atkEvts, e => e is TrapTriggeredEvt t && t.EntityId == sakuretsu.Id);
        Assert.Contains(atkEvts, e => e is DivineShieldPoppedEvt d && d.EntityId == shieldedAttacker.Id);
        Assert.Equal(Zone.Graveyard, shieldedAttacker.Zone); // 第 1 伤破屏障，后 3 伤刚好打死 3 血的精灵剑士！
        Assert.Equal(5, engine.GetHealth(state, myTarget)); // 攻击者死在攻击前，我方随从无伤

        // 2. 多莉雅德：4-3-6，冻结任何受到该随从伤害的角色（未造成伤害时不冻结）
        engine.Apply(state, new EndTurnCmd(1));
        var doriado = Give(engine, state, 0, "多莉雅德", Zone.Board, slot: 1);
        doriado.Keywords |= KeywordFlags.Windfury;
        var enemyWithShield = Give(engine, state, 1, "精灵剑士", Zone.Board, slot: 1); // 2/3 屏障
        engine.Apply(state, new AttackCmd(0, doriado.Id, enemyWithShield.Id));
        Assert.False(enemyWithShield.IsFrozen); // 被屏障完全抵消未受伤，不冻结

        engine.Apply(state, new AttackCmd(0, doriado.Id, enemyWithShield.Id));
        Assert.Equal(Zone.Graveyard, enemyWithShield.Zone);

        // 也测试打在大型随从身上（受伤后立刻冻结）
        var enemyBig = Give(engine, state, 1, "蓝宝石龙", Zone.Board, slot: 2); // 5/5
        doriado.AttacksThisTurn = 0;
        engine.Apply(state, new AttackCmd(0, doriado.Id, enemyBig.Id));
        Assert.True(enemyBig.IsFrozen);
        Assert.Equal(2, engine.GetHealth(state, enemyBig));
    }

    [Fact]
    public void StarterDecks_RoundRobinTournament_AllThreeHeroesAreCompetitive()
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var ai = new GreedyAgent();
        var starters = DeckCodec.CreateStarterDecks(db);
        Assert.Equal(3, starters.Count);

        var wins = starters.ToDictionary(d => d.HeroId, _ => 0);
        var gamesPlayed = starters.ToDictionary(d => d.HeroId, _ => 0);

        const int gamesPerOrderedPair = 30; // 6 组先后手配对 × 30 局 = 180 局完整实战对弈
        ulong seedCounter = 1000;

        for (int i = 0; i < starters.Count; i++)
        {
            for (int j = 0; j < starters.Count; j++)
            {
                if (i == j) continue;
                var d0 = starters[i];
                var d1 = starters[j];
                int pairWins0 = 0, pairWins1 = 0;

                for (int g = 0; g < gamesPerOrderedPair; g++)
                {
                    ulong seed = (++seedCounter) * 0x9E3779B97F4A7C15UL;
                    var state = GameEngine.Create1v1(db, seed, d0.HeroId, d0.CardIds, d1.HeroId, d1.CardIds,
                        extraDeck0: d0.ExtraCardIds, extraDeck1: d1.ExtraCardIds);

                    int steps = 0;
                    while (state.Phase != GamePhase.GameOver && ++steps < 2500)
                    {
                        int seat = state.Phase == GamePhase.Mulligan
                            ? (!state.Players[0].MulliganDone ? 0 : 1)
                            : state.PendingChoice != null ? state.PendingChoice.Seat : state.CurrentTeam;
                        engine.Apply(state, ai.Decide(engine, state, seat));
                    }

                    Assert.Equal(GamePhase.GameOver, state.Phase);
                    gamesPlayed[d0.HeroId]++;
                    gamesPlayed[d1.HeroId]++;
                    if (state.WinningTeam == 0) { wins[d0.HeroId]++; pairWins0++; }
                    else if (state.WinningTeam == 1) { wins[d1.HeroId]++; pairWins1++; }
                }

                _output.WriteLine($"[先手 {d0.Name}({d0.HeroId}) vs 后手 {d1.Name}({d1.HeroId})]: {pairWins0} - {pairWins1}");
            }
        }

        foreach (var d in starters)
        {
            int w = wins[d.HeroId];
            int total = gamesPlayed[d.HeroId];
            int pct = w * 100 / total;
            _output.WriteLine($"=== 英雄总成绩 {d.Name} ({d.HeroId}): {w}/{total} ({pct}%) ===");
            // 确保三套预组实战胜率均处于 38% ~ 62% 的均衡竞技区间
            Assert.InRange(pct, 38, 62);
        }
    }
}
