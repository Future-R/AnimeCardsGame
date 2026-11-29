using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.Tests;

public class RulesEngineTests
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

    private static List<string> BuildStandardDeck(CardDatabase db, int seed = 1)
    {
        var pool = db.All.Where(c => c.Collectible && !c.IsFusion).ToList();
        var rng = new DeterministicRng((ulong)seed);
        var deck = new List<string>(30);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        while (deck.Count < 30)
        {
            var c = pool[rng.NextInt(pool.Count)];
            int max = c.Rarity == Rarity.Legendary ? 1 : 2;
            counts.TryGetValue(c.Id, out int cur);
            if (cur >= max) continue;
            counts[c.Id] = cur + 1;
            deck.Add(c.Id);
        }
        return deck;
    }

    private static (GameEngine Engine, GameState State) NewStarted1v1(ulong seed = 42, IReadOnlyList<string>? deck0 = null, IReadOnlyList<string>? deck1 = null)
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var d0 = deck0 ?? BuildStandardDeck(db, 10);
        var d1 = deck1 ?? BuildStandardDeck(db, 20);
        var state = GameEngine.Create1v1(db, seed, "H-KAIBA", d0, "H-YUGI", d1);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        return (engine, state);
    }

    [Fact]
    public void Mulligan_And_Coin_SetupCorrectly()
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var state = GameEngine.Create1v1(db, 99, "H-KAIBA", BuildStandardDeck(db, 1), "H-YUGI", BuildStandardDeck(db, 2));

        Assert.Equal(GamePhase.Mulligan, state.Phase);
        Assert.Equal(3, state.Players[0].Hand.Count);
        Assert.Equal(4, state.Players[1].Hand.Count);

        // 先手换掉前 2 张，后手不换
        int[] tossed = state.Players[0].Hand.Take(2).ToArray();
        engine.Apply(state, new MulliganCmd(0, tossed));
        Assert.Equal(GamePhase.Mulligan, state.Phase);

        engine.Apply(state, new MulliganCmd(1));
        Assert.Equal(GamePhase.Main, state.Phase);
        Assert.Equal(0, state.CurrentTeam);
        Assert.Equal(1, state.TurnNumber);

        // 先手进入第 1 回合抽了 1 张（共 4 张，1 费）；后手 4 张起手 + 1 枚幸运币 = 5 张
        Assert.Equal(4, state.Players[0].Hand.Count);
        Assert.Equal(1, state.Players[0].Mana);
        Assert.Equal(5, state.Players[1].Hand.Count);
        Assert.Contains(state.Players[1].Hand, id => state.GetEntity(id).CardId == RulesConfig.CoinCardId);
    }

    [Fact]
    public void Mana_Overload_And_Coin_WorkCorrectly()
    {
        var (engine, state) = NewStarted1v1();
        // 先手结束回合，轮到后手（1费 + 幸运币）
        engine.Apply(state, new EndTurnCmd(0));
        var p1 = state.Players[1];
        Assert.Equal(1, p1.Mana);

        int coinId = p1.Hand.First(id => state.GetEntity(id).CardId == RulesConfig.CoinCardId);
        engine.Apply(state, new PlayCardCmd(1, coinId));
        Assert.Equal(2, p1.Mana);

        // 塞一张强欲之壶（2费，过载1）并打出
        var potDef = Db.Value.FindByName("强欲之壶")!;
        var pot = engine.CreateCardEntity(state, potDef, 1, Zone.Hand);
        p1.Hand.Add(pot.Id);
        engine.Apply(state, new PlayCardCmd(1, pot.Id));
        Assert.Equal(0, p1.Mana);
        Assert.Equal(1, p1.OverloadNext);

        // 下回合后手应为 MaxMana=2，锁定 1，可用 1
        engine.Apply(state, new EndTurnCmd(1));
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(2, p1.MaxMana);
        Assert.Equal(1, p1.OverloadLocked);
        Assert.Equal(1, p1.Mana);
        Assert.Equal(0, p1.OverloadNext);
    }

    [Fact]
    public void Fatigue_And_Mill_DoNotTriggerDiscardAndScaleLinearly()
    {
        var emptyDeck = Array.Empty<string>();
        var (engine, state) = NewStarted1v1(1, emptyDeck, emptyDeck);
        // Create1v1 起手抽 3 张疲劳 (1+2+3=6) + 第 1 回合抽 1 张疲劳 (4) = 10 点伤害
        var h0 = state.GetEntity(state.Players[0].HeroEntityId);
        Assert.Equal(4, state.Players[0].FatigueCounter);
        Assert.Equal(20, engine.GetHealth(state, h0));

        // 验证手牌满 10 张时爆牌进墓地
        var axeDef = Db.Value.FindByName("巨斧袭击者")!;
        var p0 = state.Players[0];
        for (int i = 0; i < 10; i++)
        {
            var c = engine.CreateCardEntity(state, axeDef, 0, Zone.Hand);
            p0.Hand.Add(c.Id);
        }
        var deckCard = engine.CreateCardEntity(state, axeDef, 0, Zone.Deck);
        p0.Deck.Add(deckCard.Id);

        var evts = new List<GameEvent>();
        var drawn = engine.DrawOneCard(state, p0, evts);
        Assert.Null(drawn);
        Assert.Contains(evts, e => e is CardBurnedEvt b && b.EntityId == deckCard.Id);
        Assert.Equal(Zone.Graveyard, deckCard.Zone);
    }

    [Fact]
    public void MinionSlots_Rush_Taunt_DivineShield_Windfury_Freeze_And_DeathOrder()
    {
        var (engine, state) = NewStarted1v1();
        var p0 = state.Players[0];
        var p1 = state.Players[1];
        p0.Mana = 10; p0.MaxMana = 10;

        // 敌方放置嘲讽随从「岩石巨兵」(1/6 嘲讽) 与普通随从「巨斧袭击者」(4/4)
        var rock = engine.CreateCardEntity(state, Db.Value.FindByName("岩石巨兵")!, 1, Zone.Board);
        rock.SlotIndex = 0; rock.PlayOrder = state.NextPlayOrder++;
        p1.MinionSlots[0] = rock.Id;

        var axe = engine.CreateCardEntity(state, Db.Value.FindByName("巨斧袭击者")!, 1, Zone.Board);
        axe.SlotIndex = 1; axe.PlayOrder = state.NextPlayOrder++;
        p1.MinionSlots[1] = axe.Id;

        // 我方从手牌打出「青眼白龙」(8费 9/9 突袭)，此时 10 费选择爆裂支付 10 费
        var bewd = engine.CreateCardEntity(state, Db.Value.FindByName("青眼白龙")!, 0, Zone.Hand);
        p0.Hand.Add(bewd.Id);
        // 即使给青眼白龙减 5 费，爆裂仍需支付固定 10 费
        bewd.Enchantments.Add(new Enchantment { Id = state.NextEnchantmentId++, CostDelta = -5 });
        Assert.Equal(3, engine.GetCost(state, bewd));

        engine.Apply(state, new PlayCardCmd(0, bewd.Id, SlotIndex: 2, UseBurst: true));
        Assert.Equal(0, p0.Mana);
        Assert.True(bewd.PaidBurst);

        // 突袭当回合不能打脸，且由于嘲讽存在也不能打非嘲讽的巨斧袭击者
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, bewd.Id, p1.HeroEntityId)));
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, bewd.Id, axe.Id)));
        Assert.Null(engine.Validate(state, new AttackCmd(0, bewd.Id, rock.Id)));

        // 给岩石巨兵挂圣盾：第一次攻击破盾无伤，赋予青眼白龙风怒再打一次将其击杀
        rock.Keywords |= KeywordFlags.DivineShield;
        bewd.Keywords |= KeywordFlags.Windfury;

        // 青眼白龙爆裂后本身也是 12/12 + 圣盾：第 1 击双方各自破圣盾（均无伤），第 2 击击杀岩石巨兵并受 1 点反伤剩 11 血
        var evts1 = engine.Apply(state, new AttackCmd(0, bewd.Id, rock.Id));
        Assert.Contains(evts1, e => e is DivineShieldPoppedEvt);
        Assert.Equal(6, engine.GetHealth(state, rock));
        Assert.Equal(12, engine.GetHealth(state, bewd));

        var evts2 = engine.Apply(state, new AttackCmd(0, bewd.Id, rock.Id));
        Assert.Contains(evts2, e => e is EntityDiedEvt d && d.EntityId == rock.Id);
        Assert.Equal(11, engine.GetHealth(state, bewd));
        Assert.Equal(0, p1.MinionSlots[0]);

        // 青眼白龙本回合已耗尽 2 次攻击，此时被冻结应持续到【下个】己方回合结束才解冻
        var freezeEvts = new List<GameEvent>();
        engine.FreezeEntity(state, bewd, freezeEvts);
        Assert.True(bewd.IsFrozen);

        engine.Apply(state, new EndTurnCmd(0));
        Assert.True(bewd.IsFrozen); // 本回合已攻击过，回合末不能立刻解冻

        engine.Apply(state, new EndTurnCmd(1)); // 轮回我方回合
        Assert.NotNull(engine.Validate(state, new AttackCmd(0, bewd.Id, axe.Id))); // 仍被冻结，错过本次攻击
        engine.Apply(state, new EndTurnCmd(0));
        Assert.False(bewd.IsFrozen); // 错过整轮攻击后解冻
    }

    [Fact]
    public void SpellSlots_TrapUniqueness_AmuletDurability_Echo_Tradeable_And_Auras()
    {
        var (engine, state) = NewStarted1v1();
        var p0 = state.Players[0];
        p0.Mana = 10; p0.MaxMana = 10;

        // 1. 同名陷阱默认允许同时放置多张（待确认 #8）
        var trapDef = Db.Value.FindByName("魔法筒")!;
        var t1 = engine.CreateCardEntity(state, trapDef, 0, Zone.Hand);
        var t2 = engine.CreateCardEntity(state, trapDef, 0, Zone.Hand);
        p0.Hand.Add(t1.Id); p0.Hand.Add(t2.Id);

        engine.Apply(state, new PlayCardCmd(0, t1.Id, SlotIndex: 0));
        Assert.Equal(t1.Id, p0.SpellSlots[0]);
        p0.Mana = 10;
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, t2.Id, SlotIndex: 1)));
        engine.Apply(state, new PlayCardCmd(0, t2.Id, SlotIndex: 1));
        Assert.Equal(t2.Id, p0.SpellSlots[1]);
        // 清理槽位 1 供后续护符测试
        p0.SpellSlots[1] = 0; t2.Zone = Zone.Removed;

        // 2. 护符耐久每回合开始 -1，3 回合后进墓地
        var swordDef = Db.Value.FindByName("光之护封剑")!;
        var sword = engine.CreateCardEntity(state, swordDef, 0, Zone.Hand);
        p0.Hand.Add(sword.Id);
        p0.Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, sword.Id, SlotIndex: 1));
        Assert.Equal(3, sword.Durability);

        for (int expected = 2; expected >= 0; expected--)
        {
            engine.Apply(state, new EndTurnCmd(0));
            engine.Apply(state, new EndTurnCmd(1));
            Assert.Equal(expected, sword.Durability);
        }
        Assert.Equal(0, p0.SpellSlots[1]);
        Assert.Equal(Zone.Graveyard, sword.Zone);

        // 3. 光环：黑魔术少女(-2 己方法术) + 人造人(+1 双方法术) + 黑魔术师(法术伤害+3)
        var dmgGirl = engine.CreateCardEntity(state, Db.Value.FindByName("黑魔术少女")!, 0, Zone.Board);
        p0.MinionSlots[0] = dmgGirl.Id;
        var jinzo = engine.CreateCardEntity(state, Db.Value.FindByName("人造人-念力震慑者")!, 1, Zone.Board);
        state.Players[1].MinionSlots[0] = jinzo.Id;
        var dm = engine.CreateCardEntity(state, Db.Value.FindByName("黑魔术师")!, 0, Zone.Board);
        p0.MinionSlots[1] = dm.Id;

        var pot = engine.CreateCardEntity(state, Db.Value.FindByName("强欲之壶")!, 0, Zone.Hand); // 基础 2 费
        p0.Hand.Add(pot.Id);
        int jinzoTax = Db.Value.FindByName("人造人-念力震慑者")!.Effects[0].Actions[0].Amount!.Base;
        Assert.Equal(Math.Max(0, 2 - 2 + jinzoTax), engine.GetCost(state, pot));
        Assert.Equal(4, engine.GetSpellDamage(state, 0));

        // 4. 回响：打出后生成临时复制，回合结束消失
        pot.Keywords |= KeywordFlags.Echo;
        p0.Mana = 10;
        engine.Apply(state, new PlayCardCmd(0, pot.Id));
        int echoId = p0.Hand.Single(id => state.GetEntity(id).IsEchoCopy);
        Assert.True(state.GetEntity(echoId).IsEchoCopy);
        engine.Apply(state, new EndTurnCmd(0));
        Assert.DoesNotContain(echoId, p0.Hand);
        Assert.Equal(Zone.Removed, state.GetEntity(echoId).Zone);

        // 5. 可交易：1 费洗回牌库并抽 1 张
        engine.Apply(state, new EndTurnCmd(1));
        var gaia = engine.CreateCardEntity(state, Db.Value.FindByName("暗黑骑士盖亚")!, 0, Zone.Hand);
        p0.Hand.Add(gaia.Id);
        int deckBefore = p0.Deck.Count;
        engine.Apply(state, new TradeCmd(0, gaia.Id));
        Assert.Equal(deckBefore, p0.Deck.Count); // 抽 1 塞 1，总数不变
        Assert.Equal(Zone.Deck, gaia.Zone);
    }

    [Fact]
    public void Team2v2_SimultaneousTurn_TeamWideTaunt_And_EliminationCleanup()
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var state = GameEngine.Create2v2(db, 777,
            "H-KAIBA", BuildStandardDeck(db, 1),
            "H-YUGI", BuildStandardDeck(db, 2),
            "H-KAIBA", BuildStandardDeck(db, 3),
            "H-YUGI", BuildStandardDeck(db, 4));

        for (int s = 0; s < 4; s++) engine.Apply(state, new MulliganCmd(s));
        Assert.Equal(GamePhase.Main, state.Phase);
        Assert.Equal(0, state.CurrentTeam);

        // 待确认 #3：2v2 同队英雄生命相加并共享 (30 + 30 = 60)，任一队友受伤/叠甲均同步
        Assert.Equal(60, engine.GetHealth(state, state.GetEntity(state.Players[0].HeroEntityId)));
        Assert.Equal(60, engine.GetHealth(state, state.GetEntity(state.Players[2].HeroEntityId)));
        var dmgEvts = new List<GameEvent>();
        engine.DealDamage(state, state.GetEntity(state.Players[0].HeroEntityId), 7, dmgEvts);
        Assert.Equal(53, engine.GetHealth(state, state.GetEntity(state.Players[2].HeroEntityId)));

        // A 队 (座位 0 和 2) 可以同时行动；只有一个人点结束回合不会切换队伍
        engine.Apply(state, new EndTurnCmd(0));
        Assert.Equal(0, state.CurrentTeam);
        Assert.NotNull(engine.Validate(state, new EndTurnCmd(0))); // 不能重复结束
        engine.Apply(state, new EndTurnCmd(2));
        Assert.Equal(1, state.CurrentTeam); // 两人均结束后切到 B 队

        // A 队座位 0 场上有嘲讽随从，应保护整个 A 队（B 队不能绕过打座位 2 的英雄）
        var rock = engine.CreateCardEntity(state, db.FindByName("岩石巨兵")!, 0, Zone.Board);
        rock.SlotIndex = 0;
        state.Players[0].MinionSlots[0] = rock.Id;

        var attacker = engine.CreateCardEntity(state, db.FindByName("巨斧袭击者")!, 1, Zone.Board);
        attacker.SlotIndex = 0;
        attacker.SummonedThisTurn = false;
        state.Players[1].MinionSlots[0] = attacker.Id;

        Assert.NotNull(engine.Validate(state, new AttackCmd(1, attacker.Id, state.Players[2].HeroEntityId)));
        Assert.Null(engine.Validate(state, new AttackCmd(1, attacker.Id, rock.Id)));

        // 座位 0 投降阵亡：其随从区清空，A 队尚未全灭（座位 2 存活），嘲讽解除后座位 1 可直击座位 2 英雄
        engine.Apply(state, new ConcedeCmd(0));
        Assert.False(state.Players[0].IsAlive);
        Assert.Equal(0, state.Players[0].MinionSlots[0]);
        Assert.Equal(GamePhase.Main, state.Phase);
        Assert.Null(engine.Validate(state, new AttackCmd(1, attacker.Id, state.Players[2].HeroEntityId)));

        // 座位 2 再阵亡 → B 队获胜
        engine.Apply(state, new ConcedeCmd(2));
        Assert.Equal(GamePhase.GameOver, state.Phase);
        Assert.Equal(1, state.WinningTeam);
    }

    [Fact]
    public void CommandJsonPolymorphism_RoundTrips()
    {
        GameCommand cmd = new PlayCardCmd(0, 12, SlotIndex: 3, TargetId: 5, UseBurst: true);
        string json = JsonSerializer.Serialize(cmd);
        var back = JsonSerializer.Deserialize<GameCommand>(json);
        Assert.Equal(cmd, back);
    }

    [Fact]
    public void Fuzz_10000RandomGames_NeverCrash_And_CloneDeterminismHolds()
    {
        var db = Db.Value;
        var engine = new GameEngine(db);
        var d0 = BuildStandardDeck(db, 101);
        var d1 = BuildStandardDeck(db, 202);
        var d2 = BuildStandardDeck(db, 303);
        var d3 = BuildStandardDeck(db, 404);

        const int totalGames = 10_000;
        for (int g = 0; g < totalGames; g++)
        {
            ulong seed = (ulong)(g + 1) * 0x9E3779B97F4A7C15UL;
            var heroes = new[] { "H-KAIBA", "H-YUGI", "H-JOEY" };
            bool is2v2 = (g % 5) == 0; // 8000 局 1v1 + 2000 局 2v2
            var state = is2v2
                ? GameEngine.Create2v2(db, seed, heroes[g % 3], d0, heroes[(g + 1) % 3], d1, heroes[(g + 2) % 3], d2, heroes[g % 3], d3)
                : GameEngine.Create1v1(db, seed, heroes[g % 3], d0, heroes[(g + 1) % 3], d1);

            // 前 50 局同时镜像运行一份 Clone，逐步比对命令序列后的 StateHasher.Hash 完全一致
            bool verifyMirror = g < 50;
            GameState? mirror = verifyMirror ? state.Clone() : null;
            if (mirror != null) Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(mirror));

            var driverRng = new DeterministicRng(seed ^ 0xA5A5A5A5A5A5A5A5UL);
            int safetySteps = 0;

            while (state.Phase != GamePhase.GameOver)
            {
                Assert.True(++safetySteps < 4000, $"第 {g} 局超过 4000 步未结束");

                GameCommand? chosen = null;
                if (state.Phase == GamePhase.Mulligan)
                {
                    for (int s = 0; s < state.Players.Length; s++)
                    {
                        if (!state.Players[s].MulliganDone)
                        {
                            var hand = state.Players[s].Hand;
                            var toss = hand.Where(_ => driverRng.NextInt(2) == 0).ToArray();
                            chosen = new MulliganCmd(s, toss);
                            break;
                        }
                    }
                }
                else if (state.PendingChoice != null)
                {
                    var legal = engine.GetLegalCommands(state, state.PendingChoice.Seat);
                    chosen = legal[driverRng.NextInt(legal.Count)];
                }
                else
                {
                    // 从当前队伍所有尚未结束回合的存活玩家中收集动作
                    var candidates = new List<GameCommand>();
                    for (int s = 0; s < state.Players.Length; s++)
                    {
                        var p = state.Players[s];
                        if (p.IsAlive && p.Team == state.CurrentTeam && !p.TurnEnded)
                            candidates.AddRange(engine.GetLegalCommands(state, s));
                    }
                    chosen = candidates[driverRng.NextInt(candidates.Count)];
                }

                Assert.NotNull(chosen);
                engine.Apply(state, chosen!);
                if (mirror != null)
                {
                    engine.Apply(mirror, chosen!);
                    Assert.Equal(StateHasher.Hash(state), StateHasher.Hash(mirror));
                }
            }

            Assert.NotNull(state.WinningTeam);
        }
    }
}
