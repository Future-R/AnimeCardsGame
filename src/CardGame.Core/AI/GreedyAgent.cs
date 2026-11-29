using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.AI;

public interface IAgent
{
    GameCommand Decide(GameEngine engine, GameState state, int seat);
}

/// <summary>
/// 确定性贪心前瞻 AI（枚举合法动作 → 在 Clone 状态上模拟结算 → 用场面/血差/手牌/护符陷阱价值评分）。
/// 发现/选牌弃置/起手留低费均统一支持，严格只用整数运算确保跨平台 100% 确定性。
/// </summary>
public sealed class GreedyAgent : IAgent
{
    public GameCommand Decide(GameEngine engine, GameState state, int seat)
    {
        if (state.Phase == GamePhase.Mulligan)
        {
            var hand = state.Players[seat].Hand;
            var toss = new List<int>();
            for (int i = 0; i < hand.Count; i++)
            {
                var ent = state.GetEntity(hand[i]);
                if (ent.BaseCost > 3) toss.Add(ent.Id);
            }
            return new MulliganCmd(seat, toss.ToArray());
        }

        var legal = engine.GetLegalCommands(state, seat);
        if (legal.Count == 0) throw new InvalidOperationException($"座位 {seat} 无任何合法命令");
        if (legal.Count == 1) return legal[0];

        int myTeam = state.Players[seat].Team;

        // PendingChoice 时逐项模拟评分（进化转盘与拼点重掷采用不窥视未来 RNG 的确定性启发式决策）
        if (state.PendingChoice != null)
        {
            var pc = state.PendingChoice;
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

            GameCommand bestChoice = legal[0];
            long bestChoiceScore = long.MinValue;
            for (int i = 0; i < legal.Count; i++)
            {
                var sim = state.Clone();
                engine.Apply(sim, legal[i]);
                long sc = Evaluate(engine, sim, myTeam, seat);
                if (sc > bestChoiceScore)
                {
                    bestChoiceScore = sc;
                    bestChoice = legal[i];
                }
            }
            return bestChoice;
        }

        // 主阶段：以“现在立刻结束回合”的得分为基线（防止打出纯负收益自残操作）
        long baseScore = Evaluate(engine, state, myTeam, seat);
        GameCommand bestCmd = new EndTurnCmd(seat);
        long bestScore = baseScore;

        // 限制单步模拟分支上限（避免满手牌×5槽位×多目标时过多克隆）
        int step = Math.Max(1, legal.Count / 40);
        for (int i = 0; i < legal.Count; i += step)
        {
            var cmd = legal[i];
            if (cmd is EndTurnCmd) continue;

            var sim = state.Clone();
            engine.Apply(sim, cmd);
            // 若产生了 PendingChoice（如发现），默认选第 0 项快速估值
            int safety = 0;
            while (sim.PendingChoice != null && sim.Phase != GamePhase.GameOver && ++safety < 6)
            {
                engine.Apply(sim, new ChooseCmd(sim.PendingChoice.Seat, 0));
            }

            long score = Evaluate(engine, sim, myTeam, seat);
            if (score > bestScore)
            {
                bestScore = score;
                bestCmd = cmd;
            }
        }

        return bestCmd;
    }

