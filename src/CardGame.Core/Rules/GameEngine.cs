using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;

namespace CardGame.Core.Rules;

public sealed record SeatSetup(int Seat, int Team, string HeroId, IReadOnlyList<string> DeckCardIds, IReadOnlyList<string>? ExtraDeckCardIds = null);

/// <summary>
/// 确定性核心规则引擎（M1 完整规则 + M2 效果队列、DSL、陷阱/护符触发、发现/选牌弃置、英雄技能）。
/// 所有状态演进通过 Apply(state, cmd) 完成，返回表现层所需的 GameEvent 序列。
/// </summary>
public sealed class GameEngine
{
    private static readonly CardDef CoinDef = new()
    {
        Id = RulesConfig.CoinCardId,
        Name = "幸运币",
        Type = CardType.Spell,
        SpellKind = SpellKind.Normal,
        Rarity = Rarity.Common,
        Cost = 0,
        Text = "在本回合中，获得一个法力水晶。",
        Collectible = false,
    };

    public CardDatabase Db { get; }
    public EffectExecutor Effects { get; }

    public GameEngine(CardDatabase db)
    {
        Db = db;
        Effects = new EffectExecutor(this);
    }

    public CardDef GetCardDef(string cardId) =>
        cardId == RulesConfig.CoinCardId ? CoinDef : Db.Get(cardId);

    // ======================== 对局初始化 ========================

    public static GameState Create1v1(CardDatabase db, ulong seed, string hero0, IReadOnlyList<string> deck0, string hero1, IReadOnlyList<string> deck1, RulesConfig? config = null, IReadOnlyList<string>? extraDeck0 = null, IReadOnlyList<string>? extraDeck1 = null) =>
        CreateGame(db, seed, new[]
        {
            new SeatSetup(0, 0, hero0, deck0, extraDeck0),
            new SeatSetup(1, 1, hero1, deck1, extraDeck1),
        }, config);

    public static GameState Create2v2(
        CardDatabase db, ulong seed,
        string hero0, IReadOnlyList<string> deck0,
        string hero1, IReadOnlyList<string> deck1,
        string hero2, IReadOnlyList<string> deck2,
        string hero3, IReadOnlyList<string> deck3,
        RulesConfig? config = null) =>
        CreateGame(db, seed, new[]
        {
            new SeatSetup(0, 0, hero0, deck0),
            new SeatSetup(1, 1, hero1, deck1),
            new SeatSetup(2, 0, hero2, deck2),
            new SeatSetup(3, 1, hero3, deck3),
        }, config);

    public static GameState CreateGame(CardDatabase db, ulong seed, IReadOnlyList<SeatSetup> seats, RulesConfig? config = null)
    {
        var cfg = config ?? new RulesConfig();
        if (seats.Count is not (2 or 4))
            throw new ArgumentException("仅支持 1v1 (2人) 或 2v2 (4人)", nameof(seats));

        var players = new PlayerState[seats.Count];
        for (int i = 0; i < seats.Count; i++)
        {
            var s = seats[i];
            if (s.Seat != i) throw new ArgumentException("座位索引必须从 0 连续递增", nameof(seats));
            players[i] = new PlayerState(cfg.MinionSlots, cfg.SpellSlots)
            {
                Seat = s.Seat,
                Team = s.Team,
                HeroId = s.HeroId,
            };
        }

        var state = new GameState(cfg, seed, players);
        var engine = new GameEngine(db);

        for (int i = 0; i < seats.Count; i++)
        {
            var p = players[i];
            var heroDef = db.GetHero(p.HeroId);
            var hero = state.CreateEntity(heroDef.Id, p.Seat, Zone.HeroZone);
            hero.BaseHp = heroDef.Health > 0 ? heroDef.Health : cfg.HeroHealth;
            p.HeroEntityId = hero.Id;

            foreach (var cardId in seats[i].DeckCardIds)
            {
                var def = engine.GetCardDef(cardId);
                var ent = engine.CreateCardEntity(state, def, p.Seat, Zone.Deck);
                p.Deck.Add(ent.Id);
            }
            state.Rng.Shuffle(p.Deck);
            if (seats[i].ExtraDeckCardIds is { } extraDeck)
            {
                if (extraDeck.Count > cfg.ExtraDeckSize) throw new ArgumentException("额外卡组超出容量", nameof(seats));
                foreach (var cardId in extraDeck)
                {
                    var def = engine.GetCardDef(cardId);
                    if (!def.IsFusion) throw new ArgumentException("额外卡组只能包含融合随从", nameof(seats));
                    p.ExtraDeck.Add(engine.CreateCardEntity(state, def, p.Seat, Zone.ExtraDeck).Id);
                }
            }
        }

        // 2v2 共享生命：同队英雄生命上限相加并共享（30 + 30 = 60）
        if (seats.Count == 4 && cfg.SharedTeamHealthIn2v2)
        {
            for (int team = 0; team <= 1; team++)
            {
                int sumHp = 0;
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Team == team) sumHp += state.GetEntity(players[i].HeroEntityId).BaseHp;
                for (int i = 0; i < players.Length; i++)
                    if (players[i].Team == team) state.GetEntity(players[i].HeroEntityId).BaseHp = sumHp;
            }
        }

        var initEvts = new List<GameEvent>();
        for (int i = 0; i < players.Length; i++)
        {
            int count = players[i].Team == 0 ? cfg.FirstTeamStartHand : cfg.SecondTeamStartHand;
            for (int c = 0; c < count; c++)
                engine.DrawOneCard(state, players[i], initEvts);
        }

