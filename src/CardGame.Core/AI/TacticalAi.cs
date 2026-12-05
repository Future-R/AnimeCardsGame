using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.AI;

/// <summary>
/// 共享确定性战术 AI 内核（S2 180卡全流派增强版）：
/// - 根除低级失误（严禁对敌方施放天使的骰子/D2护盾/治疗、严禁无收益自伤或自拆后场、严禁失误率挑到自毁动作）
/// - 亡语期望折算 + 嘲讽路障权重 + 回合尾多随从贪心连击推演（彻底解决见到栗子球/绵羊/亡语怪不敢解场的问题）
/// - 大师级艾克佐迪亚运营（防变形壶/手牌抹杀/调和宝牌自毁、算入每回合额外抽牌防爆牌烧部件、支持暗之量产工厂/死者苏生墓地回收、头部在场主动送死即胜）
/// - S2 全机制战术意识（鹰身竖琴师按列精准回手、暗黑界全手牌弃置寻优、强运重转圣杯A、棉花糖破盾斩杀、火山利刃/守墓/溢出治疗威胁评估）
/// - 100% 纯整数确定性运算，无任何 float/double/System.Random/无序集合遍历。
/// </summary>
public static class TacticalAi
{
    public const string ExodiaHeadName = "被封印的艾克佐迪亚";
    private static readonly string[] ExodiaLimbNames =
    {
        "被封印者的右臂",
        "被封印者的左臂",
        "被封印者的右足",
        "被封印者的左足",
    };

    private const long WinScore = 1_000_000_000L;
    private const long LoseScore = -1_000_000_000L;

    public static bool IsExodiaHead(string name) => string.Equals(name, ExodiaHeadName, StringComparison.Ordinal);

    public static int GetExodiaLimbIndex(string name)
    {
        for (int i = 0; i < ExodiaLimbNames.Length; i++)
            if (string.Equals(name, ExodiaLimbNames[i], StringComparison.Ordinal)) return i;
        return -1;
    }

    public static bool IsAnyExodiaPiece(string name) => IsExodiaHead(name) || GetExodiaLimbIndex(name) >= 0;

    /// <summary>检测该座位本局是否运行艾克佐迪亚构筑且五部件仍具备齐聚可能（含墓地回收手段检测）。</summary>
    public static bool HasViableExodiaPlan(GameEngine engine, GameState state, int seat, out int handLimbMask, out bool handHasHead, out int handUniqueTotal)
    {
        var p = state.Players[seat];
        handLimbMask = 0;
        handHasHead = false;
        int liveLimbMask = 0;
        int graveLimbMask = 0;
        bool liveHasHead = false;
        bool graveHasHead = false;
        bool hasLimbRecovery = false;
        bool hasHeadRecovery = false;
        bool hasSpellRecovery = false;
        bool factoryInGrave = false;

        for (int i = 0; i < p.Hand.Count; i++)
        {
            string name = engine.GetCardDef(state.GetEntity(p.Hand[i]).CardId).Name;
            if (IsExodiaHead(name)) { handHasHead = true; liveHasHead = true; }
            int li = GetExodiaLimbIndex(name);
            if (li >= 0) { handLimbMask |= (1 << li); liveLimbMask |= (1 << li); }
            if (name == "暗之量产工厂") hasLimbRecovery = true;
            if (name is "死者苏生" or "神·死者苏生" or "创世神" or "死灵女仆 娜娜") hasHeadRecovery = true;
            if (name == "魔法石采掘") hasSpellRecovery = true;
        }

        for (int i = 0; i < p.Deck.Count; i++)
        {
            string name = engine.GetCardDef(state.GetEntity(p.Deck[i]).CardId).Name;
            if (IsExodiaHead(name)) liveHasHead = true;
            int li = GetExodiaLimbIndex(name);
            if (li >= 0) liveLimbMask |= (1 << li);
            if (name == "暗之量产工厂") hasLimbRecovery = true;
            if (name is "死者苏生" or "神·死者苏生" or "创世神" or "死灵女仆 娜娜") hasHeadRecovery = true;
            if (name == "魔法石采掘") hasSpellRecovery = true;
        }

        // 头部若已在场上（亡语也可触发获胜），仍算头部存活；创世神/娜娜在场也可回收墓地头部
        for (int s = 0; s < p.MinionSlots.Length; s++)
        {
            int mid = p.MinionSlots[s];
            if (mid == 0) continue;
            string name = engine.GetCardDef(state.GetEntity(mid).CardId).Name;
            if (IsExodiaHead(name)) liveHasHead = true;
            if (name is "创世神" or "死灵女仆 娜娜") hasHeadRecovery = true;
        }

        for (int i = 0; i < p.Graveyard.Count; i++)
        {
            string name = engine.GetCardDef(state.GetEntity(p.Graveyard[i]).CardId).Name;
            if (IsExodiaHead(name)) graveHasHead = true;
            int li = GetExodiaLimbIndex(name);
            if (li >= 0) graveLimbMask |= (1 << li);
            if (name == "暗之量产工厂") factoryInGrave = true;
        }

        if (factoryInGrave && hasSpellRecovery) hasLimbRecovery = true;
        int reachableLimbMask = liveLimbMask | (hasLimbRecovery ? graveLimbMask : 0);
        bool reachableHead = liveHasHead || (hasHeadRecovery && graveHasHead);

        handUniqueTotal = CountBits(handLimbMask) + (handHasHead ? 1 : 0);
        return reachableHead && reachableLimbMask == 0b1111;
    }

    /// <summary>智能起手换牌：艾克佐迪亚卡组必留唯一部件与洁净过牌/苟活牌；常规卡组留低费曲线与引擎牌。</summary>
    public static MulliganCmd DecideMulligan(GameEngine engine, GameState state, int seat)
    {
        var p = state.Players[seat];
        bool isExodia = HasViableExodiaPlan(engine, state, seat, out _, out _, out _);
        var toss = new List<int>();
        var keptExodiaNames = new List<string>();
        bool hasCheapPlay = false;

        for (int i = 0; i < p.Hand.Count; i++)
        {
            var ent = state.GetEntity(p.Hand[i]);
            var def = engine.GetCardDef(ent.CardId);
            if (ent.BaseCost <= 2 && !IsAnyExodiaPiece(def.Name) && !IsHandWipeOrRiskyDiscard(def))
                hasCheapPlay = true;
        }

        for (int i = 0; i < p.Hand.Count; i++)
        {
            var ent = state.GetEntity(p.Hand[i]);
            var def = engine.GetCardDef(ent.CardId);

            if (isExodia)
            {
                if (IsAnyExodiaPiece(def.Name))
                {
                    // 每种艾克佐迪亚部件只留第 1 张，重复部件换走找缺件
                    if (!keptExodiaNames.Contains(def.Name))
                        keptExodiaNames.Add(def.Name);
                    else
                        toss.Add(ent.Id);
                    continue;
                }

                // 含全手弃置或随机弃牌的牌在艾克佐迪亚起手直接换走，避免自毁部件
                if (IsHandWipeOrRiskyDiscard(def) || def.Name is "调和的宝牌" or "暗之量产工厂" or "死者苏生")
                {
                    toss.Add(ent.Id);
                    continue;
                }
                if (IsCleanDrawCard(def)) continue;
                if (ent.BaseCost <= 3 && (def.Keywords.Contains(Keyword.Taunt) || def.SpellKind is SpellKind.Trap or SpellKind.Amulet || IsRemovalOrStall(def) || def.Name is "棉花糖" or "骸骨天使" or "圣精灵" or "守墓的使徒"))
                    continue;
                toss.Add(ent.Id);
                continue;
            }

            // 常规构筑：留 1~3 费实用站场/检索/过牌，换走高费卡手牌与起手空转的墓地牌
            if (ent.BaseCost > 3)
            {
                toss.Add(ent.Id);
            }
            else if (HasRandomDiscard(def) || def.Name is "手牌抹杀" or "魔法石采掘" or "死者苏生" or "战士生还" or "暗之量产工厂" or "火星" or "左手持剑右手持盾" or "D2护盾")
            {
                toss.Add(ent.Id);
            }
            else if (ent.BaseCost == 3 && !hasCheapPlay && def.Type == CardType.Spell && def.SpellKind == SpellKind.Normal && !IsCleanDrawCard(def) && !IsRemovalOrStall(def))
            {
                toss.Add(ent.Id);
            }
        }

        return new MulliganCmd(seat, toss.ToArray());
    }

