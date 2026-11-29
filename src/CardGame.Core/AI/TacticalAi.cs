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
/// 共享确定性战术 AI 内核：
/// - 支持流派识别（艾克佐迪亚五部件保手过牌、融合素材保留与融合召唤、龙族/魔法使协同）
/// - 智能去重剪枝（消除 5 槽位等价重复分支，绝不漏掉斩杀/融合/艾克佐迪亚出牌）
/// - 轻量 2-ply 回合内多步前瞻 + 斩杀快搜（自动学会先过牌/减费/加攻/破圣盾/清场再铺场攻击）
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

    /// <summary>检测该座位本局是否运行艾克佐迪亚构筑且五部件仍具备齐聚可能。</summary>
    public static bool HasViableExodiaPlan(GameEngine engine, GameState state, int seat, out int handLimbMask, out bool handHasHead, out int handUniqueTotal)
    {
        var p = state.Players[seat];
        handLimbMask = 0;
        handHasHead = false;
        int aliveLimbMask = 0;
        bool aliveHasHead = false;

        for (int i = 0; i < p.Hand.Count; i++)
        {
            string name = engine.GetCardDef(state.GetEntity(p.Hand[i]).CardId).Name;
            if (IsExodiaHead(name)) { handHasHead = true; aliveHasHead = true; }
            int li = GetExodiaLimbIndex(name);
            if (li >= 0) { handLimbMask |= (1 << li); aliveLimbMask |= (1 << li); }
        }

        for (int i = 0; i < p.Deck.Count; i++)
        {
            string name = engine.GetCardDef(state.GetEntity(p.Deck[i]).CardId).Name;
            if (IsExodiaHead(name)) aliveHasHead = true;
            int li = GetExodiaLimbIndex(name);
            if (li >= 0) aliveLimbMask |= (1 << li);
        }

        // 头部若已在场上（亡语也可触发获胜），仍算头部存活
        for (int s = 0; s < p.MinionSlots.Length; s++)
        {
            int mid = p.MinionSlots[s];
            if (mid == 0) continue;
            string name = engine.GetCardDef(state.GetEntity(mid).CardId).Name;
            if (IsExodiaHead(name)) aliveHasHead = true;
        }

        handUniqueTotal = CountBits(handLimbMask) + (handHasHead ? 1 : 0);
        return aliveHasHead && aliveLimbMask == 0b1111;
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
            if (ent.BaseCost <= 2 && !IsAnyExodiaPiece(def.Name)) hasCheapPlay = true;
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

                // 洁净过牌（不含随机弃牌）必留
                if (IsCleanDrawCard(def)) continue;
                // 含随机弃牌的牌（如天使的施舍）在艾克佐迪亚起手直接换走，避免弃掉部件
                if (HasRandomDiscard(def)) { toss.Add(ent.Id); continue; }
                // 低费防御/控制/护符/陷阱可留（<= 3 费）
                if (ent.BaseCost <= 3 && (def.Keywords.Contains(Keyword.Taunt) || def.SpellKind is SpellKind.Trap or SpellKind.Amulet || IsRemovalOrStall(def)))
                    continue;
                toss.Add(ent.Id);
                continue;
            }

            // 常规构筑：留 1~3 费实用牌（主动换走起手空转的墓地检索牌、低伤小法术与随机弃牌）
            if (ent.BaseCost > 3)
            {
                toss.Add(ent.Id);
            }
            else if (HasRandomDiscard(def) || def.Name is "魔法石采掘" or "死者苏生" or "战士生还" or "火星")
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

    /// <summary>主决策入口：支持 PendingChoice、智能剪枝、2-ply 组合前瞻、斩杀快检与可选失误率。</summary>
    public static GameCommand Decide(
        GameEngine engine,
        GameState state,
        int seat,
        AiProfile? profile = null,
        DeterministicRng? mistakeRng = null,
        int beamWidth = 4)
    {
        if (state.Phase == GamePhase.Mulligan)
            return DecideMulligan(engine, state, seat);

        var legal = engine.GetLegalCommands(state, seat);
        if (legal.Count == 0) throw new InvalidOperationException($"座位 {seat} 无任何合法命令");
        if (legal.Count == 1) return legal[0];

        int myTeam = state.Players[seat].Team;
        bool smartDiscover = profile?.SmartDiscover ?? true;

        // 1. 待选择阶段（发现 / 抉择 / 进化转盘 / 拼点重掷）
        if (state.PendingChoice != null)
            return DecidePendingChoice(engine, state, seat, myTeam, legal, profile, smartDiscover, mistakeRng);

        // 2. 去重剪枝：消除 5 槽位等价重复，同时绝不丢弃斩杀/艾克佐迪亚/融合/过牌命令
        var candidates = PruneCommands(engine, state, seat, legal);

        long endTurnScore = Evaluate(engine, state, myTeam, seat, profile);
        bool exodiaPlan = HasViableExodiaPlan(engine, state, seat, out int handLimbs, out bool handHead, out int handUnique);

        // 3. 第一层（1-ply）全量评估候选动作
        var evaluated = new List<(GameCommand Cmd, long OnePlyScore, GameState AfterState)>(candidates.Count);
        for (int i = 0; i < candidates.Count; i++)
        {
            var cmd = candidates[i];
            if (cmd is EndTurnCmd) continue;

            // 风险与滞后预扣：防艾克佐迪亚自毁、防满手乱打随机弃牌、防协同附着/取消往复死循环
            long riskPenalty = ComputeCommandRiskPenalty(engine, state, seat, cmd, exodiaPlan, handUnique);
            if (cmd is DetachSupportCmd) riskPenalty -= 220L;

            var sim = CloneForSim(state, seat, 1);
            engine.Apply(sim, cmd);
            ResolveSimChoices(engine, sim, myTeam, seat, profile);

            // 若立刻赢下本局（例如集齐 4 肢拍下艾克佐迪亚或直接斩杀），瞬间执行！
            if (sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam)
                return cmd;

            long sc = Evaluate(engine, sim, myTeam, seat, profile) + riskPenalty;
            evaluated.Add((cmd, sc, sim));
        }

        if (evaluated.Count == 0)
            return new EndTurnCmd(seat);

        evaluated.Sort((a, b) => b.OnePlyScore.CompareTo(a.OnePlyScore));

        // 4. 第二层（2-ply）回合内多步前瞻：发掘「先加攻/装备/破圣盾/减费/过牌/清场 -> 再攻击或出牌」及多段斩杀
        var finalScored = new List<(GameCommand Cmd, long Score)>(evaluated.Count + 1)
        {
            (new EndTurnCmd(seat), endTurnScore),
        };

        int expandCount = Math.Min(beamWidth, evaluated.Count);
        // 额外把靠前但尚未进 top beam 的「幸运币/过牌/加攻/装备/AoE/融合」动作拉进来做前瞻，防止 1-ply 低估铺垫牌
        var expandedIndices = new List<int>(expandCount + 4);
        for (int i = 0; i < expandCount; i++) expandedIndices.Add(i);
        // 优先保证 0 费幸运币（或 0 费节奏法术）必定获得 2-ply 展开机会，让后手懂得硬币跳费出关键随从/法术！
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
        for (int i = expandCount; i < evaluated.Count && expandedIndices.Count < expandCount + 3; i++)
        {
            if (!expandedIndices.Contains(i) && IsComboSetupCommand(engine, state, evaluated[i].Cmd))
                expandedIndices.Add(i);
        }

        for (int i = 0; i < evaluated.Count; i++)
        {
            var (cmd, onePly, sim1) = evaluated[i];
            long bestSeqScore = onePly;

            // DetachSupportCmd 仅做 1-ply 评估（除非附着后可直接攻击/融合），彻底杜绝 Attach <-> Detach 死循环
            if (cmd is not DetachSupportCmd && expandedIndices.Contains(i) && sim1.Phase == GamePhase.Main && sim1.CurrentTeam == myTeam && !sim1.Players[seat].TurnEnded)
            {
                long followScore = EvaluateBestFollowUp(engine, sim1, seat, myTeam, profile);
                if (followScore > bestSeqScore)
                    bestSeqScore = followScore;
            }

            finalScored.Add((cmd, bestSeqScore));
        }

        finalScored.Sort((a, b) => b.Score.CompareTo(a.Score));

        // 5. 若配置了肉鸽低层敌人失误率（非必胜局下小概率选次优动作，绝不放过明确斩杀/艾克佐迪亚）
        int mistakePct = profile?.MistakePercent ?? 0;
        if (mistakePct > 0 && mistakeRng != null && finalScored.Count > 1 && finalScored[0].Score < WinScore / 2)
        {
            if (mistakeRng.NextInt(100) < mistakePct)
            {
                int pickRange = Math.Min(finalScored.Count - 1, 3);
                return finalScored[1 + mistakeRng.NextInt(pickRange)].Cmd;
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
            return legal[0];

        if (!smartDiscover && fallbackRng != null)
            return legal[fallbackRng.NextInt(legal.Count)];

        GameCommand bestChoice = legal[0];
        long bestChoiceScore = long.MinValue;
        for (int i = 0; i < legal.Count; i++)
        {
            var sim = state.Clone();
            engine.Apply(sim, legal[i]);
            long sc = Evaluate(engine, sim, myTeam, seat, profile);
            if (sc > bestChoiceScore)
            {
                bestChoiceScore = sc;
                bestChoice = legal[i];
            }
        }
        return bestChoice;
    }

    /// <summary>回合内再往前看一步（+ 若剩余攻势接近斩杀，快速滚动直伤检查）。</summary>
    private static long EvaluateBestFollowUp(GameEngine engine, GameState state, int seat, int myTeam, AiProfile? profile)
    {
        var nextLegal = engine.GetLegalCommands(state, seat);
        if (nextLegal.Count <= 1) return Evaluate(engine, state, myTeam, seat, profile);

        var pruned = PruneCommands(engine, state, seat, nextLegal, maxKeep: 22);
        long best = Evaluate(engine, state, myTeam, seat, profile);
        bool exodiaPlan = HasViableExodiaPlan(engine, state, seat, out _, out _, out int handUnique);

        for (int i = 0; i < pruned.Count; i++)
        {
            var cmd = pruned[i];
            // 2-ply 前瞻只走不可逆战术动作（绝不把 Attach/Detach 作为第二步互逆撤销，杜绝无限震荡）
            if (cmd is EndTurnCmd or AttachSupportCmd or DetachSupportCmd) continue;

            long risk = ComputeCommandRiskPenalty(engine, state, seat, cmd, exodiaPlan, handUnique);
            var sim = CloneForSim(state, seat, 1);
            engine.Apply(sim, cmd);
            ResolveSimChoices(engine, sim, myTeam, seat, profile);

            if (sim.Phase == GamePhase.GameOver && sim.WinningTeam == myTeam)
                return WinScore - 10_000L; // 2步内即可赢！略低于1步直赢但碾压一切常规动作

            long sc = Evaluate(engine, sim, myTeam, seat, profile) + risk;

            // 若对手已濒死且我方仍有攻击者，快速贪心收割检查 3+ 步连击斩杀
            if (sim.Phase == GamePhase.Main && sim.CurrentTeam == myTeam && CanFinishByFreeAttacks(engine, sim, seat, myTeam))
                return WinScore - 20_000L;

            if (sc > best) best = sc;
        }

        return best;
    }

    /// <summary>快速模拟本回合剩余随从/英雄直接打脸（含先过嘲讽）是否足以本回合斩杀。</summary>
    private static bool CanFinishByFreeAttacks(GameEngine engine, GameState state, int seat, int myTeam)
    {
        // 找到存活敌方英雄最低血量
        int minEnemyHp = int.MaxValue;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            var h = state.GetEntity(ep.HeroEntityId);
            int totalHp = engine.GetHealth(state, h) + h.Armor;
            if (totalHp < minEnemyHp) minEnemyHp = totalHp;
        }
        if (minEnemyHp > 24) return false;

        // 估算我方当前还能打出的总场攻，不足直接早退（零克隆开销）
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

        // 真正克隆执行连续打脸验证（最多 6 步）
        var sim = state.Clone();
        for (int step = 0; step < 6 && sim.Phase == GamePhase.Main && sim.CurrentTeam == myTeam; step++)
        {
            var leg = engine.GetLegalCommands(sim, seat);
            AttackCmd? faceAtk = null;
            for (int i = 0; i < leg.Count; i++)
            {
                if (leg[i] is AttackCmd a)
                {
                    var tgt = sim.TryGetEntity(a.TargetId);
                    if (tgt != null && tgt.Zone == Zone.HeroZone)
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

    private static void ResolveSimChoices(GameEngine engine, GameState sim, int myTeam, int mySeat, AiProfile? profile)
    {
        int safety = 0;
        while (sim.PendingChoice != null && sim.Phase != GamePhase.GameOver && ++safety < 4)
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
            if (pc.OptionCount <= 1 || pc.Kind == ChoiceKind.SpinWheel)
            {
                engine.Apply(sim, new ChooseCmd(pc.Seat, 0));
                continue;
            }

            // 模拟时也挑最佳选项（避免低估抉择/发现卡的价值）
            int bestIdx = 0;
            long bestSc = long.MinValue;
            int maxOpts = Math.Min(pc.OptionCount, 4);
            for (int oi = 0; oi < maxOpts; oi++)
            {
                var branch = sim.Clone();
                engine.Apply(branch, new ChooseCmd(pc.Seat, oi));
                long sc = Evaluate(engine, branch, myTeam, mySeat, profile);
                if (sc > bestSc) { bestSc = sc; bestIdx = oi; }
            }
            engine.Apply(sim, new ChooseCmd(pc.Seat, bestIdx));
        }
    }

    /// <summary>去重等价槽位，优先保留战术高价值动作。</summary>
    private static List<GameCommand> PruneCommands(GameEngine engine, GameState state, int seat, List<GameCommand> legal, int maxKeep = 44)
    {
        var result = new List<GameCommand>(Math.Min(legal.Count, maxKeep));
        var seenPlayKeys = new List<(int EntId, int TargetId, int ChooseIdx, bool Burst)>();
        var seenFusionKeys = new List<(int FusionId, string MatSig)>();

        // 槽位偏好：中间槽位 (2, 1, 3, 0, 4)
        static int SlotRank(int s) => s switch { 2 => 0, 1 => 1, 3 => 2, 0 => 3, 4 => 4, _ => 5 };

        // 为每种 PlayCardCmd(ent, target, choose, burst) 挑最优代表槽位
        var bestPlaySlot = new List<(int EntId, int TargetId, int ChooseIdx, bool Burst, int BestRank, PlayCardCmd Cmd)>();

        for (int i = 0; i < legal.Count; i++)
        {
            var cmd = legal[i];
            if (cmd is PlayCardCmd pc)
            {
                int r = SlotRank(pc.SlotIndex);
                int existing = -1;
                for (int j = 0; j < bestPlaySlot.Count; j++)
                {
                    if (bestPlaySlot[j].EntId == pc.EntityId && bestPlaySlot[j].TargetId == pc.TargetId
                        && bestPlaySlot[j].ChooseIdx == pc.ChooseIndex && bestPlaySlot[j].Burst == pc.UseBurst)
                    {
                        existing = j;
                        break;
                    }
                }
                if (existing < 0)
                    bestPlaySlot.Add((pc.EntityId, pc.TargetId, pc.ChooseIndex, pc.UseBurst, r, pc));
                else if (r < bestPlaySlot[existing].BestRank)
                    bestPlaySlot[existing] = (pc.EntityId, pc.TargetId, pc.ChooseIndex, pc.UseBurst, r, pc);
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

        if (result.Count <= maxKeep)
            return result;

        // 仅在极端大分支时按战术优先级截断，绝不随机丢弃高价值动作
        result.Sort((a, b) => CommandPriority(engine, state, seat, b).CompareTo(CommandPriority(engine, state, seat, a)));
        return result.GetRange(0, maxKeep);
    }

    private static int CommandPriority(GameEngine engine, GameState state, int seat, GameCommand cmd) => cmd switch
    {
        FusionSummonCmd => 120,
        PlayCardCmd pc => GetPlayPriority(engine, state, pc),
        AttackCmd => 95,
        HeroPowerCmd => 90,
        AttachSupportCmd => 80,
        TradeCmd => 50,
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
            if (def.SpellDamage is > 0 || def.Name is "熟练的黑魔术师" or "黑魔术少女") return true;
        }
        return false;
    }

    /// <summary>随机弃牌风险预估：艾克佐迪亚卡组严禁在手握唯一部件时赌随机弃牌；常规卡组手握大量高价值牌时优先打完好牌再施放天使的施舍。</summary>
    private static long ComputeCommandRiskPenalty(GameEngine engine, GameState state, int seat, GameCommand cmd, bool exodiaPlan, int handUniqueExodia)
    {
        if (cmd is not PlayCardCmd pc) return 0L;
        var ent = state.TryGetEntity(pc.EntityId);
        if (ent == null) return 0L;
        var def = engine.GetCardDef(ent.CardId);
        if (!HasRandomDiscard(def)) return 0L;

        var hand = state.Players[seat].Hand;
        int otherCount = Math.Max(0, hand.Count - 1);
        if (exodiaPlan && handUniqueExodia > 0)
        {
            int handSize = Math.Max(1, hand.Count);
            return -(long)handUniqueExodia * 4500L * 2L / handSize;
        }

        // 常规卡组：手牌里还有高费核心牌/法术引擎时，避免贸然随机弃 2 张（鼓励先出掉手牌再过牌）
        if (otherCount >= 2)
        {
            long risk = 0L;
            for (int i = 0; i < hand.Count; i++)
            {
                if (hand[i] == ent.Id) continue;
                var hDef = engine.GetCardDef(state.GetEntity(hand[i]).CardId);
                if (hDef.Rarity is Rarity.Legendary or Rarity.Epic or Rarity.Mythic || hDef.SpellDamage is > 0 || hDef.Cost >= 5)
                    risk += 180L;
                else
                    risk += 45L;
            }
            return -(risk * 2L / Math.Max(2, otherCount + 2));
        }

        return 0L;
    }

    /// <summary>统一核心局面估值函数（兼容 1v1 常规构筑与肉鸽自定义性格权重）。</summary>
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

            bool thisExodia = HasViableExodiaPlan(engine, state, s, out int limbMask, out bool hasHead, out int uniquePieces);
            int limbCount = CountBits(limbMask);

            // 1. 艾克佐迪亚五部件战术评估（仅对己方或可见局生效；不对敌方暗手窥牌）
            if (s == mySeat && thisExodia)
            {
                // 超线性奖励手牌中集齐的唯一肢体，让 AI 绝对不乱拍肢体上场！
                long limbBonus = limbCount switch
                {
                    1 => 4_000L,
                    2 => 9_500L,
                    3 => 17_000L,
                    4 => 28_000L,
                    _ => 0L,
                };
                score += limbBonus;
                if (hasHead) score += 5_500L;

                // 压缩牌库以逼近缺件：牌库每少 1 张 +240（但牌库空了开始吃疲劳则不再鼓励）
                if (p.Deck.Count > 0)
                    score += (35 - Math.Min(35, p.Deck.Count)) * 240L;

                // 防爆牌保护：满手 10 张会烧掉下回合抽牌（极可能烧毁艾克佐迪亚部件！）
                if (p.Hand.Count >= 10) score -= 2_800L;
                else if (p.Hand.Count == 9) score -= 450L;
            }

            // 2. 英雄生命与护甲（艾克佐迪亚流或低血时大幅提高生存权重）
            var hero = state.GetEntity(p.HeroEntityId);
            int hp = engine.GetHealth(state, hero);
            int maxHp = engine.GetMaxHealth(state, hero);
            long hpUnit = (myExodia && p.Team == myTeam) ? 240L : 140L;
            long hpVal = hp * hpUnit + hero.Armor * (hpUnit - 20L);
            if (hp <= 10) hpVal -= (11 - hp) * (myExodia && p.Team == myTeam ? 380L : 220L);
            if (hp <= 5) hpVal -= 1_400L;
            if (p.Team != myTeam)
                hpVal = hpVal * aggroPct / 100L;
            score += sign * hpVal;

            // 英雄装备武器价值
            if (hero.EquipmentId > 0)
            {
                var weapon = state.TryGetEntity(hero.EquipmentId);
                if (weapon is { Zone: Zone.Attached })
                    score += sign * (220L + weapon.BaseAtk * 95L + weapon.Durability * 75L);
            }

            // 3. 手牌资源与过载惩罚
            long handVal = (p.Hand.Count * 175L + p.ExtraDeck.Count * 35L - p.OverloadNext * 95L) * handPct / 100L;
            score += sign * handVal;

            // 己方手牌协同加成（留龙触发青眼亚白龙/诅咒之龙）
            if (s == mySeat && p.Hand.Count > 1)
            {
                int dragonsInHand = 0;
                bool hasDragonPayoff = false;
                for (int hi = 0; hi < p.Hand.Count; hi++)
                {
                    var hDef = engine.GetCardDef(state.GetEntity(p.Hand[hi]).CardId);
                    if (hDef.HasTribe("Dragon")) dragonsInHand++;
                    if (hDef.Name is "青眼亚白龙" or "诅咒之龙") hasDragonPayoff = true;
                }
                if (hasDragonPayoff && dragonsInHand >= 1) score += 200L;
            }

            // 4. 场面随从评估
            long boardVal = 0;
            bool hasFusionExtra = p.ExtraDeck.Count > 0;
            int spellcastersOnBoard = 0;

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                int mAtk = engine.GetAttack(state, m);
                int mHp = engine.GetHealth(state, m);
                if (mHp <= 0 || m.IsDestroyed) continue;

                var def = engine.GetCardDef(m.CardId);
                if (def.HasTribe("Spellcaster")) spellcastersOnBoard++;

                int maxAtks = engine.GetMaxAttacks(state, m);
                bool canStillAtkThisTurn = p.Team == state.CurrentTeam && !p.TurnEnded && !m.IsFrozen && m.AttacksThisTurn < maxAtks
                    && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge));
                int effAtk = mAtk;
                if (!canStillAtkThisTurn)
                {
                    int tempAtk = 0;
                    for (int ei = 0; ei < m.Enchantments.Count; ei++)
                        if (m.Enchantments[ei].TemporaryThisTurn) tempAtk += m.Enchantments[ei].AtkDelta;
                    effAtk = Math.Max(0, mAtk - tempAtk);
                }

                long mVal = 190L + effAtk * 145L + mHp * 115L;
                if (engine.HasKeyword(state, m, KeywordFlags.DivineShield)) mVal += 225L + effAtk * 25L;
                if (engine.HasKeyword(state, m, KeywordFlags.Taunt)) mVal += (myExodia && p.Team == myTeam) ? 420L : 175L;
                if (maxAtks > 1) mVal += effAtk * 95L * (maxAtks - 1);
                if (engine.HasKeyword(state, m, KeywordFlags.Spellproof)) mVal += 125L;
                if (engine.HasKeyword(state, m, KeywordFlags.Deathtouch)) mVal += 195L;
                if (engine.HasKeyword(state, m, KeywordFlags.Lifesteal)) mVal += effAtk * 60L;
                if (engine.HasKeyword(state, m, KeywordFlags.Stealth)) mVal += 105L;
                if (m.IsFrozen) mVal -= 140L + mAtk * 45L;
                int mySpellsInHand = 0;
                if (s == mySeat && (def.SpellDamage is > 0 || def.Name is "黑魔术少女" or "熟练的黑魔术师"))
                {
                    for (int hi = 0; hi < p.Hand.Count; hi++)
                        if (engine.GetCardDef(state.GetEntity(p.Hand[hi]).CardId).Type == CardType.Spell) mySpellsInHand++;
                }
                if (def.SpellDamage is { } sd)
                    mVal += sd * (145L + mySpellsInHand * 45L);

                // 持续引擎怪高威胁度（每回合或施法产生收益的强力站场怪）
                if (def.Name is "创世神" or "炎之剑士" or "龙女仆 托尔")
                    mVal += 320L;
                else if (def.Name == "黑魔术少女")
                    mVal += 300L + mySpellsInHand * 80L;
                else if (def.Name == "熟练的黑魔术师")
                    mVal += 280L + mySpellsInHand * 65L;

                // 融合素材留场微奖励（仅在具备相应费用的融合怪时略微保素材）
                if (s == mySeat && hasFusionExtra && IsMaterialForExtraDeck(engine, state, p, def))
                    mVal += 65L;

                if (m.EquipmentId > 0)
                {
                    var weapon = state.TryGetEntity(m.EquipmentId);
                    if (weapon is { Zone: Zone.Attached })
                        mVal += 185L + weapon.BaseAtk * 72L + weapon.Durability * 55L;
                }
                for (int si = 0; si < m.SupportIds.Count; si++)
                {
                    var support = state.TryGetEntity(m.SupportIds[si]);
                    if (support == null) continue;
                    // 附着后援保留了替死护盾 + 自身大部分身材价值，避免 AI 反复取消协同产生振荡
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

                // 艾克佐迪亚流遇到敌方大怪更重视解场
                if (myExodia && p.Team != myTeam)
                    mVal = mVal * 135L / 100L;

                boardVal += mVal;
            }

            if (spellcastersOnBoard > 0 && s == mySeat)
                boardVal += 40L;

            score += sign * (boardVal * boardPct / 100L);

            // 5. 后援区陷阱与护符价值（按法力费用与敌方威胁动态评估，让 AI 真正懂得盖放神圣防护罩/魔法筒/落穴反制快攻）
            int oppMinions = 0;
            for (int os = 0; os < state.Players.Length; os++)
            {
                if (state.Players[os].Team == p.Team || !state.Players[os].IsAlive) continue;
                for (int sl = 0; sl < state.Players[os].MinionSlots.Length; sl++)
                    if (state.Players[os].MinionSlots[sl] != 0) oppMinions++;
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
                if (myExodia && p.Team == myTeam) backrowVal += 220L;
                score += sign * backrowVal;
            }
        }

        // 非艾克佐迪亚卡组在低血或面对高场攻时，高估解场与嘲讽/陷阱防御，让控制法术卡组稳住中期
        int myHeroHp = engine.GetHealth(state, state.GetEntity(state.Players[mySeat].HeroEntityId));
        int oppTotalBoardAtk = 0;
        for (int os = 0; os < state.Players.Length; os++)
        {
            if (state.Players[os].Team == myTeam || !state.Players[os].IsAlive) continue;
            for (int sl = 0; sl < state.Players[os].MinionSlots.Length; sl++)
            {
                int mid = state.Players[os].MinionSlots[sl];
                if (mid != 0) oppTotalBoardAtk += engine.GetAttack(state, state.GetEntity(mid));
            }
        }
        if (oppTotalBoardAtk >= myHeroHp && myHeroHp > 0)
            score -= 650L; // 对手场攻已达下回合叫杀线，强迫 AI 优先解场/架墙/奶血！

        // 轻微节奏平局打破（在不亏价值时倾向用掉当回合法力）
        score -= state.Players[mySeat].Mana * 6L;
        return score;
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
        if (HasRandomDiscard(def)) return false;
        if (def.Name is "强欲之壶" or "哥布林暴发户" or "天降宝牌" or "增援") return true;
        for (int i = 0; i < def.Effects.Count; i++)
        {
            var eff = def.Effects[i];
            if (!eff.Trigger.Contains(Trigger.OnPlaySpell)) continue;
            for (int a = 0; a < eff.Actions.Count; a++)
                if (eff.Actions[a].Op == ActionOp.Draw) return true;
        }
        return false;
    }

    private static bool HasRandomDiscard(CardDef def)
    {
        if (def.Name is "神·天使的施舍") return true;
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

    /// <summary>克隆用于 AI 推演的沙盒状态，并用确定性常量盐打乱 RNG，防止 AI 窥探真实随机种子作弊（如反复试探骰子/拼点/进化转盘出牌顺序）。</summary>
    private static GameState CloneForSim(GameState state, int seat, int salt)
    {
        var sim = state.Clone();
        uint u0 = (uint)(state.TurnNumber * 2654435761u) ^ 0x9E3779B9u ^ (uint)salt;
        uint u1 = (uint)((seat + 1) * 2246822519u) ^ 0x85EBCA6Bu;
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
}