        state.Phase = GamePhase.Mulligan;
        state.CurrentTeam = 0;
        return state;
    }

    public Entity CreateCardEntity(GameState state, CardDef def, int ownerSeat, Zone zone)
    {
        var ent = state.CreateEntity(def.Id, ownerSeat, zone);
        ent.BaseCost = def.Cost;
        ent.BaseAtk = def.Attack ?? 0;
        ent.BaseHp = def.Health ?? 0;
        ent.Durability = def.Durability ?? 0;
        ent.Keywords = def.Keywords.ToFlags();
        return ent;
    }

    // ======================== 派生属性与光环实时计算 ========================

    public int GetAttack(GameState state, Entity e)
    {
        int atk = e.BaseAtk;
        for (int i = 0; i < e.Enchantments.Count; i++) atk += e.Enchantments[i].AtkDelta;
        return Math.Max(0, atk);
    }

    public int GetMaxHealth(GameState state, Entity e)
    {
        int hp = e.BaseHp;
        for (int i = 0; i < e.Enchantments.Count; i++) hp += e.Enchantments[i].HpDelta;
        return Math.Max(1, hp);
    }

    public int GetHealth(GameState state, Entity e) => GetMaxHealth(state, e) - e.Damage;

    public bool HasKeyword(GameState state, Entity e, KeywordFlags flag)
    {
        if ((e.Keywords & flag) != 0) return true;
        for (int i = 0; i < e.Enchantments.Count; i++)
            if ((e.Enchantments[i].GrantedKeywords & flag) != 0) return true;
        return false;
    }

    public IReadOnlyList<EffectDef> GetEffects(GameState state, Entity entity)
    {
        var definition = GetCardDef(entity.CardId);
        if (entity.InheritedCardIds.Count == 0) return definition.Effects;
        var effects = new List<EffectDef>(definition.Effects);
        foreach (var cardId in entity.InheritedCardIds) effects.AddRange(GetCardDef(cardId).Effects);
        return effects;
    }

    public int GetCost(GameState state, Entity cardEntity)
    {
        var def = GetCardDef(cardEntity.CardId);
        int cost = cardEntity.BaseCost;
        cost -= def.CostPerHandCard * state.Players[cardEntity.OwnerSeat].Hand.Count;
        foreach (var cardId in cardEntity.InheritedCardIds)
            cost -= GetCardDef(cardId).CostPerHandCard * state.Players[cardEntity.OwnerSeat].Hand.Count;
        for (int i = 0; i < cardEntity.Enchantments.Count; i++)
            cost += cardEntity.Enchantments[i].CostDelta;

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var mEnt = state.GetEntity(mid);
                if (mEnt.IsDestroyed || GetHealth(state, mEnt) <= 0) continue;
                var effects = GetEffects(state, mEnt);
                for (int ei = 0; ei < effects.Count; ei++)
                {
                    var eff = effects[ei];
                    if (!eff.Trigger.Contains(Trigger.Aura)) continue;
                    for (int ai = 0; ai < eff.Actions.Count; ai++)
                    {
                        var act = eff.Actions[ai];
                        if (act.Op != ActionOp.CostModifier || act.Amount == null) continue;
                        bool scopeMatch = act.Scope switch
                        {
                            Scope.Friendly => p.Seat == cardEntity.OwnerSeat,
                            Scope.Enemy => p.Team != state.Players[cardEntity.OwnerSeat].Team,
                            Scope.Both => true,
                            _ => false,
                        };
                        if (!scopeMatch) continue;
                        if (act.Filter?.Type is { } reqType && def.Type != reqType) continue;
                        if (act.Filter?.Tribe is { } reqTribe && !def.HasTribe(reqTribe)) continue;
                        cost += act.Amount.Base;
                    }
                }
            }
        }
        int minCost = cardEntity.IsEchoCopy ? Math.Min(state.Config.EchoMinCost, def.Cost) : 0;
        return Math.Max(minCost, cost);
    }

    public int GetSpellDamage(GameState state, int seat)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return 0;
        int bonus = 0;
        for (int i = 0; i < p.MinionSlots.Length; i++)
        {
            int mid = p.MinionSlots[i];
            if (mid == 0) continue;
            var mEnt = state.GetEntity(mid);
            if (mEnt.IsDestroyed || GetHealth(state, mEnt) <= 0) continue;
            var def = GetCardDef(mEnt.CardId);
            if (def.SpellDamage is { } sd) bonus += sd;
            foreach (var cardId in mEnt.InheritedCardIds) bonus += GetCardDef(cardId).SpellDamage ?? 0;
        }
        return bonus;
    }

    // ======================== 合法性校验与枚举 ========================

    public string? Validate(GameState state, GameCommand cmd)
    {
        if (state.Phase == GamePhase.GameOver) return "对局已结束";
        if (cmd.Seat < 0 || cmd.Seat >= state.Players.Length) return "无效座位";
        var p = state.Players[cmd.Seat];
        if (!p.IsAlive) return "该玩家英雄已阵亡";

        if (cmd is ConcedeCmd) return null;

        if (state.Phase == GamePhase.Mulligan)
        {
            if (cmd is not MulliganCmd m) return "当前处于起手换牌阶段";
            if (p.MulliganDone) return "已完成换牌";
            var seen = new HashSet<int>();
            foreach (int id in m.ReplaceEntityIds)
            {
                if (!seen.Add(id)) return "重复选择同一张手牌";
                if (!p.Hand.Contains(id)) return "换牌目标不在手牌中";
            }
            return null;
        }

        if (state.PendingChoice != null)
        {
            if (cmd is not ChooseCmd ch) return "当前有待处理的选择";
            if (ch.Seat != state.PendingChoice.Seat) return "不是需要做出选择的玩家";
            if (ch.OptionIndex < 0 || ch.OptionIndex >= state.PendingChoice.OptionCount) return "无效选项索引";
            return null;
        }

        if (p.Team != state.CurrentTeam) return "不是本队回合";
        if (p.TurnEnded) return "你已结束本回合";

        return cmd switch
        {
            EndTurnCmd => null,
            PlayCardCmd play => ValidatePlayCard(state, p, play),
            FusionSummonCmd fusion => ValidateFusionSummon(state, p, fusion),
            AttackCmd atk => ValidateAttack(state, p, atk),
            TradeCmd tr => ValidateTrade(state, p, tr),
            HeroPowerCmd hp => ValidateHeroPower(state, p, hp),
            _ => "当前阶段不允许该操作",
        };
    }

    private string? ValidatePlayCard(GameState state, PlayerState p, PlayCardCmd cmd)
    {
        if (!p.Hand.Contains(cmd.EntityId)) return "该牌不在手牌中";
        var ent = state.GetEntity(cmd.EntityId);
        var def = GetCardDef(ent.CardId);
        var cardEffects = GetEffects(state, ent);

        if (cmd.UseBurst)
        {
            if (def.Burst is not { } burstCost) return "该牌没有爆裂效果";
            if (p.Mana < burstCost) return "剩余法力不足以触发爆裂";
        }
        else
        {
            int cost = GetCost(state, ent);
            if (p.Mana < cost) return "法力值不足";
        }

        // 抉择索引检查
        var chooseOne = FindEffectWithTrigger(cardEffects, Trigger.ChooseOne);
        if (chooseOne != null)
        {
            int optCount = chooseOne.Options?.Count ?? 0;
            if (cmd.ChooseIndex < 0 || cmd.ChooseIndex >= optCount) return "无效抉择选项";
        }
        else if (cmd.ChooseIndex != 0)
        {
            return "该牌没有抉择选项";
        }

        if (def.Type == CardType.Minion)
        {
            if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.MinionSlots.Length) return "必须选择合法随从槽位";
            if (p.MinionSlots[cmd.SlotIndex] != 0) return "该随从槽位已被占用";

            // 战吼指向目标检查：有合法目标时必须选一个；无合法目标时允许裸下（TargetId == 0）
            var bcTarget = GetChosenTargetSelector(cardEffects, Trigger.Battlecry);
            if (bcTarget != null)
            {
                var valid = Effects.ResolveEntities(state, bcTarget, p.Seat, sourceEntityId: ent.Id, forPlayerTargeting: true);
                if (valid.Count > 0)
                {
                    if (!ContainsEntityId(valid, cmd.TargetId)) return "必须选择一个合法的登场目标";
                }
                else if (cmd.TargetId != 0)
                {
                    return "当前没有可选择的登场目标";
                }
            }
            else if (cmd.TargetId != 0)
            {
                return "该随从不需要指定目标";
            }
        }
        else if (def.Type == CardType.Spell)
        {
            if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
            {
                if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.SpellSlots.Length) return "陷阱/护符必须选择合法法术槽位";
                if (p.SpellSlots[cmd.SlotIndex] != 0) return "该法术槽位已被占用";
                if (def.SpellKind == SpellKind.Trap && state.Config.UniqueTrapByName)
                {
                    for (int i = 0; i < p.SpellSlots.Length; i++)
                    {
                        int sid = p.SpellSlots[i];
                        if (sid != 0 && state.GetEntity(sid).CardId == def.Id)
                            return "同名陷阱不能同时存在";
                    }
                }
                if (cmd.TargetId != 0) return "陷阱/护符打出时不指定目标";
            }
            else
            {
                var spTarget = GetChosenTargetSelector(def.Effects, Trigger.OnPlaySpell);
                if (spTarget != null)
                {
                    var valid = Effects.ResolveEntities(state, spTarget, p.Seat, sourceEntityId: ent.Id, forPlayerTargeting: true);
                    if (!ContainsEntityId(valid, cmd.TargetId)) return "必须选择合法的法术目标";
                }
                else if (cmd.TargetId != 0)
                {
                    return "该法术不需要指定目标";
                }
            }
        }

        return null;
    }

    private string? ValidateAttack(GameState state, PlayerState p, AttackCmd cmd)
    {
        var attacker = state.TryGetEntity(cmd.AttackerId);
        if (attacker == null || attacker.OwnerSeat != p.Seat || attacker.Zone != Zone.Board)
            return "攻击者不是你场上的随从";

        if (attacker.IsFrozen) return "被冻结的角色不能攻击";
        if (GetAttack(state, attacker) <= 0) return "攻击力为 0 不能攻击";

        int maxAttacks = HasKeyword(state, attacker, KeywordFlags.Windfury) ? 2 : 1;
        if (attacker.AttacksThisTurn >= maxAttacks) return "本回合攻击次数已用尽";

        bool hasCharge = HasKeyword(state, attacker, KeywordFlags.Charge);
        bool hasRush = HasKeyword(state, attacker, KeywordFlags.Rush);
        if (attacker.SummonedThisTurn && !hasCharge && !hasRush)
            return "本回合召唤的随从尚不能攻击";

        var target = state.TryGetEntity(cmd.TargetId);
        if (target == null) return "攻击目标不存在";
        if (target.Zone is not (Zone.Board or Zone.HeroZone)) return "目标不在可被攻击的区域";

        var targetOwner = state.Players[target.OwnerSeat];
        if (!targetOwner.IsAlive || targetOwner.Team == p.Team) return "只能攻击存活的敌方目标";
        if (HasKeyword(state, target, KeywordFlags.Immune)) return "免疫角色不能作为攻击目标";
        if (HasKeyword(state, target, KeywordFlags.Stealth)) return "潜行随从不能作为攻击目标";

        if (attacker.SummonedThisTurn && hasRush && !hasCharge && target.Zone == Zone.HeroZone)
            return "突袭随从在召唤当回合不能攻击英雄";

        if (!IsEffectiveTaunt(state, target) && HasAnyBlockingTaunt(state, p.Team, targetOwner.Seat))
            return "必须先攻击具有嘲讽的随从";

        return null;
    }

    private string? ValidateFusionSummon(GameState state, PlayerState p, FusionSummonCmd cmd)
    {
        if (!p.ExtraDeck.Contains(cmd.EntityId)) return "该融合牌不在你的额外卡组中";
        var fusion = state.GetEntity(cmd.EntityId);
        var definition = GetCardDef(fusion.CardId);
        if (!definition.IsFusion || definition.Type != CardType.Minion) return "该牌不是融合随从";
        if (cmd.MaterialIds == null || cmd.MaterialIds.Length != definition.FusionMaterials.Count) return "融合素材数量不符";
        var remaining = new List<string>(definition.FusionMaterials);
        var used = new HashSet<int>();
        foreach (int id in cmd.MaterialIds)
        {
            if (!used.Add(id)) return "不能重复使用同一个融合素材";
            var material = state.TryGetEntity(id);
            if (material == null || material.OwnerSeat != p.Seat || material.Zone != Zone.Board || material.IsDestroyed || GetHealth(state, material) <= 0)
                return "融合素材必须是你场上存活的随从";
            if (material.SlotIndex < 0 || material.SlotIndex >= p.MinionSlots.Length || p.MinionSlots[material.SlotIndex] != id)
                return "融合素材不在随从槽位中";
            if (!remaining.Remove(GetCardDef(material.CardId).Name)) return "融合素材不符合条件";
        }
        if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.MinionSlots.Length) return "必须选择合法随从槽位";
        int occupant = p.MinionSlots[cmd.SlotIndex];
        if (occupant != 0 && !used.Contains(occupant)) return "该随从槽位未被融合素材腾空";
        var effects = GetFusionEffects(state, fusion, cmd.MaterialIds);
        var choice = FindEffectWithTrigger(effects, Trigger.ChooseOne);
        if (cmd.ChooseIndex < 0 || cmd.ChooseIndex >= (choice?.Options?.Count ?? 1)) return "无效抉择选项";
        var selector = GetChosenTargetSelector(effects, Trigger.Battlecry);
        if (selector != null)
        {
            var targets = Effects.ResolveEntities(state, selector, p.Seat, fusion.Id, forPlayerTargeting: true);
            targets.RemoveAll(e => used.Contains(e.Id));
            if (targets.Count > 0 && !ContainsEntityId(targets, cmd.TargetId)) return "必须选择一个合法的登场目标";
            if (targets.Count == 0 && cmd.TargetId != 0) return "当前没有可选择的登场目标";
        }
        else if (cmd.TargetId != 0) return "该融合随从不需要指定目标";
        return null;
    }

    private IReadOnlyList<EffectDef> GetFusionEffects(GameState state, Entity fusion, IReadOnlyList<int> materialIds)
    {
        var effects = new List<EffectDef>(GetEffects(state, fusion));
        foreach (int id in materialIds) effects.AddRange(GetEffects(state, state.GetEntity(id)));
        return effects;
    }

    private string? ValidateTrade(GameState state, PlayerState p, TradeCmd cmd)
    {
        if (!p.Hand.Contains(cmd.EntityId)) return "该牌不在手牌中";
        var ent = state.GetEntity(cmd.EntityId);
        if (!HasKeyword(state, ent, KeywordFlags.Tradeable)) return "该牌不可交易";
        if (p.Mana < state.Config.TradeCost) return "法力不足以交易";
        if (p.Deck.Count == 0) return "牌库为空时不能交易";
        return null;
    }

    private string? ValidateHeroPower(GameState state, PlayerState p, HeroPowerCmd cmd)
    {
        if (p.HeroPowerUsedThisTurn) return "本回合已使用过英雄技能";
        var heroDef = Db.GetHero(p.HeroId);
        if (p.Mana < heroDef.HeroPower.Cost) return "法力不足以使用英雄技能";

        var hpTarget = GetChosenTargetSelector(heroDef.HeroPower.Effects, Trigger.HeroPower);
        if (hpTarget != null)
        {
            var valid = Effects.ResolveEntities(state, hpTarget, p.Seat, sourceEntityId: p.HeroEntityId, forPlayerTargeting: true);
            if (!ContainsEntityId(valid, cmd.TargetId)) return "英雄技能必须选择合法目标";
        }
        else if (cmd.TargetId != 0)
        {
            return "该英雄技能不需要指定目标";
        }
        return null;
    }

    private static EffectDef? FindEffectWithTrigger(IReadOnlyList<EffectDef> effects, Trigger t)
    {
        for (int i = 0; i < effects.Count; i++)
            if (effects[i].Trigger.Contains(t)) return effects[i];
        return null;
    }

    private static SelectorDef? GetChosenTargetSelector(IReadOnlyList<EffectDef> effects, Trigger t)
    {
        for (int i = 0; i < effects.Count; i++)
            if (effects[i].Trigger.Contains(t) && effects[i].Target?.Who == Who.Chosen)
                return effects[i].Target;
        return null;
    }

    private static bool HasActionOp(IReadOnlyList<EffectDef> effects, Trigger t, ActionOp op)
    {
        for (int i = 0; i < effects.Count; i++)
        {
            if (!effects[i].Trigger.Contains(t)) continue;
            for (int j = 0; j < effects[i].Actions.Count; j++)
                if (effects[i].Actions[j].Op == op) return true;
        }
        return false;
    }

    private static bool ContainsEntityId(List<Entity> list, int id)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].Id == id) return true;
        return false;
    }

    private bool IsEffectiveTaunt(GameState state, Entity e) =>
        e.Zone == Zone.Board && HasKeyword(state, e, KeywordFlags.Taunt) && !HasKeyword(state, e, KeywordFlags.Immune) && !HasKeyword(state, e, KeywordFlags.Stealth);

    private bool HasAnyBlockingTaunt(GameState state, int attackerTeam, int targetOwnerSeat)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == attackerTeam) continue;
            if (!state.Config.TauntProtectsWholeTeam && ep.Seat != targetOwnerSeat) continue;
            for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
            {
                int mid = ep.MinionSlots[slot];
                if (mid != 0 && IsEffectiveTaunt(state, state.GetEntity(mid))) return true;
            }
        }
        return false;
    }

    /// <summary>枚举指定座位当前所有合法命令（含目标、抉择、爆裂、发现/选牌弃置）。</summary>
    public List<GameCommand> GetLegalCommands(GameState state, int seat)
    {
        var list = new List<GameCommand>();
        if (state.Phase == GamePhase.GameOver || seat < 0 || seat >= state.Players.Length) return list;
        var p = state.Players[seat];
        if (!p.IsAlive) return list;

        if (state.Phase == GamePhase.Mulligan)
        {
            if (!p.MulliganDone) list.Add(new MulliganCmd(seat));
            return list;
        }

        if (state.PendingChoice != null)
        {
            if (state.PendingChoice.Seat == seat)
            {
                int optCount = state.PendingChoice.OptionCount;
                for (int i = 0; i < optCount; i++) list.Add(new ChooseCmd(seat, i));
            }
            return list;
        }

        if (p.Team != state.CurrentTeam || p.TurnEnded) return list;

        foreach (int id in p.ExtraDeck)
        {
            var definition = GetCardDef(state.GetEntity(id).CardId);
            AddFusionCommands(state, p, id, definition.FusionMaterials, 0, new List<int>(), list);
        }

        // 1. 手牌：出牌（含槽位、目标、抉择、爆裂）与交易
        for (int hi = 0; hi < p.Hand.Count; hi++)
        {
            int eid = p.Hand[hi];
            var ent = state.GetEntity(eid);
            var def = GetCardDef(ent.CardId);

            var cardEffects = GetEffects(state, ent);
            int chooseCount = FindEffectWithTrigger(cardEffects, Trigger.ChooseOne)?.Options?.Count ?? 1;
            bool[] burstModes = def.Burst.HasValue ? new[] { false, true } : new[] { false };

            foreach (bool burst in burstModes)
            {
                for (int ci = 0; ci < chooseCount; ci++)
                {
                    if (def.Type == CardType.Minion)
                    {
                        var bcTarget = GetChosenTargetSelector(cardEffects, Trigger.Battlecry);
                        var targetIds = GetCandidateTargetIds(state, bcTarget, p.Seat, ent.Id, allowZeroWhenEmpty: true);
                        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                        {
                            if (p.MinionSlots[slot] != 0) continue;
                            for (int ti = 0; ti < targetIds.Count; ti++)
                            {
                                var cmd = new PlayCardCmd(seat, eid, SlotIndex: slot, TargetId: targetIds[ti], ChooseIndex: ci, UseBurst: burst);
                                if (Validate(state, cmd) == null) list.Add(cmd);
                            }
                        }
                    }
                    else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
                    {
                        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
                        {
                            if (p.SpellSlots[slot] != 0) continue;
                            var cmd = new PlayCardCmd(seat, eid, SlotIndex: slot, ChooseIndex: ci, UseBurst: burst);
                            if (Validate(state, cmd) == null) list.Add(cmd);
                        }
                    }
                    else
                    {
                        var spTarget = GetChosenTargetSelector(def.Effects, Trigger.OnPlaySpell);
                        var targetIds = GetCandidateTargetIds(state, spTarget, p.Seat, ent.Id, allowZeroWhenEmpty: false);
                        for (int ti = 0; ti < targetIds.Count; ti++)
                        {
                            var cmd = new PlayCardCmd(seat, eid, TargetId: targetIds[ti], ChooseIndex: ci, UseBurst: burst);
                            if (Validate(state, cmd) == null) list.Add(cmd);
                        }
                    }
                }
            }

            var trade = new TradeCmd(seat, eid);
            if (Validate(state, trade) == null) list.Add(trade);
        }

        // 2. 随从攻击
        var enemyTargets = CollectPotentialEnemyTargets(state, p.Team);
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            for (int ti = 0; ti < enemyTargets.Count; ti++)
            {
                var cmd = new AttackCmd(seat, mid, enemyTargets[ti]);
                if (Validate(state, cmd) == null) list.Add(cmd);
            }
        }

        // 3. 英雄技能
        var heroDef = Db.GetHero(p.HeroId);
        var hpTarget = GetChosenTargetSelector(heroDef.HeroPower.Effects, Trigger.HeroPower);
        var hpTargets = GetCandidateTargetIds(state, hpTarget, p.Seat, p.HeroEntityId, allowZeroWhenEmpty: false);
        for (int ti = 0; ti < hpTargets.Count; ti++)
        {
            var hpCmd = new HeroPowerCmd(seat, hpTargets[ti]);
            if (Validate(state, hpCmd) == null) list.Add(hpCmd);
        }

        // 4. 结束回合
        list.Add(new EndTurnCmd(seat));
        return list;
    }

    private void AddFusionCommands(GameState state, PlayerState player, int fusionId, IReadOnlyList<string> requirements, int index, List<int> materialIds, List<GameCommand> commands)
    {
        if (index == requirements.Count)
        {
            var effects = GetFusionEffects(state, state.GetEntity(fusionId), materialIds);
            var selector = GetChosenTargetSelector(effects, Trigger.Battlecry);
            var targets = GetCandidateTargetIds(state, selector, player.Seat, fusionId, true);
            targets.RemoveAll(materialIds.Contains);
            if (targets.Count == 0) targets.Add(0);
            int choices = FindEffectWithTrigger(effects, Trigger.ChooseOne)?.Options?.Count ?? 1;
            for (int slot = 0; slot < player.MinionSlots.Length; slot++)
            {
                foreach (int target in targets)
                    for (int choice = 0; choice < choices; choice++)
                    {
                        var command = new FusionSummonCmd(player.Seat, fusionId, materialIds.ToArray(), slot, target, choice);
                        if (Validate(state, command) == null) commands.Add(command);
                    }
            }
            return;
        }
        for (int slot = 0; slot < player.MinionSlots.Length; slot++)
        {
            int id = player.MinionSlots[slot];
            if (id == 0 || materialIds.Contains(id)) continue;
            var entity = state.GetEntity(id);
            if (GetCardDef(entity.CardId).Name != requirements[index]) continue;
            // 相同素材的排列只枚举一次，保持所有不同素材组合都可选择。
            bool duplicateOrder = false;
            for (int earlier = 0; earlier < index; earlier++)
                if (requirements[earlier] == requirements[index] && materialIds[earlier] > id) duplicateOrder = true;
            if (duplicateOrder) continue;
            materialIds.Add(id);
            AddFusionCommands(state, player, fusionId, requirements, index + 1, materialIds, commands);
            materialIds.RemoveAt(materialIds.Count - 1);
        }
    }

    private List<int> GetCandidateTargetIds(GameState state, SelectorDef? sel, int ownerSeat, int sourceId, bool allowZeroWhenEmpty)
    {
        if (sel == null) return new List<int> { 0 };
        var matches = Effects.ResolveEntities(state, sel, ownerSeat, sourceEntityId: sourceId, forPlayerTargeting: true);
        if (matches.Count == 0)
            return allowZeroWhenEmpty ? new List<int> { 0 } : new List<int>();
        var ids = new List<int>(matches.Count);
        for (int i = 0; i < matches.Count; i++) ids.Add(matches[i].Id);
        return ids;
    }

    private static List<int> CollectPotentialEnemyTargets(GameState state, int myTeam)
    {
        var targets = new List<int>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var ep = state.Players[s];
            if (!ep.IsAlive || ep.Team == myTeam) continue;
            targets.Add(ep.HeroEntityId);
            for (int slot = 0; slot < ep.MinionSlots.Length; slot++)
                if (ep.MinionSlots[slot] != 0) targets.Add(ep.MinionSlots[slot]);
        }
        return targets;
    }

    // ======================== 命令执行 ========================

    public List<GameEvent> Apply(GameState state, GameCommand cmd)
    {
        string? err = Validate(state, cmd);
        if (err != null) throw new InvalidOperationException($"非法命令 ({cmd.GetType().Name}): {err}");

        var events = new List<GameEvent>();
        var p = state.Players[cmd.Seat];

        switch (cmd)
        {
            case ConcedeCmd:
                EliminatePlayer(state, p, events);
                CheckGameOver(state, events);
                break;

            case MulliganCmd m:
                ExecuteMulligan(state, p, m, events);
                return events;

            case ChooseCmd ch:
                Effects.ResolveChoice(state, ch.OptionIndex, events);
                Effects.RunQueue(state, events);
                break;

            case PlayCardCmd play:
                ExecutePlayCard(state, p, play, events);
                Effects.RunQueue(state, events);
                break;

            case FusionSummonCmd fusion:
                ExecuteFusionSummon(state, p, fusion, events);
                Effects.RunQueue(state, events);
                break;

            case AttackCmd atk:
                ExecuteAttack(state, atk, events);
                Effects.RunQueue(state, events);
                break;

            case TradeCmd tr:
                ExecuteTrade(state, p, tr, events);
                Effects.RunQueue(state, events);
                break;

            case HeroPowerCmd hp:
                ExecuteHeroPower(state, p, hp, events);
                Effects.RunQueue(state, events);
                break;

            case EndTurnCmd:
                ExecuteEndTurnForSeat(state, p, events);
                Effects.RunQueue(state, events);
                break;
        }

        if (state.Phase == GamePhase.Main && state.PendingChoice == null && AllTeamMembersEnded(state, state.CurrentTeam))
            AdvanceToNextTeamTurn(state, events);

        return events;
    }

    private void ExecuteMulligan(GameState state, PlayerState p, MulliganCmd cmd, List<GameEvent> events)
    {
        if (cmd.ReplaceEntityIds.Length > 0)
        {
            var setAside = new List<int>(cmd.ReplaceEntityIds.Length);
            foreach (int id in cmd.ReplaceEntityIds)
            {
                p.Hand.Remove(id);
                state.GetEntity(id).Zone = Zone.Deck;
                setAside.Add(id);
            }
            for (int i = 0; i < setAside.Count; i++)
                DrawOneCard(state, p, events);
            p.Deck.AddRange(setAside);
            state.Rng.Shuffle(p.Deck);
        }

        p.MulliganDone = true;
        events.Add(new MulliganCompletedEvt(p.Seat, cmd.ReplaceEntityIds.Length));

        bool allDone = true;
        for (int i = 0; i < state.Players.Length; i++)
            if (!state.Players[i].MulliganDone) allDone = false;

        if (allDone)
        {
            for (int i = 0; i < state.Players.Length; i++)
            {
                var pl = state.Players[i];
                if (pl.Team != 0 && pl.Hand.Count < state.Config.MaxHandSize)
                {
                    var coin = CreateCardEntity(state, CoinDef, pl.Seat, Zone.Hand);
                    pl.Hand.Add(coin.Id);
                    events.Add(new CardDrawnEvt(pl.Seat, coin.Id, CoinDef.Id));
                }
            }
            state.Phase = GamePhase.Main;
            state.CurrentTeam = 0;
            StartTeamTurn(state, 0, events);
        }
    }

    private void StartTeamTurn(GameState state, int team, List<GameEvent> events)
    {
        state.CurrentTeam = team;
        state.TurnNumber++;
        events.Add(new TurnStartedEvt(team, state.TurnNumber));

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team != team) continue;

            p.TurnEnded = false;
            p.PlayedElementalLastTurn = p.PlayedElementalThisTurn;
            p.PlayedElementalThisTurn = false;
            p.HeroPowerUsedThisTurn = false;
            p.MaxMana = Math.Min(state.Config.MaxMana, p.MaxMana + 1);
            p.OverloadLocked = p.OverloadNext;
            p.OverloadNext = 0;
            p.Mana = Math.Max(0, p.MaxMana - p.OverloadLocked);
            events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                m.SummonedThisTurn = false;
                m.AttacksThisTurn = 0;
            }

            // 护符耐久 -1，触发 OnAmuletTick（及归零时的 OnAmuletExpire）
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var se = state.GetEntity(sid);
                var sDef = GetCardDef(se.CardId);
                if (sDef.SpellKind != SpellKind.Amulet) continue;

                se.Durability--;
                events.Add(new AmuletTickedEvt(p.Seat, se.Id, se.Durability));
                Effects.EnqueueEffectsForTrigger(state, sDef.Effects, Trigger.OnAmuletTick, p.Seat, se.Id, sDef.Id);

                if (se.Durability <= 0)
                {
                    p.SpellSlots[slot] = 0;
                    se.Zone = Zone.Graveyard;
                    se.SlotIndex = -1;
                    p.Graveyard.Add(se.Id);
                    events.Add(new AmuletExpiredEvt(p.Seat, se.Id, slot));
                    Effects.EnqueueEffectsForTrigger(state, sDef.Effects, Trigger.OnAmuletExpire, p.Seat, se.Id, sDef.Id);
                }
            }

            // 场上随从回合开始触发
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.TurnStartSelf, p.Seat, m.Id, m.CardId);
            }

            DrawOneCard(state, p, events);
        }

        Effects.RunQueue(state, events);
        if (state.Phase == GamePhase.Main && state.PendingChoice == null && AllTeamMembersEnded(state, state.CurrentTeam))
            AdvanceToNextTeamTurn(state, events);
    }

    private void ExecutePlayCard(GameState state, PlayerState p, PlayCardCmd cmd, List<GameEvent> events)
    {
        var ent = state.GetEntity(cmd.EntityId);
        var def = GetCardDef(ent.CardId);

        int manaPaid = cmd.UseBurst ? def.Burst!.Value : GetCost(state, ent);
        p.Mana -= manaPaid;
        ent.PaidBurst = cmd.UseBurst;
        if (def.Overload is > 0) p.OverloadNext += def.Overload.Value;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

        p.Hand.Remove(ent.Id);
        bool hadStaticEcho = HasKeyword(state, ent, KeywordFlags.Echo);
        events.Add(new CardPlayedEvt(p.Seat, ent.Id, def.Id, manaPaid, cmd.UseBurst));
        if (def.HasTribe("Elemental")) p.PlayedElementalThisTurn = true;

        if (def.Type == CardType.Minion)
        {
            EffectExecutor.PlaceMinionIntoSlot(state, p, ent, cmd.SlotIndex, events);
            Effects.OnMinionSummoned(state, ent, events);

            // 登场 / 抉择 / 爆裂依次入队
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, ent), Trigger.Battlecry, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex);
            Effects.EnqueueChooseOne(state, GetEffects(state, ent), cmd.ChooseIndex, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId);
            if (cmd.UseBurst)
                Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.Burst, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex);
        }
        else if (def.Type == CardType.Spell)
        {
            if (def.Id != RulesConfig.CoinCardId)
                p.SpellsCastHistory.Add(def.Id);

            // 友方施放法术触发（如熟练的黑魔术师，按上场顺序入队）
            EnqueueFriendlySpellTriggers(state, p);

            if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
            {
                p.SpellSlots[cmd.SlotIndex] = ent.Id;
                ent.Zone = Zone.SpellZone;
                ent.SlotIndex = cmd.SlotIndex;
                ent.PlayOrder = state.NextPlayOrder++;
                if (def.SpellKind == SpellKind.Amulet) ent.Durability = def.Durability ?? 1;
                events.Add(new SpellPlacedEvt(p.Seat, ent.Id, def.Id, def.SpellKind.Value, cmd.SlotIndex));
            }
            else
            {
                if (def.Id == RulesConfig.CoinCardId)
                {
                    p.Mana = Math.Min(state.Config.MaxMana, p.Mana + 1);
                    events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));
                }

                ent.Zone = ent.IsEchoCopy ? Zone.Removed : Zone.Graveyard;
                ent.SlotIndex = -1;
                if (!ent.IsEchoCopy) p.Graveyard.Add(ent.Id);

                Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.OnPlaySpell, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId);
                Effects.EnqueueChooseOne(state, def.Effects, cmd.ChooseIndex, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId);
                if (cmd.UseBurst)
                    Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.Burst, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId);
            }
        }

        if (hadStaticEcho && p.Hand.Count < state.Config.MaxHandSize)
        {
            var echoCopy = CreateCardEntity(state, def, p.Seat, Zone.Hand);
            echoCopy.IsEchoCopy = true;
            p.Hand.Add(echoCopy.Id);
            events.Add(new EchoCreatedEvt(p.Seat, echoCopy.Id, def.Id));
        }
    }

    private void EnqueueFriendlySpellTriggers(GameState state, PlayerState p)
    {
        var boardMinions = new List<Entity>();
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            if (p.MinionSlots[slot] != 0) boardMinions.Add(state.GetEntity(p.MinionSlots[slot]));
        boardMinions.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        for (int i = 0; i < boardMinions.Count; i++)
        {
            var m = boardMinions[i];
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.OnSpellCastFriendly, p.Seat, m.Id, m.CardId);
        }
    }

    private void ExecuteFusionSummon(GameState state, PlayerState player, FusionSummonCmd cmd, List<GameEvent> events)
    {
        var fusion = state.GetEntity(cmd.EntityId);
        int attack = 0, health = 0;
        foreach (int id in cmd.MaterialIds)
        {
            var material = state.GetEntity(id);
            attack += GetAttack(state, material);
            health += GetHealth(state, material);
            fusion.InheritedKeywords |= material.Keywords;
            foreach (var enchantment in material.Enchantments) fusion.InheritedKeywords |= enchantment.GrantedKeywords;
            fusion.InheritedCardIds.Add(material.CardId);
            fusion.InheritedCardIds.AddRange(material.InheritedCardIds);
        }
        // 融合消耗只是区域移动，不发出死亡、离场触发或死亡历史。
        foreach (int id in cmd.MaterialIds)
        {
            var material = state.GetEntity(id);
            int slot = material.SlotIndex;
            player.MinionSlots[slot] = 0;
            material.Zone = Zone.Graveyard;
            material.SlotIndex = -1;
            player.Graveyard.Add(material.Id);
            events.Add(new FusionMaterialUsedEvt(player.Seat, material.Id, slot));
        }
        fusion.BaseAtk = attack;
        fusion.BaseHp = health;
        fusion.Damage = 0;
        fusion.Keywords |= fusion.InheritedKeywords;
        player.ExtraDeck.Remove(fusion.Id);
        EffectExecutor.PlaceMinionIntoSlot(state, player, fusion, cmd.SlotIndex, events);
        Effects.OnMinionSummoned(state, fusion, events);
        var effects = GetEffects(state, fusion);
        Effects.EnqueueEffectsForTrigger(state, effects, Trigger.Battlecry, player.Seat, fusion.Id, fusion.CardId, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex);
        Effects.EnqueueChooseOne(state, effects, cmd.ChooseIndex, player.Seat, fusion.Id, fusion.CardId, chosenTargetId: cmd.TargetId);
    }

    private void ExecuteAttack(GameState state, AttackCmd cmd, List<GameEvent> events)
    {
        var attacker = state.GetEntity(cmd.AttackerId);
        int actualTargetId = cmd.TargetId;
        attacker.AttacksThisTurn++;
        RemoveKeywordFlag(attacker, KeywordFlags.Stealth);
        events.Add(new AttackDeclaredEvt(attacker.Id, actualTargetId));

        // 攻击前陷阱结算（魔法筒改目标、神圣防护罩免疫并反伤）
        Effects.ResolvePreAttackTraps(state, attacker, ref actualTargetId, out bool prevented, events);

        if (!prevented
            && !attacker.IsDestroyed && GetHealth(state, attacker) > 0 && attacker.Zone == Zone.Board)
        {
            var target = state.TryGetEntity(actualTargetId);
            if (target != null && !target.IsDestroyed && GetHealth(state, target) > 0 && target.Zone is Zone.Board or Zone.HeroZone)
            {
                int atkDmg = GetAttack(state, attacker);
                int counterDmg = target.Zone == Zone.Board ? GetAttack(state, target) : 0;

                DealDamage(state, target, atkDmg, events, attacker);
                if (counterDmg > 0)
                    DealDamage(state, attacker, counterDmg, events, target);

                // 攻击后触发（如海马侠：该随从攻击后，抽一张龙牌）
                var atkDef = GetCardDef(attacker.CardId);
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, attacker), Trigger.AfterSelfAttack, attacker.OwnerSeat, attacker.Id, atkDef.Id, chosenTargetId: target.Id);
            }
        }
    }

    private void ExecuteTrade(GameState state, PlayerState p, TradeCmd cmd, List<GameEvent> events)
    {
        var ent = state.GetEntity(cmd.EntityId);
        p.Mana -= state.Config.TradeCost;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

        p.Hand.Remove(ent.Id);
        int? drawnId = DrawOneCard(state, p, events);

        ent.Zone = Zone.Deck;
        ent.IsEchoCopy = false;
        p.Deck.Add(ent.Id);
        state.Rng.Shuffle(p.Deck);
        events.Add(new CardTradedEvt(p.Seat, ent.Id, drawnId));
    }

    private void ExecuteHeroPower(GameState state, PlayerState p, HeroPowerCmd cmd, List<GameEvent> events)
    {
        var heroDef = Db.GetHero(p.HeroId);
        p.Mana -= heroDef.HeroPower.Cost;
        p.HeroPowerUsedThisTurn = true;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));
        events.Add(new HeroPowerUsedEvt(p.Seat, cmd.TargetId));

        Effects.EnqueueEffectsForTrigger(state, heroDef.HeroPower.Effects, Trigger.HeroPower, p.Seat, p.HeroEntityId, heroDef.Id, chosenTargetId: cmd.TargetId);
    }

    private void ExecuteEndTurnForSeat(GameState state, PlayerState p, List<GameEvent> events)
    {
        p.TurnEnded = true;

        // 回合结束自身触发
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.TurnEndSelf, p.Seat, m.Id, m.CardId);
        }

        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int id = p.SpellSlots[slot];
            if (id == 0) continue;
            var spell = state.GetEntity(id);
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, spell), Trigger.TurnEndSelf, p.Seat, id, spell.CardId);
        }

        // 回响临时牌消失
        for (int i = p.Hand.Count - 1; i >= 0; i--)
        {
            var he = state.GetEntity(p.Hand[i]);
            if (he.IsEchoCopy)
            {
                p.Hand.RemoveAt(i);
                he.Zone = Zone.Removed;
                events.Add(new EchoExpiredEvt(p.Seat, he.Id));
            }
        }

        // 本回合临时附魔到期
        ExpireTemporaryEnchantments(state.GetEntity(p.HeroEntityId));
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            if (p.MinionSlots[slot] != 0) ExpireTemporaryEnchantments(state.GetEntity(p.MinionSlots[slot]));

        // 冻结解除
        TryUnfreezeAtTurnEnd(state, state.GetEntity(p.HeroEntityId), events);
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            if (p.MinionSlots[slot] != 0) TryUnfreezeAtTurnEnd(state, state.GetEntity(p.MinionSlots[slot]), events);

        events.Add(new TurnEndedEvt(p.Seat));
    }

    private static void ExpireTemporaryEnchantments(Entity e) =>
        e.Enchantments.RemoveAll(enc => enc.TemporaryThisTurn);

    private void TryUnfreezeAtTurnEnd(GameState state, Entity e, List<GameEvent> events)
    {
        if (!e.IsFrozen) return;
        if (e.FrozenAfterExhausted)
        {
            e.FrozenAfterExhausted = false;
            return;
        }
        bool couldActThisTurn = !e.SummonedThisTurn
            || HasKeyword(state, e, KeywordFlags.Rush)
            || HasKeyword(state, e, KeywordFlags.Charge);
        if (couldActThisTurn)
        {
            e.IsFrozen = false;
            events.Add(new UnfrozenEvt(e.Id));
        }
    }

    private static bool AllTeamMembersEnded(GameState state, int team)
    {
        for (int i = 0; i < state.Players.Length; i++)
        {
            var p = state.Players[i];
            if (p.Team == team && p.IsAlive && !p.TurnEnded) return false;
        }
        return true;
    }

    private void AdvanceToNextTeamTurn(GameState state, List<GameEvent> events)
    {
        int nextTeam = 1 - state.CurrentTeam;
        StartTeamTurn(state, nextTeam, events);
    }

    // ======================== 抽牌 / 伤害 / 冻结 / 死亡与亡语 ========================

    public int? DrawOneCard(GameState state, PlayerState p, List<GameEvent> events)
    {
        if (!p.IsAlive) return null;
        if (p.Deck.Count == 0)
        {
            p.FatigueCounter++;
            events.Add(new FatigueEvt(p.Seat, p.FatigueCounter));
            DealDamage(state, state.GetEntity(p.HeroEntityId), p.FatigueCounter, events);
            return null;
        }

        int topId = p.Deck[0];
        p.Deck.RemoveAt(0);
        var ent = state.GetEntity(topId);

        if (p.Hand.Count >= state.Config.MaxHandSize)
        {
            ent.Zone = Zone.Graveyard;
            p.Graveyard.Add(ent.Id);
            events.Add(new CardBurnedEvt(p.Seat, ent.Id, ent.CardId));
            return null;
        }

        ent.Zone = Zone.Hand;
        p.Hand.Add(ent.Id);
        events.Add(new CardDrawnEvt(p.Seat, ent.Id, ent.CardId));
        return ent.Id;
    }

    public void DealDamage(GameState state, Entity target, int amount, List<GameEvent> events, Entity? source = null)
    {
        if (amount <= 0) return;
        if (HasKeyword(state, target, KeywordFlags.Immune)) return;

        if (HasKeyword(state, target, KeywordFlags.DivineShield))
        {
            RemoveKeywordFlag(target, KeywordFlags.DivineShield);
            events.Add(new DivineShieldPoppedEvt(target.Id));
            return;
        }

        int armorAbsorbed = Math.Min(target.Armor, amount);
        target.Armor -= armorAbsorbed;
        int hpDamage = amount - armorAbsorbed;
        target.Damage += hpDamage;
        SyncSharedTeamHeroPool(state, target);
        events.Add(new DamagedEvt(target.Id, amount, armorAbsorbed, hpDamage));
        if (source != null && HasKeyword(state, source, KeywordFlags.Deathtouch) && target.Zone == Zone.Board)
        {
            target.IsDestroyed = true;
            events.Add(new DestroyedEvt(target.Id));
        }
        if (source != null && HasKeyword(state, source, KeywordFlags.Lifesteal))
        {
            var hero = state.GetEntity(state.Players[source.OwnerSeat].HeroEntityId);
            int healed = Math.Min(hero.Damage, amount);
            if (healed > 0)
            {
                hero.Damage -= healed;
                SyncSharedTeamHeroPool(state, hero);
                events.Add(new HealedEvt(hero.Id, healed));
            }
        }
    }

    public void SyncSharedTeamHeroPool(GameState state, Entity heroEntity)
    {
        if (heroEntity.Zone != Zone.HeroZone || state.Players.Length != 4 || !state.Config.SharedTeamHealthIn2v2)
            return;
        int team = state.Players[heroEntity.OwnerSeat].Team;
        for (int i = 0; i < state.Players.Length; i++)
        {
            if (state.Players[i].Team != team) continue;
            var mateHero = state.GetEntity(state.Players[i].HeroEntityId);
            mateHero.Damage = heroEntity.Damage;
            mateHero.Armor = heroEntity.Armor;
        }
    }

    public void FreezeEntity(GameState state, Entity target, List<GameEvent> events)
    {
        if (HasKeyword(state, target, KeywordFlags.Immune)) return;
        int maxAttacks = HasKeyword(state, target, KeywordFlags.Windfury) ? 2 : 1;
        var owner = state.Players[target.OwnerSeat];
        bool onOwnActiveTurn = owner.Team == state.CurrentTeam && !owner.TurnEnded;
        if (onOwnActiveTurn && target.AttacksThisTurn >= maxAttacks)
            target.FrozenAfterExhausted = true;
        target.IsFrozen = true;
        events.Add(new FrozenEvt(target.Id));
    }

    private static void RemoveKeywordFlag(Entity e, KeywordFlags flag)
    {
        e.Keywords &= ~flag;
        for (int i = 0; i < e.Enchantments.Count; i++)
            e.Enchantments[i].GrantedKeywords &= ~flag;
    }

    public void ProcessDeathsAndWin(GameState state, List<GameEvent> events)
    {
        var dyingMinions = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (m.IsDestroyed || GetHealth(state, m) <= 0) dyingMinions.Add(m);
            }
        }
        dyingMinions.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));

        for (int i = 0; i < dyingMinions.Count; i++)
        {
            var m = dyingMinions[i];
            var owner = state.Players[m.OwnerSeat];
            int oldSlot = m.SlotIndex;
            if (oldSlot >= 0 && oldSlot < owner.MinionSlots.Length && owner.MinionSlots[oldSlot] == m.Id)
                owner.MinionSlots[oldSlot] = 0;
            m.Zone = Zone.Graveyard;
            m.SlotIndex = -1;
            m.IsDestroyed = false;
            owner.Graveyard.Add(m.Id);
            state.DeadMinionCardIds.Add(m.CardId);
            events.Add(new EntityDiedEvt(m.Id, m.CardId, m.OwnerSeat, oldSlot));

            // 亡语按上场顺序依次入队，优先使用死亡随从原本的槽位（如青眼的少女亡语拉龙）
            if (owner.IsAlive)
            {
                var mDef = GetCardDef(m.CardId);
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.Deathrattle, m.OwnerSeat, m.Id, mDef.Id, preferredSlot: oldSlot);
            }
        }

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            var hero = state.GetEntity(p.HeroEntityId);
            if (hero.IsDestroyed || GetHealth(state, hero) <= 0)
                EliminatePlayer(state, p, events);
        }

        CheckGameOver(state, events);
    }

    private static void EliminatePlayer(GameState state, PlayerState p, List<GameEvent> events)
    {
        p.IsAlive = false;
        p.TurnEnded = true;
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            p.MinionSlots[slot] = 0;
            var m = state.GetEntity(mid);
            m.Zone = Zone.Removed;
            m.SlotIndex = -1;
        }
        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int sid = p.SpellSlots[slot];
            if (sid == 0) continue;
            p.SpellSlots[slot] = 0;
            var se = state.GetEntity(sid);
            se.Zone = Zone.Removed;
            se.SlotIndex = -1;
        }
        events.Add(new HeroEliminatedEvt(p.Seat));
    }

    private static void CheckGameOver(GameState state, List<GameEvent> events)
    {
        if (state.Phase == GamePhase.GameOver) return;
        bool team0Alive = false, team1Alive = false;
        for (int i = 0; i < state.Players.Length; i++)
        {
            if (!state.Players[i].IsAlive) continue;
            if (state.Players[i].Team == 0) team0Alive = true;
            else team1Alive = true;
        }

        if (!team0Alive && !team1Alive)
        {
            state.Phase = GamePhase.GameOver;
            state.WinningTeam = -1;
            events.Add(new GameOverEvt(-1));
        }
        else if (!team0Alive)
        {
            state.Phase = GamePhase.GameOver;
            state.WinningTeam = 1;
            events.Add(new GameOverEvt(1));
        }
        else if (!team1Alive)
        {
            state.Phase = GamePhase.GameOver;
            state.WinningTeam = 0;
            events.Add(new GameOverEvt(0));
        }
    }
}