    /// <summary>主决策入口：支持 PendingChoice、防蠢硬过滤、多采样期望评估、2-ply + 残局连击推演与克制失误率。</summary>
    public static GameCommand Decide(
        GameEngine engine,
        GameState state,
        int seat,
        AiProfile? profile = null,
        DeterministicRng? mistakeRng = null,
        int beamWidth = 5)
    {
        if (state.Phase == GamePhase.Mulligan && state.PendingChoice == null)
            return DecideMulligan(engine, state, seat);

        var legal = engine.GetLegalCommands(state, seat);
        if (legal.Count == 0) throw new InvalidOperationException($"座位 {seat} 无任何合法命令");
        if (legal.Count == 1) return legal[0];

        int myTeam = state.Players[seat].Team;
        bool smartDiscover = profile?.SmartDiscover ?? true;

        // 1. 待选择阶段（发现 / 弃牌选择 / 进化转盘 / 圣杯A转盘 / 拼点重掷）
        if (state.PendingChoice != null)
            return DecidePendingChoice(engine, state, seat, myTeam, legal, profile, smartDiscover, mistakeRng);

        bool exodiaPlan = HasViableExodiaPlan(engine, state, seat, out int handLimbs, out bool handHead, out int handUnique);

        // 2. 去重剪枝 + 硬性防蠢过滤（彻底剔除给对手贴骰子/D2护盾、打自己脸、空拆己方后场等荒谬动作）
        var candidates = PruneCommands(engine, state, seat, myTeam, legal, exodiaPlan, handLimbs);

        long endTurnScore = Evaluate(engine, state, myTeam, seat, profile);

        // 3. 第一层（1-ply）全量评估候选动作（对高随机动作做双盐值期望采样，消除单次伪随机幻觉）
        var evaluated = new List<(GameCommand Cmd, long OnePlyScore, GameState AfterState)>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            var cmd = candidates[i];
            if (cmd is EndTurnCmd) continue;
            // 主动取消协同与“再次协同”评分等价，1-ply 下会 A→B→A 死循环；AI 不做主动取消。
            if (cmd is DetachSupportCmd) continue;

            long riskPenalty = ComputeCommandRiskPenalty(engine, state, seat, cmd, exodiaPlan, handLimbs, handUnique);
            if (cmd is DetachSupportCmd) riskPenalty -= 220L;

            var sim = CloneForSim(state, seat, 1);
            engine.Apply(sim, cmd);
            ResolveSimChoices(engine, sim, myTeam, seat, profile, exodiaPlan);

            // 若确定性立刻赢下本局（例如集齐 4 肢拍下艾克佐迪亚、主动送掉场上头部或直接斩杀），且非纯赌运动作，瞬间执行！
            bool multiSample = NeedsMultiSampleRng(engine, state, cmd);
            if (!multiSample && sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam)
                return cmd;

            long sc1 = Evaluate(engine, sim, myTeam, seat, profile);
            long sc = sc1;
            if (multiSample)
            {
                var simB = CloneForSim(state, seat, 2);
                engine.Apply(simB, cmd);
                ResolveSimChoices(engine, simB, myTeam, seat, profile, exodiaPlan);
                long sc2 = Evaluate(engine, simB, myTeam, seat, profile);
                // 两次不同随机流均必胜才直接短接，否则取均值作为真实期望分
                if (sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam
                    && simB.Phase == GamePhase.GameOver && simB.WinningTeam == myTeam)
                    return cmd;
                sc = (sc1 + sc2) / 2L;
            }

            evaluated.Add((cmd, sc + riskPenalty, sim));
        }

        if (evaluated.Count == 0)
            return new EndTurnCmd(seat);

        evaluated.Sort((a, b) => b.OnePlyScore.CompareTo(a.OnePlyScore));

        // 4. 第二层（2-ply）+ 回合尾贪心战斗推演：看穿「先解栗子球/先过牌/先减费/先加攻/先破棉花糖盾 -> 后续群起攻之」
        var finalScored = new List<(GameCommand Cmd, long Score)>(evaluated.Count + 1)
        {
            (new EndTurnCmd(seat), endTurnScore),
        };

        int expandCount = Math.Min(beamWidth, evaluated.Count);
        var expandedIndices = new List<int>(expandCount + 5);
        for (int i = 0; i < expandCount; i++) expandedIndices.Add(i);

        // 优先保证 0 费节奏牌（幸运币/妖精的赠礼等）必定获得展开机会
        for (int i = expandCount; i < evaluated.Count; i++)
        {
            if (evaluated[i].Cmd is PlayCardCmd pc)
            {
                var e = state.TryGetEntity(pc.EntityId);
                if (e != null && engine.GetCost(state, e) == 0 && engine.GetCardDef(e.CardId).Type == CardType.Spell)
                {
                    expandedIndices.Add(i);
                    break;
                }
            }
        }
        // 优先保证「攻击敌方守护随从（如栗子球/绵羊）」至少有一个候选进入 2-ply + 残局连击推演，绝不被手牌动作挤出视野！
        for (int i = expandCount; i < evaluated.Count; i++)
        {
            if (!expandedIndices.Contains(i) && evaluated[i].Cmd is AttackCmd atkCmd)
            {
                var tgt = state.TryGetEntity(atkCmd.TargetId);
                if (tgt is { Zone: Zone.Board } && engine.HasKeyword(state, tgt, KeywordFlags.Taunt))
                {
                    expandedIndices.Add(i);
                    break;
                }
            }
        }
        for (int i = expandCount; i < evaluated.Count && expandedIndices.Count < expandCount + 4; i++)
        {
            if (!expandedIndices.Contains(i) && IsComboSetupCommand(engine, state, evaluated[i].Cmd))
                expandedIndices.Add(i);
        }

        for (int i = 0; i < evaluated.Count; i++)
        {
            var (cmd, onePly, sim1) = evaluated[i];
            long bestSeqScore = onePly;

            if (cmd is not DetachSupportCmd && expandedIndices.Contains(i) && sim1.Phase == GamePhase.Main && sim1.CurrentTeam == myTeam && !sim1.Players[seat].TurnEnded)
            {
                long followScore = EvaluateBestFollowUp(engine, sim1, seat, myTeam, profile);
                if (followScore > bestSeqScore)
                    bestSeqScore = followScore;
            }

            finalScored.Add((cmd, bestSeqScore));
        }

        finalScored.Sort((a, b) => b.Score.CompareTo(a.Score));

        // 5. 克制拟人失误率：仅在分差极接近（<= 220 分）且绝不显著劣于空过时才小幅波动，杜绝任何自杀/资敌操作！
        int mistakePct = profile?.MistakePercent ?? 0;
        if (mistakePct > 0 && mistakeRng != null && finalScored.Count > 1 && finalScored[0].Score < WinScore / 2)
        {
            if (mistakeRng.NextInt(100) < mistakePct)
            {
                long topScore = finalScored[0].Score;
                var plausible = new List<GameCommand>(3);
                for (int i = 1; i < finalScored.Count && plausible.Count < 3; i++)
                {
                    var cand = finalScored[i];
                    if (cand.Cmd is EndTurnCmd && topScore >= endTurnScore + 380L) continue;
                    if (topScore - cand.Score <= 220L && cand.Score >= endTurnScore - 80L)
                        plausible.Add(cand.Cmd);
                }
                if (plausible.Count > 0)
                    return plausible[mistakeRng.NextInt(plausible.Count)];
            }
        }

