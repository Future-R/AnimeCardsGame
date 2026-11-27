using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Effects;

/// <summary>
/// M2 效果解释器与卡牌脚本执行器（严格无特定卡牌硬编码分支，全部通过 DSL 或命名 Script 分发）。
/// </summary>
public sealed class EffectExecutor
{
    private readonly GameEngine _engine;

    public EffectExecutor(GameEngine engine)
    {
        _engine = engine;
    }

    // ======================== 目标选择器与条件求值 ========================

    public List<Entity> ResolveEntities(GameState state, SelectorDef sel, int ownerSeat, int sourceEntityId = 0, int chosenTargetId = 0, int drawnEntityId = 0, bool forPlayerTargeting = false)
    {
        switch (sel.Who)
        {
            case Who.Self:
                var self = state.TryGetEntity(sourceEntityId);
                return self != null && MatchesFilters(state, sel, self, ownerSeat, sourceEntityId, forPlayerTargeting)
                    ? new List<Entity> { self }
                    : new List<Entity>();

            case Who.Chosen:
                if (chosenTargetId > 0)
                {
                    var chosen = state.TryGetEntity(chosenTargetId);
                    return chosen != null ? new List<Entity> { chosen } : new List<Entity>();
                }
                if (!forPlayerTargeting) return new List<Entity>();
                break;

            case Who.Drawn:
                var drawn = state.TryGetEntity(drawnEntityId);
                return drawn != null && MatchesFilters(state, sel, drawn, ownerSeat, sourceEntityId, false)
                    ? new List<Entity> { drawn }
                    : new List<Entity>();
        }

        // 收集候选池（严格按座位索引 → 区域顺序遍历，确保确定性）
        var candidates = new List<Entity>();
        var zone = sel.Zone ?? DefaultZoneForKind(sel.Kind);

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            if (!MatchesSide(state, sel.Side, ownerSeat, p.Seat)) continue;

            if (zone is ZoneFilter.Board or ZoneFilter.Anywhere)
            {
                if (sel.Kind is null or TargetKind.Hero or TargetKind.Character)
                {
                    var hero = state.GetEntity(p.HeroEntityId);
                    if (MatchesFilters(state, sel, hero, ownerSeat, sourceEntityId, forPlayerTargeting))
                        candidates.Add(hero);
                }
                if (sel.Kind is null or TargetKind.Minion or TargetKind.Character or TargetKind.Card)
                {
                    for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                    {
                        int mid = p.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (MatchesFilters(state, sel, m, ownerSeat, sourceEntityId, forPlayerTargeting))
                            candidates.Add(m);
                    }
                }
            }

            if (zone is ZoneFilter.Hand or ZoneFilter.Anywhere)
            {
                for (int i = 0; i < p.Hand.Count; i++)
                {
                    var he = state.GetEntity(p.Hand[i]);
                    if (MatchesFilters(state, sel, he, ownerSeat, sourceEntityId, false))
                        candidates.Add(he);
                }
            }

            if (zone is ZoneFilter.Deck or ZoneFilter.Anywhere)
            {
                for (int i = 0; i < p.Deck.Count; i++)
                {
                    var de = state.GetEntity(p.Deck[i]);
                    if (MatchesFilters(state, sel, de, ownerSeat, sourceEntityId, false))
                        candidates.Add(de);
                }
            }

            if (zone is ZoneFilter.Graveyard or ZoneFilter.Anywhere)
            {
                for (int i = 0; i < p.Graveyard.Count; i++)
                {
                    var ge = state.GetEntity(p.Graveyard[i]);
                    if (MatchesFilters(state, sel, ge, ownerSeat, sourceEntityId, false))
                        candidates.Add(ge);
                }
            }

            if (zone == ZoneFilter.SpellZone)
            {
                for (int slot = 0; slot < p.SpellSlots.Length; slot++)
                {
                    int sid = p.SpellSlots[slot];
                    if (sid == 0) continue;
                    var se = state.GetEntity(sid);
                    if (MatchesFilters(state, sel, se, ownerSeat, sourceEntityId, false))
                        candidates.Add(se);
                }
            }
        }