    public static long Evaluate(GameEngine engine, GameState state, int myTeam, int mySeat)
    {
        if (state.Phase == GamePhase.GameOver)
        {
            if (state.WinningTeam == myTeam) return 1_000_000_000L;
            if (state.WinningTeam == -1) return 0L;
            return -1_000_000_000L;
        }

        long score = 0;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            long sign = p.Team == myTeam ? +1L : -1L;
            if (!p.IsAlive)
            {
                score += sign * -200_000L;
                continue;
            }

            var hero = state.GetEntity(p.HeroEntityId);
            int hp = engine.GetHealth(state, hero);
            score += sign * (hp * 120L + hero.Armor * 100L);
            if (hp <= 8) score += sign * -1500L; // 濒死额外权重

            // 英雄武器：攻击力已体现在英雄攻击中，这里额外奖励耐久与装备存在感
            if (hero.EquipmentId > 0)
            {
                var weapon = state.TryGetEntity(hero.EquipmentId);
                if (weapon is { Zone: Zone.Attached })
                    score += sign * (220L + weapon.BaseAtk * 90L + weapon.Durability * 70L);
            }

            // 手牌与过载
            score += sign * (p.Hand.Count * 160L - p.OverloadNext * 90L);

            // 场上随从价值
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                int mAtk = engine.GetAttack(state, m);
                int mHp = engine.GetHealth(state, m);
                if (mHp <= 0 || m.IsDestroyed) continue;

                int maxAtks = engine.GetMaxAttacks(state, m);
                bool canStillAtkThisTurn = p.Team == state.CurrentTeam && !p.TurnEnded && !m.IsFrozen && m.AttacksThisTurn < maxAtks
                    && (!m.SummonedThisTurn || engine.HasKeyword(state, m, KeywordFlags.Rush) || engine.HasKeyword(state, m, KeywordFlags.Charge));
                if (!canStillAtkThisTurn)
                {
                    int tempAtk = 0;
                    for (int ei = 0; ei < m.Enchantments.Count; ei++)
                        if (m.Enchantments[ei].TemporaryThisTurn) tempAtk += m.Enchantments[ei].AtkDelta;
                    mAtk = Math.Max(0, mAtk - tempAtk);
                }

                long mVal = 180L + mAtk * 140L + mHp * 110L;
                if (engine.HasKeyword(state, m, KeywordFlags.DivineShield)) mVal += 220L;
                if (engine.HasKeyword(state, m, KeywordFlags.Taunt)) mVal += 160L;
                if (maxAtks > 1) mVal += mAtk * 90L * (maxAtks - 1);
                if (engine.HasKeyword(state, m, KeywordFlags.Spellproof)) mVal += 120L;
                if (engine.HasKeyword(state, m, KeywordFlags.Deathtouch)) mVal += 180L;
                if (engine.HasKeyword(state, m, KeywordFlags.Lifesteal)) mVal += mAtk * 45L;
                if (engine.HasKeyword(state, m, KeywordFlags.Stealth)) mVal += 90L;
                if (m.IsFrozen) mVal -= 140L;
                var def = engine.GetCardDef(m.CardId);
                if (def.SpellDamage is { } sd) mVal += sd * 110L;
                if (m.EquipmentId > 0)
                {
                    var weapon = state.TryGetEntity(m.EquipmentId);
                    if (weapon is { Zone: Zone.Attached })
                        mVal += 180L + weapon.BaseAtk * 70L + weapon.Durability * 55L;
                }
                for (int si = 0; si < m.SupportIds.Count; si++)
                {
                    var support = state.TryGetEntity(m.SupportIds[si]);
                    if (support == null) continue;
                    mVal += 150L;
                    var synergy = engine.GetCardDef(support.CardId).Synergy;
                    if (synergy != null)
                    {
                        if (synergy.GrantKeywords.Count > 0) mVal += 90L;
                        if (synergy.IgnoreTaunt) mVal += 80L;
                        if (synergy.ImmuneWhileAttacking) mVal += 120L;
                        if (synergy.MultiStrike > 1) mVal += mAtk * 70L;
                        if (synergy.Trample) mVal += 90L;
                    }
                }
                score += sign * mVal;
            }

            // 法术区陷阱与护符价值
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var se = state.GetEntity(sid);
                score += sign * (260L + se.Durability * 120L);
            }
        }

        // 微小激励：鼓励花掉本回合法力（只要场面+手牌综合不亏）
        score -= state.Players[mySeat].Mana * 5L;
        return score;
    }

    private static bool ShouldRerollEvolve(GameEngine engine, GameState state, PendingChoice pc)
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

    private static bool ShouldRerollJoust(PendingChoice pc) => pc.JoustScriptName switch
    {
        "DoubleBarrelDragon" => Math.Max(pc.JoustMyCost, pc.JoustEnemyCost) <= 2,
        _ => !pc.JoustWon,
    };
}
