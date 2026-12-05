using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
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

    public List<Entity> ResolveEntities(GameState state, SelectorDef sel, int ownerSeat, int sourceEntityId = 0, int chosenTargetId = 0, int drawnEntityId = 0, bool forPlayerTargeting = false, bool isSpellOrHeroPowerTargeting = false)
    {
        switch (sel.Who)
        {
            case Who.Self:
                var self = state.TryGetEntity(sourceEntityId);
                return self != null && MatchesFilters(state, sel, self, ownerSeat, sourceEntityId, forPlayerTargeting, isSpellOrHeroPowerTargeting)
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
                return drawn != null && MatchesFilters(state, sel, drawn, ownerSeat, sourceEntityId, false, false)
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

            if (zone == ZoneFilter.Board && sel.Kind is null or TargetKind.Hero or TargetKind.Character)
            {
                var hero = state.GetEntity(p.HeroEntityId);
                if (MatchesFilters(state, sel, hero, ownerSeat, sourceEntityId, forPlayerTargeting, isSpellOrHeroPowerTargeting))
                    candidates.Add(hero);
            }
            if (zone is ZoneFilter.Board or ZoneFilter.BoardAll)
            {
                for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                {
                    int mid = p.MinionSlots[slot];
                    if (mid == 0) continue;
                    var m = state.GetEntity(mid);
                    if (m.IsDormant) continue;
                    if (MatchesFilters(state, sel, m, ownerSeat, sourceEntityId, forPlayerTargeting, isSpellOrHeroPowerTargeting))
                        candidates.Add(m);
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

            if (zone is ZoneFilter.SpellZone or ZoneFilter.BoardAll or ZoneFilter.Backrow or ZoneFilter.Anywhere)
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

            if (zone is ZoneFilter.Attached or ZoneFilter.BoardAll or ZoneFilter.Backrow or ZoneFilter.Anywhere)
            {
                for (int i = 0; i < state.Entities.Count; i++)
                {
                    var ae = state.Entities[i];
                    if (ae.OwnerSeat != p.Seat || ae.Zone != Zone.Attached) continue;
                    if (MatchesFilters(state, sel, ae, ownerSeat, sourceEntityId, false))
                        candidates.Add(ae);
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

    private static ZoneFilter DefaultZoneForKind(TargetKind? kind) => kind switch
    {
        TargetKind.Card => ZoneFilter.Hand,
        TargetKind.Support or TargetKind.Equipment => ZoneFilter.Attached,
        TargetKind.BoardCard => ZoneFilter.BoardAll,
        TargetKind.Backrow => ZoneFilter.Backrow,
        _ => ZoneFilter.Board,
    };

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

    public bool MatchesFilters(GameState state, SelectorDef sel, Entity e, int ownerSeat, int sourceEntityId, bool forPlayerTargeting, bool isSpellOrHeroPowerTargeting = false)
    {
        if (sel.ExcludeSelf && e.Id == sourceEntityId) return false;
        if (!MatchesSide(state, sel.Side, ownerSeat, e.OwnerSeat)) return false;
        if (sel.DamagedOnly == true && e.Damage <= 0) return false;

        // 场上的目标必须仍存活（未被摧毁且生命>0）
        if (e.Zone is Zone.Board or Zone.HeroZone)
        {
            if (e.IsDestroyed || _engine.GetHealth(state, e) <= 0) return false;
            if (isSpellOrHeroPowerTargeting && _engine.HasKeyword(state, e, KeywordFlags.Spellproof))
                return false;
            if (forPlayerTargeting && state.Players[e.OwnerSeat].Team != state.Players[ownerSeat].Team
                && (_engine.HasKeyword(state, e, KeywordFlags.Immune) || _engine.HasKeyword(state, e, KeywordFlags.Stealth)))
                return false;
        }

        if (sel.Kind is { } kind)
        {
            switch (kind)
            {
                case TargetKind.Support when e.Zone != Zone.Attached || e.AttachmentKind != AttachmentKind.Support:
                    return false;
                case TargetKind.Equipment when e.Zone != Zone.Attached || e.AttachmentKind != AttachmentKind.Equipment:
                    return false;
                case TargetKind.BoardCard when e.Zone is not (Zone.Board or Zone.SpellZone or Zone.Attached):
                    return false;
                case TargetKind.Backrow when e.Zone == Zone.SpellZone:
                    break;
                case TargetKind.Backrow when e.Zone == Zone.Attached && e.AttachmentKind == AttachmentKind.Support:
                    break;
                // 装备牌会陈列在后援区槽位，视觉与后援牌一致；玩家点击即视为后援牌目标
                case TargetKind.Backrow when e.Zone == Zone.Attached && e.AttachmentKind == AttachmentKind.Equipment:
                    break;
                case TargetKind.Backrow:
                    return false;
                case TargetKind.Minion when e.Zone == Zone.Attached:
                    return false;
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
        if (sel.ExcludeTribe is { } notTribe && def.HasTribe(notTribe)) return false;
        if (sel.Keyword is { } kw && !_engine.HasKeyword(state, e, kw.ToFlag())) return false;
        if (sel.CardName is { } cn && def.Name != cn) return false;
        if (sel.ExcludeCardName is { } excluded && def.Name == excluded) return false;
        if (sel.NormalMinion == true && (def.Type != CardType.Minion || !IsNormalMinion(def))) return false;
        if (sel.NameContains is { } sub && !def.Name.Contains(sub, StringComparison.Ordinal)) return false;

        if (sel.CostGte != null || sel.CostLte != null)
        {
            int c = _engine.GetCost(state, e);
            if (sel.CostGte is { } gte && c < gte) return false;
            if (sel.CostLte is { } lte && c > lte) return false;
        }

        if (sel.AtkGte != null || sel.AtkLte != null)
        {
            int a = _engine.GetAttack(state, e);
            if (sel.AtkGte is { } ag && a < ag) return false;
            if (sel.AtkLte is { } al && a > al) return false;
        }

        return true;
    }

    public bool EvaluateCondition(GameState state, ConditionDef? cond, QueuedAction ctx)
    {
        if (cond == null) return true;
        if (cond.ElementalChain && !state.Players[ctx.OwnerSeat].PlayedElementalLastTurn) return false;
        if (cond.Inheritance && !MatchesInheritance(state, ctx)) return false;
        if (cond.Resonance && !_engine.IsResonance(state, ctx.OwnerSeat)) return false;
        if (cond.YourTurn && state.CurrentTeam != state.Players[ctx.OwnerSeat].Team) return false;
        if (cond.HasTokenInHand && !HasTokenInHand(state, ctx.OwnerSeat)) return false;
        if (cond.EvolutionsThisTurnGte is { } et && state.Players[ctx.OwnerSeat].EvolutionsThisTurn < et) return false;
        if (cond.EvolutionsThisGameGte is { } eg && state.Players[ctx.OwnerSeat].EvolutionsThisGame < eg) return false;
        if (cond.HasEmptyMinionSlot && FindSummonSlot(state.Players[ctx.OwnerSeat], -1) < 0) return false;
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

    /// <summary>传承：本牌任一标签在上回合打出过的牌中出现过。</summary>
    private bool MatchesInheritance(GameState state, QueuedAction ctx)
    {
        CardDef? def = null;
        var src = state.TryGetEntity(ctx.SourceEntityId);
        if (src != null) def = _engine.GetCardDef(src.CardId);
        else if (!string.IsNullOrEmpty(ctx.SourceCardId) && _engine.Db.TryGet(ctx.SourceCardId, out var d)) def = d;
        if (def == null || def.Tribes.Count == 0) return false;
        var player = state.Players[ctx.OwnerSeat];
        // 兼容旧数据：元素牌仍可用 PlayedElementalLastTurn 判定
        if (def.HasTribe("Elemental") && player.PlayedElementalLastTurn) return true;
        var last = player.PlayedTribesLastTurn;
        for (int i = 0; i < def.Tribes.Count; i++)
            if (last.Contains(def.Tribes[i])) return true;
        return false;
    }

    public static bool IsNormalMinion(CardDef def) =>
        !def.IsFusion && def.Keywords.Count == 0 && def.Effects.Count == 0 && string.IsNullOrEmpty(def.Script)
        && (def.Overload ?? 0) == 0 && (def.SpellDamage ?? 0) == 0 && def.Burst == null;

    /// <summary>卡面文字匹配：needle 可用 | 分隔多个词，任一命中即可。</summary>
    private static bool TextMatches(string text, string needle)
    {
        foreach (var part in needle.Split('|'))
            if (part.Length > 0 && text.Contains(part, StringComparison.Ordinal)) return true;
        return false;
    }

    public int EvaluateValue(GameState state, ValueDef val, QueuedAction ctx, bool isSpell)
    {
        int amount = val.Var switch
        {
            "AttackerAttack" => ctx.AttackerAttackVar,
            "SelfAttack" => state.TryGetEntity(ctx.SourceEntityId) is { } self ? _engine.GetAttack(state, self) : 0,
            "ArtifactsDied" => state.Players[ctx.OwnerSeat].ArtifactsDied,
            "HandSize" => state.Players[ctx.OwnerSeat].Hand.Count,
            "DeckSize" => state.Players[ctx.OwnerSeat].Deck.Count,
            _ => val.Base,
        };
        if (val.BonusIf != null && EvaluateCondition(state, val.BonusIf, ctx))
            amount += val.Bonus;
        if (isSpell)
            amount += _engine.GetSpellDamage(state, ctx.OwnerSeat);
        return Math.Max(0, amount);
    }

    // ======================== 入队与主循环 ========================

    /// <summary>双方随从获得治疗时：扫描双方战场上的随从（含治疗目标自身）。</summary>
    public void TriggerAnyMinionHealed(GameState state, Entity healed, List<GameEvent> events)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var passive = _engine.GetPassiveHeroPowerEffects(p);
            if (passive.Count > 0)
                EnqueueEffectsForTrigger(state, passive, Trigger.OnAnyMinionHealed, p.Seat, p.HeroEntityId, p.HeroId, chosenTargetId: healed.Id, events: events);
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (m.IsDestroyed) continue;
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnAnyMinionHealed,
                    m.OwnerSeat, m.Id, m.CardId, chosenTargetId: healed.Id, events: events);
            }
        }
    }

    /// <summary>己方随从被溢出治疗时：扫描该随从所属玩家的战场（对其自身也生效）。</summary>
    public void TriggerFriendlyMinionOverhealed(GameState state, Entity healed, List<GameEvent> events)
    {
        var owner = state.Players[healed.OwnerSeat];
        if (!owner.IsAlive) return;
        var passive = _engine.GetPassiveHeroPowerEffects(owner);
        if (passive.Count > 0)
            EnqueueEffectsForTrigger(state, passive, Trigger.OnFriendlyMinionOverhealed, owner.Seat, owner.HeroEntityId, owner.HeroId, chosenTargetId: healed.Id, events: events);
        for (int slot = 0; slot < owner.MinionSlots.Length; slot++)
        {
            int mid = owner.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || _engine.GetHealth(state, m) <= 0) continue;
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnFriendlyMinionOverhealed,
                owner.Seat, m.Id, m.CardId, chosenTargetId: healed.Id, events: events);
        }
    }

    /// <summary>任意一方融合召唤后：扫描双方战场与被动英雄技能，把素材实体交给触发效果。</summary>
    public void TriggerFusionSummoned(GameState state, List<int> materialEntityIds, List<GameEvent> events)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var passive = _engine.GetPassiveHeroPowerEffects(p);
            if (passive.Count > 0)
                EnqueueEffectsForTrigger(state, passive, Trigger.OnFusionSummon, p.Seat, p.HeroEntityId, p.HeroId, events: events, fusionMaterialEntityIds: materialEntityIds);
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (m.IsDestroyed) continue;
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnFusionSummon,
                    m.OwnerSeat, m.Id, m.CardId, events: events, fusionMaterialEntityIds: materialEntityIds);
            }
        }
    }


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
        int drawnEntityId = 0,
        bool insertFront = false,
        List<GameEvent>? events = null,
        List<int>? fusionMaterialEntityIds = null)
    {
        // 「冰翡帝 科斯默克洛」+ 地标：对手的登场/抉择效果无效
        if (trigger is Trigger.Battlecry or Trigger.ChooseOne && _engine.IsEntryEffectSuppressed(state, ownerSeat)) return;

        var toAdd = new List<QueuedAction>();
        bool overloadAll = trigger is Trigger.Battlecry or Trigger.OnPlaySpell or Trigger.HeroPower
            && _engine.HasRelic(state, ownerSeat, RelicEffectKind.OverloadAllTargets);
        int repeat = 1;
        string? repeatRelicId = null;
        if (trigger == Trigger.Battlecry)
        {
            int extra = _engine.CountRelics(state, ownerSeat, RelicEffectKind.DoubleBattlecry);
            if (extra > 0) { repeat += extra; repeatRelicId = "R-01"; }
        }
        else if (trigger == Trigger.Deathrattle)
        {
            int extra = _engine.CountRelics(state, ownerSeat, RelicEffectKind.DoubleDeathrattle);
            if (extra > 0) { repeat += extra; repeatRelicId = "R-02"; }
        }

        bool overloadTriggered = false;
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
                DrawnEntityId = drawnEntityId,
            };
            if (!EvaluateCondition(state, eff.Condition, probeCtx)) continue;

            List<int> targetIdsToApply;
            if (eff.Target?.Who == Who.Chosen)
            {
                if (chosenTargetId > 0)
                {
                    targetIdsToApply = new List<int> { chosenTargetId };
                }
                else if (overloadAll)
                {
                    bool isSpellOrHp = trigger is Trigger.OnPlaySpell or Trigger.HeroPower;
                    var allValid = ResolveEntities(state, eff.Target, ownerSeat, sourceEntityId, forPlayerTargeting: true, isSpellOrHeroPowerTargeting: isSpellOrHp);
                    if (allValid.Count == 0) continue;
                    overloadTriggered = true;
                    targetIdsToApply = new List<int>(allValid.Count);
                    for (int ti = 0; ti < allValid.Count; ti++) targetIdsToApply.Add(allValid[ti].Id);
                }
                else
                {
                    continue;
                }
            }
            else
            {
                targetIdsToApply = new List<int> { chosenTargetId };
            }

            for (int rep = 0; rep < repeat; rep++)
            {
                for (int ti = 0; ti < targetIdsToApply.Count; ti++)
                {
                    int tid = targetIdsToApply[ti];
                    for (int ai = 0; ai < eff.Actions.Count; ai++)
                    {
                        toAdd.Add(new QueuedAction
                        {
                            Action = eff.Actions[ai],
                            OwnerSeat = ownerSeat,
                            SourceEntityId = sourceEntityId,
                            SourceCardId = sourceCardId,
                            ChosenTargetId = tid,
                            PreferredSlot = preferredSlot,
                            AttackerAttackVar = attackerAttackVar,
                            DrawnEntityId = drawnEntityId,
                            FusionMaterialEntityIds = fusionMaterialEntityIds ?? new List<int>(),
                        });
                    }
                }
            }
        }

        if (toAdd.Count == 0) return;
        if (overloadTriggered) events?.Add(new RelicTriggeredEvt(ownerSeat, "R-05"));
        if (repeat > 1 && repeatRelicId != null) events?.Add(new RelicTriggeredEvt(ownerSeat, repeatRelicId));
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
        int chosenTargetId = 0,
        List<GameEvent>? events = null)
    {
        bool overloadAll = chosenTargetId == 0 && _engine.HasRelic(state, ownerSeat, RelicEffectKind.OverloadAllTargets);
        bool overloadTriggered = false;
        for (int i = 0; i < effects.Count; i++)
        {
            var eff = effects[i];
            if (!eff.Trigger.Contains(Trigger.ChooseOne) || eff.Options == null) continue;
            if (chooseIndex < 0 || chooseIndex >= eff.Options.Count) continue;
            var option = eff.Options[chooseIndex];
            if (overloadAll && option.UsesChosenTarget && eff.Target?.Who == Who.Chosen)
            {
                bool isSpell = _engine.GetCardDef(sourceCardId).Type == CardType.Spell;
                var targets = ResolveEntities(state, eff.Target, ownerSeat, sourceEntityId, forPlayerTargeting: true, isSpellOrHeroPowerTargeting: isSpell);
                foreach (var target in targets) EnqueueOption(option, target.Id);
                if (targets.Count > 0) overloadTriggered = true;
            }
            else
            {
                EnqueueOption(option, chosenTargetId);
            }
        }
        if (overloadTriggered) events?.Add(new RelicTriggeredEvt(ownerSeat, "R-05"));

        // 记录本回合最近一次抉择（待兼诗歌剧重放）；重放选项本身不写入，避免自我循环
        bool isReplayOption = false;
        for (int i = 0; i < effects.Count && !isReplayOption; i++)
        {
            var eff = effects[i];
            if (!eff.Trigger.Contains(Trigger.ChooseOne) || eff.Options == null) continue;
            if (chooseIndex < 0 || chooseIndex >= eff.Options.Count) continue;
            foreach (var action in eff.Options[chooseIndex].Actions)
                if (action.Op == ActionOp.Script && action.Name == "MachikanePoem") { isReplayOption = true; break; }
        }
        if (!isReplayOption && ownerSeat >= 0 && ownerSeat < state.Players.Length)
        {
            var chooser = state.Players[ownerSeat];
            chooser.HasLastChoice = true;
            chooser.LastChoiceCardId = sourceCardId;
            chooser.LastChoiceEntityId = sourceEntityId;
            chooser.LastChoiceIndex = chooseIndex;
            chooser.LastChoiceTargetId = chosenTargetId;
            chooser.LastChoiceTurn = state.TurnNumber;
            NotifyChooseOne(state, ownerSeat, sourceEntityId, events);
        }

        void EnqueueOption(ChooseOptionDef option, int targetId)
        {
            foreach (var action in option.Actions)
            {
                state.ActionQueue.Add(new QueuedAction
                {
                    Action = action,
                    OwnerSeat = ownerSeat,
                    SourceEntityId = sourceEntityId,
                    SourceCardId = sourceCardId,
                    ChosenTargetId = targetId,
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
                _engine.RefreshResonance(state, events);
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
                    _engine.DealDamage(state, targets[i], dmg, events, state.TryGetEntity(qa.SourceEntityId), qa.OwnerSeat);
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
                    _engine.DealDamage(state, victim, 1, events, state.TryGetEntity(qa.SourceEntityId), qa.OwnerSeat);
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
                    if (targets[i].Zone == Zone.Board)
                    {
                        if (_engine.TrySacrificeSupport(state, targets[i], events)) continue;
                    }
                    if (targets[i].Zone == Zone.Attached)
                    {
                        if (targets[i].AttachmentKind == AttachmentKind.Support)
                        {
                            _engine.DestroySupport(state, targets[i], events, sacrificed: false);
                        }
                        else if (targets[i].AttachmentKind == AttachmentKind.Equipment)
                        {
                            var equipHost = state.TryGetEntity(targets[i].AttachedToId);
                            if (equipHost != null) _engine.DestroyEquipment(state, equipHost, events, "效果消灭");
                        }
                        continue;
                    }
                    targets[i].IsDestroyed = true;
                    targets[i].LastDestroyedBySeat = qa.OwnerSeat;
                    events.Add(new DestroyedEvt(targets[i].Id));
                    if (targets[i].Zone == Zone.SpellZone)
                    {
                        var backrow = targets[i];
                        var backrowOwner = state.Players[backrow.OwnerSeat];
                        int oldSlot = backrow.SlotIndex;
                        backrowOwner.SpellSlots[oldSlot] = 0;
                        _engine.ApplyZoneTransitionRule(state, backrow, Zone.SpellZone, Zone.Graveyard);
                        backrow.SlotIndex = -1;
                        backrowOwner.Graveyard.Add(backrow.Id);
                        events.Add(new EntityDiedEvt(backrow.Id, backrow.CardId, backrow.OwnerSeat, oldSlot));
                    }
                }
                break;
            }

            case ActionOp.Heal:
            {
                int amt = EvaluateValue(state, act.Amount!, qa, false);
                if (amt <= 0 || act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                // 堕天使护士 蕾菲库儿：己方的恢复牌与技能改为造成等量伤害
                if (HealsBecomeDamage(state, qa.OwnerSeat))
                {
                    var healSource = state.TryGetEntity(qa.SourceEntityId);
                    for (int i = 0; i < targets.Count; i++)
                        _engine.DealDamage(state, targets[i], amt, events, healSource, qa.OwnerSeat);
                    break;
                }
                for (int i = 0; i < targets.Count; i++)
                {
                    int healed = Math.Min(targets[i].Damage, amt);
                    int overflow = amt - healed;
                    if (healed > 0)
                    {
                        targets[i].Damage -= healed;
                        _engine.SyncSharedTeamHeroPool(state, targets[i]);
                        events.Add(new HealedEvt(targets[i].Id, healed));
                        if (targets[i].Zone == Zone.Board)
                        {
                            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, targets[i]), Trigger.OnHealedSelf,
                                targets[i].OwnerSeat, targets[i].Id, targets[i].CardId);
                            TriggerAnyMinionHealed(state, targets[i], events);
                        }
                    }
                    // 溢出治疗：满血被治疗也算全额溢出（用户口径）
                    if (overflow > 0 && targets[i].Zone == Zone.Board && !targets[i].IsDestroyed)
                        TriggerFriendlyMinionOverhealed(state, targets[i], events);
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
                        TemporaryThisTurn = act.Temporary,
                    });
                    events.Add(new BuffedEvt(targets[i].Id, atk, hp));
                }
                break;
            }

            case ActionOp.SwapAtkHp:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    var t = targets[i];
                    int curAtk = _engine.GetAttack(state, t);
                    int curHp = _engine.GetHealth(state, t);
                    SetCurrentStats(state, t, curHp, curAtk, qa.SourceCardId);
                    events.Add(new StatsSwappedEvt(t.Id, curHp, curAtk));
                }
                break;
            }

            case ActionOp.SwapWithTarget:
            {
                if (act.Target == null) break;
                var self = state.TryGetEntity(qa.SourceEntityId);
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                if (self == null || targets.Count == 0) break;
                var other = targets[0];
                if (other.Id == self.Id) break;
                int selfAtk = _engine.GetAttack(state, self);
                int selfHp = _engine.GetHealth(state, self);
                int otherAtk = _engine.GetAttack(state, other);
                int otherHp = _engine.GetHealth(state, other);
                SetCurrentStats(state, self, otherAtk, otherHp, qa.SourceCardId);
                SetCurrentStats(state, other, selfAtk, selfHp, qa.SourceCardId);
                events.Add(new StatsSwappedEvt(self.Id, otherAtk, otherHp));
                events.Add(new StatsSwappedEvt(other.Id, selfAtk, selfHp));
                break;
            }

            case ActionOp.WinGame:
            {
                var winner = state.Players[qa.OwnerSeat];
                if (state.Phase == GamePhase.GameOver) break;
                state.Phase = GamePhase.GameOver;
                state.WinningTeam = winner.Team;
                if (string.IsNullOrEmpty(state.WinReason)) state.WinReason = "卡牌特殊胜利";
                events.Add(new GameOverEvt(winner.Team));
                break;
            }
            case ActionOp.GiveKeyword:
            {
                if (act.Target == null || act.Keyword is not { } kw) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    targets[i].Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        GrantedKeywords = kw.ToFlag(),
                    });
                    events.Add(new KeywordGrantedEvt(targets[i].Id, kw));
                }
                break;
            }

            case ActionOp.GiveMultiStrike:
            {
                if (act.Target == null) break;
                int ms = Math.Max(1, act.Count ?? (act.Amount != null ? EvaluateValue(state, act.Amount, qa, false) : 2));
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                for (int i = 0; i < targets.Count; i++)
                {
                    targets[i].Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        MultiStrike = ms,
                    });
                    events.Add(new MultiStrikeGrantedEvt(targets[i].Id, ms));
                }
                break;
            }

            case ActionOp.Evolve:
            {
                var targetSel = act.Target ?? new SelectorDef { Who = Who.Self };
                var targets = ResolveEntities(state, targetSel, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId, qa.DrawnEntityId);
                targets.RemoveAll(t => !IsValidEvolveTarget(state, t));
                if (targets.Count == 0) break;

                // 「获得两次进化」= 同一个随从连续转两次盘（同一格可以重复抽到并叠加）
                int times = Math.Max(1, act.Count ?? 1);
                var rest = new List<QueuedAction>(targets.Count * times);
                for (int i = 0; i < targets.Count; i++)
                {
                    int repeats = i == 0 ? times - 1 : times;
                    for (int r = 0; r < repeats; r++)
                    {
                        rest.Add(new QueuedAction
                        {
                            Action = new ActionDef { Op = ActionOp.Evolve, Target = new SelectorDef { Who = Who.Chosen } },
                            OwnerSeat = qa.OwnerSeat,
                            SourceEntityId = qa.SourceEntityId,
                            SourceCardId = qa.SourceCardId,
                            ChosenTargetId = targets[i].Id,
                        });
                    }
                }
                if (rest.Count > 0) state.ActionQueue.InsertRange(0, rest);

                var primary = targets[0];
                int rolled = state.Rng.NextInt(EvolveWheel.OptionCount);
                var optLabels = new List<string> { $"确认获得：{EvolveWheel.Labels[rolled]}" };
                if (_engine.CanUseStrongLuck(state, owner.Seat))
                    optLabels.Add("强运重转");

                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.EvolveWheel,
                    Seat = owner.Seat,
                    SourceEntityId = qa.SourceEntityId,
                    SourceCardId = qa.SourceCardId,
                    TargetEntityId = primary.Id,
                    RolledOptionIndex = rolled,
                    IsRerolled = false,
                    OptionLabels = optLabels,
                    OptionEntityIds = new List<int> { primary.Id },
                };
                events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.EvolveWheel, Array.Empty<string>(), state.PendingChoice.OptionEntityIds));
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

            case ActionOp.AddToHand:
            {
                var addDef = act.CardId != null
                    ? _engine.GetCardDef(act.CardId)
                    : (!string.IsNullOrEmpty(act.CardName) ? _engine.Db.FindByName(act.CardName) : null);
                if (addDef == null) break;
                var def = addDef;
                for (int i = 0; i < (act.Count ?? 1) && owner.Hand.Count < state.Config.MaxHandSize; i++)
                {
                    var copy = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    if (act.Cost is { } fixedCost) copy.BaseCost = fixedCost;
                    ApplyCostDeltaEnchantment(state, copy, act.CostDelta, qa.SourceCardId);
                    owner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, copy.Id, def.Id));
                    OnCardAddedToHand(state, owner.Seat, copy.Id, events);
                }
                break;
            }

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
                var srcEnt = state.TryGetEntity(qa.SourceEntityId);
                var copy = srcEnt != null
                    ? _engine.CloneCardEntityAsCopy(state, srcEnt, owner.Seat, Zone.Hand)
                    : _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                copy.IsEchoCopy = true;
                owner.Hand.Add(copy.Id);
                events.Add(new EchoCreatedEvt(owner.Seat, copy.Id, def.Id));
                OnCardAddedToHand(state, owner.Seat, copy.Id, events);
                break;
            }

            case ActionOp.ReturnToHand:
            {
                if (act.Target == null) break;
                var targets = ResolveEntities(state, act.Target, qa.OwnerSeat, qa.SourceEntityId, qa.ChosenTargetId);
                for (int i = 0; i < targets.Count; i++)
                    ReturnEntityToHand(state, targets[i], events, act.KeepEnchantments);
                break;
            }

            case ActionOp.CheckEnemyMinionPlayedTraps:
                ExecuteCheckEnemyMinionPlayedTraps(state, qa, events);
                break;

            case ActionOp.GainMana:
            {
                int amt = act.Amount != null ? EvaluateValue(state, act.Amount, qa, false) : 1;
                if (amt <= 0) break;
                int before = owner.Mana;
                owner.Mana = Math.Min(owner.MaxMana, owner.Mana + amt);
                if (owner.Mana != before)
                    events.Add(new ManaUpdatedEvt(owner.Seat, owner.Mana, owner.MaxMana, owner.OverloadLocked, owner.OverloadNext));
                break;
            }

            case ActionOp.ScheduleEndTurnDraw:
            {
                int n = act.Count ?? 1;
                if (n > 0) owner.PendingEndTurnDraws += n;
                break;
            }

            case ActionOp.ShuffleIntoDeck:
            {
                var names = new List<string>();
                if (act.CardNames != null) names.AddRange(act.CardNames);
                if (!string.IsNullOrEmpty(act.CardName)) names.Add(act.CardName!);
                if (!string.IsNullOrEmpty(act.CardId)) names.Add(act.CardId!);
                if (names.Count == 0) break;

                int copies = (act.Count ?? 1) + GetShuffleBonus(state, qa.OwnerSeat);
                // 多种候选时按「不重复」随机取（如机动翼剑士：4 种里随机 2 种）
                if (names.Count > 1 && act.Pick == Pick.Random)
                {
                    state.Rng.Shuffle(names);
                    int baseCopies = Math.Min(act.Count ?? 1, names.Count);
                    int extra = copies - baseCopies;
                    copies = baseCopies + extra;
                    for (int i = 0; i < copies; i++)
                    {
                        string nameI = names[i < names.Count ? i : state.Rng.NextInt(names.Count)];
                        var d = !string.IsNullOrEmpty(nameI) && _engine.Db.TryGet(nameI, out var byId) ? byId : _engine.Db.FindByName(nameI);
                        if (d == null) continue;
                        var copy = _engine.CreateCardEntity(state, d, owner.Seat, Zone.Deck);
                        owner.Deck.Add(copy.Id);
                    }
                }
                else
                {
                    string name = names[0];
                    var d = _engine.Db.TryGet(name, out var byId) ? byId : _engine.Db.FindByName(name);
                    if (d == null) break;
                    for (int i = 0; i < copies; i++)
                    {
                        var copy = _engine.CreateCardEntity(state, d, owner.Seat, Zone.Deck);
                        owner.Deck.Add(copy.Id);
                    }
                }
                state.Rng.Shuffle(owner.Deck);
                break;
            }

            case ActionOp.Script:
                ExecuteNamedScript(state, qa, act.Name ?? "", events);
                break;
        }
    }

    private void SetCurrentStats(GameState state, Entity t, int newAtk, int newHp, string sourceCardId)
    {
        int rawAtk = t.BaseAtk;
        int rawHp = t.BaseHp;
        for (int ei = 0; ei < t.Enchantments.Count; ei++)
        {
            if (t.Enchantments[ei].TemporaryThisTurn)
            {
                t.Enchantments[ei].AtkDelta = 0;
                t.Enchantments[ei].HpDelta = 0;
            }
            rawAtk += t.Enchantments[ei].AtkDelta;
            rawHp += t.Enchantments[ei].HpDelta;
        }
        int equipAtk = _engine.GetEquipmentAttackBonus(state, t);
        int equipHp = _engine.GetEquipmentHealthBonus(state, t);
        t.Damage = 0;
        t.Enchantments.Add(new Enchantment
        {
            Id = state.NextEnchantmentId++,
            SourceCardId = sourceCardId,
            AtkDelta = newAtk - rawAtk - equipAtk,
            HpDelta = newHp - rawHp - equipHp,
        });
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
                    _engine.ApplyZoneTransitionRule(state, ent, Zone.Deck, Zone.Graveyard);
                    owner.Graveyard.Add(ent.Id);
                    events.Add(new CardBurnedEvt(owner.Seat, ent.Id, ent.CardId));
                    drawnId = null;
                }
                else
                {
                    _engine.ApplyZoneTransitionRule(state, ent, Zone.Deck, Zone.Hand);
                    owner.Hand.Add(ent.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, ent.Id, ent.CardId));
                    OnCardAddedToHand(state, owner.Seat, ent.Id, events);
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
        _engine.ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.Graveyard);
        owner.Graveyard.Add(ent.Id);
        events.Add(new CardDiscardedEvt(owner.Seat, ent.Id, ent.CardId));

        var def = _engine.GetCardDef(ent.CardId);
        EnqueueEffectsForTrigger(state, _engine.GetEffects(state, ent), Trigger.OnDiscard, owner.Seat, ent.Id, def.Id, insertFront: true);
        TriggerFriendlyDiscard(state, owner, ent.Id, events);
    }

    /// <summary>己方弃置一张手牌后，扫描己方战场上的被动（如「玛克扎尔的小鬼」：每弃一张牌抽一张）。</summary>
    public void TriggerFriendlyDiscard(GameState state, PlayerState owner, int discardedEntityId, List<GameEvent> events)
    {
        for (int slot = 0; slot < owner.MinionSlots.Length; slot++)
        {
            int mid = owner.MinionSlots[slot];
            if (mid == 0) continue;
            var minion = state.GetEntity(mid);
            if (minion.IsDestroyed || minion.IsDormant) continue;
            var effects = _engine.GetEffects(state, minion);
            bool any = false;
            for (int i = 0; i < effects.Count; i++)
                if (effects[i].Trigger.Contains(Trigger.OnFriendlyDiscard)) { any = true; break; }
            if (!any) continue;
            EnqueueEffectsForTrigger(state, effects, Trigger.OnFriendlyDiscard, owner.Seat, minion.Id, minion.CardId,
                chosenTargetId: discardedEntityId, events: events);
        }
    }

    /// <summary>己方场上是否有「治疗改为伤害」的被动（堕天使护士 蕾菲库儿）。</summary>
    public bool HealsBecomeDamage(GameState state, int seat)
    {
        var p = state.Players[seat];
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || m.IsDormant) continue;
            if (_engine.GetCardDef(m.CardId).HealsBecomeDamage) return true;
        }
        return false;
    }

    /// <summary>「强能雷象」：己方将牌洗入牌库时数量 +1（场上多个则叠加）。</summary>
    public int GetShuffleBonus(GameState state, int seat)
    {
        var p = state.Players[seat];
        int bonus = 0;
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || m.IsDormant) continue;
            if (_engine.GetCardDef(m.CardId).ShuffleBonus) bonus++;
        }
        return bonus;
    }

    private static string GetEntityDiscoverySignature(Entity e)
    {
        var sb = new System.Text.StringBuilder(64);
        sb.Append(e.CardId).Append('|')
          .Append(e.BaseCost).Append('|')
          .Append(e.BaseAtk).Append('|')
          .Append(e.BaseHp).Append('|')
          .Append((int)e.Keywords).Append('|')
          .Append((int)e.InheritedKeywords).Append('|')
          .Append(e.BaseMultiStrike).Append('|')
          .Append(e.InheritedMultiStrike);
        for (int i = 0; i < e.InheritedCardIds.Count; i++)
            sb.Append('|').Append(e.InheritedCardIds[i]);
        for (int i = 0; i < e.Enchantments.Count; i++)
        {
            var enc = e.Enchantments[i];
            sb.Append("|E:")
              .Append(enc.AtkDelta).Append(',')
              .Append(enc.HpDelta).Append(',')
              .Append(enc.CostDelta).Append(',')
              .Append((int)enc.GrantedKeywords).Append(',')
              .Append(enc.MultiStrike);
        }
        return sb.ToString();
    }

    private void ExecuteDiscoverAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        if (act.From == null || act.Then == null) return;

        if (act.From.Pool == Pool.AllCards)
        {
            var cardIds = new List<string>();
            for (int i = 0; i < _engine.Db.All.Count; i++)
            {
                var def = _engine.Db.All[i];
                if (def.Id == RulesConfig.CoinCardId || !def.Collectible || def.IsFusion || def.Rarity == Rarity.Mythic) continue;
                if (act.From.Type is { } reqType && def.Type != reqType) continue;
                if (act.From.Tribe is { } reqTribe && !def.HasTribe(reqTribe)) continue;
                if (act.From.CardName is { } cn && def.Name != cn) continue;
                if (act.From.ExcludeCardName is { } ecn && def.Name == ecn) continue;
                if (act.From.NameContains is { } sub && !def.Name.Contains(sub, StringComparison.Ordinal)) continue;
                if (act.From.TextContains is { } needle && !TextMatches(def.Text, needle)) continue;
                if (act.From.CostGte is { } gte && def.Cost < gte) continue;
                if (act.From.CostLte is { } lte && def.Cost > lte) continue;
                cardIds.Add(def.Id);
            }
            if (cardIds.Count == 0) return;
            state.Rng.Shuffle(cardIds);
            if (cardIds.Count > 3) cardIds.RemoveRange(3, cardIds.Count - 3);
            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.Discover,
                Seat = owner.Seat,
                SourceEntityId = qa.SourceEntityId,
                SourceCardId = qa.SourceCardId,
                DiscoverAction = act.Then.Value,
                DiscoverDefinition = act,
                GiveKeywords = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None,
                PreferredSlot = qa.PreferredSlot,
                OptionCardIds = cardIds,
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, cardIds, Array.Empty<int>()));
            return;
        }

        if (act.From.Pool == Pool.MythicCards)
        {
            var mythicIds = new List<string>();
            for (int i = 0; i < _engine.Db.All.Count; i++)
            {
                var d = _engine.Db.All[i];
                if (d.Rarity == Rarity.Mythic && d.Id != RulesConfig.CoinCardId) mythicIds.Add(d.Id);
            }
            if (mythicIds.Count == 0) return;
            state.Rng.Shuffle(mythicIds);
            if (mythicIds.Count > 3) mythicIds.RemoveRange(3, mythicIds.Count - 3);
            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.Discover,
                Seat = owner.Seat,
                SourceEntityId = qa.SourceEntityId,
                SourceCardId = qa.SourceCardId,
                DiscoverAction = act.Then.Value,
                DiscoverDefinition = act,
                OptionCardIds = mythicIds,
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, mythicIds, Array.Empty<int>()));
            return;
        }

        if (act.From.Pool == Pool.SpellsCastThisGame)
        {
            var uniqueCardIds = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < owner.SpellsCastHistory.Count; i++)
                if (seen.Add(owner.SpellsCastHistory[i])) uniqueCardIds.Add(owner.SpellsCastHistory[i]);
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
                DiscoverDefinition = act,
                GiveKeywords = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None,
                PreferredSlot = qa.PreferredSlot,
                OptionCardIds = uniqueCardIds,
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, uniqueCardIds, Array.Empty<int>()));
            return;
        }

        var candidateEntities = new List<Entity>();
        if (act.From.Pool == Pool.DeadMinionsThisGame)
        {
            for (int s = 0; s < state.Players.Length; s++)
            {
                var p = state.Players[s];
                for (int gi = 0; gi < p.Graveyard.Count; gi++)
                {
                    var ge = state.GetEntity(p.Graveyard[gi]);
                    if (ge.CardId != RulesConfig.CoinCardId && _engine.GetCardDef(ge.CardId).Type == CardType.Minion)
                        candidateEntities.Add(ge);
                }
            }
        }
        else
        {
            var matches = ResolveEntities(state, act.From, owner.Seat, qa.SourceEntityId);
            var seenSig = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < matches.Count; i++)
            {
                if (seenSig.Add(GetEntityDiscoverySignature(matches[i])))
                    candidateEntities.Add(matches[i]);
            }
        }

        if (candidateEntities.Count == 0) return;
        state.Rng.Shuffle(candidateEntities);
        if (candidateEntities.Count > 3) candidateEntities.RemoveRange(3, candidateEntities.Count - 3);

        var optEntIds = new List<int>(candidateEntities.Count);
        var optCardIds = new List<string>(candidateEntities.Count);
        for (int i = 0; i < candidateEntities.Count; i++)
        {
            optEntIds.Add(candidateEntities[i].Id);
            optCardIds.Add(candidateEntities[i].CardId);
        }

        state.PendingChoice = new PendingChoice
        {
            Kind = ChoiceKind.Discover,
            Seat = owner.Seat,
            SourceEntityId = qa.SourceEntityId,
            SourceCardId = qa.SourceCardId,
            DiscoverAction = act.Then.Value,
            DiscoverDefinition = act,
            GiveKeywords = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None,
            PreferredSlot = qa.PreferredSlot,
            OptionCardIds = optCardIds,
            OptionEntityIds = optEntIds,
        };
        events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, optCardIds, optEntIds));
    }

    private static readonly string[] HolyGrailLabels =
    {
        "抽一张", "抽两张", "抽三张", "对手抽一张", "对手抽两张", "对手抽三张",
    };

    private void ResolveSpinWheel(GameState state, PendingChoice pc, int optionIndex, List<GameEvent> events)
    {
        var owner = state.Players[pc.Seat];
        if (optionIndex == 1 && _engine.CanUseStrongLuck(state, pc.Seat))
        {
            ConsumeStrongLuck(owner);
            events.Add(new StrongLuckUsedEvt(owner.Seat, "SpinWheel"));
            int rerolled = state.Rng.NextInt(HolyGrailLabels.Length);
            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.SpinWheel,
                Seat = pc.Seat,
                SourceEntityId = pc.SourceEntityId,
                SourceCardId = pc.SourceCardId,
                RolledOptionIndex = rerolled,
                IsRerolled = true,
                JoustScriptName = pc.JoustScriptName,
                OptionLabels = new List<string> { $"确认：{HolyGrailLabels[rerolled]}" },
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.SpinWheel, Array.Empty<string>(), Array.Empty<int>()));
            return;
        }

        int result = pc.RolledOptionIndex >= 0 ? pc.RolledOptionIndex : Math.Clamp(optionIndex, 0, HolyGrailLabels.Length - 1);
        result = Math.Clamp(result, 0, HolyGrailLabels.Length - 1);
        events.Add(new WheelSpunEvt(owner.Seat, result, HolyGrailLabels[result], "圣杯A"));

        if (result <= 2)
        {
            int count = result + 1;
            for (int i = 0; i < count; i++) _engine.DrawOneCard(state, owner, events);
        }
        else
        {
            int count = result - 2;
            for (int s = 0; s < state.Players.Length; s++)
            {
                var p = state.Players[s];
                if (!p.IsAlive || p.Team == owner.Team) continue;
                for (int i = 0; i < count; i++) _engine.DrawOneCard(state, p, events);
            }
        }
    }

    public void ResolveChoice(GameState state, int optionIndex, List<GameEvent> events)
    {
        var pc = state.PendingChoice!;
        state.PendingChoice = null;
        var owner = state.Players[pc.Seat];
        if (!owner.IsAlive) return;

        if (pc.Kind == ChoiceKind.SpinWheel)
        {
            ResolveSpinWheel(state, pc, optionIndex, events);
            return;
        }

        if (pc.Kind == ChoiceKind.DiscardFromHand)
        {
            int entityId = pc.OptionEntityIds[optionIndex];
            DiscardSpecificCard(state, owner, entityId, events);
            return;
        }

        if (pc.Kind == ChoiceKind.EvolveWheel)
        {
            if (optionIndex == 1 && _engine.CanUseStrongLuck(state, owner.Seat))
            {
                ConsumeStrongLuck(owner);
                events.Add(new StrongLuckUsedEvt(owner.Seat, "EvolveWheel"));
                int rerolled = state.Rng.NextInt(EvolveWheel.OptionCount);
                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.EvolveWheel,
                    Seat = owner.Seat,
                    SourceEntityId = pc.SourceEntityId,
                    SourceCardId = pc.SourceCardId,
                    TargetEntityId = pc.TargetEntityId,
                    RolledOptionIndex = rerolled,
                    IsRerolled = true,
                    OptionLabels = new List<string> { $"确认获得：{EvolveWheel.Labels[rerolled]}" },
                    OptionEntityIds = new List<int>(pc.OptionEntityIds),
                };
                events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.EvolveWheel, Array.Empty<string>(), state.PendingChoice.OptionEntityIds));
                return;
            }

            var target = state.TryGetEntity(pc.TargetEntityId);
            if (target != null && IsValidEvolveTarget(state, target))
            {
                int slice = pc.RolledOptionIndex >= 0 ? pc.RolledOptionIndex : Math.Clamp(optionIndex, 0, EvolveWheel.OptionCount - 1);
                EvolveWheel.ApplyOption(state, target, slice, pc.SourceCardId, events);
                if (target.OwnerSeat >= 0 && target.OwnerSeat < state.Players.Length)
                {
                    var evoOwner = state.Players[target.OwnerSeat];
                    evoOwner.EvolutionsThisTurn++;
                    evoOwner.EvolutionsThisGame++;
                    NotifyMinionEvolved(state, target, events);
                }
            }
            return;
        }

        if (pc.Kind == ChoiceKind.JoustReroll)
        {
            if (optionIndex == 1 && _engine.CanUseStrongLuck(state, owner.Seat))
            {
                ConsumeStrongLuck(owner);
                events.Add(new StrongLuckUsedEvt(owner.Seat, "Joust"));
                if (TryRollJoustOnce(state, owner, pc.JoustScriptName, events, out int myCost2, out int oppCost2, out bool won2, out _, out _))
                    ApplyJoustOutcome(state, owner, pc.SourceEntityId, pc.SourceCardId, pc.PreferredSlot, pc.JoustScriptName, myCost2, oppCost2, won2, events);
                return;
            }

            ApplyJoustOutcome(state, owner, pc.SourceEntityId, pc.SourceCardId, pc.PreferredSlot, pc.JoustScriptName, pc.JoustMyCost, pc.JoustEnemyCost, pc.JoustWon, events);
            return;
        }

        string chosenCardId = pc.OptionCardIds[optionIndex];
        var def = _engine.GetCardDef(chosenCardId);
        Entity? srcEntity = pc.OptionEntityIds.Count > optionIndex && pc.OptionEntityIds[optionIndex] > 0
            ? state.TryGetEntity(pc.OptionEntityIds[optionIndex])
            : null;

        switch (pc.DiscoverAction)
        {
            case DiscoverThen.AddCopyToHand:
            {
                int buffAtk = pc.DiscoverDefinition?.Atk ?? 0;
                int buffHp = pc.DiscoverDefinition?.Hp ?? 0;
                int costDelta = pc.DiscoverDefinition?.CostDelta ?? 0;
                for (int i = 0; i < (pc.DiscoverDefinition?.Count ?? 1) && owner.Hand.Count < state.Config.MaxHandSize; i++)
                {
                    var copy = srcEntity != null
                        ? _engine.CloneCardEntityAsCopy(state, srcEntity, owner.Seat, Zone.Hand)
                        : _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    if (pc.DiscoverDefinition?.Cost is { } fixedCost) copy.BaseCost = fixedCost;
                    if (costDelta != 0)
                    {
                        copy.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = pc.SourceCardId,
                            CostDelta = costDelta,
                        });
                    }
                    if (buffAtk != 0 || buffHp != 0)
                    {
                        copy.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = pc.SourceCardId,
                            AtkDelta = buffAtk,
                            HpDelta = buffHp,
                        });
                        events.Add(new BuffedEvt(copy.Id, buffAtk, buffHp));
                    }
                    GrantExtraKeywordsEnchantment(state, copy, pc.GiveKeywords, pc.SourceCardId);
                    owner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, copy.Id, def.Id));
                    OnCardAddedToHand(state, owner.Seat, copy.Id, events);
                }
                break;
            }

            case DiscoverThen.AddToHand:
            {
                int buffAtk = pc.DiscoverDefinition?.Atk ?? 0;
                int buffHp = pc.DiscoverDefinition?.Hp ?? 0;
                if (srcEntity != null)
                {
                    var srcOwner = state.Players[srcEntity.OwnerSeat];
                    var prevZone = srcEntity.Zone;
                    if (prevZone == Zone.Deck) srcOwner.Deck.Remove(srcEntity.Id);
                    else if (prevZone == Zone.Graveyard) srcOwner.Graveyard.Remove(srcEntity.Id);
                    else if (prevZone == Zone.Board && srcEntity.SlotIndex >= 0 && srcOwner.MinionSlots[srcEntity.SlotIndex] == srcEntity.Id)
                    {
                        srcOwner.MinionSlots[srcEntity.SlotIndex] = 0;
                        srcEntity.SlotIndex = -1;
                        _engine.DestroyAttachmentsOnLeave(state, srcEntity, events);
                    }

                    if (owner.Hand.Count >= state.Config.MaxHandSize)
                    {
                        _engine.ApplyZoneTransitionRule(state, srcEntity, prevZone, Zone.Graveyard, pc.DiscoverDefinition?.KeepEnchantments ?? false);
                        srcEntity.OwnerSeat = owner.Seat;
                        owner.Graveyard.Add(srcEntity.Id);
                        events.Add(new CardBurnedEvt(owner.Seat, srcEntity.Id, srcEntity.CardId));
                    }
                    else
                    {
                        _engine.ApplyZoneTransitionRule(state, srcEntity, prevZone, Zone.Hand, pc.DiscoverDefinition?.KeepEnchantments ?? false);
                        srcEntity.OwnerSeat = owner.Seat;
                        if (pc.DiscoverDefinition?.Cost is { } fixedCost) srcEntity.BaseCost = fixedCost;
                        ApplyCostDeltaEnchantment(state, srcEntity, pc.DiscoverDefinition?.CostDelta, pc.SourceCardId);
                        if (buffAtk != 0 || buffHp != 0)
                        {
                            srcEntity.Enchantments.Add(new Enchantment
                            {
                                Id = state.NextEnchantmentId++,
                                SourceCardId = pc.SourceCardId,
                                AtkDelta = buffAtk,
                                HpDelta = buffHp,
                            });
                            events.Add(new BuffedEvt(srcEntity.Id, buffAtk, buffHp));
                        }
                        GrantExtraKeywordsEnchantment(state, srcEntity, pc.GiveKeywords, pc.SourceCardId);
                        owner.Hand.Add(srcEntity.Id);
                        events.Add(new CardDrawnEvt(owner.Seat, srcEntity.Id, srcEntity.CardId));
                        OnCardAddedToHand(state, owner.Seat, srcEntity.Id, events);
                    }
                }
                else if (owner.Hand.Count < state.Config.MaxHandSize)
                {
                    var created = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    if (pc.DiscoverDefinition?.Cost is { } fixedCost2) created.BaseCost = fixedCost2;
                    ApplyCostDeltaEnchantment(state, created, pc.DiscoverDefinition?.CostDelta, pc.SourceCardId);
                    if (buffAtk != 0 || buffHp != 0)
                    {
                        created.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = pc.SourceCardId,
                            AtkDelta = buffAtk,
                            HpDelta = buffHp,
                        });
                        events.Add(new BuffedEvt(created.Id, buffAtk, buffHp));
                    }
                    GrantExtraKeywordsEnchantment(state, created, pc.GiveKeywords, pc.SourceCardId);
                    owner.Hand.Add(created.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, created.Id, def.Id));
                    OnCardAddedToHand(state, owner.Seat, created.Id, events);
                }
                if (pc.DiscoverAddsToCollection && def.Collectible)
                {
                    owner.StolenToCollectionCardIds.Add(def.Id);
                    events.Add(new CardAddedToCollectionEvt(owner.Seat, def.Id));
                }
                break;
            }

            case DiscoverThen.Summon:
                int slot = FindSummonSlot(owner, pc.PreferredSlot);
                if (slot >= 0)
                {
                    if (srcEntity != null)
                    {
                        // 从墓地等区域移动实体至战场：按强化流转规则判定（墓地→战场未标明 keepEnchantments 时清除强化）
                        if (srcEntity.Zone == Zone.Graveyard)
                            state.Players[srcEntity.OwnerSeat].Graveyard.Remove(srcEntity.Id);
                        else if (srcEntity.Zone == Zone.Deck)
                            state.Players[srcEntity.OwnerSeat].Deck.Remove(srcEntity.Id);
                        else if (srcEntity.Zone == Zone.Hand)
                            state.Players[srcEntity.OwnerSeat].Hand.Remove(srcEntity.Id);

                        _engine.ApplyZoneTransitionRule(state, srcEntity, srcEntity.Zone, Zone.Board, pc.DiscoverDefinition?.KeepEnchantments ?? false);
                        GrantExtraKeywordsEnchantment(state, srcEntity, pc.GiveKeywords, pc.SourceCardId);
                        PlaceMinionIntoSlot(state, owner, srcEntity, slot, events);
                        OnMinionSummoned(state, srcEntity, events);
                    }
                    else
                    {
                        var summoned = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Board);
                        GrantExtraKeywordsEnchantment(state, summoned, pc.GiveKeywords, pc.SourceCardId);
                        PlaceMinionIntoSlot(state, owner, summoned, slot, events);
                        OnMinionSummoned(state, summoned, events);
                    }
                }
                break;

            case DiscoverThen.SummonCopy:
            {
                int copySlot = FindSummonSlot(owner, pc.PreferredSlot);
                if (copySlot < 0) break;
                var copy = srcEntity != null
                    ? _engine.CloneCardEntityAsCopy(state, srcEntity, owner.Seat, Zone.Board)
                    : _engine.CreateCardEntity(state, def, owner.Seat, Zone.Board);
                if (pc.DiscoverDefinition?.Atk is { } fixedAtk)
                {
                    copy.BaseAtk = fixedAtk;
                    for (int i = 0; i < copy.Enchantments.Count; i++) copy.Enchantments[i].AtkDelta = 0;
                }
                if (pc.DiscoverDefinition?.Hp is { } fixedHp)
                {
                    copy.BaseHp = fixedHp;
                    for (int i = 0; i < copy.Enchantments.Count; i++) copy.Enchantments[i].HpDelta = 0;
                }
                GrantExtraKeywordsEnchantment(state, copy, pc.GiveKeywords, pc.SourceCardId);
                PlaceMinionIntoSlot(state, owner, copy, copySlot, events);
                OnMinionSummoned(state, copy, events);
                break;
            }

            case DiscoverThen.Discard:
            {
                // 「发现你的手牌，那张手牌弃掉」：弃置选中的那张手牌实体
                if (srcEntity == null || srcEntity.Zone != Zone.Hand) break;
                DiscardSpecificCard(state, owner, srcEntity.Id, events);
                break;
            }

            case DiscoverThen.PutInHandGraveyardDeck:
            {
                // 双子座：选中的神话牌分别置入手牌、墓地、牌库各一张
                if (owner.Hand.Count < state.Config.MaxHandSize)
                {
                    var inHand = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    owner.Hand.Add(inHand.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, inHand.Id, def.Id));
                    OnCardAddedToHand(state, owner.Seat, inHand.Id, events);
                }
                var inGrave = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Graveyard);
                owner.Graveyard.Add(inGrave.Id);
                var inDeck = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Deck);
                owner.Deck.Add(inDeck.Id);
                state.Rng.Shuffle(owner.Deck);
                events.Add(new CardAddedToCollectionEvt(owner.Seat, def.Id));
                break;
            }

            case DiscoverThen.Cast:
            {
                // 发现并施放：不支付费用，直接结算该法术（墓地里被选中的那张直接进场结算）
                if (srcEntity != null && srcEntity.Zone == Zone.Graveyard)
                {
                    var srcOwner = state.Players[srcEntity.OwnerSeat];
                    srcOwner.Graveyard.Remove(srcEntity.Id);
                    _engine.CastSpellForFree(state, srcOwner, def, srcEntity, events);
                }
                else
                {
                    _engine.CastSpellForFree(state, owner, def, null, events);
                }
                break;
            }

            case DiscoverThen.ShuffleCopiesIntoDeck:
                for (int i = 0; i < (pc.DiscoverDefinition?.Count ?? 1); i++)
                {
                    var copy = srcEntity != null
                        ? _engine.CloneCardEntityAsCopy(state, srcEntity, owner.Seat, Zone.Deck)
                        : _engine.CreateCardEntity(state, def, owner.Seat, Zone.Deck);
                    GrantExtraKeywordsEnchantment(state, copy, pc.GiveKeywords, pc.SourceCardId);
                    owner.Deck.Add(copy.Id);
                }
                state.Rng.Shuffle(owner.Deck);
                break;

            case DiscoverThen.SetTrap:
            {
                // 神器「陷阱大师」：发现一个陷阱并直接设置到空魔法槽（无空槽则置入手牌）
                var trapEnt = _engine.CreateCardEntity(state, def, owner.Seat, Zone.SpellZone);
                if (PlaceTrapIntoSlot(state, owner, trapEnt, events))
                {
                    trapEnt.PlacedTurnNumber = -1; // 决斗开始时设置，第一个回合即可发动
                }
                else
                {
                    if (owner.Hand.Count >= state.Config.MaxHandSize)
                    {
                        trapEnt.Zone = Zone.Graveyard;
                        owner.Graveyard.Add(trapEnt.Id);
                        events.Add(new CardBurnedEvt(owner.Seat, trapEnt.Id, def.Id));
                    }
                    else
                    {
                        trapEnt.Zone = Zone.Hand;
                        owner.Hand.Add(trapEnt.Id);
                        events.Add(new CardDrawnEvt(owner.Seat, trapEnt.Id, def.Id));
                        OnCardAddedToHand(state, owner.Seat, trapEnt.Id, events);
                    }
                }
                break;
            }

            case DiscoverThen.ShuffleIntoDeck:
            {
                // 把选中的那张实体牌本身洗回牌库（墓地的牌回到牌库，而非生成复制）
                if (srcEntity == null) break;
                var srcOwner = state.Players[srcEntity.OwnerSeat];
                var prevZone = srcEntity.Zone;
                if (prevZone == Zone.Graveyard) srcOwner.Graveyard.Remove(srcEntity.Id);
                else if (prevZone == Zone.Hand) srcOwner.Hand.Remove(srcEntity.Id);
                else if (prevZone == Zone.Deck) srcOwner.Deck.Remove(srcEntity.Id);
                else if (prevZone == Zone.Board && srcEntity.SlotIndex >= 0 && srcOwner.MinionSlots[srcEntity.SlotIndex] == srcEntity.Id)
                {
                    srcOwner.MinionSlots[srcEntity.SlotIndex] = 0;
                    srcEntity.SlotIndex = -1;
                    _engine.DestroyAttachmentsOnLeave(state, srcEntity, events);
                }

                _engine.ApplyZoneTransitionRule(state, srcEntity, prevZone, Zone.Deck, pc.DiscoverDefinition?.KeepEnchantments ?? false);
                srcEntity.OwnerSeat = owner.Seat;
                owner.Deck.Add(srcEntity.Id);
                state.Rng.Shuffle(owner.Deck);
                break;
            }
        }

        // 发现结算后的后续动作（如「洗入牌库，然后抽一张牌」）
        if (pc.DiscoverDefinition?.ThenActions is { Count: > 0 } thenActions)
        {
            var followUps = new List<QueuedAction>(thenActions.Count);
            for (int ti = 0; ti < thenActions.Count; ti++)
            {
                followUps.Add(new QueuedAction
                {
                    Action = thenActions[ti],
                    OwnerSeat = owner.Seat,
                    SourceEntityId = pc.SourceEntityId,
                    SourceCardId = pc.SourceCardId,
                    ChosenTargetId = srcEntity?.Id ?? 0,
                    PreferredSlot = pc.PreferredSlot,
                });
            }
            state.ActionQueue.AddRange(followUps);
        }
    }

    /// <summary>把一张陷阱/护符实体放入第一个空魔法槽；无空槽返回 false。</summary>
    public bool PlaceTrapIntoSlot(GameState state, PlayerState owner, Entity ent, List<GameEvent> events)
    {
        int slot = -1;
        for (int i = 0; i < owner.SpellSlots.Length; i++)
        {
            if (owner.SpellSlots[i] == 0) { slot = i; break; }
        }
        if (slot < 0) return false;

        owner.SpellSlots[slot] = ent.Id;
        ent.Zone = Zone.SpellZone;
        ent.SlotIndex = slot;
        ent.PlayOrder = state.NextPlayOrder++;
        var kind = _engine.GetCardDef(ent.CardId).SpellKind ?? SpellKind.Trap;
        events.Add(new SpellPlacedEvt(owner.Seat, ent.Id, ent.CardId, kind, slot));
        return true;
    }

    private static void GrantExtraKeywordsEnchantment(GameState state, Entity ent, KeywordFlags flags, string sourceCardId)
    {
        if (flags == KeywordFlags.None) return;
        ent.Enchantments.Add(new Enchantment
        {
            Id = state.NextEnchantmentId++,
            SourceCardId = sourceCardId,
            GrantedKeywords = flags,
        });
    }

    /// <summary>附加费用修正附魔（如鹰身先知：发现的「鹰身」牌法力消耗 -3）。</summary>
    private static void ApplyCostDeltaEnchantment(GameState state, Entity ent, int? costDelta, string sourceCardId)
    {
        if (costDelta is not { } delta || delta == 0) return;
        ent.Enchantments.Add(new Enchantment
        {
            Id = state.NextEnchantmentId++,
            SourceCardId = sourceCardId,
            CostDelta = delta,
        });
    }

    private void ExecuteSummonAction(GameState state, PlayerState owner, QueuedAction qa, ActionDef act, List<GameEvent> events)
    {
        int count = act.Count ?? 1;
        var extraKw = act.GiveKeywords != null ? act.GiveKeywords.ToFlags() : KeywordFlags.None;

        if (act.CardId != null || !string.IsNullOrEmpty(act.CardName))
        {
            var def = act.CardId != null ? _engine.GetCardDef(act.CardId) : _engine.Db.FindByName(act.CardName!);
            if (def == null) return;
            for (int i = 0; i < count; i++)
            {
                int slot = FindSummonSlot(owner, i == 0 ? qa.PreferredSlot : -1);
                if (slot < 0) break;
                var ent = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Board);
                ent.Keywords |= extraKw;
                PlaceMinionIntoSlot(state, owner, ent, slot, events);
                if (act.DormantTurns is { } dormantTurns && dormantTurns > 0)
                {
                    ent.DormantTurns = dormantTurns;
                    events.Add(new DormantEvt(owner.Seat, ent.Id, ent.CardId, dormantTurns));
                }
                else
                {
                    OnMinionSummoned(state, ent, events);
                }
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

                var prevZone = chosen.Zone;
                if (prevZone == Zone.Hand) owner.Hand.Remove(chosen.Id);
                else if (prevZone == Zone.Deck) owner.Deck.Remove(chosen.Id);
                else if (prevZone == Zone.Graveyard) state.Players[chosen.OwnerSeat].Graveyard.Remove(chosen.Id);

                _engine.ApplyZoneTransitionRule(state, chosen, prevZone, Zone.Board, act.KeepEnchantments);
                GrantExtraKeywordsEnchantment(state, chosen, extraKw, qa.SourceCardId);
                PlaceMinionIntoSlot(state, owner, chosen, slot, events);
                if (act.DormantTurns is { } dt && dt > 0)
                {
                    chosen.DormantTurns = dt;
                    events.Add(new DormantEvt(owner.Seat, chosen.Id, chosen.CardId, dt));
                }
                else
                {
                    OnMinionSummoned(state, chosen, events);
                }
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
            _engine.ApplyZoneTransitionRule(state, minion, Zone.Board, Zone.Board);
            newOwner.MinionSlots[newSlot] = minion.Id;
            minion.SlotIndex = newSlot;
            minion.SummonedThisTurn = true;
            minion.AttacksThisTurn = 0;
            _engine.TransferAttachmentsOwner(state, minion, newOwner.Seat);
            events.Add(new ControlChangedEvt(minion.Id, newOwner.Seat, newSlot));
        }
        else
        {
            // 待确认 #6：槽位已满时转移控制权后立刻因无槽位被消灭，控制权与亡语归属转移后的玩家
            _engine.DestroyAttachmentsOnLeave(state, minion, events);
            _engine.ApplyZoneTransitionRule(state, minion, Zone.Board, Zone.Graveyard);
            minion.SlotIndex = -1;
            newOwner.Graveyard.Add(minion.Id);
            state.DeadMinionCardIds.Add(minion.CardId);
            events.Add(new ControlChangedEvt(minion.Id, newOwner.Seat, -1));
            events.Add(new DestroyedEvt(minion.Id));
            events.Add(new EntityDiedEvt(minion.Id, minion.CardId, newOwner.Seat, -1));

            if (newOwner.IsAlive)
            {
                var mDef = _engine.GetCardDef(minion.CardId);
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, minion), Trigger.Deathrattle, newOwner.Seat, minion.Id, mDef.Id);
            }
        }
    }

    /// <summary>供引擎在回合结束时结算「延迟返回手牌」。</summary>
    public void ReturnEntityToHandPublic(GameState state, Entity ent, List<GameEvent> events, bool keepEnchantments = false)
        => ReturnEntityToHand(state, ent, events, keepEnchantments);

    private void ReturnEntityToHand(GameState state, Entity ent, List<GameEvent> events, bool keepEnchantments = false)
    {
        var owner = state.Players[ent.OwnerSeat];
        var prevZone = ent.Zone;
        if (prevZone == Zone.Board && ent.SlotIndex >= 0 && owner.MinionSlots[ent.SlotIndex] == ent.Id)
        {
            owner.MinionSlots[ent.SlotIndex] = 0;
            _engine.DestroyAttachmentsOnLeave(state, ent, events);
        }
        else if (prevZone == Zone.SpellZone && ent.SlotIndex >= 0 && owner.SpellSlots[ent.SlotIndex] == ent.Id)
        {
            owner.SpellSlots[ent.SlotIndex] = 0;
        }
        else if (prevZone == Zone.Attached)
        {
            if (ent.AttachmentKind == AttachmentKind.Support)
            {
                var host = state.TryGetEntity(ent.AttachedToId);
                host?.SupportIds.Remove(ent.Id);
            }
            else if (ent.AttachmentKind == AttachmentKind.Equipment)
            {
                var host = state.TryGetEntity(ent.AttachedToId);
                if (host != null && host.EquipmentId == ent.Id) host.EquipmentId = 0;
            }
            ent.AttachedToId = 0;
            ent.AttachmentKind = AttachmentKind.None;
        }
        else if (prevZone == Zone.Graveyard)
            owner.Graveyard.Remove(ent.Id);

        if (owner.Hand.Count >= state.Config.MaxHandSize)
        {
            _engine.ApplyZoneTransitionRule(state, ent, prevZone, Zone.Graveyard, keepEnchantments);
            ent.SlotIndex = -1;
            if (!owner.Graveyard.Contains(ent.Id)) owner.Graveyard.Add(ent.Id);
            return;
        }

        _engine.ApplyZoneTransitionRule(state, ent, prevZone, Zone.Hand, keepEnchantments);
        ent.SlotIndex = -1;
        owner.Hand.Add(ent.Id);
        events.Add(new ReturnedToHandEvt(owner.Seat, ent.Id, ent.CardId));
        OnCardAddedToHand(state, owner.Seat, ent.Id, events);
        if (prevZone == Zone.Board) TriggerHarpieLeftBoardTraps(state, ent, events);
    }

    // ======================== 4 张复杂机制命名脚本 ========================

    /// <summary>效果消灭：自动处理后援替死、装备/后援/法术区离场；返回目标本身是否被消灭。</summary>
    private bool DestroyEntityByEffect(GameState state, Entity target, int ownerSeat, List<GameEvent> events)
    {
        if (target.Zone == Zone.Board)
        {
            if (_engine.HasKeyword(state, target, KeywordFlags.Immune)) return false;
            if (_engine.TrySacrificeSupport(state, target, events)) return false;
            target.IsDestroyed = true;
            target.LastDestroyedBySeat = ownerSeat;
            events.Add(new DestroyedEvt(target.Id));
            return true;
        }
        if (target.Zone == Zone.Attached)
        {
            if (target.AttachmentKind == AttachmentKind.Support)
            {
                _engine.DestroySupport(state, target, events, sacrificed: false);
                return true;
            }
            if (target.AttachmentKind == AttachmentKind.Equipment)
            {
                var host = state.TryGetEntity(target.AttachedToId);
                if (host != null) _engine.DestroyEquipment(state, host, events, "效果消灭");
                return true;
            }
            return false;
        }
        if (target.Zone == Zone.SpellZone)
        {
            var backrowOwner = state.Players[target.OwnerSeat];
            int oldSlot = target.SlotIndex;
            if (oldSlot >= 0 && oldSlot < backrowOwner.SpellSlots.Length && backrowOwner.SpellSlots[oldSlot] == target.Id)
                backrowOwner.SpellSlots[oldSlot] = 0;
            _engine.ApplyZoneTransitionRule(state, target, Zone.SpellZone, Zone.Graveyard);
            target.SlotIndex = -1;
            backrowOwner.Graveyard.Add(target.Id);
            events.Add(new EntityDiedEvt(target.Id, target.CardId, target.OwnerSeat, oldSlot));
            return true;
        }
        return false;
    }

    private void AddCardToHandByName(GameState state, PlayerState owner, string cardName, int? cost, int count, List<GameEvent> events)
    {
        var def = _engine.Db.FindByName(cardName);
        if (def == null) return;
        for (int i = 0; i < count && owner.Hand.Count < state.Config.MaxHandSize; i++)
        {
            var copy = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
            if (cost is { } c) copy.BaseCost = c;
            owner.Hand.Add(copy.Id);
            events.Add(new CardDrawnEvt(owner.Seat, copy.Id, def.Id));
            OnCardAddedToHand(state, owner.Seat, copy.Id, events);
        }
    }

    private void DiscardRandom(GameState state, PlayerState p, int count, List<GameEvent> events)
    {
        for (int i = 0; i < count && p.Hand.Count > 0; i++)
        {
            int id = p.Hand[state.Rng.NextInt(p.Hand.Count)];
            DiscardSpecificCard(state, p, id, events);
        }
    }

    private static void EnqueueDraw(GameState state, int seat, int count)
    {
        state.ActionQueue.Add(new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Draw, Count = count },
            OwnerSeat = seat,
        });
    }

    /// <summary>该牌是否具有「抉择」效果。</summary>
    public static bool HasChooseOne(CardDef def) =>
        def.Effects.Any(e => e.Trigger.Contains(Trigger.ChooseOne) && e.Options is { Count: > 0 });

    /// <summary>手牌中是否有衍生物（collectible=false 的随从，不含幸运币）。</summary>
    public bool HasTokenInHand(GameState state, int seat)
    {
        if (seat < 0 || seat >= state.Players.Length) return false;
        var p = state.Players[seat];
        for (int i = 0; i < p.Hand.Count; i++)
        {
            var ent = state.TryGetEntity(p.Hand[i]);
            if (ent == null) continue;
            var def = _engine.GetCardDef(ent.CardId);
            if (def.Type == CardType.Minion && !def.Collectible) return true;
        }
        return false;
    }

    /// <summary>己方打出造物牌后：触发被动英雄技能、场上随从与后场护符的造物相关效果。</summary>
    public void NotifyArtifactPlayed(GameState state, PlayerState p, Entity artifact, bool isMinion, List<GameEvent> events)
    {
        var passive = _engine.GetPassiveHeroPowerEffects(p);
        if (passive.Count > 0)
        {
            EnqueueEffectsForTrigger(state, passive, Trigger.OnPlayArtifact, p.Seat, artifact.Id, artifact.CardId, events: events);
            if (isMinion)
                EnqueueEffectsForTrigger(state, passive, Trigger.OnPlayArtifactMinion, p.Seat, artifact.Id, artifact.CardId, events: events);
        }

        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.Id == artifact.Id) continue;
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnPlayArtifact, p.Seat, m.Id, m.CardId, events: events);
            if (isMinion)
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnPlayArtifactMinion, p.Seat, m.Id, m.CardId, events: events);
        }

        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int sid = p.SpellSlots[slot];
            if (sid == 0) continue;
            var sp = state.GetEntity(sid);
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnPlayArtifact, p.Seat, sp.Id, sp.CardId, events: events);
            if (isMinion)
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnPlayArtifactMinion, p.Seat, sp.Id, sp.CardId, events: events);
        }
    }

    /// <summary>消耗 1 次「强运」充能；仅当充能耗尽时标记为本回合已使用（用于 UI 灰化）。</summary>
    private static void ConsumeStrongLuck(PlayerState owner)
    {
        owner.StrongLuckCharges = Math.Max(0, owner.StrongLuckCharges - 1);
        owner.PassiveUsedThisTurn = owner.StrongLuckCharges == 0;
    }

    /// <summary>任意随从进化后：触发双方后场地标/护符的「随从进化时」效果。</summary>
    public void NotifyMinionEvolved(GameState state, Entity evolved, List<GameEvent> events)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var sp = state.GetEntity(sid);
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnMinionEvolved, p.Seat, sp.Id, sp.CardId, chosenTargetId: evolved.Id, events: events);
            }
            var passive = _engine.GetPassiveHeroPowerEffects(p);
            if (passive.Count > 0)
                EnqueueEffectsForTrigger(state, passive, Trigger.OnMinionEvolved, p.Seat, p.HeroEntityId, p.HeroId, chosenTargetId: evolved.Id, events: events);
        }
    }

    /// <summary>己方完成一次抉择：触发其战场/后场的「抉择时」效果（如热量推动）。</summary>
    public void NotifyChooseOne(GameState state, int seat, int sourceEntityId, List<GameEvent>? events)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return;
        var passive = _engine.GetPassiveHeroPowerEffects(p);
        if (passive.Count > 0)
            EnqueueEffectsForTrigger(state, passive, Trigger.OnChooseOne, seat, p.HeroEntityId, p.HeroId, chosenTargetId: sourceEntityId, events: events);
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnChooseOne, seat, m.Id, m.CardId, chosenTargetId: sourceEntityId, events: events);
        }
        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int sid = p.SpellSlots[slot];
            if (sid == 0) continue;
            var sp = state.GetEntity(sid);
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnChooseOne, seat, sp.Id, sp.CardId, chosenTargetId: sourceEntityId, events: events);
        }
    }

    /// <summary>任意一方打出元素随从后：触发双方后场地标/护符的「元素登场」效果。</summary>
    public void NotifyElementalSummoned(GameState state, Entity summoned, List<GameEvent> events)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var passive = _engine.GetPassiveHeroPowerEffects(p);
            if (passive.Count > 0)
                EnqueueEffectsForTrigger(state, passive, Trigger.OnAnyElementalMinionPlayed, p.Seat, summoned.Id, summoned.CardId, chosenTargetId: summoned.Id, events: events);
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (m.Id == summoned.Id) continue;
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnAnyElementalMinionPlayed, p.Seat, m.Id, m.CardId, chosenTargetId: summoned.Id, events: events);
            }
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var sp = state.GetEntity(sid);
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnAnyElementalMinionPlayed, p.Seat, sp.Id, sp.CardId, chosenTargetId: summoned.Id, events: events);
            }
        }
    }

    private void ExecuteNamedScript(GameState state, QueuedAction qa, string scriptName, List<GameEvent> events)
    {
        var owner = state.Players[qa.OwnerSeat];
        switch (scriptName)
        {
            case "TimeMagician":
            case "SkullKnight":
            case "DoubleBarrelDragon":
            case "BarrelDragon":
                ExecuteJoustWithOptionalReroll(state, owner, qa, scriptName, events);
                break;

            case "BloodyOrc":
            {
                // 登场：消灭一个友方随从，进化。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.Id == qa.SourceEntityId)
                    break;

                target.IsDestroyed = true;
                target.LastDestroyedBySeat = owner.Seat;
                events.Add(new DestroyedEvt(target.Id));
                if (self != null && self.Zone == Zone.Board && !self.IsDestroyed)
                    EnqueueScriptActions(state, qa, new ActionDef { Op = ActionOp.Evolve, Target = new SelectorDef { Who = Who.Self } });
                break;
            }

            case "CannonSoldier":
            {
                // 登场：消灭一个友方随从，对敌方英雄造成4点伤害。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.Id == qa.SourceEntityId)
                    break;

                target.IsDestroyed = true;
                target.LastDestroyedBySeat = owner.Seat;
                events.Add(new DestroyedEvt(target.Id));
                EnqueueScriptActions(state, qa, new ActionDef
                {
                    Op = ActionOp.Damage,
                    Amount = 4,
                    Target = new SelectorDef { Who = Who.All, Side = Side.Enemy, Kind = TargetKind.Hero },
                });
                break;
            }

            case "TradeIn":
            {
                var target = state.TryGetEntity(qa.ChosenTargetId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.IsDestroyed) break;
                int count = _engine.GetCost(state, target) / 2;
                // 先锁定费用再标记消灭，避免目标的费用光环在后续结算中改变抽牌数。
                EnqueueScriptActions(state, qa, new ActionDef { Op = ActionOp.Destroy, Target = new SelectorDef { Who = Who.Chosen } },
                    new ActionDef { Op = ActionOp.Draw, Count = count });
                break;
            }

            case "Jitako":
                if (owner.Hand.Count > 0)
                    EnqueueScriptActions(state, qa,
                        new ActionDef { Op = ActionOp.Discard, Count = 1, Pick = Pick.Random },
                        new ActionDef
                        {
                            Op = ActionOp.Discover,
                            From = new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Graveyard, Kind = TargetKind.Minion, Tribe = "Warrior" },
                            Then = DiscoverThen.SummonCopy, Atk = 3, Hp = 3,
                        });
                break;

            case "Fissure":
            {
                var minions = ResolveEntities(state, new SelectorDef { Who = Who.All, Side = Side.Any, Kind = TargetKind.Minion }, owner.Seat);
                if (minions.Count == 0) break;
                int maximum = 0;
                for (int i = 0; i < minions.Count; i++) maximum = Math.Max(maximum, _engine.GetHealth(state, minions[i]));
                minions.RemoveAll(e => _engine.GetHealth(state, e) != maximum);
                var target = minions[state.Rng.NextInt(minions.Count)];
                state.ActionQueue.Insert(0, new QueuedAction
                {
                    Action = new ActionDef { Op = ActionOp.Destroy, Target = new SelectorDef { Who = Who.Chosen } },
                    OwnerSeat = qa.OwnerSeat, SourceEntityId = qa.SourceEntityId, SourceCardId = qa.SourceCardId, ChosenTargetId = target.Id,
                });
                break;
            }

            case "LegendarySwordsman":
            {
                var self = state.TryGetEntity(qa.SourceEntityId);
                var defender = state.TryGetEntity(qa.ChosenTargetId);
                if (self is not { Zone: Zone.Board } || self.IsDestroyed || _engine.GetHealth(state, self) <= 0
                    || defender == null || defender.Zone == Zone.HeroZone
                    || (defender.Zone != Zone.Graveyard && !defender.IsDestroyed && _engine.GetHealth(state, defender) > 0)) break;
                EnqueueScriptActions(state, qa, new ActionDef
                {
                    Op = ActionOp.Heal, Amount = _engine.GetMaxHealth(state, self), Target = new SelectorDef { Who = Who.Self },
                });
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

                _engine.DealDamage(state, target, totalDmg, events, state.TryGetEntity(qa.SourceEntityId), qa.OwnerSeat);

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
                            _engine.DealDamage(state, enemyHero, excess, events, state.TryGetEntity(qa.SourceEntityId), qa.OwnerSeat);
                    }
                }
                break;
            }

            case "HarpieDancer":
            {
                var target = state.TryGetEntity(qa.ChosenTargetId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.Id == qa.SourceEntityId)
                    break;
                bool isHarpy = _engine.GetCardDef(target.CardId).Name.Contains("鹰身", StringComparison.Ordinal);
                ReturnEntityToHand(state, target, events);
                if (isHarpy && target.Zone == Zone.Hand)
                {
                    target.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -2,
                    });
                }
                break;
            }

            case "HarpieChanneler":
            {
                var harpies = new List<int>();
                for (int gi = 0; gi < owner.Graveyard.Count; gi++)
                {
                    var ge = state.GetEntity(owner.Graveyard[gi]);
                    var gdef = _engine.GetCardDef(ge.CardId);
                    if (!gdef.IsFusion && gdef.Name.Contains("鹰身", StringComparison.Ordinal))
                        harpies.Add(ge.Id);
                }
                // 随机选取墓地中的「鹰身」牌（最多 3 张）
                if (harpies.Count > 1) state.Rng.Shuffle(harpies);
                if (harpies.Count > 3) harpies.RemoveRange(3, harpies.Count - 3);
                for (int i = 0; i < harpies.Count; i++)
                {
                    var ge = state.GetEntity(harpies[i]);
                    owner.Graveyard.Remove(ge.Id);
                    _engine.ApplyZoneTransitionRule(state, ge, Zone.Graveyard, Zone.Deck);
                    ge.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -3,
                    });
                    owner.Deck.Add(ge.Id);
                }
                if (harpies.Count > 0) state.Rng.Shuffle(owner.Deck);
                _engine.DrawOneCard(state, owner, events);
                break;
            }

            case "HarpieLadySisters":
                AddCardToHandByName(state, owner, "鹰身女郎", 0, 3, events);
                break;

            case "GravekeeperMedium":
            {
                // 守墓的灵术师：任意一方融合召唤时，将该次素材的复制置入手牌（复制按规则继承素材身上的强化）。
                for (int i = 0; i < qa.FusionMaterialEntityIds.Count; i++)
                {
                    if (owner.Hand.Count >= state.Config.MaxHandSize) break;
                    var material = state.TryGetEntity(qa.FusionMaterialEntityIds[i]);
                    if (material == null) continue;
                    var matDef = _engine.GetCardDef(material.CardId);
                    var copy = _engine.CloneCardEntityAsCopy(state, material, owner.Seat, Zone.Hand);
                    owner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, copy.Id, matDef.Id));
                    OnCardAddedToHand(state, owner.Seat, copy.Id, events);
                }
                break;
            }

            case "BusterBlader":
            {
                int dragonCount = 0;
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive) continue;
                    for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                    {
                        int mid = p.MinionSlots[slot];
                        if (mid != 0 && _engine.GetCardDef(state.GetEntity(mid).CardId).HasTribe("Dragon")) dragonCount++;
                    }
                    for (int gi = 0; gi < p.Graveyard.Count; gi++)
                    {
                        var ge = state.GetEntity(p.Graveyard[gi]);
                        var gdef = _engine.GetCardDef(ge.CardId);
                        if (gdef.Type == CardType.Minion && gdef.HasTribe("Dragon")) dragonCount++;
                    }
                }
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self != null && dragonCount > 0)
                {
                    self.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        AtkDelta = dragonCount,
                        HpDelta = dragonCount,
                    });
                    events.Add(new BuffedEvt(self.Id, dragonCount, dragonCount));
                }
                break;
            }

            case "ExodiaWin":
            {
                string[] names = { "被封印者的右臂", "被封印者的左臂", "被封印者的右足", "被封印者的左足" };
                for (int ni = 0; ni < names.Length; ni++)
                {
                    bool found = false;
                    for (int hi = 0; hi < owner.Hand.Count; hi++)
                        if (_engine.GetCardDef(state.GetEntity(owner.Hand[hi]).CardId).Name == names[ni]) { found = true; break; }
                    if (!found) return;
                }
                if (state.Phase == GamePhase.GameOver) break;
                state.Phase = GamePhase.GameOver;
                state.WinningTeam = owner.Team;
                state.WinReason = "被封印的艾克佐迪亚";
                events.Add(new GameOverEvt(owner.Team));
                break;
            }

            case "DarkWorldLeviathan":
            {
                var boardTargets = ResolveEntities(state, new SelectorDef
                {
                    Who = Who.Random, Count = 1, Side = Side.Enemy, Kind = TargetKind.BoardCard, Zone = ZoneFilter.BoardAll,
                }, owner.Seat);
                if (boardTargets.Count > 0) DestroyEntityByEffect(state, boardTargets[0], owner.Seat, events);

                var handCandidates = new List<(PlayerState P, Entity E)>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive || p.Team == owner.Team) continue;
                    for (int hi = 0; hi < p.Hand.Count; hi++)
                    {
                        var he = state.GetEntity(p.Hand[hi]);
                        var hdef = _engine.GetCardDef(he.CardId);
                        if (hdef.Type == CardType.Minion && !hdef.IsFusion) handCandidates.Add((p, he));
                    }
                }
                if (handCandidates.Count > 0)
                {
                    var (fromPlayer, chosen) = handCandidates[state.Rng.NextInt(handCandidates.Count)];
                    int slot = FindSummonSlot(owner);
                    if (slot >= 0)
                    {
                        fromPlayer.Hand.Remove(chosen.Id);
                        _engine.ApplyZoneTransitionRule(state, chosen, Zone.Hand, Zone.Board);
                        chosen.OwnerSeat = owner.Seat;
                        PlaceMinionIntoSlot(state, owner, chosen, slot, events);
                        OnMinionSummoned(state, chosen, events);
                    }
                }
                break;
            }

            case "DarkWorldLightning":
            {
                for (int i = 0; i < 2; i++)
                {
                    var targets = ResolveEntities(state, new SelectorDef
                    {
                        Who = Who.Random, Count = 1, Side = Side.Enemy, Kind = TargetKind.Minion, Zone = ZoneFilter.Board,
                    }, owner.Seat);
                    if (targets.Count == 0) break;
                    if (DestroyEntityByEffect(state, targets[0], owner.Seat, events))
                        DiscardRandom(state, owner, 1, events);
                }
                break;
            }

            case "HandDestruction":
            {
                var counts = new int[state.Players.Length];
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive) continue;
                    counts[s] = p.Hand.Count;
                    DiscardRandom(state, p, counts[s], events);
                }
                for (int s = 0; s < state.Players.Length; s++)
                    if (state.Players[s].IsAlive && counts[s] > 0) EnqueueDraw(state, s, counts[s]);
                break;
            }

            case "MorphingJar":
            {
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive) continue;
                    DiscardRandom(state, p, p.Hand.Count, events);
                }
                for (int s = 0; s < state.Players.Length; s++)
                    if (state.Players[s].IsAlive) EnqueueDraw(state, s, 5);
                break;
            }

            case "InjectionAngelLily":
            {
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self == null || self.Zone != Zone.Board || self.IsDestroyed || _engine.GetHealth(state, self) <= 0
                    || _engine.GetAttack(state, self) <= 0) break;
                var targets = new List<Entity>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive || p.Team == owner.Team) continue;
                    var hero = state.GetEntity(p.HeroEntityId);
                    if (!_engine.HasKeyword(state, hero, KeywordFlags.Immune) && !_engine.HasKeyword(state, hero, KeywordFlags.Stealth))
                        targets.Add(hero);
                    for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                    {
                        int mid = p.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (m.IsDestroyed || _engine.GetHealth(state, m) <= 0) continue;
                        if (_engine.HasKeyword(state, m, KeywordFlags.Immune) || _engine.HasKeyword(state, m, KeywordFlags.Stealth)) continue;
                        targets.Add(m);
                    }
                }
                if (targets.Count == 0) break;
                _engine.ResolveAttack(state, self, targets[state.Rng.NextInt(targets.Count)].Id, events, consumeAttack: false);
                break;
            }

            case "XYZDragonCannon":
            {
                DiscardRandom(state, owner, 1, events);

                var minions = ResolveEntities(state, new SelectorDef
                {
                    Who = Who.Random, Count = 1, Side = Side.Enemy, Kind = TargetKind.Minion, Zone = ZoneFilter.Board,
                }, owner.Seat);
                if (minions.Count > 0) DestroyEntityByEffect(state, minions[0], owner.Seat, events);

                var supports = ResolveEntities(state, new SelectorDef
                {
                    Who = Who.Random, Count = 1, Side = Side.Enemy, Kind = TargetKind.Backrow, Zone = ZoneFilter.Backrow,
                }, owner.Seat);
                if (supports.Count > 0) DestroyEntityByEffect(state, supports[0], owner.Seat, events);

                var enemyHands = new List<PlayerState>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (p.IsAlive && p.Team != owner.Team && p.Hand.Count > 0) enemyHands.Add(p);
                }
                if (enemyHands.Count > 0)
                {
                    var p = enemyHands[state.Rng.NextInt(enemyHands.Count)];
                    DiscardSpecificCard(state, p, p.Hand[state.Rng.NextInt(p.Hand.Count)], events);
                }
                break;
            }

            case "HolyGrailA":
            {
                int rolled = state.Rng.NextInt(HolyGrailLabels.Length);
                var labels = new List<string> { $"确认：{HolyGrailLabels[rolled]}" };
                if (_engine.CanUseStrongLuck(state, owner.Seat)) labels.Add("强运重转");
                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.SpinWheel,
                    Seat = owner.Seat,
                    SourceEntityId = qa.SourceEntityId,
                    SourceCardId = qa.SourceCardId,
                    RolledOptionIndex = rolled,
                    JoustScriptName = "HolyGrailA",
                    OptionLabels = labels,
                };
                events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.SpinWheel, Array.Empty<string>(), Array.Empty<int>()));
                break;
            }

            case "RelicMillenniumScale":
            {
                // 神器「千年天平」：回合开始时，发现一张可作为额外牌库中融合素材的随从，其法力消耗-1
                if (owner.ExtraDeck.Count == 0) break;
                var allRules = new List<FusionMaterialRule>();
                for (int ei = 0; ei < owner.ExtraDeck.Count; ei++)
                {
                    var fDef = _engine.GetCardDef(state.GetEntity(owner.ExtraDeck[ei]).CardId);
                    allRules.AddRange(fDef.GetExpandedFusionSlots());
                }
                if (allRules.Count == 0) break;

                var matchingIds = new List<string>();
                for (int i = 0; i < _engine.Db.All.Count; i++)
                {
                    var c = _engine.Db.All[i];
                    if (!c.Collectible || c.Type != CardType.Minion || c.IsFusion || c.Rarity == Rarity.Mythic) continue;
                    bool ok = false;
                    for (int ri = 0; ri < allRules.Count; ri++)
                    {
                        var r = allRules[ri];
                        if (!string.IsNullOrEmpty(r.CardName) && c.Name != r.CardName) continue;
                        if (!string.IsNullOrEmpty(r.NameContains) && !c.Name.Contains(r.NameContains, StringComparison.Ordinal)) continue;
                        if (r.CostGte is { } gte && c.Cost < gte) continue;
                        if (r.CostLte is { } lte && c.Cost > lte) continue;
                        if (!string.IsNullOrEmpty(r.Tribe) && !c.HasTribe(r.Tribe)) continue;
                        ok = true;
                        break;
                    }
                    if (ok) matchingIds.Add(c.Id);
                }
                if (matchingIds.Count == 0) break;

                events.Add(new RelicTriggeredEvt(owner.Seat, "R-11"));
                state.Rng.Shuffle(matchingIds);
                if (matchingIds.Count > 3) matchingIds.RemoveRange(3, matchingIds.Count - 3);
                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.Discover,
                    Seat = owner.Seat,
                    SourceEntityId = qa.SourceEntityId,
                    SourceCardId = qa.SourceCardId,
                    DiscoverAction = DiscoverThen.AddCopyToHand,
                    DiscoverDefinition = new ActionDef { Op = ActionOp.Discover, CostDelta = -1, Then = DiscoverThen.AddCopyToHand },
                    OptionCardIds = matchingIds,
                };
                events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, matchingIds, Array.Empty<int>()));
                break;
            }

            case "MythicSnatchSteal":
            {
                // 神·强夺：从对手牌库发现一张牌，这张牌加入你的收藏。
                PlayerState? enemy = null;
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var cand = state.Players[s];
                    if (cand.IsAlive && cand.Team != owner.Team && cand.Deck.Count > 0)
                    {
                        enemy = cand;
                        break;
                    }
                }
                if (enemy == null) break;

                var optionEntityIds = new List<int>(enemy.Deck);
                state.Rng.Shuffle(optionEntityIds);
                if (optionEntityIds.Count > 3) optionEntityIds.RemoveRange(3, optionEntityIds.Count - 3);
                var optionCardIds = new List<string>(optionEntityIds.Count);
                for (int oi = 0; oi < optionEntityIds.Count; oi++)
                    optionCardIds.Add(state.GetEntity(optionEntityIds[oi]).CardId);

                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.Discover,
                    Seat = owner.Seat,
                    SourceEntityId = qa.SourceEntityId,
                    SourceCardId = qa.SourceCardId,
                    DiscoverAction = DiscoverThen.AddToHand,
                    DiscoverDefinition = new ActionDef { Op = ActionOp.Discover, Then = DiscoverThen.AddToHand },
                    DiscoverAddsToCollection = true,
                    OptionCardIds = optionCardIds,
                    OptionEntityIds = optionEntityIds,
                };
                events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.Discover, optionCardIds, optionEntityIds));
                break;
            }

            case "KyaruHeroSwap":
            {
                // 猫耳魔法使 凯露：本局决斗中将你的英雄替换为「凯露」（保留当前生命/护甲，换成新英雄技能）
                var kyaruHero = state.TryGetEntity(owner.HeroEntityId);
                if (kyaruHero == null || kyaruHero.Zone != Zone.HeroZone) break;
                if (owner.HeroId == "H-KYARU") break;
                owner.HeroId = "H-KYARU";
                kyaruHero.CardId = "H-KYARU";
                events.Add(new HeroSwappedEvt(owner.Seat, kyaruHero.Id, "H-KYARU"));
                break;
            }

            case "MythicMonsterReborn":
            {
                // 神·死者苏生：从墓地将随从尽可能召唤，并使其获得冲锋。
                var deadMinions = new List<Entity>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    for (int gi = 0; gi < p.Graveyard.Count; gi++)
                    {
                        var ge = state.GetEntity(p.Graveyard[gi]);
                        if (ge.CardId != RulesConfig.CoinCardId && _engine.GetCardDef(ge.CardId).Type == CardType.Minion)
                            deadMinions.Add(ge);
                    }
                }
                if (deadMinions.Count == 0) break;
                state.Rng.Shuffle(deadMinions);

                for (int i = 0; i < deadMinions.Count; i++)
                {
                    int slot = FindSummonSlot(owner);
                    if (slot < 0) break;
                    var minion = deadMinions[i];
                    state.Players[minion.OwnerSeat].Graveyard.Remove(minion.Id);
                    _engine.ApplyZoneTransitionRule(state, minion, Zone.Graveyard, Zone.Board, keepEnchantments: false);
                    GrantExtraKeywordsEnchantment(state, minion, KeywordFlags.Charge, qa.SourceCardId);
                    PlaceMinionIntoSlot(state, owner, minion, slot, events);
                    OnMinionSummoned(state, minion, events);
                }
                break;
            }

            case "MythicGracefulCharity":
            {
                // 神·天使的施舍：随机弃2张牌，然后抽3张牌，这些牌的法力消耗都变为0。
                DiscardRandom(state, owner, 2, events);
                for (int i = 0; i < 3; i++)
                {
                    if (state.Phase == GamePhase.GameOver) break;
                    int? drawnId = _engine.DrawOneCard(state, owner, events);
                    if (drawnId is { } id)
                    {
                        var ent = state.GetEntity(id);
                        ent.BaseCost = 0;
                        ent.Enchantments.RemoveAll(enc => enc.CostDelta > 0);
                    }
                }
                break;
            }

            case "MythicCardOfSanctity":
            {
                // 天降宝牌：抽牌直到手牌上限，这些牌的法力消耗-1。
                int guard = 0;
                while (owner.Hand.Count < state.Config.MaxHandSize && state.Phase != GamePhase.GameOver && ++guard <= state.Config.MaxHandSize + 2)
                {
                    bool deckEmpty = owner.Deck.Count == 0;
                    int? drawnId = _engine.DrawOneCard(state, owner, events);
                    if (drawnId is { } id)
                    {
                        var ent = state.GetEntity(id);
                        ent.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = qa.SourceCardId,
                            CostDelta = -1,
                        });
                    }
                    if (deckEmpty) break;
                }
                break;
            }

            case "MythicKaleidoscope":
            {
                // 万华镜 华丽的分身：选择一名随从，在我方场上尽可能召唤复制。
                var src = state.TryGetEntity(qa.ChosenTargetId);
                if (src == null || src.Zone != Zone.Board || src.IsDestroyed || _engine.GetHealth(state, src) <= 0) break;
                while (true)
                {
                    int slot = FindSummonSlot(owner);
                    if (slot < 0) break;
                    var copy = _engine.CloneCardEntityAsCopy(state, src, owner.Seat, Zone.Board);
                    PlaceMinionIntoSlot(state, owner, copy, slot, events);
                    OnMinionSummoned(state, copy, events);
                }
                break;
            }

            case "HarpieHarpist":
            {
                // 鹰身竖琴师：将一个友方随从返回手牌；若该随从是「鹰身」，再返回本随从所在列对面的牌。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (target == null || target.Zone != Zone.Board || target.OwnerSeat != owner.Seat || target.Id == qa.SourceEntityId) break;
                bool isHarpie = _engine.GetCardDef(target.CardId).Name.Contains("鹰身", StringComparison.Ordinal);
                int column = self?.SlotIndex ?? -1;
                var opposite = new List<int>();
                if (isHarpie && column >= 0)
                {
                    for (int s = 0; s < state.Players.Length; s++)
                    {
                        var p = state.Players[s];
                        if (!p.IsAlive || p.Team == owner.Team) continue;
                        if (column < p.MinionSlots.Length && p.MinionSlots[column] != 0)
                            opposite.Add(p.MinionSlots[column]);
                    }
                }
                ReturnEntityToHand(state, target, events);
                for (int i = 0; i < opposite.Count; i++)
                {
                    var other = state.TryGetEntity(opposite[i]);
                    if (other != null && other.Zone == Zone.Board) ReturnEntityToHand(state, other, events);
                }
                break;
            }

            case "HarpieWingRest":
            {
                // 鹰身女妖的羽翼休息：所有友方「鹰身」随从保留强化返回手牌，然后那些牌 +2/+2。
                var harpies = ResolveEntities(state,
                    new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Board, Kind = TargetKind.Minion, NameContains = "鹰身" },
                    owner.Seat);
                var returned = new List<int>();
                for (int i = 0; i < harpies.Count; i++)
                {
                    int id = harpies[i].Id;
                    ReturnEntityToHand(state, harpies[i], events, keepEnchantments: true);
                    returned.Add(id);
                }
                for (int i = 0; i < returned.Count; i++)
                {
                    var ent = state.TryGetEntity(returned[i]);
                    if (ent == null || ent.Zone != Zone.Hand) continue;
                    ent.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        AtkDelta = 2,
                        HpDelta = 2,
                    });
                    events.Add(new BuffedEvt(ent.Id, 2, 2));
                }
                break;
            }

            case "MightyPterosaur":
            {
                // 强袭翼龙：攻击并消灭一个随从后，恢复自身所有生命。
                var self = state.TryGetEntity(qa.SourceEntityId);
                var victim = state.TryGetEntity(qa.ChosenTargetId);
                if (self == null || self.Zone != Zone.Board || self.IsDestroyed) break;
                if (victim == null || victim.Zone == Zone.HeroZone) break;
                bool killed = victim.Zone == Zone.Graveyard || victim.IsDestroyed || _engine.GetHealth(state, victim) <= 0;
                if (!killed) break;
                EnqueueScriptActions(state, qa, new ActionDef
                {
                    Op = ActionOp.Heal,
                    Amount = _engine.GetMaxHealth(state, self),
                    Target = new SelectorDef { Who = Who.Self },
                });
                break;
            }

            case "PantherWarrior":
            {
                // 漆黑的豹战士：回合结束时随机攻击一个友方随从。
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self == null || self.Zone != Zone.Board || self.IsDestroyed || _engine.GetHealth(state, self) <= 0) break;
                var allies = ResolveEntities(state,
                    new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Board, Kind = TargetKind.Minion },
                    owner.Seat);
                allies.RemoveAll(e => e.Id == self.Id || e.IsDestroyed || _engine.GetHealth(state, e) <= 0);
                if (allies.Count == 0) break;
                var prey = allies[state.Rng.NextInt(allies.Count)];
                _engine.ResolveAttack(state, self, prey.Id, events, consumeAttack: false);
                break;
            }

            case "CopyCat":
            {
                // 模仿幻想师：攻击与生命变为对手随机随从的数值。
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self == null || self.Zone != Zone.Board) break;
                var enemies = ResolveEntities(state,
                    new SelectorDef { Side = Side.Enemy, Zone = ZoneFilter.Board, Kind = TargetKind.Minion },
                    owner.Seat);
                enemies.RemoveAll(e => e.IsDestroyed || _engine.GetHealth(state, e) <= 0);
                if (enemies.Count == 0) break;
                var src = enemies[state.Rng.NextInt(enemies.Count)];
                int atk = _engine.GetAttack(state, src);
                int hp = _engine.GetHealth(state, src);
                SetCurrentStats(state, self, atk, hp, qa.SourceCardId);
                events.Add(new StatsSwappedEvt(self.Id, atk, hp));
                break;
            }

            case "FortressTrap":
            {
                // 机动要塞铁堡垒（陷阱）：消灭己方全部机械，召唤一个合计攻防的铁堡垒衍生物。
                var mechs = ResolveEntities(state,
                    new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Board, Kind = TargetKind.Minion, Tribe = "Mech" },
                    owner.Seat);
                if (mechs.Count == 0) break;
                int totalAtk = 0, totalHp = 0;
                for (int i = 0; i < mechs.Count; i++)
                {
                    totalAtk += _engine.GetAttack(state, mechs[i]);
                    totalHp += _engine.GetHealth(state, mechs[i]);
                }
                for (int i = 0; i < mechs.Count; i++)
                {
                    var m = mechs[i];
                    if (m.IsDestroyed) continue;
                    m.IsDestroyed = true;
                    m.LastDestroyedBySeat = owner.Seat;
                    events.Add(new DestroyedEvt(m.Id));
                }
                // 立即结算死亡腾出槽位（亡语仍会入队稍后结算）
                _engine.ProcessDeathsAndWin(state, events);

                CardDef? tokenDef = null;
                for (int i = 0; i < _engine.Db.All.Count; i++)
                {
                    var d = _engine.Db.All[i];
                    if (d.Name == "机动要塞铁堡垒" && d.Type == CardType.Minion) { tokenDef = d; break; }
                }
                if (tokenDef == null) break;
                int slot = FindSummonSlot(owner, qa.PreferredSlot);
                if (slot < 0) break;
                var token = _engine.CreateCardEntity(state, tokenDef, owner.Seat, Zone.Board);
                token.BaseAtk = totalAtk;
                token.BaseHp = totalHp;
                token.Damage = 0;
                token.Keywords |= KeywordFlags.Rush | KeywordFlags.Taunt;
                PlaceMinionIntoSlot(state, owner, token, slot, events);
                OnMinionSummoned(state, token, events);
                break;
            }

            case "RocketPunch":
            {
                // 火箭喷射拳：对一个随从造成 3 点伤害；若手牌中有衍生物，随机弃一张改为 6 点。
                var target = state.TryGetEntity(qa.ChosenTargetId);
                if (target == null || target.Zone != Zone.Board) break;
                int dmg = 3;
                if (HasTokenInHand(state, owner.Seat))
                {
                    var tokens = new List<int>();
                    for (int i = 0; i < owner.Hand.Count; i++)
                    {
                        var he = state.TryGetEntity(owner.Hand[i]);
                        if (he == null) continue;
                        var hdef = _engine.GetCardDef(he.CardId);
                        if (hdef.Type == CardType.Minion && !hdef.Collectible) tokens.Add(he.Id);
                    }
                    if (tokens.Count > 0)
                    {
                        DiscardSpecificCard(state, owner, tokens[state.Rng.NextInt(tokens.Count)], events);
                        dmg = 6;
                    }
                }
                _engine.DealDamage(state, target, dmg + _engine.GetSpellDamage(state, owner.Seat), events, state.TryGetEntity(qa.SourceEntityId), owner.Seat);
                break;
            }

            case "SaffiraBurst":
            {
                // 被赋生的兽人·纱妃拉：爆裂10 — +4生命，潜行，攻击力变为本局我方造物死亡次数。
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self == null || self.Zone != Zone.Board) break;
                int curAtk = _engine.GetAttack(state, self);
                int newAtk = owner.ArtifactsDied;
                self.Enchantments.Add(new Enchantment
                {
                    Id = state.NextEnchantmentId++,
                    SourceCardId = qa.SourceCardId,
                    AtkDelta = newAtk - curAtk,
                    HpDelta = 4,
                });
                GrantExtraKeywordsEnchantment(state, self, KeywordFlags.Stealth, qa.SourceCardId);
                events.Add(new BuffedEvt(self.Id, newAtk - curAtk, 4));
                break;
            }

            case "DeusExMachina":
            {
                // 机械降神：将英雄技能替换为被动「机械降神」。
                owner.CustomHeroPower = new HeroPowerDef
                {
                    Name = "机械降神",
                    Cost = 0,
                    Passive = true,
                    PassiveId = "MechanicalDeusExMachina",
                    Text = "被动：打出造物牌时，恢复一点法力。回合结束时共鸣：弃所有牌，抽六张牌。",
                    Effects = new List<EffectDef>
                    {
                        new EffectDef
                        {
                            Trigger = new List<Trigger> { Trigger.OnPlayArtifact },
                            Actions = new List<ActionDef>
                            {
                                new ActionDef { Op = ActionOp.GainMana, Amount = 1 },
                            },
                        },
                        new EffectDef
                        {
                            Trigger = new List<Trigger> { Trigger.TurnEndSelf },
                            Condition = new ConditionDef { Resonance = true },
                            Actions = new List<ActionDef>
                            {
                                new ActionDef { Op = ActionOp.Discard, Count = 10, Pick = Pick.Random },
                                new ActionDef { Op = ActionOp.Draw, Count = 6 },
                            },
                        },
                    },
                };
                owner.HeroPowerUsedThisTurn = false;
                events.Add(new HeroPowerReplacedEvt(owner.Seat, "机械降神", true));
                break;
            }

            case "Gemini":
            {
                // 双子座：牌库中没有同名牌时，发现一张神话牌，分别置入手牌/墓地/牌库。
                var seenNames = new HashSet<string>(StringComparer.Ordinal);
                bool hasDuplicate = false;
                for (int i = 0; i < owner.Deck.Count; i++)
                {
                    var de = state.GetEntity(owner.Deck[i]);
                    if (!seenNames.Add(_engine.GetCardDef(de.CardId).Name)) { hasDuplicate = true; break; }
                }
                if (hasDuplicate) break;
                var act = new ActionDef
                {
                    Op = ActionOp.Discover,
                    From = new SelectorDef { Pool = Pool.MythicCards },
                    Then = DiscoverThen.PutInHandGraveyardDeck,
                };
                ExecuteDiscoverAction(state, owner, qa, act, events);
                break;
            }

            case "IceCradleFreeze":
            {
                // 冰翡底 伊尼恩摇篮：使用元素随从时，随机冻结其对手的一个随从；已冻结则消灭。
                var played = state.TryGetEntity(qa.ChosenTargetId);
                if (played == null || played.Zone != Zone.Board) break;
                int playedTeam = state.Players[played.OwnerSeat].Team;
                var candidates = new List<Entity>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var ep = state.Players[s];
                    if (!ep.IsAlive || ep.Team == playedTeam) continue;
                    for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
                    {
                        int mid = ep.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (!m.IsDormant) candidates.Add(m);
                    }
                }
                if (candidates.Count == 0) break;
                var victim = candidates[state.Rng.NextInt(candidates.Count)];
                if (victim.IsFrozen)
                {
                    victim.IsDestroyed = true;
                    events.Add(new DestroyedEvt(victim.Id));
                }
                else
                {
                    _engine.FreezeEntity(state, victim, events);
                }
                break;
            }

            case "AegirBattlecry":
            {
                // 冰翡之爱姬尔：抽一张「冰翡」牌；共鸣则其法力消耗 -1。
                int idx = -1;
                for (int i = 0; i < owner.Deck.Count; i++)
                {
                    var de = state.GetEntity(owner.Deck[i]);
                    if (_engine.GetCardDef(de.CardId).Name.Contains("冰翡", StringComparison.Ordinal)) { idx = i; break; }
                }
                if (idx < 0) break;
                int entId = owner.Deck[idx];
                owner.Deck.RemoveAt(idx);
                var drawn = state.GetEntity(entId);
                if (owner.Hand.Count >= state.Config.MaxHandSize)
                {
                    owner.Graveyard.Add(drawn.Id);
                    drawn.Zone = Zone.Graveyard;
                    events.Add(new CardBurnedEvt(owner.Seat, drawn.Id, drawn.CardId));
                    break;
                }
                owner.Hand.Add(drawn.Id);
                drawn.Zone = Zone.Hand;
                events.Add(new CardDrawnEvt(owner.Seat, drawn.Id, drawn.CardId));
                OnCardAddedToHand(state, owner.Seat, drawn.Id, events);
                if (_engine.IsResonance(state, owner.Seat))
                {
                    drawn.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -1,
                    });
                }
                break;
            }

            case "TremoraDeath":
            {
                // 冰翡之特蕾莫拉：冻结随机敌人；手牌随机元素牌法力消耗 -3。
                var enemies = new List<Entity>();
                int myTeam = owner.Team;
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var ep = state.Players[s];
                    if (!ep.IsAlive || ep.Team == myTeam) continue;
                    for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
                    {
                        int mid = ep.MinionSlots[slot];
                        if (mid != 0) enemies.Add(state.GetEntity(mid));
                    }
                }
                if (enemies.Count > 0)
                    _engine.FreezeEntity(state, enemies[state.Rng.NextInt(enemies.Count)], events);

                var elementals = new List<int>();
                for (int i = 0; i < owner.Hand.Count; i++)
                {
                    var he = state.GetEntity(owner.Hand[i]);
                    if (_engine.GetCardDef(he.CardId).HasTribe("Elemental")) elementals.Add(he.Id);
                }
                if (elementals.Count > 0)
                {
                    var pick = state.GetEntity(elementals[state.Rng.NextInt(elementals.Count)]);
                    pick.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -3,
                    });
                }
                break;
            }

            case "KingfisherDeath":
            {
                // 冰翡艇 翠鸟：这张牌与随机冻结的敌方随从回到手牌。
                var self = state.TryGetEntity(qa.SourceEntityId);
                if (self != null)
                {
                    owner.Graveyard.Remove(self.Id);
                    self.Zone = Zone.Hand;
                    self.SlotIndex = -1;
                    self.AttachedToId = 0;
                    self.AttachmentKind = AttachmentKind.None;
                    if (owner.Hand.Count < state.Config.MaxHandSize)
                    {
                        owner.Hand.Add(self.Id);
                        events.Add(new CardDrawnEvt(owner.Seat, self.Id, self.CardId));
                    }
                }
                var frozenEnemies = new List<Entity>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var ep = state.Players[s];
                    if (!ep.IsAlive || ep.Team == owner.Team) continue;
                    for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
                    {
                        int mid = ep.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (m.IsFrozen) frozenEnemies.Add(m);
                    }
                }
                if (frozenEnemies.Count > 0)
                {
                    var v = frozenEnemies[state.Rng.NextInt(frozenEnemies.Count)];
                    var vOwner = state.Players[v.OwnerSeat];
                    if (vOwner.MinionSlots[v.SlotIndex] == v.Id) vOwner.MinionSlots[v.SlotIndex] = 0;
                    v.Zone = Zone.Hand;
                    v.SlotIndex = -1;
                    vOwner.Hand.Add(v.Id);
                    events.Add(new ReturnedToHandEvt(vOwner.Seat, v.Id, v.CardId));
                }
                break;
            }

            case "FrostErosion":
            {
                // 冰翡侵蚀：所有冻结随从生命上限 -2，你的英雄获得等量护甲。
                int total = 0;
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var pl = state.Players[s];
                    if (!pl.IsAlive) continue;
                    for (int slot = 0; slot < pl.MinionSlots.Length; slot++)
                    {
                        int mid = pl.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (!m.IsFrozen) continue;
                        m.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = qa.SourceCardId,
                            HpDelta = -2,
                        });
                        total += 2;
                    }
                }
                if (total > 0)
                {
                    var hero = state.GetEntity(owner.HeroEntityId);
                    hero.Armor += total;
                    _engine.SyncSharedTeamHeroPool(state, hero);
                    events.Add(new ArmorGainedEvt(owner.Seat, total, hero.Armor));
                }
                break;
            }

            case "QualitySpell":
            case "QualityMinion":
            {
                // 优秀素质：对手下个回合法术/随从费用 +3。
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var ep = state.Players[s];
                    if (!ep.IsAlive || ep.Team == owner.Team) continue;
                    ep.CostPenaltyTurn = state.TurnNumber + 1;
                    if (scriptName == "QualitySpell") ep.NextTurnSpellCostPenalty += 3;
                    else ep.NextTurnMinionCostPenalty += 3;
                }
                break;
            }

            case "PsychicRebirth":
            {
                // 光明的未来：随机将墓地两张超能随从洗入牌库。
                var picks = new List<int>();
                for (int i = 0; i < owner.Graveyard.Count; i++)
                {
                    var ge = state.GetEntity(owner.Graveyard[i]);
                    var gdef = _engine.GetCardDef(ge.CardId);
                    if (gdef.Type == CardType.Minion && gdef.HasTribe("Psychic")) picks.Add(ge.Id);
                }
                if (picks.Count == 0) break;
                state.Rng.Shuffle(picks);
                int move = Math.Min(2, picks.Count);
                for (int i = 0; i < move; i++)
                {
                    var ge = state.GetEntity(picks[i]);
                    owner.Graveyard.Remove(ge.Id);
                    ge.Zone = Zone.Deck;
                    owner.Deck.Add(ge.Id);
                }
                state.Rng.Shuffle(owner.Deck);
                break;
            }

            case "Rorona":
            {
                // 炼金术士 萝乐娜：牌库无法力消耗为奇数的牌时，尽可能将随机药水置入手牌并变为 0 费。
                bool hasOdd = false;
                for (int i = 0; i < owner.Deck.Count; i++)
                    if (_engine.GetCardDef(state.GetEntity(owner.Deck[i]).CardId).Cost % 2 == 1) { hasOdd = true; break; }
                if (hasOdd) break;

                var potions = new List<string>();
                for (int i = 0; i < _engine.Db.All.Count; i++)
                {
                    var d = _engine.Db.All[i];
                    if (d.Collectible && d.Name.Contains("药水", StringComparison.Ordinal)) potions.Add(d.Id);
                }
                if (potions.Count == 0) break;
                while (owner.Hand.Count < state.Config.MaxHandSize)
                {
                    var def = _engine.GetCardDef(potions[state.Rng.NextInt(potions.Count)]);
                    var copy = _engine.CreateCardEntity(state, def, owner.Seat, Zone.Hand);
                    copy.BaseCost = 0;
                    copy.Enchantments.RemoveAll(enc => enc.CostDelta > 0);
                    owner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, copy.Id, def.Id));
                    OnCardAddedToHand(state, owner.Seat, copy.Id, events);
                }
                break;
            }

            case "MachikanePoem":
            {
                // 待兼诗歌剧：重放本回合上一个抉择（先取快照并清空，避免重放自身造成循环）。
                if (!owner.HasLastChoice || owner.LastChoiceTurn != state.TurnNumber) break;
                string lastCardId = owner.LastChoiceCardId;
                int lastIndex = owner.LastChoiceIndex;
                int lastEntityId = owner.LastChoiceEntityId;
                int lastTargetId = owner.LastChoiceTargetId;
                owner.HasLastChoice = false;
                if (!_engine.Db.TryGet(lastCardId, out var chosenDef)) break;
                int srcId = state.TryGetEntity(lastEntityId) != null ? lastEntityId : 0;
                EnqueueChooseOne(state, chosenDef.Effects, lastIndex, owner.Seat, srcId,
                    lastCardId, lastTargetId, events);
                break;
            }

            case "DigitalSummon":
            {
                // 爱丽数码：随机召唤牌库一个随从的 1/1 复制，并触发其抉择。
                var minions = new List<int>();
                for (int i = 0; i < owner.Deck.Count; i++)
                {
                    var de = state.GetEntity(owner.Deck[i]);
                    if (_engine.GetCardDef(de.CardId).Type == CardType.Minion) minions.Add(de.Id);
                }
                if (minions.Count == 0) break;
                var pickId = minions[state.Rng.NextInt(minions.Count)];
                var src = state.GetEntity(pickId);
                int slot = FindSummonSlot(owner, qa.PreferredSlot);
                if (slot < 0) break;
                var copy = _engine.CloneCardEntityAsCopy(state, src, owner.Seat, Zone.Board);
                copy.BaseAtk = 1; copy.BaseHp = 1; copy.Damage = 0;
                for (int ei = 0; ei < copy.Enchantments.Count; ei++) { copy.Enchantments[ei].AtkDelta = 0; copy.Enchantments[ei].HpDelta = 0; }
                PlaceMinionIntoSlot(state, owner, copy, slot, events);
                OnMinionSummoned(state, copy, events);
                var cdef = _engine.GetCardDef(copy.CardId);
                var choose = cdef.Effects.FirstOrDefault(e => e.Trigger.Contains(Trigger.ChooseOne) && e.Options is { Count: > 0 });
                if (choose != null)
                    EnqueueChooseOne(state, cdef.Effects, state.Rng.NextInt(choose.Options!.Count), owner.Seat, copy.Id, copy.CardId, 0, events);
                break;
            }

            case "TresenDrawChoices":
            {
                // 欢迎来到特雷森学园：抽两张抉择牌。
                for (int n = 0; n < 2; n++)
                {
                    int idx = -1;
                    for (int i = 0; i < owner.Deck.Count; i++)
                    {
                        var de = state.GetEntity(owner.Deck[i]);
                        if (HasChooseOne(_engine.GetCardDef(de.CardId))) { idx = i; break; }
                    }
                    if (idx < 0) break;
                    int entId = owner.Deck[idx];
                    owner.Deck.RemoveAt(idx);
                    var drawn = state.GetEntity(entId);
                    if (owner.Hand.Count >= state.Config.MaxHandSize)
                    {
                        drawn.Zone = Zone.Graveyard; owner.Graveyard.Add(drawn.Id);
                        events.Add(new CardBurnedEvt(owner.Seat, drawn.Id, drawn.CardId));
                        continue;
                    }
                    drawn.Zone = Zone.Hand; owner.Hand.Add(drawn.Id);
                    events.Add(new CardDrawnEvt(owner.Seat, drawn.Id, drawn.CardId));
                    OnCardAddedToHand(state, owner.Seat, drawn.Id, events);
                }
                break;
            }

            case "TresenDrawFive":
            {
                // 欢迎来到特雷森学园：抽五张，弃掉其中的非抉择牌。
                for (int n = 0; n < 5; n++)
                {
                    if (owner.Deck.Count == 0) break;
                    int? drew = _engine.DrawOneCard(state, owner, events);
                    if (drew is not { } did) continue;
                    var de = state.GetEntity(did);
                    if (!HasChooseOne(_engine.GetCardDef(de.CardId)))
                        DiscardSpecificCard(state, owner, did, events);
                }
                break;
            }

            case "HeatPush":
            {
                // 热量推动：抉择时获得一个空法力水晶，护符失去 1 耐久。
                var amu = state.TryGetEntity(qa.SourceEntityId);
                if (amu == null || amu.Zone != Zone.SpellZone) break;
                if (owner.MaxMana < state.Config.MaxMana)
                {
                    owner.MaxMana++;
                    events.Add(new ManaUpdatedEvt(owner.Seat, owner.Mana, owner.MaxMana, owner.OverloadLocked, owner.OverloadNext));
                }
                amu.Durability--;
                events.Add(new AmuletTickedEvt(owner.Seat, amu.Id, amu.Durability));
                if (amu.Durability <= 0)
                {
                    int slot = amu.SlotIndex;
                    if (slot >= 0 && slot < owner.SpellSlots.Length && owner.SpellSlots[slot] == amu.Id) owner.SpellSlots[slot] = 0;
                    amu.SlotIndex = -1;
                    amu.Zone = Zone.Graveyard;
                    owner.Graveyard.Add(amu.Id);
                    events.Add(new AmuletExpiredEvt(owner.Seat, amu.Id, slot));
                }
                break;
            }

            case "DawnReturns":
            {
                // 黎明将至：抉择随从死亡时返回手牌，法力消耗 -2。
                var dead = state.TryGetEntity(qa.ChosenTargetId);
                if (dead == null || dead.Zone != Zone.Graveyard) break;
                if (!HasChooseOne(_engine.GetCardDef(dead.CardId))) break;
                ReturnEntityToHand(state, dead, events);
                if (dead.Zone == Zone.Hand)
                {
                    dead.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -2,
                    });
                }
                break;
            }

            case "SummonHighestBeast":
            {
                // 超级恐龙王：回合结束时，从墓地召唤法力消耗最高的野兽。
                Entity? best = null;
                for (int i = 0; i < owner.Graveyard.Count; i++)
                {
                    var ge = state.GetEntity(owner.Graveyard[i]);
                    var gdef = _engine.GetCardDef(ge.CardId);
                    if (gdef.Type != CardType.Minion || !gdef.HasTribe("Beast")) continue;
                    if (best == null)
                    {
                        best = ge;
                        continue;
                    }
                    int c1 = _engine.GetCost(state, ge);
                    int c2 = _engine.GetCost(state, best);
                    if (c1 > c2 || (c1 == c2 && ge.PlayOrder < best.PlayOrder)) best = ge;
                }
                if (best == null) break;
                int slot = FindSummonSlot(owner, qa.PreferredSlot);
                if (slot < 0) break;
                owner.Graveyard.Remove(best.Id);
                _engine.ApplyZoneTransitionRule(state, best, Zone.Graveyard, Zone.Board);
                PlaceMinionIntoSlot(state, owner, best, slot, events);
                OnMinionSummoned(state, best, events);
                break;
            }

            case "BothDrawOne":
            {
                _engine.DrawOneCard(state, owner, events);
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive || p.Team == owner.Team) continue;
                    _engine.DrawOneCard(state, p, events);
                }
                break;
            }

            case "ShuffleRandomEnemyHand":
            {
                // 严峻翼龙：将对方随机一张手牌洗入其牌库。
                var victims = new List<PlayerState>();
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (p.IsAlive && p.Team != owner.Team && p.Hand.Count > 0) victims.Add(p);
                }
                if (victims.Count == 0) break;
                var victim = victims[state.Rng.NextInt(victims.Count)];
                int cardId = victim.Hand[state.Rng.NextInt(victim.Hand.Count)];
                victim.Hand.Remove(cardId);
                var ent = state.GetEntity(cardId);
                _engine.ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.Deck);
                victim.Deck.Add(cardId);
                state.Rng.Shuffle(victim.Deck);
                events.Add(new CardDiscardedEvt(victim.Seat, cardId, ent.CardId));
                break;
            }

            case "DrawPerEvolution":
            {
                int n = owner.EvolutionsThisTurn;
                for (int i = 0; i < n; i++) _engine.DrawOneCard(state, owner, events);
                break;
            }

            case "DinoPressure":
            {
                // 恐力重压：墓地三张「恐龙」保留强化返回牌库/额外牌库，每张使敌方全体随从 -1 攻击。
                var dinos = new List<int>();
                for (int i = 0; i < owner.Graveyard.Count; i++)
                {
                    var ge = state.GetEntity(owner.Graveyard[i]);
                    var gdef = _engine.GetCardDef(ge.CardId);
                    if (gdef.Type == CardType.Minion && gdef.Name.Contains("恐龙", StringComparison.Ordinal)) dinos.Add(ge.Id);
                }
                if (dinos.Count == 0) break;
                state.Rng.Shuffle(dinos);
                int moved = Math.Min(3, dinos.Count);
                for (int i = 0; i < moved; i++)
                {
                    var ge = state.GetEntity(dinos[i]);
                    owner.Graveyard.Remove(ge.Id);
                    bool toExtra = _engine.GetCardDef(ge.CardId).IsFusion && owner.ExtraDeck.Count < state.Config.ExtraDeckSize;
                    _engine.ApplyZoneTransitionRule(state, ge, Zone.Graveyard, toExtra ? Zone.ExtraDeck : Zone.Deck, keepEnchantments: true);
                    if (toExtra) owner.ExtraDeck.Add(ge.Id);
                    else owner.Deck.Add(ge.Id);

                    for (int s = 0; s < state.Players.Length; s++)
                    {
                        var ep = state.Players[s];
                        if (!ep.IsAlive || ep.Team == owner.Team) continue;
                        for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
                        {
                            int mid = ep.MinionSlots[slot];
                            if (mid == 0) continue;
                            var m = state.GetEntity(mid);
                            m.Enchantments.Add(new Enchantment
                            {
                                Id = state.NextEnchantmentId++,
                                SourceCardId = qa.SourceCardId,
                                AtkDelta = -1,
                            });
                            events.Add(new BuffedEvt(m.Id, -1, 0));
                        }
                    }
                }
                state.Rng.Shuffle(owner.Deck);
                break;
            }

            case "EvolutionSurge":
            {
                // 超越进化：随机野兽获得进化，重复三次。
                for (int rep = 0; rep < 3; rep++)
                {
                    var beasts = new List<Entity>();
                    for (int slot = 0; slot < owner.MinionSlots.Length; slot++)
                    {
                        int mid = owner.MinionSlots[slot];
                        if (mid == 0) continue;
                        var m = state.GetEntity(mid);
                        if (m.IsDestroyed) continue;
                        if (_engine.GetCardDef(m.CardId).HasTribe("Beast")) beasts.Add(m);
                    }
                    if (beasts.Count == 0) break;
                    var target = beasts[state.Rng.NextInt(beasts.Count)];
                    int slice = state.Rng.NextInt(EvolveWheel.OptionCount);
                    EvolveWheel.ApplyOption(state, target, slice, qa.SourceCardId, events);
                    var evoOwner = state.Players[target.OwnerSeat];
                    evoOwner.EvolutionsThisTurn++;
                    evoOwner.EvolutionsThisGame++;
                    NotifyMinionEvolved(state, target, events);
                }
                break;
            }

            case "AzureKnight":
            {
                // 绀碧之机界骑士：将相邻友方随从推开一格
                int slot = qa.PreferredSlot;
                if (slot < 0 || slot >= owner.MinionSlots.Length) break;
                void PushOne(int from, int to)
                {
                    if (from < 0 || from >= owner.MinionSlots.Length) return;
                    if (to < 0 || to >= owner.MinionSlots.Length) return;
                    int entId = owner.MinionSlots[from];
                    if (entId == 0) return;
                    if (owner.MinionSlots[to] != 0) return;
                    var pushed = state.GetEntity(entId);
                    owner.MinionSlots[to] = entId;
                    owner.MinionSlots[from] = 0;
                    pushed.SlotIndex = to;
                    events.Add(new MinionSummonedEvt(owner.Seat, pushed.Id, pushed.CardId, to));
                }
                // 先移远端，避免覆盖：左邻 → slot-2，右邻 → slot+2
                PushOne(slot - 1, slot - 2);
                PushOne(slot + 1, slot + 2);
                break;
            }

            case "SkyKnight":
            {
                // 苍穹之机界骑士：对面列有敌方卡牌 → 回 2 法力；共鸣 → 抽一张费用不同的「机界骑士」
                int slot = qa.PreferredSlot;
                if (_engine.CountEnemyCardsInFacingColumn(state, owner.Seat, slot) > 0)
                {
                    owner.Mana = Math.Min(owner.MaxMana, owner.Mana + 2);
                    events.Add(new ManaUpdatedEvt(owner.Seat, owner.Mana, owner.MaxMana, owner.OverloadLocked, owner.OverloadNext));
                }
                if (_engine.IsResonance(state, owner.Seat))
                {
                    int myCost = _engine.GetCost(state, state.TryGetEntity(qa.SourceEntityId) ?? state.GetEntity(owner.HeroEntityId));
                    int idx = -1;
                    for (int i = 0; i < owner.Deck.Count; i++)
                    {
                        var de = state.GetEntity(owner.Deck[i]);
                        var ddef = _engine.GetCardDef(de.CardId);
                        if (ddef.Name.Contains("机界骑士", StringComparison.Ordinal) && ddef.Cost != myCost) { idx = i; break; }
                    }
                    if (idx >= 0)
                    {
                        int cardEnt = owner.Deck[idx];
                        owner.Deck.RemoveAt(idx);
                        var drawn = state.GetEntity(cardEnt);
                        if (owner.Hand.Count < state.Config.MaxHandSize)
                        {
                            drawn.Zone = Zone.Hand;
                            owner.Hand.Add(cardEnt);
                            events.Add(new CardDrawnEvt(owner.Seat, cardEnt, drawn.CardId));
                            OnCardAddedToHand(state, owner.Seat, cardEnt, events);
                        }
                        else
                        {
                            drawn.Zone = Zone.Graveyard;
                            owner.Graveyard.Add(cardEnt);
                            events.Add(new CardBurnedEvt(owner.Seat, cardEnt, drawn.CardId));
                        }
                    }
                }
                break;
            }

            case "CrimsonKnight":
            {
                // 红莲之机界骑士：对对面列敌方随从 4 伤；共鸣 → 改为消灭
                var victim = _engine.FindEnemyMinionInFacingColumn(state, owner.Seat, qa.PreferredSlot);
                if (victim == null) break;
                if (_engine.IsResonance(state, owner.Seat))
                {
                    victim.IsDestroyed = true;
                    victim.LastDestroyedBySeat = owner.Seat;
                    events.Add(new DestroyedEvt(victim.Id));
                }
                else
                {
                    _engine.DealDamage(state, victim, 4 + _engine.GetSpellDamage(state, owner.Seat), events, state.TryGetEntity(qa.SourceEntityId), owner.Seat);
                }
                break;
            }

            case "VioletKnight":
            {
                // 紫宵之机界骑士：对面列有敌方卡牌 → 回 2 法力；共鸣 → 超能随从回手（费-2）并抽 1
                int slot = qa.PreferredSlot;
                if (_engine.CountEnemyCardsInFacingColumn(state, owner.Seat, slot) > 0)
                {
                    owner.Mana = Math.Min(owner.MaxMana, owner.Mana + 2);
                    events.Add(new ManaUpdatedEvt(owner.Seat, owner.Mana, owner.MaxMana, owner.OverloadLocked, owner.OverloadNext));
                }
                if (_engine.IsResonance(state, owner.Seat))
                {
                    // 指定任意一个超能随从（可为对手的）：回其持有者手牌，费用 -2
                    var bounced = state.TryGetEntity(qa.ChosenTargetId);
                    if (bounced != null && bounced.Zone == Zone.Board && !bounced.IsDestroyed
                        && _engine.GetCardDef(bounced.CardId).HasTribe("Psychic"))
                    {
                        ReturnEntityToHand(state, bounced, events);
                        if (bounced.Zone == Zone.Hand)
                        {
                            bounced.Enchantments.Add(new Enchantment
                            {
                                Id = state.NextEnchantmentId++,
                                SourceCardId = qa.SourceCardId,
                                CostDelta = -2,
                            });
                        }
                    }
                    _engine.DrawOneCard(state, owner, events);
                }
                break;
            }

            case "NightingaleKnight":
            {
                // 宵星之自鸣天琴・机界骑士：对面列每有一张敌方卡牌，回 1 法力
                int n = _engine.CountEnemyCardsInFacingColumn(state, owner.Seat, qa.PreferredSlot);
                if (n > 0)
                {
                    owner.Mana = Math.Min(owner.MaxMana, owner.Mana + n);
                    events.Add(new ManaUpdatedEvt(owner.Seat, owner.Mana, owner.MaxMana, owner.OverloadLocked, owner.OverloadNext));
                }
                break;
            }

            case "StarMemory":
            {
                // 星遗物的机忆：从牌库召唤一个超能随从的 3/3 复制，回合结束时回手
                var psychics = new List<int>();
                for (int i = 0; i < owner.Deck.Count; i++)
                {
                    var de = state.GetEntity(owner.Deck[i]);
                    var ddef = _engine.GetCardDef(de.CardId);
                    if (ddef.Type == CardType.Minion && ddef.HasTribe("Psychic")) psychics.Add(de.Id);
                }
                if (psychics.Count == 0) break;
                var src = state.GetEntity(psychics[state.Rng.NextInt(psychics.Count)]);
                int freeSlot = FindSummonSlot(owner, qa.PreferredSlot);
                if (freeSlot < 0) break;
                var copy = _engine.CloneCardEntityAsCopy(state, src, owner.Seat, Zone.Board);
                copy.BaseAtk = 3;
                copy.BaseHp = 3;
                copy.Damage = 0;
                for (int ei = 0; ei < copy.Enchantments.Count; ei++)
                {
                    copy.Enchantments[ei].AtkDelta = 0;
                    copy.Enchantments[ei].HpDelta = 0;
                }
                PlaceMinionIntoSlot(state, owner, copy, freeSlot, events);
                OnMinionSummoned(state, copy, events);
                owner.PendingEndTurnReturns.Add(copy.Id);
                break;
            }

            case "StarshineLandmark":
            {
                // 星遗物刻印的伤痕：己方随从在有敌方牌的列登场 → +1/+1；共鸣 → 对面列敌方随从 -1/-1
                var summoned = state.TryGetEntity(qa.ChosenTargetId);
                if (summoned == null || summoned.Zone != Zone.Board) break;
                if (summoned.OwnerSeat != owner.Seat) break;
                int column = summoned.SlotIndex;
                if (_engine.CountEnemyCardsInFacingColumn(state, owner.Seat, column) <= 0) break;

                summoned.Enchantments.Add(new Enchantment
                {
                    Id = state.NextEnchantmentId++,
                    SourceCardId = qa.SourceCardId,
                    AtkDelta = 1,
                    HpDelta = 1,
                });
                events.Add(new BuffedEvt(summoned.Id, 1, 1));

                if (_engine.IsResonance(state, owner.Seat))
                {
                    var victim = _engine.FindEnemyMinionInFacingColumn(state, owner.Seat, column);
                    if (victim != null)
                    {
                        victim.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = qa.SourceCardId,
                            AtkDelta = -1,
                            HpDelta = -1,
                        });
                        events.Add(new BuffedEvt(victim.Id, -1, -1));
                    }
                }
                break;
            }

            case "Paracide":
            {
                // 寄生虫帕拉赛德：亡语，将三张同名卡洗入对手牌库。
                var def = _engine.GetCardDef(qa.SourceCardId);
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var p = state.Players[s];
                    if (!p.IsAlive || p.Team == owner.Team) continue;
                    for (int i = 0; i < 3; i++)
                    {
                        var copy = _engine.CreateCardEntity(state, def, p.Seat, Zone.Deck);
                        p.Deck.Add(copy.Id);
                    }
                    state.Rng.Shuffle(p.Deck);
                    events.Add(new CardAddedToCollectionEvt(p.Seat, def.Id));
                }
                break;
            }

            case "ShuffleGraveyardIntoDeck":
            {
                // 把墓地里符合条件的牌洗回牌库（按 ActionDef.filter 的种族/类型/费用筛选），如敌方技能「发条整备」。
                var pickSel = qa.Action.Filter ?? new SelectorDef { Tribe = "Mech" };
                var moving = new List<int>();
                for (int gi = 0; gi < owner.Graveyard.Count; gi++)
                {
                    var ge = state.GetEntity(owner.Graveyard[gi]);
                    if (ge.CardId == RulesConfig.CoinCardId) continue;
                    var gdef = _engine.GetCardDef(ge.CardId);
                    if (pickSel.Type is { } reqType && gdef.Type != reqType) continue;
                    if (!string.IsNullOrEmpty(pickSel.Tribe) && !gdef.HasTribe(pickSel.Tribe)) continue;
                    if (pickSel.CostGte is { } costGte && _engine.GetCost(state, ge) < costGte) continue;
                    if (pickSel.CostLte is { } costLte && _engine.GetCost(state, ge) > costLte) continue;
                    if (pickSel.Keyword is { } kw && !_engine.HasKeyword(state, ge, kw.ToFlag())) continue;
                    moving.Add(ge.Id);
                }
                if (moving.Count == 0) break;
                for (int i = 0; i < moving.Count; i++)
                {
                    var ge = state.GetEntity(moving[i]);
                    owner.Graveyard.Remove(ge.Id);
                    _engine.ApplyZoneTransitionRule(state, ge, Zone.Graveyard, Zone.Deck);
                    owner.Deck.Add(ge.Id);
                }
                state.Rng.Shuffle(owner.Deck);
                break;
            }

            case "ChaosOrb":
            {
                // 混沌法球：使用或弃置时转盘 1~8，消灭对手场上（随从 + 后援）随机对应张数的牌
                var orbOwner = state.Players[qa.OwnerSeat];
                int orbN = state.Rng.NextInt(8) + 1;
                events.Add(new WheelSpunEvt(orbOwner.Seat, orbN - 1, $"{orbN} 张牌", "混沌法球"));
                EnqueueScriptActions(state, qa, new ActionDef
                {
                    Op = ActionOp.Destroy,
                    Target = new SelectorDef { Who = Who.Random, Count = orbN, Side = Side.Enemy, Zone = ZoneFilter.BoardAll },
                });
                break;
            }

            case "CrystalPotion":
            {
                // 爆晶药水：消灭自己的一个法力水晶（法力上限 -1，当前法力夹取）
                var cpOwner = state.Players[qa.OwnerSeat];
                if (cpOwner.MaxMana > 0)
                {
                    cpOwner.MaxMana--;
                    if (cpOwner.Mana > cpOwner.MaxMana) cpOwner.Mana = cpOwner.MaxMana;
                    events.Add(new ManaUpdatedEvt(cpOwner.Seat, cpOwner.Mana, cpOwner.MaxMana, cpOwner.OverloadLocked, cpOwner.OverloadNext));
                }
                break;
            }

            case "IllusionPotion":
            {
                // 幻觉药水：己方所有随从的 1/1 复制置入手牌，法力消耗变为 1（保留原卡效果，不带强化）
                var ipOwner = state.Players[qa.OwnerSeat];
                for (int slot = 0; slot < ipOwner.MinionSlots.Length; slot++)
                {
                    int mid = ipOwner.MinionSlots[slot];
                    if (mid == 0) continue;
                    var m = state.GetEntity(mid);
                    if (m.IsDestroyed || m.IsDormant) continue;
                    if (ipOwner.Hand.Count >= state.Config.MaxHandSize) break;
                    var copy = _engine.CloneCardEntityAsCopy(state, m, ipOwner.Seat, Zone.Hand);
                    copy.Enchantments.Clear();
                    copy.BaseAtk = 1;
                    copy.BaseHp = 1;
                    copy.BaseCost = 1;
                    ipOwner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(ipOwner.Seat, copy.Id, copy.CardId));
                    OnCardAddedToHand(state, ipOwner.Seat, copy.Id, events);
                }
                break;
            }

            case "PolymorphPotion":
            {
                // 变形药水：把对手刚打出的随从变成 1/1 绵羊（原地替换，不触发亡语）
                var ppTarget = state.TryGetEntity(qa.ChosenTargetId);
                if (ppTarget == null || ppTarget.Zone != Zone.Board) break;
                var ppOwner = state.Players[ppTarget.OwnerSeat];
                int ppSlot = ppTarget.SlotIndex;
                if (ppSlot < 0 || ppSlot >= ppOwner.MinionSlots.Length || ppOwner.MinionSlots[ppSlot] != ppTarget.Id) break;
                var sheepDef = _engine.Db.FindByName("绵羊");
                if (sheepDef == null) break;

                int oldOrder = ppTarget.PlayOrder;
                ppOwner.MinionSlots[ppSlot] = 0;
                _engine.DestroyAttachmentsOnLeave(state, ppTarget, events);
                ppTarget.Zone = Zone.Graveyard;
                ppTarget.SlotIndex = -1;
                ppOwner.Graveyard.Add(ppTarget.Id);
                events.Add(new DestroyedEvt(ppTarget.Id));

                var sheep = _engine.CreateCardEntity(state, sheepDef, ppOwner.Seat, Zone.Board);
                PlaceMinionIntoSlot(state, ppOwner, sheep, ppSlot, events);
                sheep.PlayOrder = oldOrder;
                OnMinionSummoned(state, sheep, events);
                break;
            }

            case "BloodFuryPotion":
            {
                // 血怒药水：+4 攻击；若目标是恶魔，再 +4 生命
                var bfTarget = state.TryGetEntity(qa.ChosenTargetId);
                if (bfTarget == null) break;
                var bfActions = new List<ActionDef>
                {
                    new() { Op = ActionOp.Buff, Target = new SelectorDef { Who = Who.Chosen }, Atk = 4 },
                };
                if (_engine.GetCardDef(bfTarget.CardId).HasTribe("Demon"))
                    bfActions.Add(new ActionDef { Op = ActionOp.Buff, Target = new SelectorDef { Who = Who.Chosen }, Hp = 4 });
                EnqueueScriptActions(state, qa, bfActions.ToArray());
                break;
            }

            case "ExpiredGoodsDiscard":
            {
                // 过期货物专卖商：登场弃掉法力消耗最高的牌，并记住它（同名多张取最左）
                var egOwner = state.Players[qa.OwnerSeat];
                var egSelf = state.TryGetEntity(qa.SourceEntityId);
                if (egOwner.Hand.Count == 0) break;
                int bestId = 0, bestCost = -1;
                for (int i = 0; i < egOwner.Hand.Count; i++)
                {
                    int cost = _engine.GetCost(state, state.GetEntity(egOwner.Hand[i]));
                    if (cost > bestCost) { bestCost = cost; bestId = egOwner.Hand[i]; }
                }
                if (bestId == 0) break;
                string storedCardId = state.GetEntity(bestId).CardId;
                egSelf?.StoredCardIds.Add(storedCardId);
                DiscardSpecificCard(state, egOwner, bestId, events);
                break;
            }

            case "ExpiredGoodsRecall":
            {
                // 亡语：把弃掉的那张牌的两张复制置入手牌
                var rgSelf = state.TryGetEntity(qa.SourceEntityId);
                if (rgSelf == null || rgSelf.StoredCardIds.Count == 0) break;
                var rgOwner = state.Players[rgSelf.OwnerSeat];
                if (!_engine.Db.TryGet(rgSelf.StoredCardIds[0], out var rgDef)) break;
                for (int i = 0; i < 2; i++)
                {
                    if (rgOwner.Hand.Count >= state.Config.MaxHandSize) break;
                    var copy = _engine.CreateCardEntity(state, rgDef, rgOwner.Seat, Zone.Hand);
                    rgOwner.Hand.Add(copy.Id);
                    events.Add(new CardDrawnEvt(rgOwner.Seat, copy.Id, rgDef.Id));
                    OnCardAddedToHand(state, rgOwner.Seat, copy.Id, events);
                }
                break;
            }

            case "Benedictus":
            {
                // 大主教本尼迪塔斯：复制对手的牌库，洗入你的牌库
                var bnOwner = state.Players[qa.OwnerSeat];
                for (int s = 0; s < state.Players.Length; s++)
                {
                    var opp = state.Players[s];
                    if (!opp.IsAlive || opp.Team == bnOwner.Team) continue;
                    var deckIds = new List<int>(opp.Deck);
                    for (int i = 0; i < deckIds.Count; i++)
                    {
                        var card = state.GetEntity(deckIds[i]);
                        if (!_engine.Db.TryGet(card.CardId, out var d)) continue;
                        var copy = _engine.CreateCardEntity(state, d, bnOwner.Seat, Zone.Deck);
                        bnOwner.Deck.Add(copy.Id);
                    }
                }
                state.Rng.Shuffle(bnOwner.Deck);
                break;
            }

            case "BlackLotus":
            {
                // 黑莲花：获得 3 个「空的」法力水晶（只加上限，不补当前法力）
                var lotusOwner = state.Players[qa.OwnerSeat];
                if (lotusOwner.MaxMana < state.Config.MaxMana)
                {
                    lotusOwner.MaxMana = Math.Min(state.Config.MaxMana, lotusOwner.MaxMana + 3);
                    events.Add(new ManaUpdatedEvt(lotusOwner.Seat, lotusOwner.Mana, lotusOwner.MaxMana, lotusOwner.OverloadLocked, lotusOwner.OverloadNext));
                }
                break;
            }

            case "ReduceHandCost":
            {
                // 代价降低 / 银色小工具 / 敌方专属减费技能：手牌中的随从（可按种族或类型筛选）法力消耗降低。
                int reduce = qa.Action.Amount != null ? EvaluateValue(state, qa.Action.Amount, qa, false) : 2;
                string? reqTribe = qa.Action.Filter?.Tribe;
                CardType? reqType = qa.Action.Filter?.Type ?? CardType.Minion;
                var handIds = new List<int>(owner.Hand);
                for (int i = 0; i < handIds.Count; i++)
                {
                    var ent = state.TryGetEntity(handIds[i]);
                    if (ent == null || ent.Zone != Zone.Hand) continue;
                    var def = _engine.GetCardDef(ent.CardId);
                    if (reqType is { } rt && def.Type != rt) continue;
                    if (!string.IsNullOrEmpty(reqTribe) && !def.HasTribe(reqTribe)) continue;
                    ent.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -reduce,
                    });
                }
                break;
            }

            case "SilverGadget":
            {
                // 银色小工具：手牌中的机械牌法力消耗 -1；若该牌本身是「小工具」，再 -1
                foreach (int hid in new List<int>(owner.Hand))
                {
                    var he = state.TryGetEntity(hid);
                    if (he == null || he.Zone != Zone.Hand) continue;
                    var hdef = _engine.GetCardDef(he.CardId);
                    if (hdef.Type != CardType.Minion || !hdef.HasTribe("Mech")) continue;
                    int reduce = hdef.Name.Contains("小工具", StringComparison.Ordinal) ? 2 : 1;
                    he.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        CostDelta = -reduce,
                    });
                }
                break;
            }

            case "TwinElf":
            {
                // 双生精灵：保留当前强化召唤一个失去亡语的复制，优先占用原槽位。
                var src = state.TryGetEntity(qa.SourceEntityId);
                if (src == null || src.Zone != Zone.Graveyard) break;
                int slot = FindSummonSlot(state.Players[qa.OwnerSeat], qa.PreferredSlot);
                if (slot < 0) break;
                var copy = _engine.CloneCardEntityAsCopy(state, src, qa.OwnerSeat, Zone.Board);
                copy.SuppressDeathrattle = true;
                PlaceMinionIntoSlot(state, state.Players[qa.OwnerSeat], copy, slot, events);
                OnMinionSummoned(state, copy, events);
                break;
            }

            case "D2Shield":
            {
                // D2护盾：当前生命翻倍；若超过生命上限，则上限也提升到该值。
                var t = state.TryGetEntity(qa.ChosenTargetId);
                if (t == null || t.Zone != Zone.Board || t.IsDestroyed) break;
                int maxHp = _engine.GetMaxHealth(state, t);
                int cur = Math.Max(0, _engine.GetHealth(state, t));
                int doubled = cur * 2;
                if (doubled > maxHp)
                {
                    t.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = qa.SourceCardId,
                        HpDelta = doubled - maxHp,
                    });
                    t.Damage = 0;
                }
                else
                {
                    t.Damage = maxHp - doubled;
                }
                events.Add(new HealedEvt(t.Id, Math.Max(0, doubled - cur)));
                break;
            }

            case "DangerMachine6":
            {
                // 危险机器6型：双方回合结束时在 6 个结果里随机转盘。
                var amulet = state.TryGetEntity(qa.SourceEntityId);
                if (amulet == null || amulet.Zone != Zone.SpellZone) break;
                var amuletOwner = state.Players[qa.OwnerSeat];
                int oppSeat = -1;
                for (int s = 0; s < state.Players.Length; s++)
                    if (state.Players[s].IsAlive && state.Players[s].Team != amuletOwner.Team) { oppSeat = s; break; }

                void Queue(int seat, ActionDef a) => state.ActionQueue.Insert(0, new QueuedAction
                {
                    Action = a,
                    OwnerSeat = seat,
                    SourceEntityId = amulet.Id,
                    SourceCardId = amulet.CardId,
                });

                int roll = state.Rng.NextInt(6);
                string[] machineLabels =
                {
                    "我方弃 3 张", "对手弃 3 张", "我方抽 3 张", "对手抽 3 张", "消灭对手一个随从", "自身破坏",
                };
                events.Add(new WheelSpunEvt(amuletOwner.Seat, roll, machineLabels[roll], "危险机器6型"));
                switch (roll)
                {
                    case 0:
                        Queue(amuletOwner.Seat, new ActionDef { Op = ActionOp.Discard, Count = 3, Pick = Pick.Random });
                        break;
                    case 1:
                        if (oppSeat >= 0) Queue(oppSeat, new ActionDef { Op = ActionOp.Discard, Count = 3, Pick = Pick.Random });
                        break;
                    case 2:
                        Queue(amuletOwner.Seat, new ActionDef { Op = ActionOp.Draw, Count = 3 });
                        break;
                    case 3:
                        if (oppSeat >= 0) Queue(oppSeat, new ActionDef { Op = ActionOp.Draw, Count = 3 });
                        break;
                    case 4:
                        Queue(amuletOwner.Seat, new ActionDef
                        {
                            Op = ActionOp.Destroy,
                            Target = new SelectorDef { Who = Who.Random, Count = 1, Side = Side.Enemy, Kind = TargetKind.Minion },
                        });
                        break;
                    case 5:
                    {
                        int slot = amulet.SlotIndex;
                        if (slot >= 0 && slot < amuletOwner.SpellSlots.Length && amuletOwner.SpellSlots[slot] == amulet.Id)
                            amuletOwner.SpellSlots[slot] = 0;
                        _engine.ApplyZoneTransitionRule(state, amulet, Zone.SpellZone, Zone.Graveyard);
                        amulet.SlotIndex = -1;
                        amuletOwner.Graveyard.Add(amulet.Id);
                        events.Add(new AmuletExpiredEvt(amuletOwner.Seat, amulet.Id, slot));
                        break;
                    }
                }
                break;
            }

            default:
                throw new InvalidOperationException($"未注册的卡牌脚本：{scriptName}");
        }
    }

    private bool IsValidEvolveTarget(GameState state, Entity t)
    {
        if (t.CardId == RulesConfig.CoinCardId || t.Zone == Zone.HeroZone) return false;
        if (_engine.GetCardDef(t.CardId).Type != CardType.Minion) return false;
        if (t.Zone == Zone.Hand) return true;
        if (t.Zone == Zone.Board) return !t.IsDestroyed && _engine.GetHealth(state, t) > 0;
        return false;
    }

    private bool TryRollJoustOnce(
        GameState state,
        PlayerState owner,
        string scriptName,
        List<GameEvent> events,
        out int myCost,
        out int oppCost,
        out bool won,
        out string? myCardId,
        out string? oppCardId)
    {
        myCost = 0; oppCost = 0; won = false; myCardId = null; oppCardId = null;
        if (scriptName == "SkullKnight")
        {
            var myMinions = ResolveEntities(state, new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Deck, Type = CardType.Minion }, owner.Seat);
            var oppMinions = ResolveEntities(state, new SelectorDef { Side = Side.Enemy, Zone = ZoneFilter.Deck, Type = CardType.Minion }, owner.Seat);
            var myPick = myMinions.Count > 0 ? myMinions[state.Rng.NextInt(myMinions.Count)] : null;
            var oppPick = oppMinions.Count > 0 ? oppMinions[state.Rng.NextInt(oppMinions.Count)] : null;
            myCost = myPick != null ? _engine.GetCost(state, myPick) : 0;
            oppCost = oppPick != null ? _engine.GetCost(state, oppPick) : 0;
            won = myPick != null && (oppPick == null || myCost > oppCost);
            myCardId = myPick?.CardId;
            oppCardId = oppPick?.CardId;
            events.Add(new JoustRevealedEvt(owner.Seat, myCardId, oppCardId, won, myCost, oppCost));
            return true;
        }
        else
        {
            var friendly = ResolveEntities(state, new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Deck, Kind = TargetKind.Card }, owner.Seat);
            var enemy = ResolveEntities(state, new SelectorDef { Side = Side.Enemy, Zone = ZoneFilter.Deck, Kind = TargetKind.Card }, owner.Seat);
            if (friendly.Count == 0 || enemy.Count == 0) return false;
            var myCard = friendly[state.Rng.NextInt(friendly.Count)];
            var enemyCard = enemy[state.Rng.NextInt(enemy.Count)];
            myCost = _engine.GetCost(state, myCard);
            oppCost = _engine.GetCost(state, enemyCard);
            won = myCost > oppCost;
            myCardId = myCard.CardId;
            oppCardId = enemyCard.CardId;
            events.Add(new JoustRevealedEvt(owner.Seat, myCardId, oppCardId, won, myCost, oppCost));
            return true;
        }
    }

    private void ExecuteJoustWithOptionalReroll(GameState state, PlayerState owner, QueuedAction qa, string scriptName, List<GameEvent> events)
    {
        if (!TryRollJoustOnce(state, owner, scriptName, events, out int myCost, out int oppCost, out bool won, out string? myCardId, out string? oppCardId))
            return;

        if (_engine.CanUseStrongLuck(state, owner.Seat))
        {
            state.PendingChoice = new PendingChoice
            {
                Kind = ChoiceKind.JoustReroll,
                Seat = owner.Seat,
                SourceEntityId = qa.SourceEntityId,
                SourceCardId = qa.SourceCardId,
                PreferredSlot = qa.PreferredSlot,
                JoustScriptName = scriptName,
                JoustMyCost = myCost,
                JoustEnemyCost = oppCost,
                JoustWon = won,
                OptionCardIds = new List<string> { myCardId ?? "", oppCardId ?? "" },
                OptionLabels = new List<string> { "保留结果", "强运重掷" },
            };
            events.Add(new ChoiceRequestedEvt(owner.Seat, ChoiceKind.JoustReroll, state.PendingChoice.OptionCardIds, Array.Empty<int>()));
            return;
        }

        ApplyJoustOutcome(state, owner, qa.SourceEntityId, qa.SourceCardId, qa.PreferredSlot, scriptName, myCost, oppCost, won, events);
    }

    private void ApplyJoustOutcome(
        GameState state,
        PlayerState owner,
        int sourceEntityId,
        string sourceCardId,
        int preferredSlot,
        string scriptName,
        int myCost,
        int enemyCost,
        bool won,
        List<GameEvent> events)
    {
        if (scriptName == "SkullKnight")
        {
            if (won)
            {
                var self = state.TryGetEntity(sourceEntityId);
                if (self is { Zone: Zone.Graveyard })
                    ReturnEntityToHand(state, self, events, keepEnchantments: true);
            }
            return;
        }

        if (scriptName == "TimeMagician")
        {
            var ctx = new QueuedAction
            {
                Action = new ActionDef { Op = ActionOp.Prevent },
                OwnerSeat = owner.Seat,
                SourceEntityId = sourceEntityId,
                SourceCardId = sourceCardId,
                PreferredSlot = preferredSlot,
            };
            EnqueueScriptActions(state, ctx, new ActionDef
            {
                Op = ActionOp.Destroy,
                Target = new SelectorDef
                {
                    Who = Who.All,
                    Side = won ? Side.Enemy : Side.Friendly,
                    Kind = TargetKind.Minion,
                    Zone = ZoneFilter.Board,
                },
            });
            return;
        }

        var dummyCtx = new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Prevent },
            OwnerSeat = owner.Seat,
            SourceEntityId = sourceEntityId,
            SourceCardId = sourceCardId,
            PreferredSlot = preferredSlot,
        };

        if (scriptName == "DoubleBarrelDragon")
        {
            EnqueueScriptActions(state, dummyCtx, new ActionDef
            {
                Op = ActionOp.SplitDamage,
                Amount = Math.Max(myCost, enemyCost),
                Target = new SelectorDef { Who = Who.Random, Side = Side.Any, Kind = TargetKind.Minion },
            });
        }
        else if (scriptName == "BarrelDragon")
        {
            EnqueueScriptActions(state, dummyCtx, new ActionDef
            {
                Op = ActionOp.Destroy,
                Target = new SelectorDef { Who = Who.Random, Count = 3, Side = won ? Side.Enemy : Side.Friendly, Kind = TargetKind.Minion },
            });
        }
    }

    private void ExecuteCheckEnemyMinionPlayedTraps(GameState state, QueuedAction qa, List<GameEvent> events)
    {
        var played = state.TryGetEntity(qa.ChosenTargetId);
        if (played is not { Zone: Zone.Board } || played.IsDestroyed || _engine.GetHealth(state, played) <= 0)
            return;

        int playedTeam = state.Players[played.OwnerSeat].Team;
        var enemyTraps = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == playedTeam) continue;
            for (int slot = 0; slot < ep.SpellSlots.Length; slot++)
            {
                int sid = ep.SpellSlots[slot];
                if (sid == 0) continue;
                var trap = state.GetEntity(sid);
                if (_engine.CanTrapTrigger(state, trap))
                    enemyTraps.Add(trap);
            }
        }
        enemyTraps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        int oldQueueCount = state.ActionQueue.Count;
        for (int i = 0; i < enemyTraps.Count; i++)
        {
            if (played.IsDestroyed || _engine.GetHealth(state, played) <= 0 || played.Zone != Zone.Board) break;
            var trap = enemyTraps[i];
            if (!_engine.CanTrapTrigger(state, trap)) continue;
            var effects = _engine.GetEffects(state, trap);
            bool matches = false;
            for (int ei = 0; ei < effects.Count; ei++)
            {
                if (effects[ei].Trigger.Contains(Trigger.TrapEnemyMinionPlayed))
                {
                    var context = new QueuedAction
                    {
                        Action = new ActionDef { Op = ActionOp.Prevent },
                        OwnerSeat = trap.OwnerSeat,
                        SourceEntityId = trap.Id,
                        SourceCardId = trap.CardId,
                        ChosenTargetId = played.Id,
                    };
                    if (EvaluateCondition(state, effects[ei].Condition, context)) { matches = true; break; }
                }
            }
            if (!matches) continue;
            ConsumeTrap(state, state.Players[trap.OwnerSeat], trap, events);
            EnqueueEffectsForTrigger(state, effects, Trigger.TrapEnemyMinionPlayed, trap.OwnerSeat, trap.Id, trap.CardId, chosenTargetId: played.Id);
        }
        if (state.ActionQueue.Count > oldQueueCount && oldQueueCount > 0)
        {
            var triggered = state.ActionQueue.GetRange(oldQueueCount, state.ActionQueue.Count - oldQueueCount);
            state.ActionQueue.RemoveRange(oldQueueCount, triggered.Count);
            state.ActionQueue.InsertRange(0, triggered);
        }
    }

    private static void EnqueueScriptActions(GameState state, QueuedAction source, params ActionDef[] actions)
    {
        var queued = new List<QueuedAction>(actions.Length);
        for (int i = 0; i < actions.Length; i++)
            queued.Add(new QueuedAction
            {
                Action = actions[i], OwnerSeat = source.OwnerSeat, SourceEntityId = source.SourceEntityId,
                SourceCardId = source.SourceCardId, ChosenTargetId = source.ChosenTargetId, PreferredSlot = source.PreferredSlot,
            });
        state.ActionQueue.InsertRange(0, queued);
    }

    /// <summary>任意卡牌进入手牌后，触发场上友方“进入手牌时”效果（如鹰身引导者）。</summary>
    public void OnCardAddedToHand(GameState state, int seat, int addedEntityId, List<GameEvent> events)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return;

        // 神器「千年锡杖」：法力消耗大于 5 的随从进入手牌时，费用变为 5（之后的光环/附魔仍可叠加）
        if (_engine.HasRelic(state, seat, RelicEffectKind.MillenniumRod))
        {
            var added = state.TryGetEntity(addedEntityId);
            if (added != null && added.Zone == Zone.Hand && _engine.GetCardDef(added.CardId).Type == CardType.Minion)
            {
                int before = _engine.GetCost(state, added);
                if (before > 5)
                    added.Enchantments.Add(new Enchantment
                    {
                        Id = state.NextEnchantmentId++,
                        SourceCardId = added.CardId,
                        CostDelta = 5 - before,
                    });
            }
        }

        var boardMinions = new List<Entity>();
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            if (p.MinionSlots[slot] != 0) boardMinions.Add(state.GetEntity(p.MinionSlots[slot]));
        boardMinions.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));
        for (int i = 0; i < boardMinions.Count; i++)
        {
            var m = boardMinions[i];
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnCardAddedToHand,
                seat, m.Id, m.CardId, drawnEntityId: addedEntityId);
        }
    }

    /// <summary>所有召唤渠道共用；陷阱按入场顺序揭示，动作排在已有的登场效果之前。</summary>
    // ======================== 离场 / 受伤 / 英雄减伤 触发 ========================

    /// <summary>对指定座位触发某种陷阱：按上场顺序检查，条件通过才消耗并结算。</summary>
    private bool TriggerTrapForEvent(GameState state, int ownerSeat, Trigger trigger, int eventEntityId, List<GameEvent> events)
    {
        var owner = state.Players[ownerSeat];
        if (!owner.IsAlive) return false;

        var traps = new List<Entity>();
        for (int slot = 0; slot < owner.SpellSlots.Length; slot++)
        {
            int sid = owner.SpellSlots[slot];
            if (sid == 0) continue;
            var trap = state.GetEntity(sid);
            if (_engine.CanTrapTrigger(state, trap)) traps.Add(trap);
        }
        if (traps.Count == 0) return false;
        traps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        int oldQueueCount = state.ActionQueue.Count;
        bool any = false;
        for (int i = 0; i < traps.Count; i++)
        {
            var trap = traps[i];
            if (trap.Zone != Zone.SpellZone || !_engine.CanTrapTrigger(state, trap)) continue;
            var effects = _engine.GetEffects(state, trap);
            bool matches = false;
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(trigger)) continue;
                var context = new QueuedAction
                {
                    Action = new ActionDef { Op = ActionOp.Prevent },
                    OwnerSeat = trap.OwnerSeat,
                    SourceEntityId = trap.Id,
                    SourceCardId = trap.CardId,
                    ChosenTargetId = eventEntityId,
                };
                if (EvaluateCondition(state, eff.Condition, context)) { matches = true; break; }
            }
            if (!matches) continue;
            ConsumeTrap(state, owner, trap, events);
            EnqueueEffectsForTrigger(state, effects, trigger, trap.OwnerSeat, trap.Id, trap.CardId, chosenTargetId: eventEntityId);
            any = true;
        }
        if (state.ActionQueue.Count > oldQueueCount && oldQueueCount > 0)
        {
            var triggered = state.ActionQueue.GetRange(oldQueueCount, state.ActionQueue.Count - oldQueueCount);
            state.ActionQueue.RemoveRange(oldQueueCount, triggered.Count);
            state.ActionQueue.InsertRange(0, triggered);
        }
        return any;
    }

    /// <summary>「鹰身」随从离开战场（死亡 / 回手 / 回牌库 / 融合）时触发对应陷阱。</summary>
    public void TriggerHarpieLeftBoardTraps(GameState state, Entity left, List<GameEvent> events)
    {
        if (!_engine.GetCardDef(left.CardId).Name.Contains("鹰身", StringComparison.Ordinal)) return;
        TriggerTrapForEvent(state, left.OwnerSeat, Trigger.TrapFriendlyHarpieLeftBoard, left.Id, events);
    }

    /// <summary>友方随从进入墓地：鹰身离场陷阱 + 「你的随从进入墓地时」类触发。</summary>
    public void NotifyFriendlyMinionDied(GameState state, Entity dead, List<GameEvent> events)
    {
        TriggerHarpieLeftBoardTraps(state, dead, events);
        var owner = state.Players[dead.OwnerSeat];
        if (!owner.IsAlive) return;
        var passive = _engine.GetPassiveHeroPowerEffects(owner);
        if (passive.Count > 0)
            EnqueueEffectsForTrigger(state, passive, Trigger.OnFriendlyMinionDied, owner.Seat, owner.HeroEntityId, owner.HeroId, chosenTargetId: dead.Id, events: events);
        for (int slot = 0; slot < owner.MinionSlots.Length; slot++)
        {
            int mid = owner.MinionSlots[slot];
            if (mid == 0 || mid == dead.Id) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || _engine.GetHealth(state, m) <= 0) continue;
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, m), Trigger.OnFriendlyMinionDied, owner.Seat, m.Id, m.CardId);
        }
        // 后场护符/地标也可监听“友方随从死亡”（黎明将至）
        for (int slot = 0; slot < owner.SpellSlots.Length; slot++)
        {
            int sid = owner.SpellSlots[slot];
            if (sid == 0) continue;
            var sp = state.GetEntity(sid);
            EnqueueEffectsForTrigger(state, _engine.GetEffects(state, sp), Trigger.OnFriendlyMinionDied, owner.Seat, sp.Id, sp.CardId, chosenTargetId: dead.Id, events: events);
        }

        // 被动：双方随从死亡时（挽歌：随机进化一个我方随从）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var passives = _engine.GetPassiveHeroPowerEffects(p);
            if (passives.Count == 0) continue;
            EnqueueEffectsForTrigger(state, passives, Trigger.OnAnyMinionDied, p.Seat, p.HeroEntityId, p.HeroId,
                chosenTargetId: dead.Id, events: events);
        }
    }

    /// <summary>该随从受到伤害后触发自身效果（棉花糖）。</summary>
    public void NotifyDamagedSelf(GameState state, Entity target, List<GameEvent> events)
    {
        EnqueueEffectsForTrigger(state, _engine.GetEffects(state, target), Trigger.OnDamagedSelf, target.OwnerSeat, target.Id, target.CardId);
    }

    /// <summary>英雄受到伤害前结算减伤陷阱（魔术师防护），返回修正后的伤害值。</summary>
    public int ApplyHeroDamageTraps(GameState state, Entity hero, int amount, List<GameEvent> events)
    {
        var owner = state.Players[hero.OwnerSeat];
        if (!owner.IsAlive || amount <= 0) return amount;

        var traps = new List<Entity>();
        for (int slot = 0; slot < owner.SpellSlots.Length; slot++)
        {
            int sid = owner.SpellSlots[slot];
            if (sid == 0) continue;
            var trap = state.GetEntity(sid);
            if (_engine.CanTrapTrigger(state, trap)) traps.Add(trap);
        }
        traps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        for (int i = 0; i < traps.Count && amount > 0; i++)
        {
            var trap = traps[i];
            if (trap.Zone != Zone.SpellZone || !_engine.CanTrapTrigger(state, trap)) continue;
            var effects = _engine.GetEffects(state, trap);
            bool matches = false;
            int reduction = 4;
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(Trigger.TrapHeroDamaged)) continue;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op == ActionOp.Script && act.Name == "MagicianProtection")
                    {
                        matches = true;
                        reduction = act.Amount?.Base ?? 4;
                    }
                }
            }
            if (!matches) continue;

            ConsumeTrap(state, owner, trap, events);
            bool hasSpellcaster = ResolveEntities(state,
                new SelectorDef { Side = Side.Friendly, Zone = ZoneFilter.Board, Tribe = "Spellcaster" },
                owner.Seat).Count > 0;
            amount = hasSpellcaster ? 0 : Math.Max(0, amount - reduction);
        }
        return amount;
    }

    public void OnMinionSummoned(GameState state, Entity summoned, List<GameEvent> events)
    {
        // 龙战士：本随从召唤时不会触发陷阱（但被动「暴走」之类的登场效果仍然生效）
        if (!_engine.GetCardDef(summoned.CardId).TrapProof)
            TriggerMinionSummonedTraps(state, summoned, events);

        // 被动：双方随从登场时（暴走：双方随从登场受到 1 点伤害）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var passives = _engine.GetPassiveHeroPowerEffects(p);
            if (passives.Count == 0) continue;
            EnqueueEffectsForTrigger(state, passives, Trigger.OnAnyMinionSummoned, p.Seat, p.HeroEntityId, p.HeroId,
                chosenTargetId: summoned.Id, events: events);
        }

        // 后场地标/护符监听「任意随从登场」（星遗物刻印的伤痕）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var sp = state.Players[s];
            if (!sp.IsAlive) continue;
            for (int slot = 0; slot < sp.SpellSlots.Length; slot++)
            {
                int sid = sp.SpellSlots[slot];
                if (sid == 0) continue;
                var back = state.GetEntity(sid);
                EnqueueEffectsForTrigger(state, _engine.GetEffects(state, back), Trigger.OnAnyMinionSummoned,
                    sp.Seat, back.Id, back.CardId, chosenTargetId: summoned.Id, events: events);
            }
        }

        // 己方召唤机械随从：机动要塞铁堡垒
        if (_engine.GetCardDef(summoned.CardId).HasTribe("Mech"))
            TriggerTrapForEvent(state, summoned.OwnerSeat, Trigger.TrapFriendlyMechSummoned, summoned.Id, events);
    }

    /// <summary>随从登场触发对手盖伏的「落穴」类陷阱。</summary>
    private void TriggerMinionSummonedTraps(GameState state, Entity summoned, List<GameEvent> events)
    {
        var traps = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var player = state.Players[s];
            if (!player.IsAlive) continue;
            for (int slot = 0; slot < player.SpellSlots.Length; slot++)
            {
                int id = player.SpellSlots[slot];
                if (id == 0) continue;
                var trap = state.GetEntity(id);
                if (_engine.CanTrapTrigger(state, trap)) traps.Add(trap);
            }
        }
        traps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));
        // EnqueueEffectsForTrigger 的 front 插入保持各陷阱的上场先后。
        int oldQueueCount = state.ActionQueue.Count;
        for (int i = 0; i < traps.Count; i++)
        {
            var trap = traps[i];
            if (!_engine.CanTrapTrigger(state, trap)) continue;
            var effects = _engine.GetEffects(state, trap);
            bool matches = false;
            for (int ei = 0; ei < effects.Count; ei++)
                if (effects[ei].Trigger.Contains(Trigger.TrapMinionSummoned))
                {
                    var context = new QueuedAction
                    {
                        Action = new ActionDef { Op = ActionOp.Prevent }, OwnerSeat = trap.OwnerSeat,
                        SourceEntityId = trap.Id, SourceCardId = trap.CardId, ChosenTargetId = summoned.Id,
                    };
                    if (EvaluateCondition(state, effects[ei].Condition, context)) { matches = true; break; }
                }
            if (!matches || trap.Zone != Zone.SpellZone) continue;
            ConsumeTrap(state, state.Players[trap.OwnerSeat], trap, events);
            EnqueueEffectsForTrigger(state, effects, Trigger.TrapMinionSummoned, trap.OwnerSeat, trap.Id, trap.CardId, chosenTargetId: summoned.Id);
        }
        if (state.ActionQueue.Count > oldQueueCount && oldQueueCount > 0)
        {
            var triggered = state.ActionQueue.GetRange(oldQueueCount, state.ActionQueue.Count - oldQueueCount);
            state.ActionQueue.RemoveRange(oldQueueCount, triggered.Count);
            state.ActionQueue.InsertRange(0, triggered);
        }
    }

    // ======================== 攻击前陷阱拦截（魔法筒 / 反射镜力） ========================

    public void ResolvePreAttackTraps(GameState state, Entity attacker, ref int targetId, out bool damagePrevented, List<GameEvent> events)
    {
        damagePrevented = false;
        // 龙战士：本随从攻击时不会触发陷阱（英雄攻击不受影响）
        if (attacker.Zone == Zone.Board && _engine.GetCardDef(attacker.CardId).TrapProof) return;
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
                if (_engine.CanTrapTrigger(state, se))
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
            if (!_engine.CanTrapTrigger(state, trap)) continue;
            var trapOwner = state.Players[trap.OwnerSeat];
            var trapDef = _engine.GetCardDef(trap.CardId);

            var trapEffects = _engine.GetEffects(state, trap);
            for (int ei = 0; ei < trapEffects.Count; ei++)
            {
                var eff = trapEffects[ei];

                // 1. 敌方随从攻击时（如魔法筒、炸裂装甲）；英雄挥动武器攻击不触发“随从攻击”陷阱
                if (eff.Trigger.Contains(Trigger.TrapEnemyMinionAttacks) && attacker.Zone == Zone.Board)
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

                        ConsumeTrap(state, trapOwner, trap, events);
                        int oldTarget = targetId;
                        targetId = redirectPool[state.Rng.NextInt(redirectPool.Count)].Id;
                        events.Add(new AttackRedirectedEvt(attacker.Id, oldTarget, targetId));
                        break;
                    }

                    // 轮盘蜘蛛：6 格等概率转盘，结果全部作用于发起攻击的敌方随从
                    if (eff.Actions.Count == 1 && eff.Actions[0].Op == ActionOp.Script && eff.Actions[0].Name == "RouletteSpider")
                    {
                        ConsumeTrap(state, trapOwner, trap, events);
                        int roll = state.Rng.NextInt(6);
                        string[] spiderLabels = { "攻击者 +2 攻击", "攻击者 +2 生命", "攻击者 -2 攻击", "攻击者 -2 生命", "攻击转移", "攻击者被消灭" };
                        events.Add(new WheelSpunEvt(trapOwner.Seat, roll, spiderLabels[roll], "轮盘蜘蛛"));
                        switch (roll)
                        {
                            case 0: AddRouletteBuff(state, attacker, trapDef.Id, 2, 0, events); break;
                            case 1: AddRouletteBuff(state, attacker, trapDef.Id, 0, 2, events); break;
                            case 2: AddRouletteBuff(state, attacker, trapDef.Id, -2, 0, events); break;
                            case 3: AddRouletteBuff(state, attacker, trapDef.Id, 0, -2, events); break;
                            case 4:
                            {
                                int rouletteCurTarget = targetId;
                                var pool = ResolveEntities(state,
                                    new SelectorDef { Side = Side.Any, Kind = TargetKind.Character },
                                    trapOwner.Seat, sourceEntityId: attacker.Id);
                                pool.RemoveAll(c => c.Id == attacker.Id || c.Id == rouletteCurTarget || c.IsDestroyed
                                    || _engine.HasKeyword(state, c, KeywordFlags.Immune));
                                if (pool.Count > 0)
                                {
                                    int old = targetId;
                                    targetId = pool[state.Rng.NextInt(pool.Count)].Id;
                                    events.Add(new AttackRedirectedEvt(attacker.Id, old, targetId));
                                }
                                break;
                            }
                            case 5:
                                attacker.IsDestroyed = true;
                                events.Add(new DestroyedEvt(attacker.Id));
                                break;
                        }
                        break;
                    }

                    ConsumeTrap(state, trapOwner, trap, events);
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
                                ChosenTargetId = attacker.Id,
                                AttackerAttackVar = atkVal,
                            }, events);
                        }
                    }
                    break;
                }

                // 2. 你的英雄受到攻击时（如神圣防护罩-反射镜力-）
                if (eff.Trigger.Contains(Trigger.TrapHeroAttacked) && targetId == trapOwner.HeroEntityId)
                {
                    ConsumeTrap(state, trapOwner, trap, events);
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

    /// <summary>我方随从被对手消灭时触发的陷阱（如天之冥福）。</summary>
    public void TriggerFriendlyMinionDestroyedByEnemyTraps(GameState state, int deadOwnerSeat, List<GameEvent> events)
    {
        var deadOwner = state.Players[deadOwnerSeat];
        if (!deadOwner.IsAlive) return;

        var traps = new List<Entity>();
        for (int slot = 0; slot < deadOwner.SpellSlots.Length; slot++)
        {
            int sid = deadOwner.SpellSlots[slot];
            if (sid == 0) continue;
            var trap = state.GetEntity(sid);
            if (_engine.CanTrapTrigger(state, trap))
                traps.Add(trap);
        }
        traps.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        for (int i = 0; i < traps.Count; i++)
        {
            var trap = traps[i];
            if (trap.Zone != Zone.SpellZone || !_engine.CanTrapTrigger(state, trap)) continue;
            var effects = _engine.GetEffects(state, trap);
            bool matches = false;
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(Trigger.TrapFriendlyMinionDestroyedByEnemy)) continue;
                var context = new QueuedAction
                {
                    Action = new ActionDef { Op = ActionOp.Prevent },
                    OwnerSeat = trap.OwnerSeat,
                    SourceEntityId = trap.Id,
                    SourceCardId = trap.CardId,
                };
                if (!EvaluateCondition(state, eff.Condition, context)) continue;

                // 避免在敌方完全没有任何可破坏目标时白白空发陷阱
                bool anyExecutable = false;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op == ActionOp.Destroy && act.Target != null)
                    {
                        if (ResolveEntities(state, act.Target, trap.OwnerSeat, trap.Id).Count > 0)
                        {
                            anyExecutable = true;
                            break;
                        }
                    }
                    else
                    {
                        anyExecutable = true;
                        break;
                    }
                }
                if (anyExecutable) { matches = true; break; }
            }
            if (!matches) continue;
            ConsumeTrap(state, deadOwner, trap, events);
            EnqueueEffectsForTrigger(state, effects, Trigger.TrapFriendlyMinionDestroyedByEnemy, deadOwnerSeat, trap.Id, trap.CardId);
        }
    }

    /// <summary>轮盘蜘蛛的数值结果：直接给攻击随从挂一条永久附魔。</summary>
    private static void AddRouletteBuff(GameState state, Entity target, string sourceCardId, int atk, int hp, List<GameEvent> events)
    {
        target.Enchantments.Add(new Enchantment
        {
            Id = state.NextEnchantmentId++,
            SourceCardId = sourceCardId,
            AtkDelta = atk,
            HpDelta = hp,
        });
        events.Add(new BuffedEvt(target.Id, atk, hp));
    }

    private void ConsumeTrap(GameState state, PlayerState trapOwner, Entity trap, List<GameEvent> events)
    {
        int oldSlot = trap.SlotIndex;
        if (oldSlot >= 0 && oldSlot < trapOwner.SpellSlots.Length && trapOwner.SpellSlots[oldSlot] == trap.Id)
            trapOwner.SpellSlots[oldSlot] = 0;
        _engine.ApplyZoneTransitionRule(state, trap, Zone.SpellZone, Zone.Graveyard);
        trap.SlotIndex = -1;
        trapOwner.Graveyard.Add(trap.Id);
        trapOwner.Metrics.TrapsTriggered++;
        events.Add(new TrapTriggeredEvt(trapOwner.Seat, trap.Id, trap.CardId, oldSlot));

        // 神器「陷阱大师」：你的陷阱触发时，对随机敌人造成 3 点法术伤害
        if (_engine.HasRelic(state, trapOwner.Seat, RelicEffectKind.TrapMaster))
        {
            var victim = PickRandomEnemyCharacter(state, trapOwner.Seat);
            if (victim != null)
            {
                events.Add(new RelicTriggeredEvt(trapOwner.Seat, "R-14"));
                int dmg = 3 + _engine.GetSpellDamage(state, trapOwner.Seat);
                _engine.DealDamage(state, victim, dmg, events, trap, trapOwner.Seat);
            }
        }
    }

    /// <summary>在敌方阵营（英雄 + 场上随从）中随机取一个仍存活的目标。</summary>
    private Entity? PickRandomEnemyCharacter(GameState state, int seat)
    {
        int myTeam = state.Players[seat].Team;
        var candidates = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            var hero = state.TryGetEntity(ep.HeroEntityId);
            if (hero != null && !hero.IsDestroyed) candidates.Add(hero);
            for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
            {
                int mid = ep.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.TryGetEntity(mid);
                if (m == null || m.IsDestroyed) continue;
                if (_engine.GetHealth(state, m) <= 0) continue;
                candidates.Add(m);
            }
        }
        if (candidates.Count == 0) return null;
        return candidates[state.Rng.NextInt(candidates.Count)];
    }
}