        if (sel.Who == Who.Random && !forPlayerTargeting)
        {
            int count = sel.Count ?? 1;
            if (candidates.Count <= count) return candidates;
            var picked = new List<Entity>(count);
            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                int idx = state.Rng.NextInt(candidates.Count);
                picked.Add(candidates[idx]);
                candidates.RemoveAt(idx);
            }
            return picked;
        }

        return candidates;
    }

    private static ZoneFilter DefaultZoneForKind(TargetKind? kind) =>
        kind == TargetKind.Card ? ZoneFilter.Hand : ZoneFilter.Board;

    private static bool MatchesSide(GameState state, Side? side, int ownerSeat, int targetSeat)
    {
        if (side is null or Side.Any) return true;
        var owner = state.Players[ownerSeat];
        var target = state.Players[targetSeat];
        return side.Value switch
        {
            Side.Friendly => targetSeat == ownerSeat, // 01_游戏规则.md: “友方” = 仅自己（不含队友）
            Side.Teammate => targetSeat != ownerSeat && target.Team == owner.Team,
            Side.Enemy => target.Team != owner.Team,
            _ => true,
        };
    }

    public bool MatchesFilters(GameState state, SelectorDef sel, Entity e, int ownerSeat, int sourceEntityId, bool forPlayerTargeting)
    {
        if (sel.ExcludeSelf && e.Id == sourceEntityId) return false;
        if (!MatchesSide(state, sel.Side, ownerSeat, e.OwnerSeat)) return false;

        // 场上的目标必须仍存活（未被摧毁且生命>0）
        if (e.Zone is Zone.Board or Zone.HeroZone)
        {
            if (e.IsDestroyed || _engine.GetHealth(state, e) <= 0) return false;
            if (forPlayerTargeting && e.OwnerSeat != ownerSeat && _engine.HasKeyword(state, e, KeywordFlags.Immune))
                return false;
        }

        if (sel.Kind is { } kind)
        {
            switch (kind)
            {
                case TargetKind.Minion when e.Zone != Zone.Board && (e.CardId == RulesConfig.CoinCardId || e.Zone == Zone.HeroZone || _engine.GetCardDef(e.CardId).Type != CardType.Minion):
                    return false;
                case TargetKind.Minion when e.Zone == Zone.HeroZone:
                    return false;
                case TargetKind.Hero when e.Zone != Zone.HeroZone:
                    return false;
                case TargetKind.Character when e.Zone is not (Zone.Board or Zone.HeroZone):
                    return false;
            }
        }

        if (e.Zone == Zone.HeroZone)
        {
            // 英雄无种族、无卡牌费用过滤
            if (sel.Tribe != null || sel.CardName != null || sel.NameContains != null || sel.CostGte != null || sel.CostLte != null || sel.Type is CardType.Minion or CardType.Spell)
                return false;
            if (sel.Keyword is { } hkw && !_engine.HasKeyword(state, e, hkw.ToFlag()))
                return false;
            return true;
        }

        var def = _engine.GetCardDef(e.CardId);
        if (sel.Type is { } reqType && def.Type != reqType) return false;
        if (sel.Tribe is { } tribe && !def.HasTribe(tribe)) return false;
        if (sel.Keyword is { } kw && !_engine.HasKeyword(state, e, kw.ToFlag())) return false;
        if (sel.CardName is { } cn && def.Name != cn) return false;
        if (sel.NameContains is { } sub && !def.Name.Contains(sub, StringComparison.Ordinal)) return false;

        if (sel.CostGte != null || sel.CostLte != null)
        {
            int c = _engine.GetCost(state, e);
            if (sel.CostGte is { } gte && c < gte) return false;
            if (sel.CostLte is { } lte && c > lte) return false;
        }

        return true;
    }

    public bool EvaluateCondition(GameState state, ConditionDef? cond, QueuedAction ctx)
    {
        if (cond == null) return true;
        if (cond.Not != null && EvaluateCondition(state, cond.Not, ctx)) return false;
        if (cond.All != null)
        {
            for (int i = 0; i < cond.All.Count; i++)
                if (!EvaluateCondition(state, cond.All[i], ctx)) return false;
        }
        if (cond.Has != null)
        {
            var matches = ResolveEntities(state, cond.Has, ctx.OwnerSeat, ctx.SourceEntityId, ctx.ChosenTargetId, ctx.DrawnEntityId);
            if (matches.Count == 0) return false;
        }
        return true;
    }

    public int EvaluateValue(GameState state, ValueDef val, QueuedAction ctx, bool isSpell)
    {
        int amount = val.Var switch
        {
            "AttackerAttack" => ctx.AttackerAttackVar,
            _ => val.Base,
        };
        if (val.BonusIf != null && EvaluateCondition(state, val.BonusIf, ctx))
            amount += val.Bonus;
        if (isSpell)
            amount += _engine.GetSpellDamage(state, ctx.OwnerSeat);
        return Math.Max(0, amount);
    }

    // ======================== 入队与主循环 ========================

    public void EnqueueEffectsForTrigger(
        GameState state,
        IReadOnlyList<EffectDef> effects,
        Trigger trigger,
        int ownerSeat,
        int sourceEntityId,
        string sourceCardId,
        int chosenTargetId = 0,
        int preferredSlot = -1,
        int attackerAttackVar = 0,
        bool insertFront = false)
    {
        var toAdd = new List<QueuedAction>();
        for (int i = 0; i < effects.Count; i++)
        {
            var eff = effects[i];
            if (!eff.Trigger.Contains(trigger)) continue;

            var probeCtx = new QueuedAction
            {
                Action = new ActionDef { Op = ActionOp.Prevent },
                OwnerSeat = ownerSeat,
                SourceEntityId = sourceEntityId,
                SourceCardId = sourceCardId,
                ChosenTargetId = chosenTargetId,
                PreferredSlot = preferredSlot,
                AttackerAttackVar = attackerAttackVar,
            };
            if (!EvaluateCondition(state, eff.Condition, probeCtx)) continue;
            if (eff.Target?.Who == Who.Chosen && chosenTargetId <= 0)
            {
                // 若要求指向目标但未选目标（如无合法目标时裸下战吼随从），仅 Script(如血腥魔兽人)仍允许跳过，普通指向效果跳过
                continue;
            }

            for (int ai = 0; ai < eff.Actions.Count; ai++)
            {
                toAdd.Add(new QueuedAction
                {
                    Action = eff.Actions[ai],
                    OwnerSeat = ownerSeat,
                    SourceEntityId = sourceEntityId,
                    SourceCardId = sourceCardId,
                    ChosenTargetId = chosenTargetId,
                    PreferredSlot = preferredSlot,
                    AttackerAttackVar = attackerAttackVar,
                });
            }
        }

        if (toAdd.Count == 0) return;
        if (insertFront) state.ActionQueue.InsertRange(0, toAdd);
        else state.ActionQueue.AddRange(toAdd);
    }

    public void EnqueueChooseOne(
        GameState state,
        IReadOnlyList<EffectDef> effects,
        int chooseIndex,
        int ownerSeat,
        int sourceEntityId,
        string sourceCardId,
        int chosenTargetId = 0)
    {
        for (int i = 0; i < effects.Count; i++)
        {
            var eff = effects[i];
            if (!eff.Trigger.Contains(Trigger.ChooseOne) || eff.Options == null) continue;
            if (chooseIndex < 0 || chooseIndex >= eff.Options.Count) continue;
            var actions = eff.Options[chooseIndex].Actions;
            for (int ai = 0; ai < actions.Count; ai++)
            {
                state.ActionQueue.Add(new QueuedAction
                {
                    Action = actions[ai],
                    OwnerSeat = ownerSeat,
                    SourceEntityId = sourceEntityId,
                    SourceCardId = sourceCardId,
                    ChosenTargetId = chosenTargetId,
                });
            }
        }
    }

    public void RunQueue(GameState state, List<GameEvent> events)
    {
        int guard = 0;
        while (state.Phase != GamePhase.GameOver && state.PendingChoice == null)
        {
            if (state.ActionQueue.Count > 0)
            {
                if (++guard > 1000) throw new InvalidOperationException("效果队列循环超过安全上限 (1000)");
                var qa = state.ActionQueue[0];
                state.ActionQueue.RemoveAt(0);
                ExecuteSingleAction(state, qa, events);
                continue;
            }

            // 队列清空后执行一次死亡结算（若有随从死亡并入队了亡语，继续循环结算亡语）
            int beforeQueue = state.ActionQueue.Count;
            _engine.ProcessDeathsAndWin(state, events);
            if (state.ActionQueue.Count == beforeQueue) break;
        }
    }

    private void ExecuteSingleAction(GameState state, QueuedAction qa, List<GameEvent> events)
    {
        var act = qa.Action;
        if (!EvaluateCondition(state, act.If, qa)) return;
        var owner = state.Players[qa.OwnerSeat];
        if (!owner.IsAlive && act.Op is not ActionOp.Damage and not ActionOp.Destroy) return;

        switch (act.Op)
        {
            case ActionOp.Damage:
            {
                int dmg = EvaluateValue(state, act.Amount!, qa, act.Spell);
                if (dmg <= 0 || act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                    _engine.DealDamage(state, targets[i], dmg, events);
                break;
            }

            case ActionOp.SplitDamage:
            {
                int missiles = EvaluateValue(state, act.Amount!, qa, act.Spell);
                if (missiles <= 0 || act.Target == null) break;
                var poolSel = new SelectorDef
                {
                    Who = Who.All,
                    Side = act.Target.Side,
                    Kind = act.Target.Kind,
                    Zone = act.Target.Zone,
                    Tribe = act.Target.Tribe,
                };
                for (int m = 0; m < missiles; m++)
                {
                    var alive = ResolveEntities(state, poolSel, qa.OwnerSeat, qa.SourceEntityId);
                    alive.RemoveAll(e => _engine.HasKeyword(state, e, KeywordFlags.Immune));
                    if (alive.Count == 0) break;
                    var victim = alive[state.Rng.NextInt(alive.Count)];
                    _engine.DealDamage(state, victim, 1, events);
                }
                break;
            }

            case ActionOp.Destroy:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    if (_engine.HasKeyword(state, targets[i], KeywordFlags.Immune)) continue;
                    targets[i].IsDestroyed = true;
                    events.Add(new DestroyedEvt(targets[i].Id));
                }
                break;
            }

            case ActionOp.Heal:
            {
                int amt = EvaluateValue(state, act.Amount!, qa, false);
                if (amt <= 0 || act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    int healed = Math.Min(targets[i].Damage, amt);
                    if (healed > 0)
                    {
                        targets[i].Damage -= healed;
                        _engine.SyncSharedTeamHeroPool(state, targets[i]);
                        events.Add(new HealedEvt(targets[i].Id, healed));
                    }
                }
                break;
            }

            case ActionOp.Buff:
            {
                if (act.Target == null) break;
                int atk = act.Atk ?? 0;
                int hp = act.Hp ?? 0;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    targets[i].Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        AtkDelta = atk,
                        HpDelta = hp,
                    });
                    events.Add(new BuffedEvt(targets[i].Id, atk, hp));
                }
                break;
            }

            case ActionOp.GiveKeyword:
            {
                if (act.Target == null || act.Keyword is not { } kw) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    targets[i].Keywords |= kw.ToFlag();
                    events.Add(new KeywordGrantedEvt(targets[i].Id, kw));
                }
                break;
            }

            case ActionOp.Freeze:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                    _engine.FreezeEntity(state, targets[i], events);
                break;
            }

            case ActionOp.GainArmor:
            {
                int amt = EvaluateValue(state, act.Amount!, qa, false);
                if (amt <= 0) break;
                var hero = state.GetEntity(owner.HeroEntityId);
                hero.Armor += amt;
                _engine.SyncSharedTeamHeroPool(state, hero);
                events.Add(new ArmorGainedEvt(owner.Seat, amt, hero.Armor));
                break;
            }

            case ActionOp.Draw:
                ExecuteDrawAction(state, owner, qa, act, events);
                break;

            case ActionOp.Discard:
                ExecuteDiscardAction(state, owner, qa, act, events);
                break;

            case ActionOp.Discover:
                ExecuteDiscoverAction(state, owner, qa, act, events);
                break;

            case ActionOp.Summon:
                ExecuteSummonAction(state, owner, qa, act, events);
                break;

            case ActionOp.GainControl:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId);
                for (int i = 0; i < targets.Count; i++)
                    TransferMinionControl(state, owner, targets[i], events);
                break;
            }

            case ActionOp.EchoCopy:
            {
                if (string.IsNullOrEmpty(qa.SourceCardId) || owner.Hand.Count >= state.Config.MaxHandSize) break;
                var def = _engine.GetCardDef(qa.SourceCardId);
                var copy = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                copy.IsEchoCopy = true;
                owner.Hand.Add(copy.Id);
                events.Add(new EchoCreatedEvt(owner.Seat, copy.Id, def.Id));
                break;
            }

            case ActionOp.ReturnToHand:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId);
                for (int i = 0; i < targets.Count; i++)
                    ReturnEntityToHand(state, targets[i], events);
                break;
            }

            case ActionOp.Script:
                ExecuteNamedScript(state, qa, act.Name ?? "", events);
                break;
        }
    }

    private void ExecuteDrawAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        int count = act.Count ?? 1;
        for (int i = 0; i < count; i++)
        {
            int? drawnId;
            if (act.Filter == null)
            {
                drawnId = _engine.DrawOneCard(state, owner, events);
            }
            else
            {
                var filterSel = new SelectorDef
                {
                    Side = Side.Friendly,
                    Zone = ZoneFilter.Deck,
                    Tribe = act.Filter.Tribe,
                    Type = act.Filter.Type,
                    Keyword = act.Filter.Keyword,
                    CardName = act.Filter.CardName,
                    NameContains = act.Filter.NameContains,
                    CostGte = act.Filter.CostGte,
                    CostLte = act.Filter.CostLte,
                };
                int matchIdx = -1;
                for (int di = 0; di < owner.Deck.Count; di++)
                {
                    if (MatchesFilters(state, filterSel, state.GetEntity(owner.Deck[di]), owner.Seat, qa.SourceEntityId, false))
                    {
                        matchIdx = di;
                        break;
                    }
                }
                if (matchIdx < 0) break;
                int entId = owner.Deck[matchIdx];
                owner.Deck.RemoveAt(matchIdx);
                var ent = state.GetEntity(entId);
                if (owner.Hand.Count >= state.Config.MaxHandSize)
                {
                    ent.Zone = Zone.Graveyard;
                    owner.Graveyard.Add(ent.Id);
                    events.Add(new CardBurnedEvt(owner.Seat, ent.Id, ent.CardId));
                    drawnId = null;
                }
                else
                {
                    ent.Zone = Zone.Hand;
                    owner.Hand.Add(ent.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, ent.Id, ent.CardId));
                    drawnId = ent.Id;
                }
            }

            if (drawnId.HasValue && act.ThenActions is { Count: > 0 })
            {
                var followUps = new List<QueuedAction>(act.ThenActions.Count);
                for (int ti = 0; ti < act.ThenActions.Count; ti++)
                {
                    followUps.Add(new QueuedAction
                    {
                        Action = act.ThenActions[ti],
                        OwnerSeat = qa.OwnerSeat,
                        SourceEntityId = qa.SourceEntityId,
                        SourceCardId = qa.SourceCardId,
                        ChosenTargetId = qa.ChosenTargetId,
                        DrawnEntityId = drawnId.Value,
                        PreferredSlot = qa.PreferredSlot,
                    });
                }
                state.ActionQueue.InsertRange(0, followUps);
            }
        }
    }

    private void ExecuteDiscardAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        int count = act.Count ?? 1;
        var pick = act.Pick ?? Pick.Random;

        if (pick == Pick.Chosen)
        {
            if (owner.Hand.Count == 0 || count <= 0) return;
            // 若还要继续弃剩余张数，把 count-1 塞回队列头部
            if (count > 1)
            {
                state.ActionQueue.Insert(0, new QueuedAction
                {
                    Action = new ActionDef { Op = ActionOp.Discard, Count = count - 1, Pick = Pick.Chosen },
                    OwnerSeat = qa.OwnerSeat,
                    SourceEntityId = qa.SourceEntityId,
                    SourceCardId = qa.SourceCardId,
                });
            }

            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.DiscardFromHand,
                Seat = owner.Seat,
                SourceEntityId = qa.SourceEntityId,
                SourceCardId = qa.SourceCardId,
                OptionEntityIds = new List<int>(owner.Hand),
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.DiscardFromHand, Array.Empty<string>(), state.PendingChoice.OptionEntityIds));
            return;
        }

        for (int i = 0; i < count && owner.Hand.Count > 0; i++)
        {
            int discardId;
            if (pick == Pick.LowestCost)
            {
                int minCost = int.MaxValue;
                for (int hi = 0; hi < owner.Hand.Count; hi++)
                    minCost = Math.Min(minCost, _engine.GetCost(state, state.GetEntity(owner.Hand[hi])));
                var lowest = new List<int>();
                for (int hi = 0; hi < owner.Hand.Count; hi++)
                    if (_engine.GetCost(state, state.GetEntity(owner.Hand[hi])) == minCost)
                        lowest.Add(owner.Hand[hi]);
                discardId = lowest[state.Rng.NextInt(lowest.Count)];
            }
            else
            {
                discardId = owner.Hand[state.Rng.NextInt(owner.Hand.Count)];
            }

            DiscardSpecificCard(state, owner, discardId, events);
        }
    }

    public void DiscardSpecificCard(GameState state, PlayerState owner, int entityId, List<GameEvent> events)
    {
        if (!owner.Hand.Remove(entityId)) return;
        var ent = state.GetEntity(entityId);
        ent.Zone = Zone.Graveyard;
        owner.Graveyard.Add(ent.Id);
        events.Add(new CardDiscardedEvt(owner.Seat, ent.Id, ent.CardId));

        var def = _engine.GetCardDef(ent.CardId);
        EnqueueEffectsForTrigger(state, def.Effects, Trigger.OnDiscard, owner.Seat, ent.Id, def.Id, insertFront: true);
    }

    private void ExecuteDiscoverAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        if (act.From == null || act.Then == null) return;

        var uniqueCardIds = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (act.From.Pool == Pool.SpellsCastThisGame)
        {
            for (int i = 0; i < owner.SpellsCastHistory.Count; i++)
                if (seen.Add(owner.SpellsCastHistory[i])) uniqueCardIds.Add(owner.SpellsCastHistory[i]);
        }
        else if (act.From.Pool == Pool.DeadMinionsThisGame)
        {
            // 待确认 #14：墓地中的随从可能受到强化（如青眼的贤士），按墓地实体逐个作为候选，不按卡名去重
            var deadEntities = new List<Entity>();
            for (int s = 0; s < state.Players.Length; s++)
            {
                var p = state.Players[s];
                for (int gi = 0; gi < p.Graveyard.Count; gi++)
                {
                    var ge = state.GetEntity(p.Graveyard[gi]);
                    if (ge.CardId != RulesConfig.CoinCardId && _engine.GetCardDef(ge.CardId).Type == CardType.Minion)
                        deadEntities.Add(ge);
                }
            }
            if (deadEntities.Count == 0) return;
            state.Rng.Shuffle(deadEntities);
            if (deadEntities.Count > 3) deadEntities.RemoveRange(3, deadEntities.Count - 3);

            var optEntIds = new List<int>(deadEntities.Count);
            var optCardIds = new List<string>(deadEntities.Count);
            for (int i = 0; i < deadEntities.Count; i++)
            {
                optEntIds.Add(deadEntities[i].Id);
                optCardIds.Add(deadEntities[i].CardId);
            }

            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.Discover,
                Seat = owner.Seat,
                SourceEntityId = qa.SourceEntityId,
                SourceCardId = qa.SourceCardId,
                DiscoverAction = act.Then.Value,
                GiveKeywords = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None,
                PreferredSlot = qa.PreferredSlot,
                OptionCardIds = optCardIds,
                OptionEntityIds = optEntIds,
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, optCardIds, optEntIds));
            return;
        }
        else
        {
            var matches = ResolveEntities(state, act.From, owner.Seat, qa.SourceEntityId);
            for (int i = 0; i < matches.Count; i++)
                if (seen.Add(matches[i].CardId)) uniqueCardIds.Add(matches[i].CardId);
        }

        if (uniqueCardIds.Count == 0) return;

        state.Rng.Shuffle(uniqueCardIds);
        if (uniqueCardIds.Count > 3) uniqueCardIds.RemoveRange(3, uniqueCardIds.Count - 3);

        state.PendingChoice = new PendingChoice
        {
            Kind = ChoiceKind.Discover,
            Seat = owner.Seat,
            SourceEntityId = qa.SourceEntityId,
            SourceCardId = qa.SourceCardId,
            DiscoverAction = act.Then.Value,
            GiveKeywords = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None,
            PreferredSlot = qa.PreferredSlot,
            OptionCardIds = uniqueCardIds,
        };
        events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, uniqueCardIds, Array.Empty<int>()));
    }

    public void ResolveChoice(GameState state, int optionIndex, List<GameEvent> events)
    {
        var pc = state.PendingChoice!;
        state.PendingChoice = null;
        var owner = state.Players[pc.Seat];
        if (!owner.IsAlive) return;

        if (pc.Kind == ChoiceKind.DiscardFromHand)
        {
            int entityId = pc.OptionEntityIds[optionIndex];
            DiscardSpecificCard(state, owner, entityId, events);
            return;
        }

        string chosenCardId = pc.OptionCardIds[optionIndex];
        var def = _engine.GetCardDef(chosenCardId);

        switch (pc.DiscoverAction)
        {
            case DiscoverThen.AddCopyToHand:
            case DiscoverThen.AddToHand:
                if (owner.Hand.Count < state.Config.MaxHandSize)
                {
                    var copy = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    copy.Keywords |= pc.GiveKeywords;
                    owner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, copy.Id, def.Id));
                }
                break;

            case DiscoverThen.Summon:
                int slot = FindSummonSlot(owner, pc.PreferredSlot);
                if (slot >= 0)
                {
                    if (pc.OptionEntityIds.Count > optionIndex)
                    {
                        // 从墓地直接拉出该随从实体（保留其墓地中的强化附魔）
                        var revived = state.GetEntity(pc.OptionEntityIds[optionIndex]);
                        state.Players[revived.OwnerSeat].Graveyard.Remove(revived.Id);
                        revived.Damage = 0;
                        revived.IsDestroyed = false;
                        revived.IsFrozen = false;
                        revived.FrozenAfterExhausted = false;
                        revived.Keywords |= pc.GiveKeywords;
                        PlaceMinionIntoSlot(state, owner, revived, slot, events);
                    }
                    else
                    {
                        var summoned = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Board);
                        summoned.Keywords |= pc.GiveKeywords;
                        PlaceMinionIntoSlot(state, owner, summoned, slot, events);
                    }
                }
                break;
        }
    }

    private void ExecuteSummonAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        int count = act.Count ?? 1;
        var extraKw = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None;

        if (act.CardId != null)
        {
            var def = _engine.GetCardDef(act.CardId);
            for (int i = 0; i < count; i++)
            {
                int slot = FindSummonSlot(owner, i == 0 ? qa.PreferredSlot : -1);
                if (slot < 0) break;
                var ent = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Board);
                ent.Keywords |= extraKw;
                PlaceMinionIntoSlot(state, owner, ent, slot, events);
            }
            return;
        }

        if (act.From != null)
        {
            for (int i = 0; i < count; i++)
            {
                int slot = FindSummonSlot(owner, i == 0 ? qa.PreferredSlot : -1);
                if (slot < 0) break;

                var candidates = ResolveEntities(state, act.From, owner.Seat, qa.SourceEntityId);
                if (candidates.Count == 0) break;

                var pick = act.Pick ?? Pick.Random;
                var chosen = pick == Pick.HandOrder
                    ? candidates[0]
                    : candidates[state.Rng.NextInt(candidates.Count)];

                if (chosen.Zone == Zone.Hand) owner.Hand.Remove(chosen.Id);
                else if (chosen.Zone == Zone.Deck) owner.Deck.Remove(chosen.Id);

                chosen.Keywords |= extraKw;
                PlaceMinionIntoSlot(state, owner, chosen, slot, events);
            }
        }
    }

    public static int FindSummonSlot(PlayerState owner, int preferredSlot = -1)
    {
        if (preferredSlot >= 0 && preferredSlot < owner.MinionSlots.Length && owner.MinionSlots[preferredSlot] == 0)
            return preferredSlot;
        for (int i = 0; i < owner.MinionSlots.Length; i++)
            if (owner.MinionSlots[i] == 0) return i;
        return -1;
    }

    public static void PlaceMinionIntoSlot(GameState state, PlayerState owner, Entity ent, int slot, List<GameEvent> events)
    {
        owner.MinionSlots[slot] = ent.Id;
        ent.OwnerSeat = owner.Seat;
        ent.Zone = Zone.Board;
        ent.SlotIndex = slot;
        ent.SummonedThisTurn = true;
        ent.AttacksThisTurn = 0;
        ent.IsDestroyed = false;
        ent.PlayOrder = state.NextPlayOrder++;
        events.Add(new MinionSummonedEvt(owner.Seat, ent.Id, ent.CardId, slot));
    }

    private void TransferMinionControl(GameState state, PlayerState newOwner, Entity minion, List<GameEvent> events)
    {
        if (minion.Zone != Zone.Board || minion.OwnerSeat == newOwner.Seat) return;

        var oldOwner = state.Players[minion.OwnerSeat];
        if (minion.SlotIndex >= 0 && minion.SlotIndex < oldOwner.MinionSlots.Length && oldOwner.MinionSlots[minion.SlotIndex] == minion.Id)
            oldOwner.MinionSlots[minion.SlotIndex] = 0;

        minion.OwnerSeat = newOwner.Seat;
        int newSlot = FindSummonSlot(newOwner);
        if (newSlot >= 0)
        {
            newOwner.MinionSlots[newSlot] = minion.Id;
            minion.SlotIndex = newSlot;
            minion.SummonedThisTurn = true;
            minion.AttacksThisTurn = 0;
            events.Add(new ControlChangedEvt(minion.Id, newOwner.Seat, newSlot));
        }
        else
        {
            // 待确认 #6：槽位已满时转移控制权后立刻因无槽位被消灭，控制权与亡语归属转移后的玩家
            minion.Zone = Zone.Graveyard;
            minion.SlotIndex = -1;
            minion.IsDestroyed = false;
            newOwner.Graveyard.Add(minion.Id);
            state.DeadMinionCardIds.Add(minion.CardId);
            events.Add(new ControlChangedEvt(minion.Id, newOwner.Seat, -1));
            events.Add(new DestroyedEvt(minion.Id));
            events.Add(new EntityDiedEvt(minion.Id, minion.CardId, newOwner.Seat, -1));

            if (newOwner.IsAlive)
            {
                var mDef = _engine.GetCardDef(minion.CardId);
                EnqueueEffectsForTrigger(state, mDef.Effects, Trigger.Deathrattle, newOwner.Seat, minion.Id, mDef.Id);
            }
        }
    }

    private void ReturnEntityToHand(GameState state, Entity ent, List<GameEvent> events)
    {
        var owner = state.Players[ent.OwnerSeat];
        if (ent.Zone == Zone.Board && ent.SlotIndex >= 0 && owner.MinionSlots[ent.SlotIndex] == ent.Id)
            owner.MinionSlots[ent.SlotIndex] = 0;
        else if (ent.Zone == Zone.Graveyard)
            owner.Graveyard.Remove(ent.Id);

        if (owner.Hand.Count >= state.Config.MaxHandSize)
        {
            ent.Zone = Zone.Graveyard;
            ent.SlotIndex = -1;
            if (!owner.Graveyard.Contains(ent.Id)) owner.Graveyard.Add(ent.Id);
            return;
        }

        var def = _engine.GetCardDef(ent.CardId);
        ent.Zone = Zone.Hand;
        ent.SlotIndex = -1;
        ent.Damage = 0;
        ent.IsDestroyed = false;
        ent.IsFrozen = false;
        ent.FrozenAfterExhausted = false;
        ent.Keywords = def.Keywords.ToFlags();
        ent.Enchantments.Clear();
        owner.Hand.Add(ent.Id);
        events.Add(new ReturnedToHandEvt(owner.Seat, ent.Id, ent.CardId));
    }

    // ======================== 4 张复杂机制命名脚本 ========================

    private void ExecuteNamedScript(GameState state, QueuedAction qa, string scriptName, List<GameEvent> events)
    {
        var owner = state.Players[qa.OwnerSeat];
        switch (scriptName)
        {
            case "SkullKnight":
            {
                // 亡语：揭示双方牌库里的一张随从牌。如果你的牌法力值消耗较大，则将该随从移回你的手牌。
                var myMinions = ResolveEntities(state, new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Deck, Type = CardType.Minion }, owner.Seat);
                var oppMinions = ResolveEntities(state, new SelectorDef { Side = Side.Enemy, Zone = ZoneFilter.Deck, Type = CardType.Minion }, owner.Seat);

                var myPick = myMinions.Count > 0 ? myMinions[state.Rng.NextInt(myMinions.Count)] : null;
                var oppPick = oppMinions.Count > 0 ? oppMinions[state.Rng.NextInt(oppMinions.Count)] : null;

                bool won = myPick != null && (oppPick == null || _engine.GetCost(state, myPick) > _engine.GetCost(state, oppPick));
                events.Add(new JoustRevealedEvt(owner.Seat, myPick?.CardId, oppPick?.CardId, won));

                if (won)
                {
                    var self = state.TryGetEntity(qa.SourceEntityId);
                    if (self is { Zone: Zone.Graveyard })
                        ReturnEntityToHand(state, self, events);
                }
                break;
            }

            case "BloodyOrc":
            {
                // 登场：消灭一个友方随从，获得+2/+2。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.Id == qa.SourceEntityId)
                    break;

                target.IsDestroyed = true;
                events.Add(new DestroyedEvt(target.Id));
                if (self != null && self.Zone == Zone.Board)
                {
                    self.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        AtkDelta = 2,
                        HpDelta = 2,
                    });
                    events.Add(new BuffedEvt(self.Id, 2, 2));
                }
                break;
            }

            case "DeathFinalSpell":
            {
                // 对随从造成10点伤害。如果你控制魔法使随从，超出的伤害由敌方英雄承受。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                if (target == null || target.Zone != Zone.Board) break;

                int totalDmg = 10 + _engine.GetSpellDamage(state, owner.Seat);
                bool blocked = _engine.HasKeyword(state, target, KeywordFlags.DivineShield)
                    || _engine.HasKeyword(state, target, KeywordFlags.Immune);
                int hpBefore = _engine.GetHealth(state, target);
                int excess = blocked ? 0 : Math.Max(0, totalDmg - hpBefore);

                _engine.DealDamage(state, target, totalDmg, events);

                if (excess > 0)
                {
                    bool hasSpellcaster = ResolveEntities(state,
                        new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Board, Tribe = "Spellcaster" },
                        owner.Seat).Count > 0;
                    if (hasSpellcaster)
                    {
                        Entity? enemyHero = null;
                        var targetOwner = state.Players[target.OwnerSeat];
                        if (targetOwner.IsAlive && targetOwner.Team != owner.Team)
                        {
                            enemyHero = state.GetEntity(targetOwner.HeroEntityId);
                        }
                        else
                        {
                            var heroes = ResolveEntities(state, new SelectorDef { Side = Side.Enemy, Kind = TargetKind.Hero }, owner.Seat);
                            if (heroes.Count > 0) enemyHero = heroes[0];
                        }
                        if (enemyHero != null)
                            _engine.DealDamage(state, enemyHero, excess, events);
                    }
                }
                break;
            }

            default:
                throw new InvalidOperationException($"未注册的卡牌脚本：{scriptName}");
        }
    }

    // ======================== 攻击前陷阱拦截（魔法筒 / 反射镜力） ========================

    public void ResolvePreAttackTraps(GameState state, Entity attacker, ref int targetId, out bool damagePrevented, List<GameEvent> events)
    {
        damagePrevented = false;
        var attackerOwner = state.Players[attacker.OwnerSeat];

        // 收集敌方阵营所有陷阱，按上场顺序检查
        var enemyTraps = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == attackerOwner.Team) continue;
            for (int slot = 0; slot < ep.SpellSlots.Length; slot++)
            {
                int sid = ep.SpellSlots[slot];
                if (sid == 0) continue;
                var se = state.GetEntity(sid);
                if (_engine.GetCardDef(se.CardId).SpellKind == SpellKind.Trap)
                    enemyTraps.Add(se);
            }
        }
        enemyTraps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        for (int i = 0; i < enemyTraps.Count; i++)
        {
            if (attacker.IsDestroyed || _engine.GetHealth(state, attacker) <= 0) break;
            var curTarget = state.TryGetEntity(targetId);
            if (curTarget == null || curTarget.IsDestroyed || _engine.GetHealth(state, curTarget) <= 0) break;

            var trap = enemyTraps[i];
            if (trap.Zone != Zone.SpellZone) continue;
            var trapOwner = state.Players[trap.OwnerSeat];
            var trapDef = _engine.GetCardDef(trap.CardId);

            for (int ei = 0; ei < trapDef.Effects.Count; ei++)
            {
                var eff = trapDef.Effects[ei];

                // 1. 敌方随从攻击时（如魔法筒）
                if (eff.Trigger.Contains(Trigger.TrapEnemyMinionAttacks))
                {
                    if (eff.Actions.Count == 1 && eff.Actions[0].Op == ActionOp.Script && eff.Actions[0].Name == "MagicCylinder")
                    {
                        var redirectPool = ResolveEntities(state,
                            new SelectorDef { Side = Side.Enemy, Kind = TargetKind.Character, ExcludeSelf = true },
                            trapOwner.Seat,
                            sourceEntityId: attacker.Id);
                        int curTid = targetId;
                        redirectPool.RemoveAll(c => c.Id == curTid || _engine.HasKeyword(state, c, KeywordFlags.Immune));
                        if (redirectPool.Count == 0) continue; // 无其他合法敌方目标时不空发

                        ConsumeTrap(trapOwner, trap, events);
                        int oldTarget = targetId;
                        targetId = redirectPool[state.Rng.NextInt(redirectPool.Count)].Id;
                        events.Add(new AttackRedirectedEvt(attacker.Id, oldTarget, targetId));
                        break;
                    }
                }

                // 2. 你的英雄受到攻击时（如神圣防护罩-反射镜力-）
                if (eff.Trigger.Contains(Trigger.TrapHeroAttacked) && targetId == trapOwner.HeroEntityId)
                {
                    ConsumeTrap(trapOwner, trap, events);
                    int atkVal = _engine.GetAttack(state, attacker);
                    for (int ai = 0; ai < eff.Actions.Count; ai++)
                    {
                        var act = eff.Actions[ai];
                        if (act.Op == ActionOp.Prevent)
                        {
                            damagePrevented = true;
                        }
                        else
                        {
                            ExecuteSingleAction(state, new QueuedAction
                            {
                                Action = act,
                                OwnerSeat = trapOwner.Seat,
                                SourceEntityId = trap.Id,
                                SourceCardId = trapDef.Id,
                                AttackerAttackVar = atkVal,
                            }, events);
                        }
                    }
                    break;
                }
            }
        }
    }

    private static void ConsumeTrap(PlayerState trapOwner, Entity trap, List<GameEvent> events)
    {
        int oldSlot = trap.SlotIndex;
        if (oldSlot >= 0 && oldSlot < trapOwner.SpellSlots.Length && trapOwner.SpellSlots[oldSlot] == trap.Id)
            trapOwner.SpellSlots[oldSlot] = 0;
        trap.Zone = Zone.Graveyard;
        trap.SlotIndex = -1;
        trapOwner.Graveyard.Add(trap.Id);
        events.Add(new TrapTriggeredEvt(trapOwner.Seat, trap.Id, trap.CardId, oldSlot));
    }
}