        return finalScored[0].Cmd;
    }

    private static GameCommand DecidePendingChoice(
        GameEngine engine,
        GameState state,
        int seat,
        int myTeam,
        List<GameCommand> legal,
        AiProfile? profile,
        bool smartDiscover,
        DeterministicRng? fallbackRng)
    {
        var pc = state.PendingChoice!;
        if (pc.Kind == ChoiceKind.EvolveWheel)
        {
            if (legal.Count >= 2 && ShouldRerollEvolve(engine, state, pc))
                return legal[1];
            return legal[0];
        }
        if (pc.Kind == ChoiceKind.JoustReroll)
        {
            if (legal.Count >= 2 && ShouldRerollJoust(pc))
                return legal[1];
            return legal[0];
        }
        if (pc.Kind == ChoiceKind.SpinWheel)
        {
            if (legal.Count >= 2 && ShouldRerollSpinWheel(pc))
                return legal[1];
            return legal[0];
        }

        bool exodiaPlan = HasViableExodiaPlan(engine, state, seat, out _, out _, out _);

        // 非智能发现仅对普通三选一发现降低精度；手动弃牌永远启用精确选择以免错弃核心牌
        if (!smartDiscover && pc.Kind != ChoiceKind.DiscardFromHand && !exodiaPlan && fallbackRng != null)
            return legal[fallbackRng.NextInt(legal.Count)];

        GameCommand bestChoice = legal[0];
        long bestChoiceScore = long.MinValue;
        for (int i = 0; i < legal.Count; i++)
        {
            long choiceBias = 0L;
            if (pc.Kind == ChoiceKind.DiscardFromHand && i < pc.OptionEntityIds.Count)
                choiceBias = ComputeManualDiscardBias(engine, state, seat, pc.OptionEntityIds[i], exodiaPlan);

            var sim = CloneForSim(state, seat, i + 1);
            engine.Apply(sim, legal[i]);
            ResolveSimChoices(engine, sim, myTeam, seat, profile, exodiaPlan);
            long sc = Evaluate(engine, sim, myTeam, seat, profile) + choiceBias;
            if (sc > bestChoiceScore)
            {
                bestChoiceScore = sc;
                bestChoice = legal[i];
            }
        }
        return bestChoice;
    }

    /// <summary>手动选择弃牌时的启发修正：严禁弃掉唯一艾克佐迪亚部件，重奖弃置暗黑界/白石/漆黑斗龙。</summary>
    private static long ComputeManualDiscardBias(GameEngine engine, GameState state, int seat, int discardEntityId, bool exodiaPlan)
    {
        var ent = state.TryGetEntity(discardEntityId);
        if (ent == null) return 0L;
        var def = engine.GetCardDef(ent.CardId);

        if (exodiaPlan && IsAnyExodiaPiece(def.Name))
        {
            // 若手牌里有 2 张以上同名部件，弃掉多余重复件完全安全；唯一件则严禁弃置！
            int copies = 0;
            var hand = state.Players[seat].Hand;
            for (int i = 0; i < hand.Count; i++)
                if (engine.GetCardDef(state.GetEntity(hand[i]).CardId).Name == def.Name) copies++;
            if (copies <= 1) return -60_000L;
            return +250L;
        }

        // 弃置正收益触发牌主动加分
        return def.Name switch
        {
            "暗黑界之龙神 黑拉法" => +950L,
            "漆黑的斗龙" => +620L,
            "暗黑界的术师 丝诺" => +480L,
            "太古的白石" or "传说的白石" => +440L,
            _ => 0L,
        };
    }

    /// <summary>回合内再往前看一步 + 对最优分支做贪心连击收尾，兼顾多步破墙斩杀视野与千局压测吞吐性能。</summary>
    private static long EvaluateBestFollowUp(GameEngine engine, GameState state, int seat, int myTeam, AiProfile? profile)
    {
        long baseEval = EvaluateWithCombatTail(engine, state, seat, myTeam, profile);
        var nextLegal = engine.GetLegalCommands(state, seat);
        if (nextLegal.Count <= 1) return baseEval;

        bool exodiaPlan = HasViableExodiaPlan(engine, state, seat, out int handLimbs, out _, out int handUnique);
        var pruned = PruneCommands(engine, state, seat, myTeam, nextLegal, exodiaPlan, handLimbs, maxKeep: 12);
        long best = baseEval;
        GameState? bestFollowSim = null;
        long bestFollowRaw = long.MinValue;
        long bestFollowRisk = 0L;

        for (int i = 0; i < pruned.Count; i++)
        {
            var cmd = pruned[i];
            if (cmd is EndTurnCmd or AttachSupportCmd or DetachSupportCmd) continue;

            long risk = ComputeCommandRiskPenalty(engine, state, seat, cmd, exodiaPlan, handLimbs, handUnique);
            var sim = CloneForSim(state, seat, 3);
            engine.Apply(sim, cmd);
            ResolveSimChoices(engine, sim, myTeam, seat, profile, exodiaPlan);

            if (sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam)
                return WinScore - 10_000L;
            if (CanFinishByFreeAttacks(engine, sim, seat, myTeam))
                return WinScore - 18_000L;

            long sc = Evaluate(engine, sim, myTeam, seat, profile) + risk;
            if (sc > best) best = sc;
            if (sc > bestFollowRaw)
            {
                bestFollowRaw = sc;
                bestFollowSim = sim;
                bestFollowRisk = risk;
            }
        }

        if (bestFollowSim != null)
        {
            long tailScore = EvaluateWithCombatTail(engine, bestFollowSim, seat, myTeam, profile) + bestFollowRisk;
            if (tailScore > best) best = tailScore;
        }

        return best;
    }

    /// <summary>
    /// 在多步推演叶节点上，若己方场上仍有未行动的攻击者，快速贪心模拟剩余合理攻击（至多 3 步）：
    /// 彻底解决 2-ply 视野装不下「先交 1~2 频率拆掉栗子球/绵羊，后面大怪接着踢脸或优势吃怪」的问题！
    /// </summary>
    private static long EvaluateWithCombatTail(GameEngine engine, GameState state, int seat, int myTeam, AiProfile? profile)
    {
        long curBest = Evaluate(engine, state, myTeam, seat, profile);
        if (state.Phase != GamePhase.Main || state.CurrentTeam != myTeam || state.PendingChoice != null)
            return curBest;

        var p = state.Players[seat];
        if (p.TurnEnded) return curBest;

        // 快速检查是否存在可攻击单位（零克隆早退）
        int readyUnits = 0;
        for (int s = 0; s < p.MinionSlots.Length; s++)
        {
            int mid = p.MinionSlots[s];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (!m.IsFrozen && m.AttacksThisTurn < engine.GetMaxAttacks(state, m)
                && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge)))
                readyUnits++;
        }
        var hero = state.GetEntity(p.HeroEntityId);
        if (!hero.IsFrozen && engine.GetAttack(state, hero) > 0 && hero.AttacksThisTurn < engine.GetMaxAttacks(state, hero))
            readyUnits++;

        if (readyUnits == 0) return curBest;
        if (CanFinishByFreeAttacks(engine, state, seat, myTeam))
            return WinScore - 20_000L;

        var rollSim = CloneForSim(state, seat, 7);
        for (int step = 0; step < 3 && rollSim.Phase == GamePhase.Main && rollSim.CurrentTeam == myTeam && rollSim.PendingChoice == null; step++)
        {
            var leg = engine.GetLegalCommands(rollSim, seat);
            AttackCmd? bestAtk = null;
            long bestStepScore = curBest;
            int checkedAtks = 0;

            for (int i = 0; i < leg.Count && checkedAtks < 5; i++)
            {
                if (leg[i] is not AttackCmd atk) continue;
                checkedAtks++;
                var branch = CloneForSim(rollSim, seat, 11 + step);
                engine.Apply(branch, atk);
                if (branch.PendingChoice != null)
                    ResolveSimChoices(engine, branch, myTeam, seat, profile, false);

                if (branch.Phase == GamePhase.GameOver && branch.WinningTeam == myTeam)
                    return WinScore - 25_000L - step * 100L;

                long bScore = Evaluate(engine, branch, myTeam, seat, profile);
                if (bScore > bestStepScore)
                {
                    bestStepScore = bScore;
                    bestAtk = atk;
                }
            }

            if (bestAtk == null) break;
            engine.Apply(rollSim, bestAtk);
            if (rollSim.PendingChoice != null)
                ResolveSimChoices(engine, rollSim, myTeam, seat, profile, false);
            curBest = bestStepScore;
        }

        return curBest;
    }

    /// <summary>快速模拟本回合剩余随从/英雄直接打脸是否足以本回合斩杀。</summary>
    private static bool CanFinishByFreeAttacks(GameEngine engine, GameState state, int seat, int myTeam)
    {
        int minEnemyHp = int.MaxValue;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            var h = state.GetEntity(ep.HeroEntityId);
            int totalHp = engine.GetHealth(state, h) + h.Armor;
            if (totalHp < minEnemyHp) minEnemyHp = totalHp;
        }
        if (minEnemyHp > 28) return false;

        var p = state.Players[seat];
        int readyAtk = 0;
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            int maxAtks = engine.GetMaxAttacks(state, m);
            if (!m.IsFrozen && m.AttacksThisTurn < maxAtks && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Charge)))
                readyAtk += engine.GetAttack(state, m) * (maxAtks - m.AttacksThisTurn);
        }
        var myHero = state.GetEntity(p.HeroEntityId);
        if (!myHero.IsFrozen && myHero.AttacksThisTurn < engine.GetMaxAttacks(state, myHero))
            readyAtk += engine.GetAttack(state, myHero);

        if (readyAtk < minEnemyHp) return false;

        var sim = CloneForSim(state, seat, 5);
        for (int step = 0; step < 6 && sim.Phase == GamePhase.Main && sim.CurrentTeam == myTeam; step++)
        {
            var leg = engine.GetLegalCommands(sim, seat);
            AttackCmd? faceAtk = null;
            for (int i = 0; i < leg.Count; i++)
            {
                if (leg[i] is AttackCmd a)
                {
                    var tgt = sim.TryGetEntity(a.TargetId);
                    if (tgt != null && tgt.Zone == Zone.HeroZone && sim.Players[tgt.OwnerSeat].Team != myTeam)
                    {
                        faceAtk = a;
                        break;
                    }
                }
            }
            if (faceAtk == null) break;
            engine.Apply(sim, faceAtk);
            if (sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam)
                return true;
            if (sim.PendingChoice != null) break;
        }

        return false;
    }

    private static void ResolveSimChoices(GameEngine engine, GameState sim, int myTeam, int mySeat, AiProfile? profile, bool exodiaPlan)
    {
        int safety = 0;
        while (sim.PendingChoice != null && sim.Phase != GamePhase.GameOver && ++safety < 6)
        {
            var pc = sim.PendingChoice;
            if (pc.Kind == ChoiceKind.EvolveWheel)
            {
                int idx = (pc.OptionCount >= 2 && ShouldRerollEvolve(engine, sim, pc)) ? 1 : 0;
                engine.Apply(sim, new ChooseCmd(pc.Seat, idx));
                continue;
            }
            if (pc.Kind == ChoiceKind.JoustReroll)
            {
                int idx = (pc.OptionCount >= 2 && ShouldRerollJoust(pc)) ? 1 : 0;
                engine.Apply(sim, new ChooseCmd(pc.Seat, idx));
                continue;
            }
            if (pc.Kind == ChoiceKind.SpinWheel)
            {
                int idx = (pc.OptionCount >= 2 && ShouldRerollSpinWheel(pc)) ? 1 : 0;
                engine.Apply(sim, new ChooseCmd(pc.Seat, idx));
                continue;
            }
            if (pc.OptionCount <= 1)
            {
                engine.Apply(sim, new ChooseCmd(pc.Seat, 0));
                continue;
            }

            // 完整遍历所有候选（最多 10 张手牌弃置或 4 选 1 发现），绝不漏掉手牌后排的暗黑界/白石！
            int bestIdx = 0;
            long bestSc = long.MinValue;
            int maxOpts = Math.Min(pc.OptionCount, 10);
            for (int oi = 0; oi < maxOpts; oi++)
            {
                long bias = 0L;
                if (pc.Kind == ChoiceKind.DiscardFromHand && pc.Seat == mySeat && oi < pc.OptionEntityIds.Count)
                    bias = ComputeManualDiscardBias(engine, sim, mySeat, pc.OptionEntityIds[oi], exodiaPlan);

                var branch = CloneForSim(sim, mySeat, 20 + oi);
                engine.Apply(branch, new ChooseCmd(pc.Seat, oi));
                long sc = Evaluate(engine, branch, myTeam, mySeat, profile) + bias;
                if (sc > bestSc) { bestSc = sc; bestIdx = oi; }
            }
            engine.Apply(sim, new ChooseCmd(pc.Seat, bestIdx));
        }
    }

    /// <summary>去重等价槽位，剔除自残/资敌低级错误，并为列对位效果（如鹰身竖琴师）保留全部有意义的列。</summary>
    private static List<GameCommand> PruneCommands(
        GameEngine engine,
        GameState state,
        int seat,
        int myTeam,
        List<GameCommand> legal,
        bool exodiaPlan,
        int handLimbMask,
        int maxKeep = 48)
    {
        var result = new List<GameCommand>(Math.Min(legal.Count, maxKeep));
        var seenFusionKeys = new List<(int FusionId, string MatSig)>();

        static int SlotRank(int s) => s switch { 2 => 0, 1 => 1, 3 => 2, 0 => 3, 4 => 4, _ => 5 };

        var bestPlaySlot = new List<(int EntId, int TargetId, int ChooseIdx, bool Burst, int ColKey, int BestRank, PlayCardCmd Cmd)>();

        for (int i = 0; i < legal.Count; i++)
        {
            var cmd = legal[i];
            if (IsHardBlunderCommand(engine, state, seat, myTeam, cmd, exodiaPlan, handLimbMask))
                continue;

            if (cmd is PlayCardCmd pc)
            {
                int r = SlotRank(pc.SlotIndex);
                // 鹰身竖琴师的登场效果与自身落位列号绑定（弹回对面同列全部卡牌），对敌方该列有牌的槽位独立保留！
                int colKey = -1;
                var ent = state.TryGetEntity(pc.EntityId);
                if (ent != null && pc.SlotIndex >= 0 && engine.GetCardDef(ent.CardId).Name == "鹰身竖琴师")
                {
                    if (EnemyColumnHasAnyCard(state, myTeam, pc.SlotIndex))
                        colKey = pc.SlotIndex;
                }

                int existing = -1;
                for (int j = 0; j < bestPlaySlot.Count; j++)
                {
                    if (bestPlaySlot[j].EntId == pc.EntityId && bestPlaySlot[j].TargetId == pc.TargetId
                        && bestPlaySlot[j].ChooseIdx == pc.ChooseIndex && bestPlaySlot[j].Burst == pc.UseBurst
                        && bestPlaySlot[j].ColKey == colKey)
                    {
                        existing = j;
                        break;
                    }
                }
                if (existing < 0)
                    bestPlaySlot.Add((pc.EntityId, pc.TargetId, pc.ChooseIndex, pc.UseBurst, colKey, r, pc));
                else if (r < bestPlaySlot[existing].BestRank)
                    bestPlaySlot[existing] = (pc.EntityId, pc.TargetId, pc.ChooseIndex, pc.UseBurst, colKey, r, pc);
            }
            else if (cmd is FusionSummonCmd fc)
            {
                var sorted = (int[])fc.MaterialIds.Clone();
                Array.Sort(sorted);
                string sig = string.Join(",", sorted);
                bool dup = false;
                for (int j = 0; j < seenFusionKeys.Count; j++)
                    if (seenFusionKeys[j].FusionId == fc.EntityId && seenFusionKeys[j].MatSig == sig) { dup = true; break; }
                if (!dup)
                {
                    seenFusionKeys.Add((fc.EntityId, sig));
                    result.Add(fc);
                }
            }
            else
            {
                result.Add(cmd);
            }
        }

        for (int i = 0; i < bestPlaySlot.Count; i++)
            result.Add(bestPlaySlot[i].Cmd);

        if (result.Count == 0)
            result.Add(new EndTurnCmd(seat));

        if (result.Count <= maxKeep)
            return result;

        result.Sort((a, b) => CommandPriority(engine, state, seat, b).CompareTo(CommandPriority(engine, state, seat, a)));
        return result.GetRange(0, maxKeep);
    }

    private static bool EnemyColumnHasAnyCard(GameState state, int myTeam, int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= 5) return false;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team == myTeam) continue;
            if (slotIndex < p.MinionSlots.Length && p.MinionSlots[slotIndex] != 0) return true;
            if (slotIndex < p.SpellSlots.Length && p.SpellSlots[slotIndex] != 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 硬性防蠢过滤器：拦截所有因 Side.Any 宽泛目标规则产生的反直觉资敌/自残动作
    /// （如对敌方随从用「天使的骰子」/「D2护盾」、拿火球砸自己脸、拿旋风拆自己陷阱、抵价购物吃 1 费白板抽 0 张）。
    /// </summary>
    private static bool IsHardBlunderCommand(
        GameEngine engine,
        GameState state,
        int seat,
        int myTeam,
        GameCommand cmd,
        bool exodiaPlan,
        int handLimbMask)
    {
        if (cmd is HeroPowerCmd hpCmd)
        {
            var hp = engine.GetHeroPower(state.Players[seat]);
            if (hpCmd.TargetId > 0)
            {
                var tgt = state.TryGetEntity(hpCmd.TargetId);
                if (tgt == null) return false;
                bool tgtEnemy = state.Players[tgt.OwnerSeat].Team != myTeam;
                for (int i = 0; i < hp.Effects.Count; i++)
                {
                    var acts = hp.Effects[i].Actions;
                    for (int a = 0; a < acts.Count; a++)
                    {
                        if (acts[a].Op == ActionOp.Damage && !tgtEnemy)
                            return !IsProfitableFriendlyPop(engine, state, seat, tgt, exodiaPlan, handLimbMask);
                        if (acts[a].Op == ActionOp.Heal && tgtEnemy)
                            return true;
                    }
                }
                return false;
            }

            // 无目标临时加攻技能（如海马「压倒性力量」）：场上无本回合可攻击友方随从时不空按浪费法力
            bool anyNonTempBoardBuff = false;
            bool hasTempBoardAtkBuff = false;
            for (int i = 0; i < hp.Effects.Count; i++)
            {
                var acts = hp.Effects[i].Actions;
                for (int a = 0; a < acts.Count; a++)
                {
                    if (acts[a].Op == ActionOp.Buff
                        && acts[a].Temporary
                        && (acts[a].Hp ?? 0) <= 0
                        && acts[a].Target is { Side: Side.Friendly, Kind: TargetKind.Minion } tSel
                        && tSel.Zone is null or ZoneFilter.Board)
                    {
                        hasTempBoardAtkBuff = true;
                    }
                    else
                    {
                        anyNonTempBoardBuff = true;
                    }
                }
            }
            if (hasTempBoardAtkBuff && !anyNonTempBoardBuff)
            {
                var p = state.Players[seat];
                bool anyCanAttack = false;
                for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                {
                    int mid = p.MinionSlots[slot];
                    if (mid == 0) continue;
                    var m = state.GetEntity(mid);
                    if (m.IsDestroyed || engine.GetHealth(state, m) <= 0 || m.IsFrozen) continue;
                    if (engine.HasKeyword(state, m, KeywordFlags.CannotAttack)) continue;
                    if (m.AttacksThisTurn >= engine.GetMaxAttacks(state, m)) continue;
                    if (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge))
                    {
                        anyCanAttack = true;
                        break;
                    }
                }
                if (!anyCanAttack) return true;
            }
            return false;
        }

        if (cmd is not PlayCardCmd pc) return false;
        var ent = state.TryGetEntity(pc.EntityId);
        if (ent == null) return false;
        var def = engine.GetCardDef(ent.CardId);

        // 无指定目标法术防空发：敌方空场严禁空放清场/弹幕法术，空后场严禁空放大风暴/羽毛扫，空法术墓地严禁空放魔法石采掘
        if (pc.TargetId <= 0)
        {
            switch (def.Name)
            {
                case "千把刀":
                case "闪电风暴":
                case "暗黑界之雷":
                case "地碎":
                case "黑洞":
                    return !HasAnyEnemyMinionOnBoard(engine, state, myTeam);

                case "鹰身女妖的羽毛扫":
                case "大风暴":
                    return !HasAnyEnemyBackrowOrAttachment(state, myTeam);

                case "魔法石采掘":
                {
                    var grave = state.Players[seat].Graveyard;
                    for (int gi = 0; gi < grave.Count; gi++)
                    {
                        var gd = engine.GetCardDef(state.GetEntity(grave[gi]).CardId);
                        if (gd.Type == CardType.Spell && gd.Name != "魔法石采掘") return false;
                    }
                    return true;
                }
            }
            return false;
        }

        var target = state.TryGetEntity(pc.TargetId);
        if (target == null) return false;

        bool isEnemyTarget = state.Players[target.OwnerSeat].Team != myTeam;
        bool isFriendlyTarget = target.OwnerSeat == seat;

        switch (def.Name)
        {
            // 纯正面强化法术：严禁给敌方随从！
            case "天使的骰子":
            case "D2护盾":
                return isEnemyTarget;

            // 暗黑骑士盖亚（消灭一个守护随从）：严禁砍掉自己的守护墙（除非是必胜老艾头等特例）！
            case "暗黑骑士盖亚":
                return isFriendlyTarget && !IsProfitableFriendlyPop(engine, state, seat, target, exodiaPlan, handLimbMask);

            // 抉择治疗：严禁奶敌方角色
            case "鹰身调香师" when pc.ChooseIndex == 1:
                return isEnemyTarget;

            // 后场破坏：严禁拆自己陷阱/护符/装备（唯一例外：拆自己的黑项链刚好斩杀敌方英雄）
            case "旋风":
                if (!isFriendlyTarget) return false;
                if (engine.GetCardDef(target.CardId).Name == "黑项链")
                {
                    int killDmg = 3 + engine.GetSpellDamage(state, seat);
                    return !AnyEnemyHeroWithinLethal(engine, state, myTeam, killDmg);
                }
                return true;

            // 单体直伤：严禁砸己方英雄；砸己方随从仅允许能直接获胜或触发高收益亡语的特例
            case "火星":
            case "火球":
            case "真红眼黑龙":
            case "毁灭咒文-死亡终极咒":
                if (!isFriendlyTarget) return false;
                if (target.Zone == Zone.HeroZone) return true;
                return !IsProfitableFriendlyPop(engine, state, seat, target, exodiaPlan, handLimbMask);

            // 抵价购物：吃 0~1 费随从抽 0 张牌（1/2 = 0），除非主动引爆必胜艾克佐迪亚头或白石/黑龙之雏
            case "抵价购物":
                if (target.BaseCost < 2 && !IsProfitableFriendlyPop(engine, state, seat, target, exodiaPlan, handLimbMask))
                    return true;
                if (engine.GetAttack(state, target) >= 6 && !IsExodiaHead(engine.GetCardDef(target.CardId).Name))
                    return true;
                return false;

            // 交换攻血：防止把敌方 1/10 千年盾变成 10/1，或把己方高攻随从换成 0 血自杀
            case "左手持剑右手持盾":
            {
                int curAtk = engine.GetAttack(state, target);
                int curHp = engine.GetHealth(state, target);
                if (isFriendlyTarget)
                {
                    if (curAtk == 0)
                        return !IsProfitableFriendlyPop(engine, state, seat, target, exodiaPlan, handLimbMask);
                    return curHp <= curAtk;
                }
                if (isEnemyTarget)
                    return curHp > curAtk;
                return false;
            }

            // 夜目流奈 (5/1) 与目标互换身材：严禁拿 5/1 去把敌方小怪换成 5/1
            case "月魔将 夜目流奈":
            {
                if (isEnemyTarget)
                {
                    int tAtk = engine.GetAttack(state, target);
                    int tHp = engine.GetHealth(state, target);
                    return tAtk + tHp < 7 && tAtk < 5;
                }
                return false;
            }
        }

        // 通用检查：对敌方随从装己方装备（除特殊诅咒装备如黑项链外）一律拦截
        if (def.IsEquipment && isEnemyTarget && def.Name != "黑项链")
            return true;

        return false;
    }

    private static bool HasAnyEnemyMinionOnBoard(GameEngine engine, GameState state, int myTeam)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            for (int sl = 0; sl < ep.MinionSlots.Length; sl++)
            {
                int mid = ep.MinionSlots[sl];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (!m.IsDestroyed && engine.GetHealth(state, m) > 0) return true;
            }
        }
        return false;
    }

    private static bool HasAnyEnemyBackrowOrAttachment(GameState state, int myTeam)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            for (int sl = 0; sl < ep.SpellSlots.Length; sl++)
                if (ep.SpellSlots[sl] != 0) return true;
        }
        for (int i = 0; i < state.Entities.Count; i++)
        {
            var e = state.Entities[i];
            if (e.Zone == Zone.Attached && state.Players[e.OwnerSeat].Team != myTeam)
                return true;
        }
        return false;
    }

    private static bool AnyEnemyHeroWithinLethal(GameEngine engine, GameState state, int myTeam, int dmg)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            var h = state.GetEntity(ep.HeroEntityId);
            if (engine.GetHealth(state, h) + h.Armor <= dmg) return true;
        }
        return false;
    }

    private static bool IsProfitableFriendlyPop(
        GameEngine engine,
        GameState state,
        int seat,
        Entity target,
        bool exodiaPlan,
        int handLimbMask)
    {
        if (target.Zone != Zone.Board) return false;
        string tName = engine.GetCardDef(target.CardId).Name;
        // 场上已有艾克佐迪亚头部且手握齐四肢：点掉自己的头瞬间亡语获胜！
        if (exodiaPlan && IsExodiaHead(tName) && handLimbMask == 0b1111)
            return true;
        if (tName is "传说的白石" or "太古的白石" or "黑龙之雏" or "守墓的使徒" or "骸骨天使")
            return true;
        if (tName == "真红眼飞龙")
        {
            var grave = state.Players[seat].Graveyard;
            for (int i = 0; i < grave.Count; i++)
                if (engine.GetCardDef(state.GetEntity(grave[i]).CardId).Name == "真红眼黑龙") return true;
        }
        if (tName == "青眼的少女")
        {
            var hand = state.Players[seat].Hand;
            for (int i = 0; i < hand.Count; i++)
            {
                var hd = engine.GetCardDef(state.GetEntity(hand[i]).CardId);
                if (hd.HasTribe("Dragon") && hd.Cost >= 6) return true;
            }
        }
        return false;
    }

    private static bool NeedsMultiSampleRng(GameEngine engine, GameState state, GameCommand cmd)
    {
        if (cmd is not PlayCardCmd pc) return false;
        var ent = state.TryGetEntity(pc.EntityId);
        if (ent == null) return false;
        string name = engine.GetCardDef(ent.CardId).Name;
        return name is "天使的骰子" or "圣杯A" or "多面手女郎" or "时间魔术师" or "左轮手枪龙"
            or "双管手枪龙" or "天使的施舍" or "神·天使的施舍" or "血腥魔兽人" or "独眼白虎" or "雷电娘娘";
    }

    private static int CommandPriority(GameEngine engine, GameState state, int seat, GameCommand cmd) => cmd switch
    {
        FusionSummonCmd => 120,
        PlayCardCmd pc => GetPlayPriority(engine, state, pc),
        AttackCmd => 98,
        HeroPowerCmd => 92,
        PlayLandmarkCmd => 88,
        AttachSupportCmd => 80,
        TradeCmd => 55,
        EndTurnCmd => 10,
        _ => 40,
    };

    private static int GetPlayPriority(GameEngine engine, GameState state, PlayCardCmd pc)
    {
        var ent = state.TryGetEntity(pc.EntityId);
        if (ent == null) return 50;
        var def = engine.GetCardDef(ent.CardId);
        if (IsExodiaHead(def.Name)) return 150;
        if (IsCleanDrawCard(def)) return 118;
        if (def.Type == CardType.Minion) return 102 + Math.Min(14, ent.BaseCost * 2);
        if (def.Type == CardType.Spell) return 104 + Math.Min(10, ent.BaseCost * 2);
        return 85 + Math.Min(15, ent.BaseCost * 2);
    }

    private static bool IsComboSetupCommand(GameEngine engine, GameState state, GameCommand cmd)
    {
        if (cmd is HeroPowerCmd or FusionSummonCmd or AttachSupportCmd) return true;
        if (cmd is PlayCardCmd pc)
        {
            var ent = state.TryGetEntity(pc.EntityId);
            if (ent == null) return false;
            var def = engine.GetCardDef(ent.CardId);
            if (def.IsEquipment || IsCleanDrawCard(def) || def.Type == CardType.Spell) return true;
            if (def.SpellDamage is > 0 || def.Name is "熟练的黑魔术师" or "黑魔术少女" or "银色小工具" or "金色小工具" or "冲锋陷阵的队长" or "舞蹈妖精" or "圣精灵")
                return true;
        }
        return false;
    }

    /// <summary>风险预扣：严防艾克佐迪亚自毁手牌（变形壶/手牌抹杀/调和的宝牌/天使的施舍），并抑制常规卡组盲弃大哥。</summary>
    private static long ComputeCommandRiskPenalty(
        GameEngine engine,
        GameState state,
        int seat,
        GameCommand cmd,
        bool exodiaPlan,
        int handLimbMask,
        int handUniqueExodia)
    {
        if (cmd is not PlayCardCmd pc) return 0L;
        var ent = state.TryGetEntity(pc.EntityId);
        if (ent == null) return 0L;
        var def = engine.GetCardDef(ent.CardId);
        var hand = state.Players[seat].Hand;

        if (exodiaPlan)
        {
            // 未齐四肢前严禁把唯一艾克佐迪亚肢体或头部当普通随从拍到场上送掉！
            if (IsExodiaHead(def.Name) && handLimbMask != 0b1111)
            {
                int headCopies = CountCardNameInList(engine, state, hand, def.Name);
                if (headCopies <= 1) return -25_000L;
            }
            if (GetExodiaLimbIndex(def.Name) >= 0)
            {
                int limbCopies = CountCardNameInList(engine, state, hand, def.Name);
                if (limbCopies <= 1) return -28_000L;
            }

            if (handUniqueExodia > 0)
            {
                // 全手牌抹除或亡语全弃（变形壶/手牌抹杀/危险机器6型）会直接葬送手里的艾克佐迪亚部件！
                if (def.Name is "变形壶" or "手牌抹杀" or "危险机器6型")
                    return -38_000L;

                // 调和的宝牌会随机弃置最低费牌；由于四肢均为 1 费，除非手里另有 0 费牌垫刀，否则极易弃掉部件！
                if (def.Name == "调和的宝牌")
                {
                    bool hasZeroCostCushion = false;
                    for (int i = 0; i < hand.Count; i++)
                    {
                        if (hand[i] == ent.Id) continue;
                        var he = state.GetEntity(hand[i]);
                        var hd = engine.GetCardDef(he.CardId);
                        if (engine.GetCost(state, he) == 0 && !IsAnyExodiaPiece(hd.Name))
                        {
                            hasZeroCostCushion = true;
                            break;
                        }
                    }
                    if (!hasZeroCostCushion) return -24_000L;
                }

                // 灵魂龙回合结束强制弃 1 张牌，手牌若只剩部件会被迫自弃
                if (def.Name == "灵魂龙")
                    return -8_000L;

                if (HasRandomDiscard(def))
                {
                    int handSize = Math.Max(1, hand.Count);
                    return -(long)handUniqueExodia * 9_000L * 2L / handSize;
                }
            }
        }

        // 见习魔术师在本局尚未施放过任何法术时裸拍会白白浪费发现法术登场
        if (def.Name == "见习魔术师" && state.Players[seat].SpellsCastHistory.Count == 0)
            return -320L;

        // 单体直伤（火星/火球）保留纪律：敌方英雄尚处高血安全线(>13)且己方无施法联动随从时，优先留作解场或斩杀，不在1费空砸满血脸
        if (def.Name is "火星" or "火球" && pc.TargetId > 0)
        {
            var tgt = state.TryGetEntity(pc.TargetId);
            if (tgt is { Zone: Zone.HeroZone } && state.Players[tgt.OwnerSeat].Team != state.Players[seat].Team)
            {
                int eHp = engine.GetHealth(state, tgt) + tgt.Armor;
                int spellDmg = (def.Name == "火球" ? 6 : 2) + engine.GetSpellDamage(state, seat);
                if (eHp - spellDmg > 13)
                {
                    bool hasSpellTrigger = false;
                    var p = state.Players[seat];
                    for (int sl = 0; sl < p.MinionSlots.Length; sl++)
                    {
                        int mid = p.MinionSlots[sl];
                        if (mid == 0) continue;
                        string mn = engine.GetCardDef(state.GetEntity(mid).CardId).Name;
                        if (mn is "熟练的黑魔术师" or "地狱火结界像" or "黑魔术师" or "黑魔术少女")
                        {
                            hasSpellTrigger = true;
                            break;
                        }
                    }
                    if (!hasSpellTrigger) return -230L;
                }
            }
        }

        if (!HasRandomDiscard(def)) return 0L;

        int otherCount = Math.Max(0, hand.Count - 1);
        if (otherCount >= 2)
        {
            long risk = 0L;
            for (int i = 0; i < hand.Count; i++)
            {
                if (hand[i] == ent.Id) continue;
                var hDef = engine.GetCardDef(state.GetEntity(hand[i]).CardId);
                if (hDef.Name is "暗黑界之龙神 黑拉法" or "暗黑界的术师 丝诺" or "漆黑的斗龙" or "传说的白石" or "太古的白石")
                    risk -= 140L; // 手握弃置收益牌时鼓励施放天使的施舍！
                else if (hDef.Rarity is Rarity.Legendary or Rarity.Epic or Rarity.Mythic || hDef.SpellDamage is > 0 || hDef.Cost >= 5)
                    risk += 175L;
                else
                    risk += 40L;
            }
            if (risk > 0L)
                return -(risk * 2L / Math.Max(2, otherCount + 2));
            return Math.Min(320L, -risk);
        }

        return 0L;
    }

    private static int CountCardNameInList(GameEngine engine, GameState state, List<int> entityIds, string cardName)
    {
        int cnt = 0;
        for (int i = 0; i < entityIds.Count; i++)
            if (engine.GetCardDef(state.GetEntity(entityIds[i]).CardId).Name == cardName) cnt++;
        return cnt;
    }

    private static int GetExtraDrawPerTurn(PlayerState p)
    {
        int extra = 0;
        for (int i = 0; i < p.SpecialRules.Count; i++)
            if (p.SpecialRules[i].Kind == BattleSpecialRuleKind.ExtraDrawPerTurn)
                extra += Math.Max(0, p.SpecialRules[i].Amount);
        return extra;
    }

    /// <summary>统一核心局面估值函数（S2 全机制 & 亡语期望折算 & 嘲讽路障感知版）。</summary>
    public static long Evaluate(GameEngine engine, GameState state, int myTeam, int mySeat, AiProfile? profile = null)
    {
        if (state.Phase == GamePhase.GameOver)
        {
            if (state.WinningTeam == myTeam) return WinScore;
            if (state.WinningTeam == -1) return 0L;
            return LoseScore;
        }

        int boardPct = profile?.BoardWeightPct ?? 100;
        int aggroPct = profile?.AggroWeightPct ?? 100;
        int handPct = profile?.HandWeightPct ?? 100;

        bool myExodia = HasViableExodiaPlan(engine, state, mySeat, out _, out _, out _);

        // 统计己方当前仍可发起攻击的场攻总和（用于衡量敌方守护随从「栗子球/绵羊」造成的路障惩罚）
        int myReadyAttackers = 0;
        int myReadyTotalAtk = 0;
        var myPlayer = state.Players[mySeat];
        if (myPlayer.IsAlive && myPlayer.Team == state.CurrentTeam && !myPlayer.TurnEnded)
        {
            for (int slot = 0; slot < myPlayer.MinionSlots.Length; slot++)
            {
                int mid = myPlayer.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                int maxAtks = engine.GetMaxAttacks(state, m);
                if (!m.IsFrozen && m.AttacksThisTurn < maxAtks
                    && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge)))
                {
                    int a = engine.GetAttack(state, m);
                    if (a > 0) { myReadyAttackers++; myReadyTotalAtk += a * (maxAtks - m.AttacksThisTurn); }
                }
            }
        }

        long score = 0;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            long sign = p.Team == myTeam ? +1L : -1L;
            if (!p.IsAlive)
            {
                score += sign * -400_000L;
                continue;
            }

            bool thisExodia = HasViableExodiaPlan(engine, state, s, out int limbMask, out bool hasHead, out _);
            int limbCount = CountBits(limbMask);

            // 1. 艾克佐迪亚五部件战术评估（仅对己方生效，绝不窥探敌方暗手）
            if (s == mySeat && thisExodia)
            {
                long limbBonus = limbCount switch
                {
                    1 => 4_500L,
                    2 => 10_500L,
                    3 => 19_000L,
                    4 => 32_000L,
                    _ => 0L,
                };
                score += limbBonus;
                if (hasHead) score += 6_500L;

                // 若头部已在场上且手握齐四肢，鼓励立即送掉头部触发亡语即胜
                if (!hasHead && limbMask == 0b1111)
                {
                    for (int sl = 0; sl < p.MinionSlots.Length; sl++)
                    {
                        int mid = p.MinionSlots[sl];
                        if (mid != 0 && IsExodiaHead(engine.GetCardDef(state.GetEntity(mid).CardId).Name))
                            score += 9_000L;
                    }
                }

                // 压缩牌库以逼近缺件
                if (p.Deck.Count > 0)
                    score += (35 - Math.Min(35, p.Deck.Count)) * 260L;
            }

            // 防爆牌保护：精确计入下回合初自动抽牌张数（1 + ExtraDrawPerTurn），杜绝老艾每回合双抽却抽到 9 张手牌自爆！
            if (s == mySeat && p.Deck.Count > 0)
            {
                int nextTurnDraws = 1 + GetExtraDrawPerTurn(p);
                int projectedOverflow = p.Hand.Count + nextTurnDraws - state.Config.MaxHandSize;
                if (projectedOverflow > 0)
                    score -= projectedOverflow * (thisExodia ? 3_800L : 420L);
                else if (thisExodia && p.Hand.Count + nextTurnDraws == state.Config.MaxHandSize)
                    score -= 350L; // 留出 1 格缓冲以防亡语/被动补牌爆掉关键部件
            }

            // 2. 英雄生命与护甲（护甲不可回血且会被轻易磨掉，权重适度低于真实血量，防止栗子球 +3 甲吓退进攻！）
            var hero = state.GetEntity(p.HeroEntityId);
            int hp = engine.GetHealth(state, hero);
            long hpUnit = (myExodia && p.Team == myTeam) ? 240L : 145L;
            long armorUnit = (hpUnit * 62L) / 100L; // 常规约 90/点（3 甲 = 270），远低于拆掉 1/1 嘲讽栗子球的综合收益！
            long hpVal = hp * hpUnit + hero.Armor * armorUnit;
            if (hp <= 10) hpVal -= (11 - hp) * (myExodia && p.Team == myTeam ? 380L : 220L);
            if (hp <= 5) hpVal -= 1_400L;
            if (p.Team != myTeam)
                hpVal = hpVal * aggroPct / 100L;
            score += sign * hpVal;

            // 英雄装备武器价值（含石中剑亡语衍生湖中剑期望）
            if (hero.EquipmentId > 0)
            {
                var weapon = state.TryGetEntity(hero.EquipmentId);
                if (weapon is { Zone: Zone.Attached })
                {
                    long wVal = 220L + weapon.BaseAtk * 95L + weapon.Durability * 75L;
                    if (engine.GetCardDef(weapon.CardId).Name == "圣剑 石中剑") wVal += 280L;
                    score += sign * wVal;
                }
            }

            // 3. 手牌资源与过载惩罚（回响临时牌在回合结束即消失，绝不计入永久手牌价值，防止白扔真牌换废回响！）
            int realHandCount = 0;
            int playableEchoCount = 0;
            for (int hi = 0; hi < p.Hand.Count; hi++)
            {
                var he = state.GetEntity(p.Hand[hi]);
                if (!he.IsEchoCopy) realHandCount++;
                else if (p.Team == state.CurrentTeam && !p.TurnEnded && p.Mana >= engine.GetCost(state, he))
                    playableEchoCount++;
            }
            long handVal = (realHandCount * 180L + playableEchoCount * 25L + p.ExtraDeck.Count * 35L - p.OverloadNext * 95L) * handPct / 100L;
            score += sign * handVal;

            if (s == mySeat && p.Hand.Count > 0)
            {
                int dragonsInHand = 0;
                bool hasDragonPayoff = false;
                for (int hi = 0; hi < p.Hand.Count; hi++)
                {
                    var hEnt = state.GetEntity(p.Hand[hi]);
                    var hDef = engine.GetCardDef(hEnt.CardId);
                    if (hDef.HasTribe("Dragon")) dragonsInHand++;
                    if (hDef.Name is "青眼亚白龙" or "诅咒之龙" or "唤龙笛") hasDragonPayoff = true;
                    // 手牌强化/减费感知（让银色小工具、金色小工具、冲锋陷阵的队长、鹰身先知等铺垫价值清晰可见！）
                    int costRed = Math.Max(0, hEnt.BaseCost - engine.GetCost(state, hEnt));
                    if (costRed > 0) score += Math.Min(4, costRed) * 55L;
                    if (hDef.Type == CardType.Minion)
                    {
                        int handBuffAtk = Math.Max(0, engine.GetAttack(state, hEnt) - (hDef.Attack ?? 0));
                        int handBuffHp = Math.Max(0, engine.GetMaxHealth(state, hEnt) - (hDef.Health ?? 0));
                        score += handBuffAtk * 55L + handBuffHp * 45L;
                    }
                }
                if (hasDragonPayoff && dragonsInHand >= 1) score += 200L;
            }

            // 4. 场面随从评估
            long boardVal = 0;
            bool hasFusionExtra = p.ExtraDeck.Count > 0;
            int spellcastersOnBoard = 0;
            int nonPantherMinions = 0;
            int panthersOnBoard = 0;
            int deathrattleMult = 1 + engine.CountRelics(state, p.Seat, RelicEffectKind.DoubleDeathrattle);

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                int mAtk = engine.GetAttack(state, m);
                int mHp = engine.GetHealth(state, m);
                if (mHp <= 0 || m.IsDestroyed) continue;

                var def = engine.GetCardDef(m.CardId);
                if (def.Name == "漆黑的豹战士") panthersOnBoard++;
                else nonPantherMinions++;

                if (def.HasTribe("Spellcaster")) spellcastersOnBoard++;

                int maxAtks = engine.GetMaxAttacks(state, m);
                bool canAttack = !engine.HasKeyword(state, m, KeywordFlags.CannotAttack);
                bool canStillAtkThisTurn = canAttack && p.Team == state.CurrentTeam && !p.TurnEnded && !m.IsFrozen && m.AttacksThisTurn < maxAtks
                    && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge));
                int effAtk = mAtk;
                if (!canStillAtkThisTurn)
                {
                    int tempAtk = 0;
                    for (int ei = 0; ei < m.Enchantments.Count; ei++)
                        if (m.Enchantments[ei].TemporaryThisTurn) tempAtk += m.Enchantments[ei].AtkDelta;
                    effAtk = Math.Max(0, mAtk - tempAtk);
                }

                long atkStatVal = canAttack ? effAtk * 145L : 0L;
                long mVal = 195L + atkStatVal + mHp * 115L;

                bool hasShield = engine.HasKeyword(state, m, KeywordFlags.DivineShield);
                bool hasTaunt = engine.HasKeyword(state, m, KeywordFlags.Taunt);
                if (hasShield) mVal += 225L + effAtk * 25L;
                if (hasTaunt)
                {
                    mVal += (myExodia && p.Team == myTeam) ? 420L : 185L;
                    // 若这是挡在我方未行动攻击者面前的敌方嘲讽（如栗子球/绵羊），追加路障威胁分，驱动 AI 优先破墙！
                    if (p.Team != myTeam && myReadyAttackers > 0)
                        mVal += 195L + Math.Min(320L, myReadyTotalAtk * 26L);
                }

                if (canAttack && maxAtks > 1) mVal += effAtk * 95L * (maxAtks - 1);
                if (engine.HasKeyword(state, m, KeywordFlags.Spellproof)) mVal += 135L;
                if (engine.HasKeyword(state, m, KeywordFlags.Deathtouch)) mVal += 205L;
                if (engine.HasKeyword(state, m, KeywordFlags.Lifesteal)) mVal += effAtk * 65L;
                if (engine.HasKeyword(state, m, KeywordFlags.Stealth)) mVal += 115L;
                if (m.IsFrozen && canAttack) mVal -= 140L + mAtk * 45L;

                int mySpellsInHand = 0;
                if (s == mySeat && (def.SpellDamage is > 0 || def.Name is "黑魔术少女" or "熟练的黑魔术师" or "地狱火结界像"))
                {
                    for (int hi = 0; hi < p.Hand.Count; hi++)
                        if (engine.GetCardDef(state.GetEntity(p.Hand[hi]).CardId).Type == CardType.Spell) mySpellsInHand++;
                }
                if (def.SpellDamage is { } sd)
                    mVal += sd * (145L + mySpellsInHand * 45L);

                // S1 + S2 持续光环/回合触发引擎高威胁度（让 AI 优先保己方核心、优先解敌方引擎！）
                switch (def.Name)
                {
                    case "欧贝利斯克之巨神兵":
                        mVal += 850L; // 回合开始全清敌方随从！
                        break;
                    case "创世神":
                    case "女武神·希格露恩":
                        mVal += 440L;
                        break;
                    case "火山利刃":
                        mVal += 160L + mAtk * 155L; // 无法普攻但每回合初无伤轰炸 mAtk 点伤害！
                        break;
                    case "炎之剑士":
                    case "龙女仆 托尔":
                    case "人造人-念力震慑者":
                        mVal += 330L;
                        break;
                    case "黑魔术少女":
                        mVal += 310L + mySpellsInHand * 80L;
                        break;
                    case "熟练的黑魔术师":
                    case "地狱火结界像":
                        mVal += 270L + mySpellsInHand * 65L;
                        break;
                    case "守墓的巫女":
                    case "守墓的灵术师":
                    case "鹰身引导者":
                    case "舞蹈妖精":
                    case "圣精灵":
                    case "注射天使 莉莉":
                    case "火焰巫师":
                        mVal += 280L;
                        break;
                    case "棉花糖":
                        // 棉花糖受非致命伤会重获屏障：完整屏障态估值更高，激励 AI 先破盾再一击打穿，不要刮痧送盾！
                        mVal += hasShield ? 260L : 80L;
                        break;
                }

                // 存活随从内含其必然亡语期望价值（消除「打死栗子球对方加3甲所以我干脆不打」的短视错觉！）
                mVal += EstimateLivingDeathrattleValue(engine, state, p, def) * deathrattleMult;

                if (s == mySeat && hasFusionExtra && IsMaterialForExtraDeck(engine, state, p, def))
                    mVal += 65L;

                if (m.EquipmentId > 0)
                {
                    var weapon = state.TryGetEntity(m.EquipmentId);
                    if (weapon is { Zone: Zone.Attached })
                    {
                        mVal += 185L + weapon.BaseAtk * 72L + weapon.Durability * 55L;
                        if (engine.GetCardDef(weapon.CardId).Name is "神剑 不死鸟之剑" or "圣剑 石中剑")
                            mVal += 160L;
                    }
                }
                for (int si = 0; si < m.SupportIds.Count; si++)
                {
                    var support = state.TryGetEntity(m.SupportIds[si]);
                    if (support == null) continue;
                    mVal += 165L + support.BaseAtk * 105L + support.BaseHp * 90L;
                    var synergy = engine.GetCardDef(support.CardId).Synergy;
                    if (synergy != null)
                    {
                        if (synergy.GrantKeywords.Count > 0) mVal += 110L;
                        if (synergy.IgnoreTaunt) mVal += 85L;
                        if (synergy.ImmuneWhileAttacking) mVal += 130L;
                        if (synergy.MultiStrike > 1) mVal += effAtk * 80L;
                        if (synergy.Trample) mVal += 95L;
                    }
                }

                if (myExodia && p.Team != myTeam)
                    mVal = mVal * 135L / 100L;

                boardVal += mVal;
            }

            // 漆黑的豹战士在回合结束会随机砍一刀友方随从：若场上有其他普通友方随从，预扣误伤惩罚（单骑站场则无副作用！）
            if (panthersOnBoard > 0 && nonPantherMinions > 0)
                boardVal -= panthersOnBoard * 340L;

            if (spellcastersOnBoard > 0 && s == mySeat)
                boardVal += 40L;

            score += sign * (boardVal * boardPct / 100L);

            // 5. 后援区陷阱与护符价值（含光之护封剑回合末全场冰冻估值）
            int oppMinions = 0;
            int oppUnfrozenAtk = 0;
            for (int os = 0; os < state.Players.Length; os++)
            {
                if (state.Players[os].Team == p.Team || !state.Players[os].IsAlive) continue;
                for (int sl = 0; sl < state.Players[os].MinionSlots.Length; sl++)
                {
                    int omid = state.Players[os].MinionSlots[sl];
                    if (omid == 0) continue;
                    oppMinions++;
                    var om = state.GetEntity(omid);
                    if (!om.IsFrozen && !engine.HasKeyword(state, om, KeywordFlags.Immune) && !engine.HasKeyword(state, om, KeywordFlags.CannotAttack))
                        oppUnfrozenAtk += engine.GetAttack(state, om);
                }
            }
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var se = state.GetEntity(sid);
                var sDef = engine.GetCardDef(se.CardId);
                long backrowVal = sDef.SpellKind == SpellKind.Trap
                    ? (260L + sDef.Cost * 135L + (oppMinions > 0 ? 110L : 0L))
                    : (260L + se.Durability * 145L);
                if (sDef.Name == "光之护封剑" && se.Durability > 0)
                    backrowVal += oppUnfrozenAtk * 95L;
                if (myExodia && p.Team == myTeam) backrowVal += 220L;
                score += sign * backrowVal;
            }
        }

        // 敌方场攻达叫杀线时强迫解场/架墙/回血/开光之护封剑
        bool mySwordsActive = false;
        if (myPlayer.IsAlive && myPlayer.Team == state.CurrentTeam)
        {
            for (int sl = 0; sl < myPlayer.SpellSlots.Length; sl++)
            {
                int sid = myPlayer.SpellSlots[sl];
                if (sid != 0 && engine.GetCardDef(state.GetEntity(sid).CardId).Name == "光之护封剑")
                {
                    mySwordsActive = true;
                    break;
                }
            }
        }

        int myHeroHp = engine.GetHealth(state, state.GetEntity(state.Players[mySeat].HeroEntityId))
                       + state.GetEntity(state.Players[mySeat].HeroEntityId).Armor;
        int oppTotalBoardAtk = 0;
        if (!mySwordsActive)
        {
            for (int os = 0; os < state.Players.Length; os++)
            {
                if (state.Players[os].Team == myTeam || !state.Players[os].IsAlive) continue;
                for (int sl = 0; sl < state.Players[os].MinionSlots.Length; sl++)
                {
                    int mid = state.Players[os].MinionSlots[sl];
                    if (mid == 0) continue;
                    var om = state.GetEntity(mid);
                    if (!om.IsFrozen && !engine.HasKeyword(state, om, KeywordFlags.CannotAttack))
                        oppTotalBoardAtk += engine.GetAttack(state, om) * engine.GetMaxAttacks(state, om);
                }
            }
        }
        if (oppTotalBoardAtk >= myHeroHp && myHeroHp > 0)
            score -= 850L;

        return score;
    }

    /// <summary>估算场上存活随从自带的亡语期望收益（计入存活价值后，击杀敌方亡语随从不再被「触发对方亡语」吓退）。</summary>
    private static long EstimateLivingDeathrattleValue(GameEngine engine, GameState state, PlayerState owner, CardDef def)
    {
        return def.Name switch
        {
            "栗子球" => 255L, // 对应 3 点护甲 (~270)，使击杀 1/1 嘲讽栗子球净赚完整场面与过墙收益！
            "传说的白石" or "太古的白石" or "黑龙之雏" => 210L,
            "骸骨天使" or "火山弹" or "鹰身女妖的宠物龙" => 175L,
            "守墓的使徒" or "死灵女仆 娜娜" => 270L,
            "双生精灵" => 410L,
            "鹰身女郎三姐妹" or "暗黑界的龙骑士 暗黑之剑" => 440L,
            "狮子男巫" => 620L,
            "青眼的少女" => owner.Hand.Count > 0 ? 380L : 0L,
            "真红眼飞龙" => HasCardNameInGrave(engine, state, owner, "真红眼黑龙") ? 460L : 0L,
            _ => 0L,
        };
    }

    private static bool HasCardNameInGrave(GameEngine engine, GameState state, PlayerState p, string name)
    {
        for (int i = 0; i < p.Graveyard.Count; i++)
            if (engine.GetCardDef(state.GetEntity(p.Graveyard[i]).CardId).Name == name) return true;
        return false;
    }

    private static bool IsMaterialForExtraDeck(GameEngine engine, GameState state, PlayerState p, CardDef boardDef)
    {
        for (int i = 0; i < p.ExtraDeck.Count; i++)
        {
            var fDef = engine.GetCardDef(state.GetEntity(p.ExtraDeck[i]).CardId);
            for (int m = 0; m < fDef.FusionMaterials.Count; m++)
                if (string.Equals(fDef.FusionMaterials[m], boardDef.Name, StringComparison.Ordinal))
                    return true;
            for (int r = 0; r < fDef.FusionRules.Count; r++)
            {
                var rule = fDef.FusionRules[r];
                if (!string.IsNullOrEmpty(rule.CardName) && string.Equals(rule.CardName, boardDef.Name, StringComparison.Ordinal))
                    return true;
                if (!string.IsNullOrEmpty(rule.Tribe) && boardDef.HasTribe(rule.Tribe))
                    return true;
            }
        }
        return false;
    }

    private static bool IsCleanDrawCard(CardDef def)
    {
        if (IsHandWipeOrRiskyDiscard(def)) return false;
        if (def.Name is "强欲之壶" or "哥布林暴发户" or "天降宝牌" or "增援") return true;
        for (int i = 0; i < def.Effects.Count; i++)
        {
            var eff = def.Effects[i];
            if (!eff.Trigger.Contains(Trigger.OnPlaySpell)) continue;
            bool hasDraw = false;
            bool hasDiscard = false;
            for (int a = 0; a < eff.Actions.Count; a++)
            {
                if (eff.Actions[a].Op == ActionOp.Draw) hasDraw = true;
                if (eff.Actions[a].Op == ActionOp.Discard) hasDiscard = true;
            }
            if (hasDraw && !hasDiscard) return true;
        }
        return false;
    }

    private static bool IsHandWipeOrRiskyDiscard(CardDef def) =>
        HasRandomDiscard(def) || def.Name is "变形壶" or "手牌抹杀" or "危险机器6型";

    private static bool HasRandomDiscard(CardDef def)
    {
        if (def.Name is "神·天使的施舍" or "天使的施舍") return true;
        for (int i = 0; i < def.Effects.Count; i++)
        {
            var eff = def.Effects[i];
            for (int a = 0; a < eff.Actions.Count; a++)
            {
                var act = eff.Actions[a];
                if (act.Op == ActionOp.Discard && act.Pick == Pick.Random) return true;
                if (act.Op == ActionOp.Script && act.Name is "MythicGracefulCharity") return true;
            }
        }
        return false;
    }

    private static bool IsRemovalOrStall(CardDef def)
    {
        for (int i = 0; i < def.Effects.Count; i++)
        {
            var eff = def.Effects[i];
            for (int a = 0; a < eff.Actions.Count; a++)
                if (eff.Actions[a].Op is ActionOp.Damage or ActionOp.Destroy or ActionOp.Freeze or ActionOp.Heal)
                    return true;
        }
        return false;
    }

    /// <summary>克隆用于 AI 推演的沙盒状态，并用确定性常量盐打乱 RNG，防止 AI 窥探真实随机种子作弊。</summary>
    private static GameState CloneForSim(GameState state, int seat, int salt)
    {
        var sim = state.Clone();
        uint u0 = (uint)(state.TurnNumber * 2654435761u) ^ 0x9E3779B9u ^ (uint)(salt * 374761393u);
        uint u1 = (uint)((seat + 1) * 2246822519u) ^ 0x85EBCA6Bu ^ (uint)(salt * 1597334677u);
        uint u2 = (uint)(state.Entities.Count * 3266489917u) ^ 0xC2B2AE35u;
        uint u3 = 0x27D4EB2Fu ^ (uint)(salt * 668265263u);
        sim.Rng = new DeterministicRng(u0 == 0 ? 1u : u0, u1, u2, u3);
        return sim;
    }

    private static int CountBits(int mask)
    {
        int c = 0;
        while (mask != 0) { c += mask & 1; mask >>= 1; }
        return c;
    }

    public static bool ShouldRerollEvolve(GameEngine engine, GameState state, PendingChoice pc)
    {
        var target = state.TryGetEntity(pc.TargetEntityId);
        if (target == null) return false;
        return pc.RolledOptionIndex switch
        {
            0 => engine.HasKeyword(state, target, KeywordFlags.Stealth) || engine.HasKeyword(state, target, KeywordFlags.Taunt),
            1 => engine.HasKeyword(state, target, KeywordFlags.Deathtouch) || engine.GetAttack(state, target) >= 6,
            5 => engine.HasKeyword(state, target, KeywordFlags.Spellproof),
            6 => engine.HasKeyword(state, target, KeywordFlags.Taunt) || engine.HasKeyword(state, target, KeywordFlags.Stealth),
            7 => engine.GetMaxAttacks(state, target) >= 2,
            8 => engine.HasKeyword(state, target, KeywordFlags.DivineShield),
            9 => engine.HasKeyword(state, target, KeywordFlags.Lifesteal),
            10 => engine.HasKeyword(state, target, KeywordFlags.Rush) || engine.HasKeyword(state, target, KeywordFlags.Charge)
                  || (target.Zone == Zone.Board && !target.SummonedThisTurn),
            _ => false,
        };
    }

    public static bool ShouldRerollJoust(PendingChoice pc) => pc.JoustScriptName switch
    {
        "DoubleBarrelDragon" => Math.Max(pc.JoustMyCost, pc.JoustEnemyCost) <= 2,
        _ => !pc.JoustWon,
    };

    /// <summary>圣杯A 转盘（0..2 我方抽 1~3 张，3..5 对手抽 1~3 张）：拥有强运时落到对手抽牌一律重转！</summary>
    public static bool ShouldRerollSpinWheel(PendingChoice pc) => pc.RolledOptionIndex >= 3;
}
