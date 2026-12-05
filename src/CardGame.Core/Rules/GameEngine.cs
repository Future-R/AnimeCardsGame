using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rogue;

namespace CardGame.Core.Rules;

public sealed record SeatSetup(
    int Seat,
    int Team,
    string HeroId,
    IReadOnlyList<string> DeckCardIds,
    IReadOnlyList<string>? ExtraDeckCardIds = null,
    int? HeroHealthOverride = null,
    IReadOnlyList<string>? RelicIds = null,
    IReadOnlyList<BattleSpecialRule>? SpecialRules = null,
    HeroPowerDef? HeroPowerOverride = null,
    string? DisplayNameOverride = null,
    string? HeroArtOverride = null);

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
        Art = "res://assets/cards/COIN.webp",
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
        cardId == RulesConfig.CoinCardId && !Db.TryGet(cardId, out _) ? CoinDef : Db.Get(cardId);

    // ======================== 对局初始化 ========================

    public static GameState Create1v1(CardDatabase db, ulong seed, string hero0, IReadOnlyList<string> deck0, string hero1, IReadOnlyList<string> deck1, RulesConfig? config = null, IReadOnlyList<string>? extraDeck0 = null, IReadOnlyList<string>? extraDeck1 = null, int? firstTeam = null) =>
        CreateGame(db, seed, new[]
        {
            new SeatSetup(0, 0, hero0, deck0, extraDeck0),
            new SeatSetup(1, 1, hero1, deck1, extraDeck1),
        }, config, firstTeam);

    public static GameState Create2v2(
        CardDatabase db, ulong seed,
        string hero0, IReadOnlyList<string> deck0,
        string hero1, IReadOnlyList<string> deck1,
        string hero2, IReadOnlyList<string> deck2,
        string hero3, IReadOnlyList<string> deck3,
        RulesConfig? config = null,
        int? firstTeam = null) =>
        CreateGame(db, seed, new[]
        {
            new SeatSetup(0, 0, hero0, deck0),
            new SeatSetup(1, 1, hero1, deck1),
            new SeatSetup(2, 0, hero2, deck2),
            new SeatSetup(3, 1, hero3, deck3),
        }, config, firstTeam);

    public static GameState CreateGame(CardDatabase db, ulong seed, IReadOnlyList<SeatSetup> seats, RulesConfig? config = null, int? firstTeam = null)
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
                CustomHeroPower = s.HeroPowerOverride,
                DisplayNameOverride = s.DisplayNameOverride,
                HeroArtOverride = s.HeroArtOverride,
            };
            if (s.RelicIds != null) players[i].RelicIds.AddRange(s.RelicIds);
            if (s.SpecialRules != null)
            {
                for (int ri = 0; ri < s.SpecialRules.Count; ri++)
                    players[i].SpecialRules.Add(s.SpecialRules[ri].Clone());
            }
        }

        int resolvedFirst = firstTeam is 0 or 1 ? firstTeam.Value : 0;
        var state = new GameState(cfg, seed, players) { FirstTeam = resolvedFirst };
        var engine = new GameEngine(db);

        for (int i = 0; i < seats.Count; i++)
        {
            var p = players[i];
            var heroDef = db.GetHero(p.HeroId);
            var hero = state.CreateEntity(heroDef.Id, p.Seat, Zone.HeroZone);
            int baseHp = seats[i].HeroHealthOverride ?? (heroDef.Health > 0 ? heroDef.Health : cfg.HeroHealth);
            // 神器「健壮」：决斗开始时，生命和上限变为两倍
            int doubleHpRelics = engine.CountRelics(state, p.Seat, RelicEffectKind.DoubleHeroHealth);
            for (int r = 0; r < doubleHpRelics; r++) baseHp *= 2;
            hero.BaseHp = baseHp;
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
                    if (!def.IsFusion && !def.IsLandmark) throw new ArgumentException("额外卡组只能包含融合随从或地标", nameof(seats));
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
        // 肉鸽 Boss/敌人专属开局规则（护甲、额外初始法力上限、开局自带随从）
        for (int i = 0; i < players.Length; i++)
        {
            var p = players[i];
            for (int ri = 0; ri < p.SpecialRules.Count; ri++)
            {
                var rule = p.SpecialRules[ri];
                switch (rule.Kind)
                {
                    case BattleSpecialRuleKind.StartArmor:
                        if (rule.Amount > 0) state.GetEntity(p.HeroEntityId).Armor += rule.Amount;
                        break;
                    case BattleSpecialRuleKind.StartMaxManaBonus:
                        if (rule.Amount > 0) p.MaxMana = Math.Min(cfg.MaxMana, p.MaxMana + rule.Amount);
                        break;
                    case BattleSpecialRuleKind.StartWithMinion:
                    {
                        var mDef = !string.IsNullOrEmpty(rule.CardId)
                            ? (db.TryGet(rule.CardId, out var found) ? found : null)
                            : (!string.IsNullOrEmpty(rule.CardName) ? db.FindByName(rule.CardName) : null);
                        if (mDef == null || mDef.Type != CardType.Minion) break;
                        int cnt = Math.Max(1, rule.Amount);
                        for (int k = 0; k < cnt; k++)
                        {
                            int slot = EffectExecutor.FindSummonSlot(p);
                            if (slot < 0) break;
                            var mEnt = engine.CreateCardEntity(state, mDef, p.Seat, Zone.Board);
                            EffectExecutor.PlaceMinionIntoSlot(state, p, mEnt, slot, initEvts);
                            mEnt.SummonedThisTurn = false;
                        }
                        break;
                    }
                }
            }
        }

        for (int i = 0; i < players.Length; i++)
        {
            int count = players[i].Team == state.FirstTeam ? cfg.FirstTeamStartHand : cfg.SecondTeamStartHand;
            for (int c = 0; c < count; c++)
                engine.DrawOneCard(state, players[i], initEvts);
        }

        // 开局按当前牌库张数记录共鸣状态（不触发“变为共鸣”效果）
        for (int i = 0; i < players.Length; i++)
            players[i].WasResonance = engine.IsResonance(state, players[i].Seat);

        // 神器「陷阱大师」：决斗开始时（决定先后手后、起手换牌前）发现一个陷阱并设置
        bool trapDiscoverTaken = false;
        for (int i = 0; i < players.Length; i++)
        {
            var p = players[i];
            if (!engine.HasRelic(state, p.Seat, RelicEffectKind.TrapMaster)) continue;

            var trapIds = new List<string>();
            for (int ci = 0; ci < db.All.Count; ci++)
            {
                var c = db.All[ci];
                if (c.Collectible && c.Type == CardType.Spell && c.SpellKind == SpellKind.Trap) trapIds.Add(c.Id);
            }
            if (trapIds.Count == 0) continue;
            state.Rng.Shuffle(trapIds);

            if (!trapDiscoverTaken)
            {
                trapDiscoverTaken = true;
                if (trapIds.Count > 3) trapIds.RemoveRange(3, trapIds.Count - 3);
                state.PendingChoice = new PendingChoice
                {
                    Kind = ChoiceKind.Discover,
                    Seat = p.Seat,
                    SourceEntityId = p.HeroEntityId,
                    SourceCardId = "R-14",
                    DiscoverAction = DiscoverThen.SetTrap,
                    DiscoverDefinition = new ActionDef { Op = ActionOp.Discover, Then = DiscoverThen.SetTrap },
                    OptionCardIds = trapIds,
                };
            }
            else
            {
                // 多人同持「陷阱大师」时，其余座位直接随机设置一张陷阱（开局只保留一个待选槽）
                var autoTrap = engine.CreateCardEntity(state, engine.GetCardDef(trapIds[0]), p.Seat, Zone.SpellZone);
                if (engine.Effects.PlaceTrapIntoSlot(state, p, autoTrap, initEvts))
                    autoTrap.PlacedTurnNumber = -1;
            }
        }

        state.Phase = GamePhase.Mulligan;
        state.CurrentTeam = state.FirstTeam;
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
        ent.BaseMultiStrike = Math.Max(1, def.MultiStrike ?? 1);
        return ent;
    }

    // ======================== 强化流转与复制继承 ========================

    private static int ZoneFlowRank(Zone z) => z switch
    {
        Zone.Deck or Zone.ExtraDeck => 0,
        Zone.Hand => 1,
        Zone.Board or Zone.SpellZone or Zone.Attached => 2,
        Zone.Graveyard => 3,
        _ => -1,
    };

    public static bool IsForwardOrLateralMove(Zone fromZone, Zone toZone)
    {
        int rFrom = ZoneFlowRank(fromZone);
        int rTo = ZoneFlowRank(toZone);
        if (rFrom < 0 || rTo < 0) return false;
        if (rFrom < rTo) return true; // 正向：牌库(0) → 手牌(1) → 战场(2) → 墓地(3)
        if (rFrom == rTo && rFrom is 1 or 2) return true; // 平级：手牌↔手牌、战场↔战场
        return false;
    }

    /// <summary>
    /// 强化流转核心规则：正向或平级移动完整保留所有增益/减益强化；
    /// 其余逆向移动在未显式指定 keepEnchantments 时清除所有强化。
    /// </summary>
    public void ApplyZoneTransitionRule(GameState state, Entity ent, Zone fromZone, Zone toZone, bool keepEnchantments = false)
    {
        bool preserve = keepEnchantments || IsForwardOrLateralMove(fromZone, toZone);
        if (preserve)
        {
            if (fromZone != toZone)
            {
                ent.Damage = 0;
                ent.IsFrozen = false;
                ent.FrozenAfterExhausted = false;
                ent.SummonedThisTurn = false;
                ent.AttacksThisTurn = 0;
                ent.IsDestroyed = false;
                ent.LastDestroyedBySeat = -1;
                if (toZone != Zone.SpellZone) ent.PlacedTurnNumber = -1;
            }
            ent.Zone = toZone;
            return;
        }

        var def = GetCardDef(ent.CardId);
        ent.Zone = toZone;
        ent.BaseCost = def.Cost;
        if (!def.IsFusion)
        {
            ent.BaseAtk = def.Attack ?? 0;
            ent.BaseHp = def.Health ?? 0;
            ent.InheritedKeywords = KeywordFlags.None;
            ent.InheritedMultiStrike = 1;
            ent.InheritedCardIds.Clear();
        }
        ent.Durability = def.Durability ?? 0;
        ent.Keywords = def.Keywords.ToFlags() | ent.InheritedKeywords;
        ent.BaseMultiStrike = Math.Max(1, def.MultiStrike ?? 1);
        ent.Enchantments.Clear();
        ent.Damage = 0;
        ent.Armor = 0;
        ent.IsFrozen = false;
        ent.FrozenAfterExhausted = false;
        ent.SummonedThisTurn = false;
        ent.AttacksThisTurn = 0;
        ent.IsDestroyed = false;
        ent.LastDestroyedBySeat = -1;
        ent.PaidBurst = false;
        ent.IsEchoCopy = false;
        ent.PlacedTurnNumber = -1;
    }

    /// <summary>「复制」不是移动而是创建，完整继承原实体身上的所有增益与减益强化。</summary>
    public Entity CloneCardEntityAsCopy(GameState state, Entity source, int ownerSeat, Zone targetZone)
    {
        var copy = state.CreateEntity(source.CardId, ownerSeat, targetZone);
        copy.BaseCost = source.BaseCost;
        copy.BaseAtk = source.BaseAtk;
        copy.BaseHp = source.BaseHp;
        copy.Durability = GetCardDef(source.CardId).Durability ?? source.Durability;
        copy.Keywords = source.Keywords;
        copy.InheritedKeywords = source.InheritedKeywords;
        copy.BaseMultiStrike = source.BaseMultiStrike;
        copy.InheritedMultiStrike = source.InheritedMultiStrike;
        copy.InheritedCardIds.AddRange(source.InheritedCardIds);
        for (int i = 0; i < source.Enchantments.Count; i++)
        {
            var srcEnc = source.Enchantments[i];
            copy.Enchantments.Add(new Enchantment
            {
                Id = state.NextEnchantmentId++,
                SourceCardId = srcEnc.SourceCardId,
                AtkDelta = srcEnc.AtkDelta,
                HpDelta = srcEnc.HpDelta,
                CostDelta = srcEnc.CostDelta,
                GrantedKeywords = srcEnc.GrantedKeywords,
                MultiStrike = srcEnc.MultiStrike,
                TemporaryThisTurn = srcEnc.TemporaryThisTurn,
            });
        }
        return copy;
    }

    // ======================== 派生属性与光环实时计算 ========================

    public int GetMaxAttacks(GameState state, Entity e)
    {
        if (state.ReplayStats is { } recorded) return recorded[e.Id - 1].MaxAttacks;
        int max = Math.Max(1, Math.Max(e.BaseMultiStrike, e.InheritedMultiStrike));
        if (HasKeyword(state, e, KeywordFlags.Windfury)) max = Math.Max(max, 2);
        for (int i = 0; i < e.Enchantments.Count; i++)
            if (e.Enchantments[i].MultiStrike > max) max = e.Enchantments[i].MultiStrike;
        if (GetArtoriaEquipmentCardId(state, e) == "MY-010") max = Math.Max(max, 2); // 彩蛋：湖中剑赋予 2 连击
        if (e.Zone == Zone.Board)
        {
            for (int i = 0; i < e.SupportIds.Count; i++)
            {
                var support = state.TryGetEntity(e.SupportIds[i]);
                if (support == null) continue;
                int ms = GetCardDef(support.CardId).Synergy?.MultiStrike ?? 0;
                if (ms > max) max = ms;
            }
        }
        return max;
    }

    public Entity? GetEquipment(GameState state, Entity host) =>
        host.EquipmentId > 0 ? state.TryGetEntity(host.EquipmentId) : null;

    /// <summary>
    /// 隐藏联动（彩蛋，不写入卡面与提示）：圣骑士 阿尔托莉雅装备石中剑（MY-005）获得守护，
    /// 装备湖中剑（MY-010）获得 2 连击。返回其装备卡 ID，未满足宿主条件时为 null。
    /// </summary>
    private string? GetArtoriaEquipmentCardId(GameState state, Entity e)
    {
        if (e.Zone != Zone.Board || e.CardId != "MY-008") return null;
        var equipment = GetEquipment(state, e);
        return equipment != null && equipment.Zone == Zone.Attached ? equipment.CardId : null;
    }

    public List<Entity> GetSupports(GameState state, Entity host)
    {
        var list = new List<Entity>(host.SupportIds.Count);
        for (int i = 0; i < host.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(host.SupportIds[i]);
            if (support != null) list.Add(support);
        }
        return list;
    }

    public bool HasTrample(GameState state, Entity e)
    {
        if (e.Zone != Zone.Board) return false;
        for (int i = 0; i < e.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(e.SupportIds[i]);
            if (support != null && GetCardDef(support.CardId).Synergy?.Trample == true) return true;
        }
        return false;
    }

    public bool HasIgnoreTaunt(GameState state, Entity e)
    {
        if (e.Zone != Zone.Board) return false;
        for (int i = 0; i < e.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(e.SupportIds[i]);
            if (support != null && GetCardDef(support.CardId).Synergy?.IgnoreTaunt == true) return true;
        }
        return false;
    }

    public bool HasImmuneWhileAttacking(GameState state, Entity e)
    {
        if (e.Zone != Zone.Board) return false;
        for (int i = 0; i < e.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(e.SupportIds[i]);
            if (support != null && GetCardDef(support.CardId).Synergy?.ImmuneWhileAttacking == true) return true;
        }
        return false;
    }

    public int GetEquipmentAttackBonus(GameState state, Entity e)
    {
        if (e.Zone is not (Zone.Board or Zone.HeroZone) || e.EquipmentId <= 0) return 0;
        var equipment = state.TryGetEntity(e.EquipmentId);
        return equipment != null && equipment.Zone == Zone.Attached ? equipment.BaseAtk : 0;
    }

    public int GetEquipmentHealthBonus(GameState state, Entity e)
    {
        if (e.Zone != Zone.Board || e.EquipmentId <= 0) return 0;
        var equipment = state.TryGetEntity(e.EquipmentId);
        return equipment != null && equipment.Zone == Zone.Attached ? equipment.Durability : 0;
    }

    public HeroPowerDef GetHeroPower(PlayerState p) =>
        p.CustomHeroPower ?? Db.GetHero(p.HeroId).HeroPower;

    /// <summary>返回该玩家被动英雄技能携带的 DSL 效果列表（支持 Aura / TurnStartSelf / TurnEndSelf / OnSpellCastFriendly 等）。</summary>
    public IReadOnlyList<EffectDef> GetPassiveHeroPowerEffects(PlayerState p)
    {
        var hp = GetHeroPower(p);
        return hp is { Passive: true, Effects.Count: > 0 } ? hp.Effects : Array.Empty<EffectDef>();
    }

    public int CountRelics(GameState state, int seat, RelicEffectKind kind)
    {
        if (seat < 0 || seat >= state.Players.Length) return 0;
        var relics = state.Players[seat].RelicIds;
        int cnt = 0;
        for (int i = 0; i < relics.Count; i++)
        {
            if (RogueCatalog.TryMapBuiltinRelicKind(relics[i], out var k) && k == kind)
                cnt++;
        }
        return cnt;
    }

    public bool HasRelic(GameState state, int seat, RelicEffectKind kind) =>
        CountRelics(state, seat, kind) > 0;

    /// <summary>共鸣：己方牌库剩余张数为偶数。</summary>
    public bool IsResonance(GameState state, int seat)
    {
        if (seat < 0 || seat >= state.Players.Length) return false;
        var p = state.Players[seat];
        return p.IsAlive && p.Deck.Count % 2 == 0;
    }

    /// <summary>结算后检查共鸣状态变化；从非共鸣变为共鸣时触发「共鸣时」效果。</summary>
    public void RefreshResonance(GameState state, List<GameEvent> events)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            bool now = IsResonance(state, s);
            if (now == p.WasResonance) continue;
            p.WasResonance = now;
            if (!now) continue;
            events.Add(new ResonanceChangedEvt(s, true));

            var passive = GetPassiveHeroPowerEffects(p);
            if (passive.Count > 0)
                Effects.EnqueueEffectsForTrigger(state, passive, Trigger.OnResonanceGained, s, p.HeroEntityId, p.HeroId, events: events);

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (m.IsDormant) continue;
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.OnResonanceGained, s, m.Id, m.CardId, events: events);
            }
        }
    }

    /// <summary>神器「千年眼」：对方的手牌和陷阱始终对拥有者展示。</summary>
    public bool CanSeeEnemyHiddenZones(GameState state, int viewerSeat) =>
        state.ReplayHiddenZones is { } recorded ? recorded[viewerSeat] : HasRelic(state, viewerSeat, RelicEffectKind.MillenniumEye);

    /// <summary>判断在当前神器状态下，打出指定手牌是否需要玩家手动点选目标（有「超载」时免选目标，自动对全体合法目标生效）。</summary>
    public bool NeedsManualTargetForCard(GameState state, int seat, Entity ent, int? chooseIndex = null)
    {
        if (HasRelic(state, seat, RelicEffectKind.OverloadAllTargets)) return false;
        var def = GetCardDef(ent.CardId);
        if (def.IsEquipment) return true;
        if (def.Type == CardType.Minion)
        {
            var fx = GetEffects(state, ent);
            return GetPlayTargetSelector(fx, Trigger.Battlecry, chooseIndex) != null
                || GetPlayTargetSelector(fx, Trigger.ChooseOne, chooseIndex) != null;
        }
        if (def.Type == CardType.Spell && def.SpellKind is not (SpellKind.Trap or SpellKind.Amulet))
            return GetPlayTargetSelector(def.Effects, Trigger.OnPlaySpell, chooseIndex) != null;
        return false;
    }

    public bool NeedsManualTargetForHeroPower(GameState state, int seat)
    {
        if (HasRelic(state, seat, RelicEffectKind.OverloadAllTargets)) return false;
        var hp = GetHeroPower(state.Players[seat]);
        return GetChosenTargetSelector(hp.Effects, Trigger.HeroPower) != null;
    }

    private int GetNormalMinionRelicBonus(GameState state, Entity e)
    {
        if (e.Zone is not (Zone.Board or Zone.Hand or Zone.Deck)) return 0;
        if (e.CardId == RulesConfig.CoinCardId) return 0;
        if (e.OwnerSeat < 0 || e.OwnerSeat >= state.Players.Length) return 0;
        int relics = CountRelics(state, e.OwnerSeat, RelicEffectKind.NormalMinionsPlus3);
        if (relics <= 0) return 0;
        var def = GetCardDef(e.CardId);
        return def.Type == CardType.Minion && EffectExecutor.IsNormalMinion(def) ? relics * 3 : 0;
    }

    public int GetAttack(GameState state, Entity e)
    {
        if (state.ReplayStats is { } recorded) return recorded[e.Id - 1].Attack;
        int atk = e.BaseAtk;
        for (int i = 0; i < e.Enchantments.Count; i++) atk += e.Enchantments[i].AtkDelta;
        atk += GetEquipmentAttackBonus(state, e);
        atk += GetNormalMinionRelicBonus(state, e);
        atk += GetSupportStatBonus(state, e, attack: true);
        atk += GetStatAuraBonus(state, e, attack: true);
        return Math.Max(0, atk);
    }

    public int GetMaxHealth(GameState state, Entity e)
    {
        if (state.ReplayStats is { } recorded) return recorded[e.Id - 1].MaxHealth;
        int hp = e.BaseHp;
        for (int i = 0; i < e.Enchantments.Count; i++) hp += e.Enchantments[i].HpDelta;
        hp += GetEquipmentHealthBonus(state, e);
        hp += GetNormalMinionRelicBonus(state, e);
        hp += GetSupportStatBonus(state, e, attack: false);
        hp += GetStatAuraBonus(state, e, attack: false);
        return Math.Max(0, hp);
    }

    /// <summary>协同后援授予宿主的攻/血加成。</summary>
    private int GetSupportStatBonus(GameState state, Entity host, bool attack)
    {
        if (host.Zone != Zone.Board || host.SupportIds.Count == 0) return 0;
        int bonus = 0;
        for (int i = 0; i < host.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(host.SupportIds[i]);
            if (support == null) continue;
            var syn = GetCardDef(support.CardId).Synergy;
            if (syn == null) continue;
            bonus += attack ? syn.Atk : syn.Hp;
        }
        return bonus;
    }

    /// <summary>
    /// 静态属性光环（Aura + Buff）。只扫描战场随从，且不递归调用 GetAttack/GetMaxHealth，
    /// 避免「攻/血 → 光环 → 攻/血」的无限递归。
    /// </summary>
    private int GetStatAuraBonus(GameState state, Entity target, bool attack)
    {
        if (target.Zone != Zone.Board) return 0;
        var targetDef = GetCardDef(target.CardId);
        int bonus = 0;

        void AccumulateStatAura(IReadOnlyList<EffectDef> effects, PlayerState auraOwner, int srcId)
        {
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(Trigger.Aura)) continue;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op != ActionOp.Buff) continue;
                    bool scopeMatch = act.Scope switch
                    {
                        Scope.Friendly => auraOwner.Seat == target.OwnerSeat,
                        Scope.Enemy => auraOwner.Team != state.Players[target.OwnerSeat].Team,
                        Scope.Both => true,
                        _ => false,
                    };
                    if (!scopeMatch) continue;
                    if (act.Filter is { ExcludeSelf: true } && srcId == target.Id) continue;
                    if (act.Filter?.Type is { } reqType && targetDef.Type != reqType) continue;
                    if (act.Filter?.Tribe is { } reqTribe && !targetDef.HasTribe(reqTribe)) continue;
                    if (act.Filter?.Keyword is { } reqKw && !HasKeyword(state, target, reqKw.ToFlag())) continue;
                    if (act.Filter?.NormalMinion == true && !EffectExecutor.IsNormalMinion(targetDef)) continue;
                    if (act.Filter?.NameContains is { } needle && !targetDef.Name.Contains(needle, StringComparison.Ordinal)) continue;
                    bonus += attack ? act.Atk ?? 0 : act.Hp ?? 0;
                }
            }
        }

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            AccumulateStatAura(GetPassiveHeroPowerEffects(p), p, p.HeroEntityId);
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var src = state.GetEntity(mid);
                if (src.IsDestroyed) continue;
                AccumulateStatAura(GetEffects(state, src), p, src.Id);
            }
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var src = state.GetEntity(sid);
                AccumulateStatAura(GetEffects(state, src), p, src.Id);
            }
        }
        return bonus;
    }

    public int GetHealth(GameState state, Entity e) =>
        state.ReplayStats is { } recorded ? recorded[e.Id - 1].Health : GetMaxHealth(state, e) - e.Damage;

    public bool HasKeyword(GameState state, Entity e, KeywordFlags flag)
    {
        if (state.ReplayStats is { } recorded) return (recorded[e.Id - 1].Keywords & flag) != 0;
        if (flag is KeywordFlags.Rush or KeywordFlags.Charge && IsRushChargeSuppressed(state, e)) return false;
        if ((e.Keywords & flag) != 0) return true;
        for (int i = 0; i < e.Enchantments.Count; i++)
            if ((e.Enchantments[i].GrantedKeywords & flag) != 0) return true;

        if (e.Zone is Zone.Board or Zone.HeroZone && e.EquipmentId > 0)
        {
            var equipment = state.TryGetEntity(e.EquipmentId);
            if (equipment != null && equipment.Zone == Zone.Attached
                && (equipment.Keywords & flag) != 0) return true;
        }

        // 彩蛋：阿尔托莉雅装备石中剑时获得守护
        if (flag == KeywordFlags.Taunt && GetArtoriaEquipmentCardId(state, e) == "MY-005") return true;

        if (e.Zone == Zone.Board && flag != KeywordFlags.Synergy)
        {
            for (int i = 0; i < e.SupportIds.Count; i++)
            {
                var support = state.TryGetEntity(e.SupportIds[i]);
                if (support == null) continue;
                var grant = GetCardDef(support.CardId).Synergy?.GrantKeywords;
                if (grant == null) continue;
                for (int k = 0; k < grant.Count; k++)
                    if (grant[k].ToFlag() == flag) return true;
            }
            if (flag == KeywordFlags.Rush && HasArtifactRushAura(state, e)) return true;
        }
        return false;
    }

    /// <summary>
    /// 「加速装置」光环：我方造物随从具有突袭。
    /// 只检查己方后场护符，避免在 HasKeyword 热路径上做全盘扫描。
    /// </summary>
    private bool HasArtifactRushAura(GameState state, Entity target)
    {
        if (target.Zone != Zone.Board) return false;
        if (target.OwnerSeat < 0 || target.OwnerSeat >= state.Players.Length) return false;
        if (!GetCardDef(target.CardId).HasTribe("Artifact")) return false;

        var owner = state.Players[target.OwnerSeat];
        for (int slot = 0; slot < owner.SpellSlots.Length; slot++)
        {
            int sid = owner.SpellSlots[slot];
            if (sid == 0) continue;
            var spell = state.GetEntity(sid);
            var effects = GetEffects(state, spell);
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(Trigger.Aura)) continue;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op != ActionOp.GiveKeyword) continue;
                    bool grantsRush = act.Keyword == Keyword.Rush;
                    if (!grantsRush && act.GiveKeywords != null)
                        for (int ki = 0; ki < act.GiveKeywords.Count; ki++)
                            if (act.GiveKeywords[ki] == Keyword.Rush) grantsRush = true;
                    if (!grantsRush) continue;
                    if (act.Scope is not (Scope.Friendly or Scope.Both or null)) continue;
                    if (act.Filter?.Type is { } reqType && reqType != CardType.Minion) continue;
                    if (act.Filter?.Tribe is { } reqTribe && !GetCardDef(target.CardId).HasTribe(reqTribe)) continue;
                    return true;
                }
            }
        }
        return false;
    }

    public IReadOnlyList<EffectDef> GetEffects(GameState state, Entity entity)
    {
        var definition = GetCardDef(entity.CardId);
        bool suppressRattle = entity.SuppressDeathrattle || IsDeathrattleSuppressed(state, entity.OwnerSeat);
        if (entity.InheritedCardIds.Count == 0 && !suppressRattle) return definition.Effects;
        var effects = new List<EffectDef>(definition.Effects);
        foreach (var cardId in entity.InheritedCardIds) effects.AddRange(GetCardDef(cardId).Effects);
        if (suppressRattle)
            effects.RemoveAll(e => e.Trigger.Contains(CardGame.Core.Effects.Trigger.Deathrattle));
        return effects;
    }

    public int GetCost(GameState state, Entity cardEntity)
    {
        if (state.ReplayStats is { } recorded) return recorded[cardEntity.Id - 1].Cost;
        var def = GetCardDef(cardEntity.CardId);
        if (def.Id == RogueAscension.CurseCardId && state.Config.RogueFloor > 0)
            return state.Config.RogueFloor;
        int cost = cardEntity.BaseCost;
        cost -= def.CostPerHandCard * state.Players[cardEntity.OwnerSeat].Hand.Count;
        foreach (var cardId in cardEntity.InheritedCardIds)
            cost -= GetCardDef(cardId).CostPerHandCard * state.Players[cardEntity.OwnerSeat].Hand.Count;

        int perEnemyLead = def.CostPerEnemyMinionLead;
        foreach (var cardId in cardEntity.InheritedCardIds)
            perEnemyLead += GetCardDef(cardId).CostPerEnemyMinionLead;
        if (perEnemyLead > 0)
        {
            int myMinions = CountAliveMinionsForSeat(state, cardEntity.OwnerSeat);
            int enemyMinions = CountAliveEnemyMinions(state, state.Players[cardEntity.OwnerSeat].Team);
            cost -= perEnemyLead * Math.Max(0, enemyMinions - myMinions);
        }

        // 对手场上每有一个随从就减费（魔导电子巨人）
        int perEnemy = def.CostPerEnemyMinion;
        foreach (var cardId in cardEntity.InheritedCardIds)
            perEnemy += GetCardDef(cardId).CostPerEnemyMinion;
        if (perEnemy > 0)
            cost -= perEnemy * CountAliveEnemyMinions(state, state.Players[cardEntity.OwnerSeat].Team);

        for (int i = 0; i < cardEntity.Enchantments.Count; i++)
            cost += cardEntity.Enchantments[i].CostDelta;

        // 「优秀素质」：对手下个回合的下一张法术/随从牌费用惩罚（仅手牌，打出后清零）
        var costOwner = state.Players[cardEntity.OwnerSeat];
        if (cardEntity.Zone == Zone.Hand && costOwner.CostPenaltyTurn == state.TurnNumber)
        {
            if (def.Type == CardType.Spell) cost += costOwner.NextTurnSpellCostPenalty;
            else if (def.Type == CardType.Minion) cost += costOwner.NextTurnMinionCostPenalty;
        }

        // 「冰翡咒缚」：对手控制「冰翡底 伊尼恩摇篮」时，你的法术费用 +1
        if (def.Type == CardType.Spell)
        {
            for (int s = 0; s < state.Players.Length; s++)
            {
                var opp = state.Players[s];
                if (!opp.IsAlive || opp.Team == costOwner.Team) continue;
                if (!ControlsLandmark(state, opp.Seat, "冰翡底 伊尼恩摇篮")) continue;
                if (HasAmuletNamed(state, opp.Seat, "冰翡咒缚")) { cost += 1; break; }
            }
        }

        void ApplyCostAuraList(GameState st, IReadOnlyList<EffectDef> auraEffects, PlayerState auraOwner)
        {
            for (int ei = 0; ei < auraEffects.Count; ei++)
            {
                var eff = auraEffects[ei];
                if (!eff.Trigger.Contains(Trigger.Aura)) continue;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op != ActionOp.CostModifier || act.Amount == null) continue;
                    bool scopeMatch = act.Scope switch
                    {
                        Scope.Friendly => auraOwner.Seat == cardEntity.OwnerSeat,
                        Scope.Enemy => auraOwner.Team != st.Players[cardEntity.OwnerSeat].Team,
                        Scope.Both => true,
                        _ => false,
                    };
                    if (!scopeMatch) continue;
                    if (act.Filter?.Type is { } reqType && def.Type != reqType) continue;
                    if (act.Filter?.Tribe is { } reqTribe && !def.HasTribe(reqTribe)) continue;
                    if (act.Filter?.Keyword is { } reqKw && !def.Keywords.Contains(reqKw)) continue;
                    cost += act.Amount.Base;
                }
            }
        }

        // 费用光环可能来自被动英雄技能、场上随从，也可能来自法术区的护符（前线基地）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            ApplyCostAuraList(state, GetPassiveHeroPowerEffects(p), p);

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var mEnt = state.GetEntity(mid);
                if (mEnt.IsDestroyed || GetHealth(state, mEnt) <= 0) continue;
                ApplyCostAuraList(state, GetEffects(state, mEnt), p);
            }
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var sEnt = state.GetEntity(sid);
                ApplyCostAuraList(state, GetEffects(state, sEnt), p);
            }
        }
        // 神器「黑魔导」：法术法力消耗-1
        if (def.Type == CardType.Spell && def.Id != RulesConfig.CoinCardId)
            cost -= CountRelics(state, cardEntity.OwnerSeat, RelicEffectKind.DarkMagicianRelic);

        // 规则：回响生成的复制法力消耗无法低于 1
        int minCost = cardEntity.IsEchoCopy ? state.Config.EchoMinCost : 0;
        return Math.Max(minCost, cost);
    }

    public int GetSpellDamage(GameState state, int seat)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return 0;
        int bonus = CountRelics(state, seat, RelicEffectKind.DarkMagicianRelic);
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

    private int CountAliveMinionsForSeat(GameState state, int seat)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return 0;
        int cnt = 0;
        for (int i = 0; i < p.MinionSlots.Length; i++)
        {
            int mid = p.MinionSlots[i];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (!m.IsDestroyed && GetHealth(state, m) > 0) cnt++;
        }
        return cnt;
    }

    private int CountAliveEnemyMinions(GameState state, int myTeam)
    {
        int cnt = 0;
        for (int s = 0; s < state.Players.Length; s++)
        {
            if (state.Players[s].Team != myTeam)
                cnt += CountAliveMinionsForSeat(state, s);
        }
        return cnt;
    }

    public bool CanUseStrongLuck(GameState state, int seat)
    {
        if (seat < 0 || seat >= state.Players.Length) return false;
        var p = state.Players[seat];
        if (!p.IsAlive) return false;
        var heroPower = GetHeroPower(p);
        return heroPower.Passive && heroPower.PassiveId == "StrongLuck" && p.StrongLuckCharges > 0;
    }

    /// <summary>该座位是否持有指定 PassiveId 的被动英雄技能。</summary>
    public bool HasPassive(GameState state, int seat, string passiveId)
    {
        if (seat < 0 || seat >= state.Players.Length) return false;
        var p = state.Players[seat];
        if (!p.IsAlive) return false;
        var hp = GetHeroPower(p);
        return hp.Passive && hp.PassiveId == passiveId;
    }

    /// <summary>对手是否有「长眠诅咒」：亡语无效。</summary>
    public bool IsDeathrattleSuppressed(GameState state, int ownerSeat)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            if (s == ownerSeat) continue;
            var other = state.Players[s];
            if (!other.IsAlive || other.Team == state.Players[ownerSeat].Team) continue;
            if (HasPassive(state, s, "LongSleepCurse")) return true;
        }
        return false;
    }

    public bool AreTrapsDisabled(GameState state, int trapOwnerSeat)
    {
        bool CheckTrapLockEffects(IReadOnlyList<EffectDef> effects, PlayerState p)
        {
            for (int ei = 0; ei < effects.Count; ei++)
            {
                var eff = effects[ei];
                if (!eff.Trigger.Contains(Trigger.Aura)) continue;
                for (int ai = 0; ai < eff.Actions.Count; ai++)
                {
                    var act = eff.Actions[ai];
                    if (act.Op != ActionOp.DisableTraps) continue;
                    bool scopeMatch = act.Scope switch
                    {
                        Scope.Friendly => p.Seat == trapOwnerSeat,
                        Scope.Enemy => p.Team != state.Players[trapOwnerSeat].Team,
                        Scope.Both or null => true,
                        _ => false,
                    };
                    if (scopeMatch) return true;
                }
            }
            return false;
        }

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            if (CheckTrapLockEffects(GetPassiveHeroPowerEffects(p), p)) return true;
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var mEnt = state.GetEntity(mid);
                if (mEnt.IsDestroyed || GetHealth(state, mEnt) <= 0) continue;
                if (CheckTrapLockEffects(GetEffects(state, mEnt), p)) return true;
            }
        }
        return false;
    }

    public bool CanTrapTrigger(GameState state, Entity trap)
    {
        if (trap.Zone != Zone.SpellZone) return false;
        if (GetCardDef(trap.CardId).SpellKind != SpellKind.Trap) return false;
        // 明确规则：陷阱在设置的回合不能发动
        if (trap.PlacedTurnNumber == state.TurnNumber) return false;
        if (AreTrapsDisabled(state, trap.OwnerSeat)) return false;
        return true;
    }

    // ======================== 合法性校验与枚举 ========================

    public string? Validate(GameState state, GameCommand cmd)
    {
        if (state.ReplayStats != null) return "录像回放中";
        if (state.Phase == GamePhase.GameOver) return "对局已结束";
        if (cmd.Seat < 0 || cmd.Seat >= state.Players.Length) return "无效座位";
        var p = state.Players[cmd.Seat];
        if (!p.IsAlive) return "该玩家英雄已阵亡";

        if (cmd is ConcedeCmd) return null;

        // 待处理选择优先于起手换牌（如「陷阱大师」在换牌前发现陷阱）
        if (state.PendingChoice != null)
        {
            if (cmd is not ChooseCmd ch) return "当前有待处理的选择";
            if (ch.Seat != state.PendingChoice.Seat) return "不是需要做出选择的玩家";
            if (ch.OptionIndex < 0 || ch.OptionIndex >= state.PendingChoice.OptionCount) return "无效选项索引";
            return null;
        }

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

        if (p.Team != state.CurrentTeam) return "不是本队回合";
        if (p.TurnEnded) return "你已结束本回合";

        return cmd switch
        {
            EndTurnCmd => null,
            PlayCardCmd play => ValidatePlayCard(state, p, play),
            FusionSummonCmd fusion => ValidateFusionSummon(state, p, fusion),
            AttackCmd atk => ValidateAttack(state, p, atk),
            AttachSupportCmd attach => ValidateAttachSupport(state, p, attach),
            DetachSupportCmd detach => ValidateDetachSupport(state, p, detach),
            TradeCmd tr => ValidateTrade(state, p, tr),
            HeroPowerCmd hp => ValidateHeroPower(state, p, hp),
            PlayLandmarkCmd lm => ValidatePlayLandmark(state, p, lm),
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
            if (def.Type == CardType.Minion && IsBloodPayment(state, p))
            {
                // 血之代偿：用生命支付，生命必须高于消耗（支付后仍需存活）
                var heroEnt = state.GetEntity(p.HeroEntityId);
                if (GetHealth(state, heroEnt) <= cost) return "生命值不足以支付召唤代价";
            }
            else if (p.Mana < cost)
            {
                return "法力值不足";
            }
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

        bool overloadAll = HasRelic(state, p.Seat, RelicEffectKind.OverloadAllTargets);

        if (def.Type == CardType.Minion)
        {
            if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.MinionSlots.Length) return "必须选择合法随从槽位";
            if (p.MinionSlots[cmd.SlotIndex] != 0) return "该随从槽位已被占用";

            // 战吼指向目标检查：有「超载」神器时免选目标，自动对全体合法目标生效
            var bcTarget = GetPlayTargetSelector(cardEffects, Trigger.Battlecry, cmd.ChooseIndex)
                ?? GetPlayTargetSelector(cardEffects, Trigger.ChooseOne, cmd.ChooseIndex);
            if (bcTarget != null && !overloadAll)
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
                return overloadAll ? "拥有「超载」神器时无需手动选择目标" : "该随从不需要指定目标";
            }
        }
        else if (def.Type == CardType.Spell)
        {
            if (def.IsEquipment)
            {
                if (cmd.SlotIndex >= 0) return "装备不占用随从或法术槽位";
                if (overloadAll)
                {
                    if (cmd.TargetId != 0) return "拥有「超载」神器时无需手动选择装备对象";
                    if (GetValidEquipmentHosts(state, p, def).Count == 0) return "当前没有可装备的友方角色";
                }
                else
                {
                    var host = state.TryGetEntity(cmd.TargetId);
                    if (host == null) return "必须选择一个英雄或随从作为装备对象";
                    if (host.OwnerSeat != p.Seat) return "只能装备给友方英雄或随从";
                    if (host.Zone == Zone.HeroZone)
                    {
                        if (!def.CanEquipHero) return "该装备不能由英雄装备";
                        if (def.EquipRequireTribe != null) return "该装备只能由指定种族的随从装备";
                        if (GetHealth(state, host) <= 0) return "英雄已阵亡";
                    }
                    else if (host.Zone == Zone.Board)
                    {
                        if (host.IsDestroyed || GetHealth(state, host) <= 0) return "装备对象已阵亡";
                        if (def.EquipRequireTribe is { } tribe && !GetCardDef(host.CardId).HasTribe(tribe))
                            return "装备对象不满足种族限制";
                    }
                    else
                    {
                        return "装备对象必须是场上的英雄或随从";
                    }
                }
            }
            else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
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
                var spTarget = GetPlayTargetSelector(def.Effects, Trigger.OnPlaySpell, cmd.ChooseIndex);
                if (spTarget != null)
                {
                    var valid = Effects.ResolveEntities(state, spTarget, p.Seat, sourceEntityId: ent.Id, forPlayerTargeting: true, isSpellOrHeroPowerTargeting: true);
                    if (overloadAll)
                    {
                        if (valid.Count == 0) return "当前没有合法的法术目标";
                        if (cmd.TargetId != 0) return "拥有「超载」神器时无需手动选择目标";
                    }
                    else if (!ContainsEntityId(valid, cmd.TargetId))
                    {
                        return "必须选择合法的法术目标";
                    }
                }
                else if (cmd.TargetId != 0)
                {
                    return "该法术不需要指定目标";
                }
            }
        }

        return null;
    }

    /// <summary>血之代偿：己方法术区是否有「消耗生命而非法力召唤随从」的护符。</summary>
    public bool IsBloodPayment(GameState state, PlayerState p)
    {
        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int sid = p.SpellSlots[slot];
            if (sid == 0) continue;
            var se = state.GetEntity(sid);
            if (se.IsDestroyed) continue;
            if (GetCardDef(se.CardId).BloodPayment) return true;
        }
        return false;
    }

    private string? ValidateAttack(GameState state, PlayerState p, AttackCmd cmd)
    {
        var attacker = state.TryGetEntity(cmd.AttackerId);
        if (attacker == null || attacker.OwnerSeat != p.Seat || attacker.Zone is not (Zone.Board or Zone.HeroZone))
            return "攻击者不是你场上的随从或英雄";

        bool isHero = attacker.Zone == Zone.HeroZone;
        if (isHero && attacker.Id != p.HeroEntityId) return "无效的英雄攻击者";

        if (attacker.IsFrozen) return "被冻结的角色不能攻击";
        if (attacker.IsDormant) return "休眠中的随从不能攻击";
        if (HasKeyword(state, attacker, KeywordFlags.CannotAttack)) return "该角色无法攻击";
        if (!isHero && GetCardDef(attacker.CardId).CannotAttackWhileDamaged && attacker.Damage > 0)
            return "该随从受伤时无法攻击";
        if (GetAttack(state, attacker) <= 0)
            return isHero ? "英雄没有可攻击的装备" : "攻击力为 0 不能攻击";

        int maxAttacks = GetMaxAttacks(state, attacker);
        if (attacker.AttacksThisTurn >= maxAttacks) return "本回合攻击次数已用尽";

        if (!isHero)
        {
            bool hasCharge = HasKeyword(state, attacker, KeywordFlags.Charge);
            bool hasRush = HasKeyword(state, attacker, KeywordFlags.Rush);
            if (attacker.SummonedThisTurn && !hasCharge && !hasRush)
                return "本回合召唤的随从尚不能攻击";
        }

        var target = state.TryGetEntity(cmd.TargetId);
        if (target == null) return "攻击目标不存在";
        if (target.Zone is not (Zone.Board or Zone.HeroZone)) return "目标不在可被攻击的区域";

        var targetOwner = state.Players[target.OwnerSeat];
        if (!targetOwner.IsAlive || targetOwner.Team == p.Team) return "只能攻击存活的敌方目标";
        if (HasKeyword(state, target, KeywordFlags.Immune)) return "免疫角色不能作为攻击目标";
        if (HasKeyword(state, target, KeywordFlags.Stealth)) return "潜行随从不能作为攻击目标";
        if (target.IsDormant) return "休眠中的随从无法被攻击";

        if (!isHero)
        {
            bool hasCharge = HasKeyword(state, attacker, KeywordFlags.Charge);
            bool hasRush = HasKeyword(state, attacker, KeywordFlags.Rush);
            if (attacker.SummonedThisTurn && hasRush && !hasCharge && target.Zone == Zone.HeroZone)
                return "突袭随从在召唤当回合不能攻击英雄";
        }

        if (!HasIgnoreTaunt(state, attacker) && !IsEffectiveTaunt(state, target) && HasAnyBlockingTaunt(state, p.Team, targetOwner.Seat))
            return "必须先攻击具有守护的随从";

        return null;
    }

    private string? ValidateAttachSupport(GameState state, PlayerState p, AttachSupportCmd cmd)
    {
        if (p.SupportDetachedThisTurn) return "本回合解除过协同，无法再协同随从";
        var supporter = state.TryGetEntity(cmd.SupporterId);
        if (supporter == null || supporter.OwnerSeat != p.Seat || supporter.Zone != Zone.Board)
            return "协同随从不在你场上";
        if (!HasKeyword(state, supporter, KeywordFlags.Synergy))
            return "该随从没有协同";
        if (GetCardDef(supporter.CardId).Synergy == null)
            return "该随从没有可授予的协同效果";
        if (supporter.IsDestroyed || GetHealth(state, supporter) <= 0) return "协同随从已阵亡";

        var host = state.TryGetEntity(cmd.HostId);
        if (host == null || host.OwnerSeat != p.Seat || host.Zone != Zone.Board)
            return "宿主必须是你场上的随从";
        if (host.Id == supporter.Id) return "不能附着到自己身上";
        if (host.IsDestroyed || GetHealth(state, host) <= 0) return "宿主已阵亡";

        var synergy = GetCardDef(supporter.CardId).Synergy;
        if (synergy?.RequireTribe is { } tribe && !GetCardDef(host.CardId).HasTribe(tribe))
            return "宿主不满足协同的种族要求";

        return null;
    }

    private string? ValidateDetachSupport(GameState state, PlayerState p, DetachSupportCmd cmd)
    {
        var supporter = state.TryGetEntity(cmd.SupporterId);
        if (supporter == null || supporter.OwnerSeat != p.Seat || supporter.Zone != Zone.Attached
            || supporter.AttachmentKind != AttachmentKind.Support)
            return "该牌不是你的后援";

        if (cmd.SlotIndex >= 0)
        {
            if (cmd.SlotIndex >= p.MinionSlots.Length) return "无效随从槽位";
            if (p.MinionSlots[cmd.SlotIndex] != 0) return "该随从槽位已被占用";
        }
        else if (EffectExecutor.FindSummonSlot(p) < 0)
        {
            return "随从区已满，无法取消协同";
        }
        return null;
    }

    private string? ValidateFusionSummon(GameState state, PlayerState p, FusionSummonCmd cmd)
    {
        if (!p.ExtraDeck.Contains(cmd.EntityId)) return "该融合牌不在你的额外卡组中";
        var fusion = state.GetEntity(cmd.EntityId);
        var definition = GetCardDef(fusion.CardId);
        if (!definition.IsFusion || definition.Type != CardType.Minion) return "该牌不是融合随从";
        var slots = definition.GetExpandedFusionSlots();
        if (cmd.MaterialIds == null || cmd.MaterialIds.Length != slots.Count) return "融合素材数量不符";
        var used = new HashSet<int>();
        var materials = new List<Entity>(slots.Count);
        bool superFusion = HasPassive(state, p.Seat, "SuperFusion");
        foreach (int id in cmd.MaterialIds)
        {
            if (!used.Add(id)) return "不能重复使用同一个融合素材";
            var material = state.TryGetEntity(id);
            bool ownerOk = material != null
                && (material.OwnerSeat == p.Seat
                    || (superFusion && state.Players[material.OwnerSeat].Team != p.Team));
            if (material == null || !ownerOk || material.Zone != Zone.Board || material.IsDestroyed || GetHealth(state, material) <= 0)
                return superFusion ? "融合素材必须是场上存活的随从" : "融合素材必须是你场上存活的随从";
            var matOwner = state.Players[material.OwnerSeat];
            if (material.SlotIndex < 0 || material.SlotIndex >= matOwner.MinionSlots.Length || matOwner.MinionSlots[material.SlotIndex] != id)
                return "融合素材不在随从槽位中";
            materials.Add(material);
        }
        if (!CanAssignFusionMaterials(state, materials, slots, 0, 0)) return "融合素材不符合条件";
        if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.MinionSlots.Length) return "必须选择合法随从槽位";
        int occupant = p.MinionSlots[cmd.SlotIndex];
        if (occupant != 0 && !used.Contains(occupant)) return "该随从槽位未被融合素材腾空";
        var effects = GetFusionEffects(state, fusion, cmd.MaterialIds);
        var choice = FindEffectWithTrigger(effects, Trigger.ChooseOne);
        if (cmd.ChooseIndex < 0 || cmd.ChooseIndex >= (choice?.Options?.Count ?? 1)) return "无效抉择选项";
        var selector = GetPlayTargetSelector(effects, Trigger.Battlecry, cmd.ChooseIndex);
        bool overloadAll = HasRelic(state, p.Seat, RelicEffectKind.OverloadAllTargets);
        if (selector != null && !overloadAll)
        {
            var targets = Effects.ResolveEntities(state, selector, p.Seat, fusion.Id, forPlayerTargeting: true);
            targets.RemoveAll(e => used.Contains(e.Id));
            if (targets.Count > 0 && !ContainsEntityId(targets, cmd.TargetId)) return "必须选择一个合法的登场目标";
            if (targets.Count == 0 && cmd.TargetId != 0) return "当前没有可选择的登场目标";
        }
        else if (cmd.TargetId != 0) return "该融合随从不需要指定目标";
        return null;
    }

    private bool MatchesFusionSlot(GameState state, Entity material, FusionMaterialRule slot)
    {
        var def = GetCardDef(material.CardId);
        if (def.Type != CardType.Minion) return false;
        if (!string.IsNullOrEmpty(slot.CardName) && def.Name != slot.CardName) return false;
        if (!string.IsNullOrEmpty(slot.NameContains) && !def.Name.Contains(slot.NameContains, StringComparison.Ordinal)) return false;
        if (slot.CostGte is { } gte && GetCost(state, material) < gte) return false;
        if (slot.CostLte is { } lte && GetCost(state, material) > lte) return false;
        if (!string.IsNullOrEmpty(slot.Tribe) && !def.HasTribe(slot.Tribe)) return false;
        return true;
    }

    private bool CanAssignFusionMaterials(GameState state, IReadOnlyList<Entity> materials, IReadOnlyList<FusionMaterialRule> slots, int slotIndex, int usedMask)
    {
        if (slotIndex == slots.Count) return true;
        var slot = slots[slotIndex];
        for (int i = 0; i < materials.Count; i++)
        {
            if ((usedMask & (1 << i)) != 0) continue;
            if (!MatchesFusionSlot(state, materials[i], slot)) continue;
            if (CanAssignFusionMaterials(state, materials, slots, slotIndex + 1, usedMask | (1 << i)))
                return true;
        }
        return false;
    }

    private static bool FusionSlotEquals(FusionMaterialRule a, FusionMaterialRule b) =>
        a.CardName == b.CardName && a.NameContains == b.NameContains
        && a.CostGte == b.CostGte && a.CostLte == b.CostLte && a.Tribe == b.Tribe;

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
        if (!HasKeyword(state, ent, KeywordFlags.Tradeable)) return "该牌无法重铸";
        if (p.Mana < state.Config.TradeCost) return "法力不足以重铸";
        if (p.Deck.Count == 0) return "牌库为空时不能重铸";
        return null;
    }

    private string? ValidateHeroPower(GameState state, PlayerState p, HeroPowerCmd cmd)
    {
        var heroPower = GetHeroPower(p);
        if (heroPower.Passive) return "被动英雄技能不能主动使用";
        if (p.HeroPowerUsedThisTurn) return "本回合已使用过英雄技能";
        if (p.Mana < heroPower.Cost) return "法力不足以使用英雄技能";

        var hpTarget = GetChosenTargetSelector(heroPower.Effects, Trigger.HeroPower);
        bool overloadAll = HasRelic(state, p.Seat, RelicEffectKind.OverloadAllTargets);
        if (hpTarget != null)
        {
            var valid = Effects.ResolveEntities(state, hpTarget, p.Seat, sourceEntityId: p.HeroEntityId, forPlayerTargeting: true, isSpellOrHeroPowerTargeting: true);
            if (overloadAll)
            {
                if (valid.Count == 0) return "当前没有合法的英雄技能目标";
                if (cmd.TargetId != 0) return "拥有「超载」神器时无需手动选择目标";
            }
            else if (!ContainsEntityId(valid, cmd.TargetId))
            {
                return "英雄技能必须选择合法目标";
            }
        }
        else if (cmd.TargetId != 0)
        {
            return "该英雄技能不需要指定目标";
        }

        bool hasAnyHpEffect = false;
        bool hasSatisfiedHpEffect = false;
        var probeCtx = new QueuedAction
        {
            Action = new ActionDef { Op = ActionOp.Prevent },
            OwnerSeat = p.Seat,
            SourceEntityId = p.HeroEntityId,
            SourceCardId = p.HeroId,
            ChosenTargetId = cmd.TargetId,
        };
        for (int i = 0; i < heroPower.Effects.Count; i++)
        {
            var eff = heroPower.Effects[i];
            if (!eff.Trigger.Contains(Trigger.HeroPower)) continue;
            hasAnyHpEffect = true;
            if (Effects.EvaluateCondition(state, eff.Condition, probeCtx))
            {
                hasSatisfiedHpEffect = true;
                break;
            }
        }
        if (hasAnyHpEffect && !hasSatisfiedHpEffect)
            return "当前不满足英雄技能发动条件";

        return null;
    }

    public List<Entity> GetValidEquipmentHosts(GameState state, PlayerState p, CardDef def)
    {
        var hosts = new List<Entity>();
        var hero = state.GetEntity(p.HeroEntityId);
        if (def.CanEquipHero && def.EquipRequireTribe == null && GetHealth(state, hero) > 0)
            hosts.Add(hero);
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int mid = p.MinionSlots[slot];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || GetHealth(state, m) <= 0) continue;
            if (def.EquipRequireTribe is { } tribe && !GetCardDef(m.CardId).HasTribe(tribe)) continue;
            hosts.Add(m);
        }
        return hosts;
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

    /// <summary>普通出牌效果先确定目标，再检查选中的抉择分支。尚未选分支时检查所有选项。</summary>
    private static SelectorDef? GetPlayTargetSelector(IReadOnlyList<EffectDef> effects, Trigger playTrigger, int? chooseIndex)
    {
        // 抉择目标按具体选项决定（有的选项不需要目标）
        if (playTrigger != Trigger.ChooseOne)
        {
            var target = GetChosenTargetSelector(effects, playTrigger);
            if (target != null) return target;
        }

        foreach (var effect in effects)
        {
            if (!effect.Trigger.Contains(Trigger.ChooseOne) || effect.Target?.Who != Who.Chosen || effect.Options == null) continue;
            bool usesTarget = chooseIndex is int index
                ? index >= 0 && index < effect.Options.Count && effect.Options[index].UsesChosenTarget
                : effect.Options.Any(option => option.UsesChosenTarget);
            if (usesTarget) return effect.Target;
        }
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
                if (mid != 0)
                {
                    var blocker = state.GetEntity(mid);
                    if (!blocker.IsDormant && IsEffectiveTaunt(state, blocker)) return true;
                }
            }
        }
        return false;
    }

    /// <summary>枚举指定座位当前所有合法命令（含目标、抉择、爆裂、发现/选牌弃置）。</summary>
    public List<GameCommand> GetLegalCommands(GameState state, int seat)
    {
        var list = new List<GameCommand>();
        if (state.ReplayStats != null || state.Phase == GamePhase.GameOver || seat < 0 || seat >= state.Players.Length) return list;
        var p = state.Players[seat];
        if (!p.IsAlive) return list;

        // 待处理选择优先于起手换牌（如「陷阱大师」在换牌前发现陷阱）
        if (state.PendingChoice != null)
        {
            if (state.PendingChoice.Seat == seat)
            {
                int optCount = state.PendingChoice.OptionCount;
                for (int i = 0; i < optCount; i++) list.Add(new ChooseCmd(seat, i));
            }
            return list;
        }

        if (state.Phase == GamePhase.Mulligan)
        {
            if (!p.MulliganDone) list.Add(new MulliganCmd(seat));
            return list;
        }

        if (p.Team != state.CurrentTeam || p.TurnEnded) return list;

        foreach (int id in p.ExtraDeck)
        {
            var definition = GetCardDef(state.GetEntity(id).CardId);
            if (definition.IsLandmark)
            {
                var lm = new PlayLandmarkCmd(seat, id);
                if (Validate(state, lm) == null) list.Add(lm);
                continue;
            }
            AddFusionCommands(state, p, id, definition.GetExpandedFusionSlots(), 0, new List<int>(), list);
        }

        // 1. 手牌：出牌（含槽位、目标、抉择、爆裂）与交易
        bool overloadAll = HasRelic(state, p.Seat, RelicEffectKind.OverloadAllTargets);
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
                        var bcTarget = overloadAll ? null
                            : (GetPlayTargetSelector(cardEffects, Trigger.Battlecry, ci)
                               ?? GetPlayTargetSelector(cardEffects, Trigger.ChooseOne, ci));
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
                    else if (def.IsEquipment)
                    {
                        if (overloadAll)
                        {
                            var cmd = new PlayCardCmd(seat, eid, TargetId: 0, ChooseIndex: ci, UseBurst: burst);
                            if (Validate(state, cmd) == null) list.Add(cmd);
                        }
                        else
                        {
                            var equipTargets = new List<int> { p.HeroEntityId };
                            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                                if (p.MinionSlots[slot] != 0) equipTargets.Add(p.MinionSlots[slot]);
                            for (int ti = 0; ti < equipTargets.Count; ti++)
                            {
                                var cmd = new PlayCardCmd(seat, eid, TargetId: equipTargets[ti], ChooseIndex: ci, UseBurst: burst);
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
                        var spTarget = GetPlayTargetSelector(def.Effects, Trigger.OnPlaySpell, ci);
                        var targetIds = overloadAll
                            ? new List<int> { 0 }
                            : GetCandidateTargetIds(state, spTarget, p.Seat, ent.Id, allowZeroWhenEmpty: false, isSpellOrHeroPowerTargeting: true);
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

        // 2. 随从与英雄攻击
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
        for (int ti = 0; ti < enemyTargets.Count; ti++)
        {
            var heroAttack = new AttackCmd(seat, p.HeroEntityId, enemyTargets[ti]);
            if (Validate(state, heroAttack) == null) list.Add(heroAttack);
        }

        // 2.5 协同附着 / 取消协同
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int sid = p.MinionSlots[slot];
            if (sid == 0) continue;
            var supporter = state.GetEntity(sid);
            if (!HasKeyword(state, supporter, KeywordFlags.Synergy)) continue;
            for (int hostSlot = 0; hostSlot < p.MinionSlots.Length; hostSlot++)
            {
                int hid = p.MinionSlots[hostSlot];
                if (hid == 0) continue;
                var attach = new AttachSupportCmd(seat, sid, hid);
                if (Validate(state, attach) == null) list.Add(attach);
            }
        }
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
        {
            int hid = p.MinionSlots[slot];
            if (hid == 0) continue;
            var host = state.GetEntity(hid);
            for (int si = 0; si < host.SupportIds.Count; si++)
            {
                var detach = new DetachSupportCmd(seat, host.SupportIds[si]);
                if (Validate(state, detach) == null) list.Add(detach);
            }
        }

        // 3. 英雄技能
        var heroPower = GetHeroPower(p);
        var hpTarget = GetChosenTargetSelector(heroPower.Effects, Trigger.HeroPower);
        var hpTargets = overloadAll
            ? new List<int> { 0 }
            : GetCandidateTargetIds(state, hpTarget, p.Seat, p.HeroEntityId, allowZeroWhenEmpty: false, isSpellOrHeroPowerTargeting: true);
        for (int ti = 0; ti < hpTargets.Count; ti++)
        {
            var hpCmd = new HeroPowerCmd(seat, hpTargets[ti]);
            if (Validate(state, hpCmd) == null) list.Add(hpCmd);
        }

        // 4. 结束回合
        list.Add(new EndTurnCmd(seat));
        return list;
    }

    private void AddFusionCommands(GameState state, PlayerState player, int fusionId, IReadOnlyList<FusionMaterialRule> requirements, int index, List<int> materialIds, List<GameCommand> commands)
    {
        if (index == requirements.Count)
        {
            var effects = GetFusionEffects(state, state.GetEntity(fusionId), materialIds);
            bool overloadAll = HasRelic(state, player.Seat, RelicEffectKind.OverloadAllTargets);
            int choices = FindEffectWithTrigger(effects, Trigger.ChooseOne)?.Options?.Count ?? 1;
            for (int choice = 0; choice < choices; choice++)
            {
                var selector = overloadAll ? null : GetPlayTargetSelector(effects, Trigger.Battlecry, choice);
                var targets = GetCandidateTargetIds(state, selector, player.Seat, fusionId, true);
                targets.RemoveAll(materialIds.Contains);
                if (targets.Count == 0) targets.Add(0);
                for (int slot = 0; slot < player.MinionSlots.Length; slot++)
                {
                    foreach (int target in targets)
                    {
                        var command = new FusionSummonCmd(player.Seat, fusionId, materialIds.ToArray(), slot, target, choice);
                        if (Validate(state, command) == null) commands.Add(command);
                    }
                }
            }
            return;
        }
        var candidateIds = new List<int>();
        for (int slot = 0; slot < player.MinionSlots.Length; slot++)
            if (player.MinionSlots[slot] != 0) candidateIds.Add(player.MinionSlots[slot]);
        if (HasPassive(state, player.Seat, "SuperFusion"))
        {
            for (int s = 0; s < state.Players.Length; s++)
            {
                var other = state.Players[s];
                if (!other.IsAlive || other.Team == player.Team) continue;
                for (int slot = 0; slot < other.MinionSlots.Length; slot++)
                    if (other.MinionSlots[slot] != 0) candidateIds.Add(other.MinionSlots[slot]);
            }
        }
        for (int ci = 0; ci < candidateIds.Count; ci++)
        {
            int id = candidateIds[ci];
            if (id == 0 || materialIds.Contains(id)) continue;
            var entity = state.GetEntity(id);
            if (!MatchesFusionSlot(state, entity, requirements[index])) continue;
            // 相同素材条件的排列只枚举一次，保持所有不同素材组合都可选择。
            bool duplicateOrder = false;
            for (int earlier = 0; earlier < index; earlier++)
                if (FusionSlotEquals(requirements[earlier], requirements[index]) && materialIds[earlier] > id) duplicateOrder = true;
            if (duplicateOrder) continue;
            materialIds.Add(id);
            AddFusionCommands(state, player, fusionId, requirements, index + 1, materialIds, commands);
            materialIds.RemoveAt(materialIds.Count - 1);
        }
    }

    private List<int> GetCandidateTargetIds(GameState state, SelectorDef? sel, int ownerSeat, int sourceId, bool allowZeroWhenEmpty, bool isSpellOrHeroPowerTargeting = false)
    {
        if (sel == null) return new List<int> { 0 };
        var matches = Effects.ResolveEntities(state, sel, ownerSeat, sourceEntityId: sourceId, forPlayerTargeting: true, isSpellOrHeroPowerTargeting: isSpellOrHeroPowerTargeting);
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

            case AttachSupportCmd attach:
                ExecuteAttachSupport(state, p, attach, events);
                Effects.RunQueue(state, events);
                break;

            case DetachSupportCmd detach:
                ExecuteDetachSupport(state, p, detach, events);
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

            case PlayLandmarkCmd lm:
                ExecutePlayLandmark(state, p, lm, events);
                Effects.RunQueue(state, events);
                break;

            case EndTurnCmd:
                ExecuteEndTurnForSeat(state, p, events);
                Effects.RunQueue(state, events);
                break;
        }

        RefreshResonance(state, events);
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
                var tossed = state.GetEntity(id);
                ApplyZoneTransitionRule(state, tossed, Zone.Hand, Zone.Deck);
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
                if (pl.Team != state.FirstTeam && pl.Hand.Count < state.Config.MaxHandSize)
                {
                    var coin = CreateCardEntity(state, CoinDef, pl.Seat, Zone.Hand);
                    pl.Hand.Add(coin.Id);
                    events.Add(new CardDrawnEvt(pl.Seat, coin.Id, CoinDef.Id));
                }
            }
            state.Phase = GamePhase.Main;
            state.CurrentTeam = state.FirstTeam;
            StartTeamTurn(state, state.FirstTeam, events);
        }
    }

    private void StartTeamTurn(GameState state, int team, List<GameEvent> events)
    {
        // 神器「绯红之王」：跳过对方的第一个回合（真正削去其第 1 回合的法力成长与抽牌）
        bool teamHasZeroTurns = false;
        for (int s = 0; s < state.Players.Length; s++)
            if (state.Players[s].IsAlive && state.Players[s].Team == team && state.Players[s].TurnsStarted == 0)
                teamHasZeroTurns = true;
        if (teamHasZeroTurns)
        {
            for (int s = 0; s < state.Players.Length; s++)
            {
                var opp = state.Players[s];
                if (!opp.IsAlive || opp.Team == team) continue;
                if (HasRelic(state, opp.Seat, RelicEffectKind.SkipEnemyFirstTurn) && !opp.TriggeredOnceRelics.Contains("R-04"))
                {
                    opp.TriggeredOnceRelics.Add("R-04");
                    events.Add(new RelicTriggeredEvt(opp.Seat, "R-04"));
                    events.Add(new TurnSkippedEvt(team));
                    StartTeamTurn(state, 1 - team, events);
                    return;
                }
            }
        }

        state.CurrentTeam = team;
        state.TurnNumber++;
        events.Add(new TurnStartedEvt(team, state.TurnNumber));
        if (state.TurnNumber == 1 && state.Config.RogueOpeningCurse)
        {
            var player = state.Players[0];
            if (player.IsAlive && player.Hand.Count < state.Config.MaxHandSize)
            {
                var curse = CreateCardEntity(state, GetCardDef(RogueAscension.CurseCardId), player.Seat, Zone.Hand);
                player.Hand.Add(curse.Id);
                events.Add(new CardDrawnEvt(player.Seat, curse.Id, curse.CardId));
                Effects.OnCardAddedToHand(state, player.Seat, curse.Id, events);
            }
        }

        // 被动技能“每回合一次”（如城之内强运）在每个新回合开始时对所有存活玩家刷新
        for (int s = 0; s < state.Players.Length; s++)
            if (state.Players[s].IsAlive)
                state.Players[s].PassiveUsedThisTurn = false;

        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team != team) continue;

            p.TurnEnded = false;
            p.TurnsStarted++;
            p.Metrics.TurnsTaken++;
            p.DragonMirrorUsedThisTurn = false;
            p.PlayedElementalLastTurn = p.PlayedElementalThisTurn;
            p.PlayedElementalThisTurn = false;
            p.PlayedTribesLastTurn.Clear();
            p.PlayedTribesLastTurn.AddRange(p.PlayedTribesThisTurn);
            p.PlayedTribesThisTurn.Clear();
            p.SupportDetachedThisTurn = false;
            p.EvolutionsThisTurn = 0;
            if (p.StrongLuckCharges < 5) p.StrongLuckCharges++;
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
                if (m.DormantTurns > 0)
                {
                    m.DormantTurns--;
                    if (m.DormantTurns == 0)
                    {
                        // 苏醒的当回合仍受召唤失调影响，不能立即攻击
                        m.SummonedThisTurn = true;
                        events.Add(new DormantWokeEvt(p.Seat, m.Id, m.CardId));
                    }
                }
            }

            var heroEnt = state.GetEntity(p.HeroEntityId);
            heroEnt.SummonedThisTurn = false;
            heroEnt.AttacksThisTurn = 0;

            for (int i = 0; i < state.Entities.Count; i++)
            {
                var attached = state.Entities[i];
                if (attached.OwnerSeat != p.Seat || attached.Zone != Zone.Attached) continue;
                attached.SummonedThisTurn = false;
                attached.AttacksThisTurn = 0;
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
                Effects.EnqueueEffectsForTrigger(state, sDef.Effects, Trigger.OnAmuletTick, p.Seat, se.Id, sDef.Id, events: events);

                if (se.Durability <= 0)
                {
                    p.SpellSlots[slot] = 0;
                    ApplyZoneTransitionRule(state, se, Zone.SpellZone, Zone.Graveyard);
                    se.SlotIndex = -1;
                    p.Graveyard.Add(se.Id);
                    events.Add(new AmuletExpiredEvt(p.Seat, se.Id, slot));
                    Effects.EnqueueEffectsForTrigger(state, sDef.Effects, Trigger.OnAmuletExpire, p.Seat, se.Id, sDef.Id, events: events);
                }
            }

            // 被动英雄技能与场上随从回合开始触发
            var passiveStart = GetPassiveHeroPowerEffects(p);
            if (passiveStart.Count > 0)
                Effects.EnqueueEffectsForTrigger(state, passiveStart, Trigger.TurnStartSelf, p.Seat, p.HeroEntityId, p.HeroId, events: events);

            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.TurnStartSelf, p.Seat, m.Id, m.CardId, events: events);
            }

            DrawOneCard(state, p, events);

            // 敌方特殊规则：每回合额外抽牌
            for (int ri = 0; ri < p.SpecialRules.Count; ri++)
            {
                if (p.SpecialRules[ri].Kind == BattleSpecialRuleKind.ExtraDrawPerTurn)
                {
                    for (int ed = 0; ed < p.SpecialRules[ri].Amount; ed++)
                        DrawOneCard(state, p, events);
                }
            }

            // 神器「千年天平」：回合开始时，发现一张可作为额外牌库中融合素材的随从，其法力消耗-1
            if (HasRelic(state, p.Seat, RelicEffectKind.MillenniumScale) && p.ExtraDeck.Count > 0)
            {
                state.ActionQueue.Add(new QueuedAction
                {
                    Action = new ActionDef { Op = ActionOp.Script, Name = "RelicMillenniumScale" },
                    OwnerSeat = p.Seat,
                    SourceEntityId = p.HeroEntityId,
                    SourceCardId = "R-11",
                });
            }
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
        bool bloodPaid = !cmd.UseBurst && def.Type == CardType.Minion && IsBloodPayment(state, p);
        if (bloodPaid)
        {
            // 血之代偿：消耗生命而非法力来召唤随从
            var heroForCost = state.GetEntity(p.HeroEntityId);
            heroForCost.Damage += manaPaid;
            SyncSharedTeamHeroPool(state, heroForCost);
            p.Metrics.DamageTaken += manaPaid;
            events.Add(new DamagedEvt(heroForCost.Id, manaPaid, 0, manaPaid));
        }
        else
        {
            p.Mana -= manaPaid;
        }
        ent.PaidBurst = cmd.UseBurst;
        // 「优秀素质」惩罚只作用于下一张：打出对应类型后清零
        if (!cmd.UseBurst)
        {
            if (def.Type == CardType.Spell) p.NextTurnSpellCostPenalty = 0;
            else if (def.Type == CardType.Minion) p.NextTurnMinionCostPenalty = 0;
        }
        if (def.Overload is > 0) p.OverloadNext += def.Overload.Value;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

        p.Hand.Remove(ent.Id);
        bool hadStaticEcho = HasKeyword(state, ent, KeywordFlags.Echo);
        events.Add(new CardPlayedEvt(p.Seat, ent.Id, def.Id, manaPaid, cmd.UseBurst));
        if (def.HasTribe("Elemental")) p.PlayedElementalThisTurn = true;
        for (int ti = 0; ti < def.Tribes.Count; ti++)
        {
            string tribe = def.Tribes[ti];
            if (!p.PlayedTribesThisTurn.Contains(tribe)) p.PlayedTribesThisTurn.Add(tribe);
        }

        if (def.Type == CardType.Minion)
        {
            p.Metrics.MinionsPlayed++;

            // 神器「龙之镜」：每回合第一次打出龙随从时，将一张法力消耗-4的复制置入手牌
            if (def.HasTribe("Dragon") && !p.DragonMirrorUsedThisTurn && HasRelic(state, p.Seat, RelicEffectKind.DragonMirror))
            {
                p.DragonMirrorUsedThisTurn = true;
                events.Add(new RelicTriggeredEvt(p.Seat, "R-08"));
                if (p.Hand.Count < state.Config.MaxHandSize)
                {
                    var mirrorCopy = CloneCardEntityAsCopy(state, ent, p.Seat, Zone.Hand);
                    mirrorCopy.BaseCost = Math.Max(0, def.Cost - 4);
                    mirrorCopy.Enchantments.RemoveAll(enc => enc.CostDelta > 0);
                    p.Hand.Add(mirrorCopy.Id);
                    events.Add(new CardDrawnEvt(p.Seat, mirrorCopy.Id, def.Id));
                    Effects.OnCardAddedToHand(state, p.Seat, mirrorCopy.Id, events);
                }
            }

            ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.Board);
            EffectExecutor.PlaceMinionIntoSlot(state, p, ent, cmd.SlotIndex, events);
            Effects.OnMinionSummoned(state, ent, events);

            // 造物牌相关触发：机械降神（英雄技能回蓝）/ 加速装置（造物随从回蓝）
            if (def.HasTribe("Artifact"))
                Effects.NotifyArtifactPlayed(state, p, ent, true, events);

            // 元素随从登场：地标「冰翡底 伊尼恩摇篮」
            if (def.HasTribe("Elemental"))
                Effects.NotifyElementalSummoned(state, ent, events);

            // 神器「狂野凶猛的大自然」：使用野兽牌时抽一张牌，若抽到野兽，那张牌获得 +2/+2
            if (def.HasTribe("Beast") && HasRelic(state, p.Seat, RelicEffectKind.WildNature))
            {
                events.Add(new RelicTriggeredEvt(p.Seat, "R-15"));
                if (DrawOneCard(state, p, events) is { } drawnId)
                {
                    var drawnEnt = state.GetEntity(drawnId);
                    if (GetCardDef(drawnEnt.CardId).HasTribe("Beast"))
                    {
                        drawnEnt.Enchantments.Add(new Enchantment
                        {
                            Id = state.NextEnchantmentId++,
                            SourceCardId = "R-15",
                            AtkDelta = 2,
                            HpDelta = 2,
                        });
                        events.Add(new BuffedEvt(drawnEnt.Id, 2, 2));
                    }
                }
            }

            // 登场 / 抉择 / 爆裂依次入队
            var minionEffects = GetEffects(state, ent);
            Effects.EnqueueEffectsForTrigger(state, minionEffects, Trigger.Battlecry, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex, events: events);
            Effects.EnqueueChooseOne(state, minionEffects, cmd.ChooseIndex, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, events: events);
            if (cmd.UseBurst)
                Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.Burst, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex, events: events);

            // 神器「活死人的呼声」：从手牌打出随从后，立即无损触发其亡语
            if (HasRelic(state, p.Seat, RelicEffectKind.CallOfTheHaunted) && FindEffectWithTrigger(minionEffects, Trigger.Deathrattle) != null)
            {
                events.Add(new RelicTriggeredEvt(p.Seat, "R-12"));
                Effects.EnqueueEffectsForTrigger(state, minionEffects, Trigger.Deathrattle, p.Seat, ent.Id, def.Id, preferredSlot: cmd.SlotIndex, events: events);
            }

            state.ActionQueue.Add(new QueuedAction
            {
                Action = new ActionDef { Op = ActionOp.CheckEnemyMinionPlayedTraps },
                OwnerSeat = p.Seat,
                SourceEntityId = ent.Id,
                SourceCardId = def.Id,
                ChosenTargetId = ent.Id,
                PreferredSlot = cmd.SlotIndex,
            });
        }
        else if (def.Type == CardType.Spell)
        {
            if (def.Id != RulesConfig.CoinCardId)
            {
                p.SpellsCastHistory.Add(def.Id);
                p.Metrics.SpellsPlayed++;
            }

            // 友方施放法术触发（如熟练的黑魔术师，按上场顺序入队）
            EnqueueFriendlySpellTriggers(state, p);

            if (def.IsEquipment)
            {
                bool overloadAll = HasRelic(state, p.Seat, RelicEffectKind.OverloadAllTargets);
                var hosts = overloadAll
                    ? GetValidEquipmentHosts(state, p, def)
                    : new List<Entity> { state.GetEntity(cmd.TargetId) };
                if (overloadAll && hosts.Count > 0)
                    events.Add(new RelicTriggeredEvt(p.Seat, "R-05"));

                for (int hi = 0; hi < hosts.Count; hi++)
                {
                    var host = hosts[hi];
                    var eqEnt = hi == 0 ? ent : CloneCardEntityAsCopy(state, ent, p.Seat, Zone.Attached);
                    if (host.EquipmentId > 0)
                        DestroyEquipment(state, host, events, "替换装备");

                    if (hi == 0) ApplyZoneTransitionRule(state, eqEnt, Zone.Hand, Zone.Attached);
                    eqEnt.AttachmentKind = AttachmentKind.Equipment;
                    eqEnt.AttachedToId = host.Id;
                    eqEnt.SlotIndex = -1;
                    eqEnt.PlayOrder = state.NextPlayOrder++;
                    host.EquipmentId = eqEnt.Id;
                    events.Add(new EquipmentAttachedEvt(p.Seat, eqEnt.Id, def.Id, host.Id));
                }
            }
            else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
            {
                p.SpellSlots[cmd.SlotIndex] = ent.Id;
                ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.SpellZone);
                ent.SlotIndex = cmd.SlotIndex;
                ent.PlayOrder = state.NextPlayOrder++;
                ent.PlacedTurnNumber = state.TurnNumber;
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

                if (ent.IsEchoCopy)
                {
                    ent.Zone = Zone.Removed;
                    ent.SlotIndex = -1;
                }
                else
                {
                    ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.Graveyard);
                    ent.SlotIndex = -1;
                    p.Graveyard.Add(ent.Id);
                }

                Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.OnPlaySpell, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, events: events);
                Effects.EnqueueChooseOne(state, def.Effects, cmd.ChooseIndex, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, events: events);
                if (cmd.UseBurst)
                    Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.Burst, p.Seat, ent.Id, def.Id, chosenTargetId: cmd.TargetId, events: events);
            }
        }

        if (hadStaticEcho && p.Hand.Count < state.Config.MaxHandSize)
        {
            var echoCopy = CloneCardEntityAsCopy(state, ent, p.Seat, Zone.Hand);
            echoCopy.IsEchoCopy = true;
            p.Hand.Add(echoCopy.Id);
            events.Add(new EchoCreatedEvt(p.Seat, echoCopy.Id, def.Id));
        }
    }

    /// <summary>「发现并施放」：不支付法力，直接结算选中的法术（需要目标时自动选取合法目标）。</summary>
    public void CastSpellForFree(GameState state, PlayerState p, CardDef def, Entity? existing, List<GameEvent> events)
    {
        if (def.Type != CardType.Spell) return;

        // 复用原实体（如从墓地发现的那张），避免留下一张幽灵副本
        var ent = existing ?? CreateCardEntity(state, def, p.Seat, Zone.Graveyard);
        ent.Zone = Zone.Graveyard;
        ent.SlotIndex = -1;
        if (!p.Graveyard.Contains(ent.Id)) p.Graveyard.Add(ent.Id);
        events.Add(new CardPlayedEvt(p.Seat, ent.Id, def.Id, 0, false));

        if (def.HasTribe("Elemental")) p.PlayedElementalThisTurn = true;
        for (int ti = 0; ti < def.Tribes.Count; ti++)
        {
            string tribe = def.Tribes[ti];
            if (!p.PlayedTribesThisTurn.Contains(tribe)) p.PlayedTribesThisTurn.Add(tribe);
        }
        if (def.Id != RulesConfig.CoinCardId)
        {
            p.SpellsCastHistory.Add(def.Id);
            p.Metrics.SpellsPlayed++;
        }
        EnqueueFriendlySpellTriggers(state, p);

        int targetId = AutoPickSpellTarget(state, p, def, ent.Id);
        Effects.EnqueueEffectsForTrigger(state, def.Effects, Trigger.OnPlaySpell, p.Seat, ent.Id, def.Id, chosenTargetId: targetId, events: events);
        Effects.EnqueueChooseOne(state, def.Effects, 0, p.Seat, ent.Id, def.Id, chosenTargetId: targetId, events: events);
    }

    /// <summary>效果施放法术时自动挑选一个合法目标（确定性随机）。</summary>
    private int AutoPickSpellTarget(GameState state, PlayerState p, CardDef def, int sourceEntityId)
    {
        var selector = GetPlayTargetSelector(def.Effects, Trigger.OnPlaySpell, 0);
        if (selector == null) return 0;
        var targets = Effects.ResolveEntities(state, selector, p.Seat, sourceEntityId, forPlayerTargeting: true);
        targets.RemoveAll(t => t.IsDestroyed || t.IsDormant);
        if (targets.Count == 0) return 0;
        return targets[state.Rng.NextInt(targets.Count)].Id;
    }

    private void EnqueueFriendlySpellTriggers(GameState state, PlayerState p)
    {
        var passiveSpell = GetPassiveHeroPowerEffects(p);
        if (passiveSpell.Count > 0)
            Effects.EnqueueEffectsForTrigger(state, passiveSpell, Trigger.OnSpellCastFriendly, p.Seat, p.HeroEntityId, p.HeroId);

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
        var materialEntityIds = new List<int>(cmd.MaterialIds.Length);
        foreach (int id in cmd.MaterialIds)
        {
            var material = state.GetEntity(id);
            materialEntityIds.Add(material.Id);
            attack += GetAttack(state, material);
            health += GetHealth(state, material);
            fusion.InheritedKeywords |= material.Keywords;
            foreach (var enchantment in material.Enchantments) fusion.InheritedKeywords |= enchantment.GrantedKeywords;
            fusion.InheritedMultiStrike = Math.Max(fusion.InheritedMultiStrike, GetMaxAttacks(state, material));
            fusion.InheritedCardIds.Add(material.CardId);
            fusion.InheritedCardIds.AddRange(material.InheritedCardIds);
        }
        // 融合消耗只是区域移动，不发出死亡、离场触发或死亡历史；按正向移动(战场→墓地)保留素材自身强化。
        foreach (int id in cmd.MaterialIds)
        {
            var material = state.GetEntity(id);
            var matOwner = state.Players[material.OwnerSeat];
            int slot = material.SlotIndex;
            if (slot >= 0 && slot < matOwner.MinionSlots.Length && matOwner.MinionSlots[slot] == material.Id)
                matOwner.MinionSlots[slot] = 0;
            DestroyAttachmentsOnLeave(state, material, events);
            ApplyZoneTransitionRule(state, material, Zone.Board, Zone.Graveyard);
            material.SlotIndex = -1;
            matOwner.Graveyard.Add(material.Id);
            events.Add(new FusionMaterialUsedEvt(material.OwnerSeat, material.Id, slot));
            // 融合素材也算「离开战场」：鹰身离场类陷阱照常触发
            Effects.TriggerHarpieLeftBoardTraps(state, material, events);
        }
        fusion.BaseAtk = attack;
        fusion.BaseHp = health;
        fusion.Damage = 0;
        fusion.Keywords |= fusion.InheritedKeywords;
        player.Metrics.FusionsSummoned++;
        player.ExtraDeck.Remove(fusion.Id);
        ApplyZoneTransitionRule(state, fusion, Zone.ExtraDeck, Zone.Board);
        EffectExecutor.PlaceMinionIntoSlot(state, player, fusion, cmd.SlotIndex, events);
        Effects.OnMinionSummoned(state, fusion, events);
        Effects.TriggerFusionSummoned(state, materialEntityIds, events);
        var effects = GetEffects(state, fusion);
        Effects.EnqueueEffectsForTrigger(state, effects, Trigger.Battlecry, player.Seat, fusion.Id, fusion.CardId, chosenTargetId: cmd.TargetId, preferredSlot: cmd.SlotIndex, events: events);
        Effects.EnqueueChooseOne(state, effects, cmd.ChooseIndex, player.Seat, fusion.Id, fusion.CardId, chosenTargetId: cmd.TargetId, events: events);
    }

    private void ExecuteAttack(GameState state, AttackCmd cmd, List<GameEvent> events)
    {
        var attacker = state.GetEntity(cmd.AttackerId);
        ResolveAttack(state, attacker, cmd.TargetId, events, consumeAttack: true);
    }

    /// <summary>完整攻击结算（含攻击前陷阱、反击、攻击后触发、武器耐久）。</summary>
    public void ResolveAttack(GameState state, Entity attacker, int targetId, List<GameEvent> events, bool consumeAttack)
    {
        if (consumeAttack) attacker.AttacksThisTurn++;
        RemoveKeywordFlag(attacker, KeywordFlags.Stealth);
        attacker.IsAttacking = true;
        events.Add(new AttackDeclaredEvt(attacker.Id, targetId));

        try
        {
            // 攻击前陷阱结算（魔法筒改目标、神圣防护罩免疫并反伤）
            Effects.ResolvePreAttackTraps(state, attacker, ref targetId, out bool prevented, events);

            if (!prevented
                && !attacker.IsDestroyed && GetHealth(state, attacker) > 0 && attacker.Zone is Zone.Board or Zone.HeroZone)
            {
                var target = state.TryGetEntity(targetId);
                if (target != null && !target.IsDestroyed && GetHealth(state, target) > 0 && target.Zone is Zone.Board or Zone.HeroZone)
                {
                    int atkDmg = GetAttack(state, attacker);
                    int counterDmg = target.Zone == Zone.Board ? GetAttack(state, target) : 0;
                    int excess = 0;
                    if (target.Zone == Zone.Board && HasTrample(state, attacker)
                        && !HasKeyword(state, target, KeywordFlags.DivineShield)
                        && !HasKeyword(state, target, KeywordFlags.Immune))
                    {
                        excess = Math.Max(0, atkDmg - (GetHealth(state, target) + target.Armor));
                    }

                    DealDamage(state, target, atkDmg, events, attacker);
                    if (excess > 0) DealTrampleOverflow(state, attacker, target, excess, events);

                    if (counterDmg > 0 && !HasImmuneWhileAttacking(state, attacker))
                        DealDamage(state, attacker, counterDmg, events, target);

                    // 攻击后触发（如海马侠：该随从攻击后，抽一张龙牌）
                    if (attacker.Zone == Zone.Board)
                    {
                        var atkDef = GetCardDef(attacker.CardId);
                        Effects.EnqueueEffectsForTrigger(state, GetEffects(state, attacker), Trigger.AfterSelfAttack, attacker.OwnerSeat, attacker.Id, atkDef.Id, chosenTargetId: target.Id);
                        for (int si = 0; si < attacker.SupportIds.Count; si++)
                        {
                            var support = state.TryGetEntity(attacker.SupportIds[si]);
                            if (support == null) continue;
                            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, support), Trigger.OnHostAttack, attacker.OwnerSeat, support.Id, support.CardId, chosenTargetId: target.Id);
                        }
                    }
                }
            }
        }
        finally
        {
            attacker.IsAttacking = false;
            ConsumeWeaponDurability(state, attacker, events);
        }
    }

    private string DescribeDamageSource(Entity? source)
    {
        if (source == null) return "";
        if (source.Zone == Zone.HeroZone)
        {
            for (int i = 0; i < Db.Heroes.Count; i++)
                if (Db.Heroes[i].Id == source.CardId) return Db.Heroes[i].Name;
            return "英雄";
        }
        return GetCardDef(source.CardId).Name;
    }

    private void DealTrampleOverflow(GameState state, Entity attacker, Entity target, int excess, List<GameEvent> events)
    {
        var targetOwner = state.Players[target.OwnerSeat];
        Entity? enemyHero = null;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team == state.Players[attacker.OwnerSeat].Team) continue;
            enemyHero = state.GetEntity(p.HeroEntityId);
            break;
        }
        if (enemyHero != null)
            DealDamage(state, enemyHero, excess, events, attacker);
    }

    private void ConsumeWeaponDurability(GameState state, Entity attacker, List<GameEvent> events)
    {
        if (attacker.Zone != Zone.HeroZone || attacker.EquipmentId <= 0) return;
        var equipment = state.TryGetEntity(attacker.EquipmentId);
        if (equipment == null || equipment.Zone != Zone.Attached) return;
        equipment.Durability--;
        events.Add(new EquipmentDurabilityEvt(equipment.Id, equipment.Durability));
        if (equipment.Durability <= 0)
            DestroyEquipment(state, attacker, events, "耐久耗尽");
    }

    private void ExecuteTrade(GameState state, PlayerState p, TradeCmd cmd, List<GameEvent> events)
    {
        var ent = state.GetEntity(cmd.EntityId);
        p.Mana -= state.Config.TradeCost;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

        p.Hand.Remove(ent.Id);
        int? drawnId = DrawOneCard(state, p, events);

        // 手牌 → 牌库属于逆向移动，未写“保留强化”故清除身上的强化效果
        ApplyZoneTransitionRule(state, ent, Zone.Hand, Zone.Deck);
        p.Deck.Add(ent.Id);
        state.Rng.Shuffle(p.Deck);
        events.Add(new CardTradedEvt(p.Seat, ent.Id, drawnId));
    }

    /// <summary>某座位第 column 列的对面，敌方卡牌数量（敌方随从 + 敌方后场牌）。</summary>
    public int CountEnemyCardsInFacingColumn(GameState state, int seat, int column)
    {
        if (seat < 0 || seat >= state.Players.Length || column < 0) return 0;
        int team = state.Players[seat].Team;
        int count = 0;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team == team) continue;
            if (column < p.MinionSlots.Length)
            {
                int mid = p.MinionSlots[column];
                if (mid != 0)
                {
                    var m = state.GetEntity(mid);
                    if (!m.IsDestroyed && !m.IsDormant && GetHealth(state, m) > 0) count++;
                }
            }
            if (column < p.SpellSlots.Length && p.SpellSlots[column] != 0) count++;
        }
        return count;
    }

    /// <summary>某座位第 column 列对面的敌方随从（按座位顺序取第一个）。</summary>
    public Entity? FindEnemyMinionInFacingColumn(GameState state, int seat, int column)
    {
        if (seat < 0 || seat >= state.Players.Length || column < 0) return null;
        int team = state.Players[seat].Team;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive || p.Team == team) continue;
            if (column >= p.MinionSlots.Length) continue;
            int mid = p.MinionSlots[column];
            if (mid == 0) continue;
            var m = state.GetEntity(mid);
            if (m.IsDestroyed || m.IsDormant || GetHealth(state, m) <= 0) continue;
            return m;
        }
        return null;
    }

    /// <summary>当前手牌/战场上的地标（全局唯一）。</summary>
    public Entity? FindLandmark(GameState state)
    {
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int id = p.SpellSlots[slot];
                if (id == 0) continue;
                var ent = state.GetEntity(id);
                if (GetCardDef(ent.CardId).IsLandmark) return ent;
            }
        }
        return null;
    }

    /// <summary>指定座位是否控制某张具名地标。</summary>
    public bool ControlsLandmark(GameState state, int seat, string landmarkName)
    {
        if (seat < 0 || seat >= state.Players.Length) return false;
        var p = state.Players[seat];
        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int id = p.SpellSlots[slot];
            if (id == 0) continue;
            var def = GetCardDef(state.GetEntity(id).CardId);
            if (def.IsLandmark && def.Name == landmarkName) return true;
        }
        return false;
    }

    private bool HasAmuletNamed(GameState state, int seat, string name)
    {
        var p = state.Players[seat];
        for (int slot = 0; slot < p.SpellSlots.Length; slot++)
        {
            int id = p.SpellSlots[slot];
            if (id == 0) continue;
            var def = GetCardDef(state.GetEntity(id).CardId);
            if (def.SpellKind == SpellKind.Amulet && def.Name == name) return true;
        }
        return false;
    }

    /// <summary>「冰翡咒缚」：对方突袭/冲锋无效。</summary>
    private bool IsRushChargeSuppressed(GameState state, Entity e)
    {
        if (e.OwnerSeat < 0 || e.OwnerSeat >= state.Players.Length) return false;
        int myTeam = state.Players[e.OwnerSeat].Team;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var opp = state.Players[s];
            if (!opp.IsAlive || opp.Team == myTeam) continue;
            if (HasAmuletNamed(state, opp.Seat, "冰翡咒缚")) return true;
        }
        return false;
    }

    /// <summary>「冰翡帝 科斯默克洛」：对手控制地标时，其对手的登场/抉择效果无效。</summary>
    public bool IsEntryEffectSuppressed(GameState state, int effectOwnerSeat)
    {
        if (effectOwnerSeat < 0 || effectOwnerSeat >= state.Players.Length) return false;
        int myTeam = state.Players[effectOwnerSeat].Team;
        for (int s = 0; s < state.Players.Length; s++)
        {
            var opp = state.Players[s];
            if (!opp.IsAlive || opp.Team == myTeam) continue;
            if (!ControlsLandmark(state, opp.Seat, "冰翡底 伊尼恩摇篮")) continue;
            for (int slot = 0; slot < opp.MinionSlots.Length; slot++)
            {
                int mid = opp.MinionSlots[slot];
                if (mid == 0) continue;
                if (GetCardDef(state.GetEntity(mid).CardId).Name == "冰翡帝 科斯默克洛") return true;
            }
        }
        return false;
    }

    /// <summary>地标锁定中（打出者的下个回合结束前，双方都不能再打出地标）。</summary>
    public bool IsLandmarkLocked(GameState state) =>
        state.LandmarkLockSeat >= 0 && state.TurnNumber <= state.LandmarkLockExpireTurn;

    private string? ValidatePlayLandmark(GameState state, PlayerState p, PlayLandmarkCmd cmd)
    {
        if (p.Team != state.CurrentTeam || p.TurnEnded) return "现在不是你的回合";
        if (!p.ExtraDeck.Contains(cmd.EntityId)) return "该地标不在额外牌组中";
        var ent = state.GetEntity(cmd.EntityId);
        var def = GetCardDef(ent.CardId);
        if (!def.IsLandmark) return "该牌不是地标";
        if (IsLandmarkLocked(state)) return "地标锁定中：需等到发动者下个回合结束";
        if (p.Mana < GetCost(state, ent)) return "法力不足";
        bool hasSlot = false;
        for (int i = 0; i < p.SpellSlots.Length; i++)
            if (p.SpellSlots[i] == 0) { hasSlot = true; break; }
        if (!hasSlot) return "后援区没有空位";
        return null;
    }

    private void ExecutePlayLandmark(GameState state, PlayerState p, PlayLandmarkCmd cmd, List<GameEvent> events)
    {
        var ent = state.GetEntity(cmd.EntityId);
        var def = GetCardDef(ent.CardId);
        int manaPaid = GetCost(state, ent);
        p.Mana -= manaPaid;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

        p.ExtraDeck.Remove(ent.Id);

        // 全局唯一：先消灭旧地标
        var old = FindLandmark(state);
        if (old != null)
        {
            var oldOwner = state.Players[old.OwnerSeat];
            int oldSlot = old.SlotIndex;
            if (oldSlot >= 0 && oldSlot < oldOwner.SpellSlots.Length && oldOwner.SpellSlots[oldSlot] == old.Id)
                oldOwner.SpellSlots[oldSlot] = 0;
            old.SlotIndex = -1;
            old.Zone = Zone.Graveyard;
            oldOwner.Graveyard.Add(old.Id);
            events.Add(new LandmarkDestroyedEvt(oldOwner.Seat, old.Id, old.CardId, oldSlot));
        }

        int slot = -1;
        for (int i = 0; i < p.SpellSlots.Length; i++)
            if (p.SpellSlots[i] == 0) { slot = i; break; }
        if (slot < 0) return;

        ent.Zone = Zone.SpellZone;
        ent.OwnerSeat = p.Seat;
        ent.SlotIndex = slot;
        ent.PlacedTurnNumber = state.TurnNumber;
        ent.SummonedThisTurn = true;
        p.SpellSlots[slot] = ent.Id;

        // 锁定：直到打出者的下个回合结束
        state.LandmarkLockSeat = p.Seat;
        state.LandmarkLockExpireTurn = state.TurnNumber + 2;

        events.Add(new SpellPlacedEvt(p.Seat, ent.Id, def.Id, SpellKind.Landmark, slot));
        Effects.EnqueueEffectsForTrigger(state, GetEffects(state, ent), Trigger.OnPlaySpell, p.Seat, ent.Id, def.Id, events: events);
    }

    private void ExecuteHeroPower(GameState state, PlayerState p, HeroPowerCmd cmd, List<GameEvent> events)
    {
        var heroPower = GetHeroPower(p);
        p.Mana -= heroPower.Cost;
        p.HeroPowerUsedThisTurn = true;
        events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));
        events.Add(new HeroPowerUsedEvt(p.Seat, cmd.TargetId));

        Effects.EnqueueEffectsForTrigger(state, heroPower.Effects, Trigger.HeroPower, p.Seat, p.HeroEntityId, p.HeroId, chosenTargetId: cmd.TargetId, events: events);
    }

    private void ExecuteEndTurnForSeat(GameState state, PlayerState p, List<GameEvent> events)
    {
        p.TurnEnded = true;

        // 地标锁定到期：发动者的下个回合结束时解除
        if (state.LandmarkLockSeat == p.Seat && state.TurnNumber >= state.LandmarkLockExpireTurn)
        {
            state.LandmarkLockSeat = -1;
            state.LandmarkLockExpireTurn = -1;
        }

        // 回合结束自身触发（含被动英雄技能、随从与后场护符）
        var passiveEnd = GetPassiveHeroPowerEffects(p);
        if (passiveEnd.Count > 0)
            Effects.EnqueueEffectsForTrigger(state, passiveEnd, Trigger.TurnEndSelf, p.Seat, p.HeroEntityId, p.HeroId);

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

        for (int i = 0; i < p.Hand.Count; i++)
        {
            var card = state.GetEntity(p.Hand[i]);
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, card), Trigger.TurnEndInHand, p.Seat, card.Id, card.CardId);
        }

        // 任意一方回合结束触发（如危险机器6型：双方回合结束都转盘）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var other = state.Players[s];
            if (!other.IsAlive) continue;
            for (int slot = 0; slot < other.SpellSlots.Length; slot++)
            {
                int id = other.SpellSlots[slot];
                if (id == 0) continue;
                var spell = state.GetEntity(id);
                Effects.EnqueueEffectsForTrigger(state, GetEffects(state, spell), Trigger.TurnEndAny, other.Seat, id, spell.CardId);
            }
        }

        // 延迟返回手牌（「星遗物的机忆」：在**对方**回合结束时回手）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var delayedOwner = state.Players[s];
            if (!delayedOwner.IsAlive || delayedOwner.Team == p.Team) continue;
            if (delayedOwner.PendingEndTurnReturns.Count == 0) continue;
            var pendingReturns = new List<int>(delayedOwner.PendingEndTurnReturns);
            delayedOwner.PendingEndTurnReturns.Clear();
            for (int i = 0; i < pendingReturns.Count; i++)
            {
                var ent = state.TryGetEntity(pendingReturns[i]);
                if (ent == null || ent.Zone != Zone.Board || ent.OwnerSeat != delayedOwner.Seat || ent.IsDestroyed) continue;
                Effects.ReturnEntityToHandPublic(state, ent, events);
            }
        }

        // 一次性延迟抽牌（如「创造术」：本回合结束时抽一张牌）
        if (p.PendingEndTurnDraws > 0)
        {
            int pendingDraws = p.PendingEndTurnDraws;
            p.PendingEndTurnDraws = 0;
            for (int i = 0; i < pendingDraws; i++) DrawOneCard(state, p, events);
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

        // 本回合临时附魔到期（覆盖该玩家名下所有区域的实体）
        for (int i = 0; i < state.Entities.Count; i++)
            if (state.Entities[i].OwnerSeat == p.Seat)
                ExpireTemporaryEnchantments(state.Entities[i]);

        // 「优秀素质」：到该回合结束仍未打出对应类型的牌 → 惩罚作废
        for (int s = 0; s < state.Players.Length; s++)
        {
            var penalized = state.Players[s];
            if (penalized.CostPenaltyTurn < 0 || penalized.CostPenaltyTurn > state.TurnNumber) continue;
            penalized.NextTurnSpellCostPenalty = 0;
            penalized.NextTurnMinionCostPenalty = 0;
            penalized.CostPenaltyTurn = -1;
        }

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
        // 先结算完“回合结束”触发，再解除冻结（冻结随从在回合结束效果中仍视为冻结）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (p.Team != state.CurrentTeam || !p.TurnEnded) continue;
            TryUnfreezeAtTurnEnd(state, state.GetEntity(p.HeroEntityId), events);
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                if (p.MinionSlots[slot] != 0) TryUnfreezeAtTurnEnd(state, state.GetEntity(p.MinionSlots[slot]), events);
        }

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
            ApplyZoneTransitionRule(state, ent, Zone.Deck, Zone.Graveyard);
            p.Graveyard.Add(ent.Id);
            events.Add(new CardBurnedEvt(p.Seat, ent.Id, ent.CardId));
            return null;
        }

        ApplyZoneTransitionRule(state, ent, Zone.Deck, Zone.Hand);
        p.Hand.Add(ent.Id);
        events.Add(new CardDrawnEvt(p.Seat, ent.Id, ent.CardId, FromDeck: true));
        Effects.OnCardAddedToHand(state, p.Seat, ent.Id, events);
        return ent.Id;
    }

    public void DealDamage(GameState state, Entity target, int amount, List<GameEvent> events, Entity? source = null, int? sourceOwnerSeat = null)
    {
        if (amount <= 0) return;
        if (target.IsDormant) return;
        if (HasKeyword(state, target, KeywordFlags.Immune)) return;
        if (target.IsAttacking && HasImmuneWhileAttacking(state, target)) return;

        // 英雄受到伤害前：魔术师防护等减伤/免疫陷阱
        if (target.Zone == Zone.HeroZone)
        {
            amount = Effects.ApplyHeroDamageTraps(state, target, amount, events);
            if (amount <= 0) return;
        }

        if (HasKeyword(state, target, KeywordFlags.DivineShield))
        {
            RemoveKeywordFlag(target, KeywordFlags.DivineShield);
            events.Add(new DivineShieldPoppedEvt(target.Id));
            return;
        }

        int killerSeat = sourceOwnerSeat ?? source?.OwnerSeat ?? -1;
        if (killerSeat >= 0) target.LastDestroyedBySeat = killerSeat;

        int armorAbsorbed = Math.Min(target.Armor, amount);
        target.Armor -= armorAbsorbed;
        int hpDamage = amount - armorAbsorbed;
        target.Damage += hpDamage;
        SyncSharedTeamHeroPool(state, target);
        if (target.Zone == Zone.HeroZone)
        {
            var targetOwner = state.Players[target.OwnerSeat];
            targetOwner.Metrics.DamageTaken += hpDamage;
            if (hpDamage > 0)
            {
                targetOwner.LastHeroDamageSource = DescribeDamageSource(source);
                targetOwner.LastHeroDamageAmount = amount;
                targetOwner.LastHeroDamageTurn = state.TurnNumber;
            }
            if (killerSeat >= 0 && killerSeat < state.Players.Length && state.Players[killerSeat].Team != targetOwner.Team)
            {
                state.Players[killerSeat].Metrics.DamageDealt += amount;
                int remainHp = GetHealth(state, target);
                if (remainHp < 0)
                    state.Players[killerSeat].Metrics.OverkillDamage = Math.Max(state.Players[killerSeat].Metrics.OverkillDamage, -remainHp);
            }
        }
        events.Add(new DamagedEvt(target.Id, amount, armorAbsorbed, hpDamage));
        if (source != null && HasKeyword(state, source, KeywordFlags.Deathtouch) && target.Zone == Zone.Board)
        {
            target.IsDestroyed = true;
            events.Add(new DestroyedEvt(target.Id));
        }
        if (source != null && HasFreezeOnDamage(state, source) && target.Zone is Zone.Board or Zone.HeroZone)
        {
            FreezeEntity(state, target, events);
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

        // 受伤后触发（如棉花糖：受到伤害后获得屏障）
        if (target.Zone == Zone.Board && !target.IsDestroyed && GetHealth(state, target) > 0)
            Effects.NotifyDamagedSelf(state, target, events);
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

    /// <summary>死亡后仍要保留强化的卡（骷髅骑士的亡语会把它带强化移回手牌）。</summary>
    public bool PreservesBuffsOnDeath(GameState state, Entity e)
    {
        var fx = GetEffects(state, e);
        for (int i = 0; i < fx.Count; i++)
            for (int a = 0; a < fx[i].Actions.Count; a++)
                if (fx[i].Actions[a].Op == ActionOp.Script && fx[i].Actions[a].Name == "SkullKnight") return true;
        return false;
    }

    public bool HasFreezeOnDamage(GameState state, Entity e)
    {
        if (e.Zone == Zone.HeroZone) return false;
        if (GetCardDef(e.CardId).FreezeOnDamage) return true;
        foreach (var cardId in e.InheritedCardIds)
            if (GetCardDef(cardId).FreezeOnDamage) return true;
        if (e.Zone == Zone.Board)
        {
            for (int i = 0; i < e.SupportIds.Count; i++)
            {
                var support = state.TryGetEntity(e.SupportIds[i]);
                if (support != null && GetCardDef(support.CardId).Synergy?.FreezeOnDamage == true) return true;
            }
        }
        return false;
    }

    /// <summary>该角色是否只能被伤害消灭（千年龙，含融合继承）。</summary>
    public bool IsOnlyDiedByDamage(Entity e)
    {
        if (e.Zone == Zone.HeroZone) return false;
        if (GetCardDef(e.CardId).OnlyDiedByDamage) return true;
        foreach (var cardId in e.InheritedCardIds)
            if (GetCardDef(cardId).OnlyDiedByDamage) return true;
        return false;
    }

    public void FreezeEntity(GameState state, Entity target, List<GameEvent> events)
    {
        if (HasKeyword(state, target, KeywordFlags.Immune)) return;
        int maxAttacks = GetMaxAttacks(state, target);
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

    // ======================== 装备 / 协同后援 ========================

    /// <summary>消灭宿主身上的装备并触发装备亡语。</summary>
    public void DestroyEquipment(GameState state, Entity host, List<GameEvent> events, string reason)
    {
        if (host.EquipmentId <= 0) return;
        var equipment = state.TryGetEntity(host.EquipmentId);
        host.EquipmentId = 0;
        if (equipment == null) return;

        equipment.AttachedToId = 0;
        equipment.AttachmentKind = AttachmentKind.None;
        var owner = state.Players[equipment.OwnerSeat];
        ApplyZoneTransitionRule(state, equipment, Zone.Attached, Zone.Graveyard);
        equipment.SlotIndex = -1;
        owner.Graveyard.Add(equipment.Id);
        events.Add(new EquipmentDestroyedEvt(equipment.Id, host.Id));
        if (owner.IsAlive)
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, equipment), Trigger.Deathrattle, owner.Seat, equipment.Id, equipment.CardId, events: events);
    }

    /// <summary>消灭一个后援；sacrificed=true 表示代替宿主被消灭。</summary>
    public void DestroySupport(GameState state, Entity support, List<GameEvent> events, bool sacrificed)
    {
        if (support.Zone != Zone.Attached || support.AttachmentKind != AttachmentKind.Support) return;
        var host = state.TryGetEntity(support.AttachedToId);
        host?.SupportIds.Remove(support.Id);

        support.AttachedToId = 0;
        support.AttachmentKind = AttachmentKind.None;
        var owner = state.Players[support.OwnerSeat];
        ApplyZoneTransitionRule(state, support, Zone.Attached, Zone.Graveyard);
        support.SlotIndex = -1;
        owner.Graveyard.Add(support.Id);
        if (sacrificed)
            events.Add(new SupportSacrificedEvt(support.Id, host?.Id ?? 0));
        else
            events.Add(new EntityDiedEvt(support.Id, support.CardId, support.OwnerSeat, -1));
        if (owner.IsAlive)
            Effects.EnqueueEffectsForTrigger(state, GetEffects(state, support), Trigger.Deathrattle, owner.Seat, support.Id, support.CardId, events: events);
    }

    /// <summary>宿主离场（回手/回卡组/融合/死亡）时，装备与全部后援一并消灭。</summary>
    public void DestroyAttachmentsOnLeave(GameState state, Entity host, List<GameEvent> events)
    {
        DestroyEquipment(state, host, events, "宿主离场");
        while (host.SupportIds.Count > 0)
        {
            var support = state.TryGetEntity(host.SupportIds[0]);
            if (support == null || support.Zone != Zone.Attached || support.AttachmentKind != AttachmentKind.Support)
            {
                host.SupportIds.RemoveAt(0);
                continue;
            }
            DestroySupport(state, support, events, sacrificed: false);
        }
    }

    /// <summary>宿主将被消灭时，先挂先死一个后援；因伤害导致的生命不足补回 1 血。</summary>
    public bool TrySacrificeSupport(GameState state, Entity host, List<GameEvent> events)
    {
        if (host.Zone != Zone.Board || host.SupportIds.Count == 0) return false;
        var support = state.TryGetEntity(host.SupportIds[0]);
        if (support == null || support.Zone != Zone.Attached || support.AttachmentKind != AttachmentKind.Support)
        {
            host.SupportIds.RemoveAt(0);
            return TrySacrificeSupport(state, host, events);
        }

        DestroySupport(state, support, events, sacrificed: true);
        if (GetHealth(state, host) <= 0)
            host.Damage = Math.Max(0, GetMaxHealth(state, host) - 1);
        host.IsDestroyed = false;
        host.LastDestroyedBySeat = -1;
        return true;
    }

    /// <summary>控制权转移时装备/后援原地跟随宿主，并归属新控制者。</summary>
    public void TransferAttachmentsOwner(GameState state, Entity host, int newOwnerSeat)
    {
        if (host.EquipmentId > 0)
        {
            var equipment = state.TryGetEntity(host.EquipmentId);
            if (equipment != null) equipment.OwnerSeat = newOwnerSeat;
        }
        for (int i = 0; i < host.SupportIds.Count; i++)
        {
            var support = state.TryGetEntity(host.SupportIds[i]);
            if (support != null) support.OwnerSeat = newOwnerSeat;
        }
    }

    private void ExecuteAttachSupport(GameState state, PlayerState p, AttachSupportCmd cmd, List<GameEvent> events)
    {
        var supporter = state.GetEntity(cmd.SupporterId);
        var host = state.GetEntity(cmd.HostId);
        int oldSlot = supporter.SlotIndex;
        if (oldSlot < 0 || oldSlot >= p.MinionSlots.Length || p.MinionSlots[oldSlot] != supporter.Id)
            oldSlot = Array.IndexOf(p.MinionSlots, supporter.Id);
        if (oldSlot < 0) return;

        // 协同随从离场前，其自身装备/后援按“离场”处理。
        DestroyAttachmentsOnLeave(state, supporter, events);

        p.MinionSlots[oldSlot] = 0;
        supporter.SlotIndex = -1;
        supporter.Zone = Zone.Attached;
        supporter.AttachmentKind = AttachmentKind.Support;
        supporter.AttachedToId = host.Id;
        host.SupportIds.Add(supporter.Id);
        events.Add(new SupportAttachedEvt(p.Seat, supporter.Id, supporter.CardId, host.Id));
    }

    private void ExecuteDetachSupport(GameState state, PlayerState p, DetachSupportCmd cmd, List<GameEvent> events)
    {
        // 本回合解除过协同后，不能再进行协同
        p.SupportDetachedThisTurn = true;
        var supporter = state.GetEntity(cmd.SupporterId);
        int slot = cmd.SlotIndex >= 0 ? cmd.SlotIndex : EffectExecutor.FindSummonSlot(p);
        if (slot < 0 || slot >= p.MinionSlots.Length || p.MinionSlots[slot] != 0) return;
        var host = state.TryGetEntity(supporter.AttachedToId);
        host?.SupportIds.Remove(supporter.Id);

        supporter.AttachedToId = 0;
        supporter.AttachmentKind = AttachmentKind.None;
        supporter.SlotIndex = slot;
        supporter.Zone = Zone.Board;
        supporter.OwnerSeat = p.Seat;
        supporter.PlayOrder = state.NextPlayOrder++;
        p.MinionSlots[slot] = supporter.Id;
        events.Add(new SupportDetachedEvt(p.Seat, supporter.Id, slot));
    }

    public void ProcessDeathsAndWin(GameState state, List<GameEvent> events)
    {
        var enemyKilledOwners = new List<int>();
        // 循环结算：光环来源离场会让其它随从的生命上限下降，可能在同一时点产生新的死亡。
        while (true)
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
                    if (m.IsDormant) continue;
                    if (m.IsDestroyed || GetHealth(state, m) <= 0)
                    {
                        // 千年龙：只能被伤害消灭。效果/牺牲标记的“消灭”在此撤销，只有生命降到 0 才真正死亡。
                        if (m.IsDestroyed && GetHealth(state, m) > 0 && IsOnlyDiedByDamage(m))
                        {
                            m.IsDestroyed = false;
                            m.LastDestroyedBySeat = -1;
                            events.Add(new DestroyPreventedEvt(m.Id, m.CardId, m.OwnerSeat));
                            continue;
                        }
                        if (TrySacrificeSupport(state, m, events)) continue;
                        dyingMinions.Add(m);
                    }
                }
            }
            if (dyingMinions.Count == 0) break;

            dyingMinions.Sort((a, b) => a.PlayOrder.CompareTo(b.PlayOrder));
            for (int i = 0; i < dyingMinions.Count; i++)
            {
                var m = dyingMinions[i];
                var owner = state.Players[m.OwnerSeat];
                int killerSeat = m.LastDestroyedBySeat;
                int oldSlot = m.SlotIndex;
                DestroyAttachmentsOnLeave(state, m, events);
                if (oldSlot >= 0 && oldSlot < owner.MinionSlots.Length && owner.MinionSlots[oldSlot] == m.Id)
                    owner.MinionSlots[oldSlot] = 0;
                // 骷髅骑士：拼点胜利要「保留强化」移回手牌，因此死亡转场本身不能洗掉强化
                ApplyZoneTransitionRule(state, m, Zone.Board, Zone.Graveyard, keepEnchantments: PreservesBuffsOnDeath(state, m));
                m.SlotIndex = -1;
                owner.Graveyard.Add(m.Id);
                state.DeadMinionCardIds.Add(m.CardId);
                if (GetCardDef(m.CardId).HasTribe("Artifact")) owner.ArtifactsDied++;
                events.Add(new EntityDiedEvt(m.Id, m.CardId, m.OwnerSeat, oldSlot));

                // 离场触发：鹰身女妖的羽翼休息类陷阱 + 友方随从进入墓地触发（复仇的潜行剑士）
                Effects.NotifyFriendlyMinionDied(state, m, events);

                // 亡语按上场顺序依次入队，优先使用死亡随从原本的槽位（如青眼的少女亡语拉龙）
                if (owner.IsAlive)
                {
                    var mDef = GetCardDef(m.CardId);
                    Effects.EnqueueEffectsForTrigger(state, GetEffects(state, m), Trigger.Deathrattle, m.OwnerSeat, m.Id, mDef.Id, preferredSlot: oldSlot, events: events);
                    if (killerSeat >= 0 && killerSeat < state.Players.Length && state.Players[killerSeat].Team != owner.Team)
                        enemyKilledOwners.Add(owner.Seat);
                }
            }
        }

        for (int i = 0; i < enemyKilledOwners.Count; i++)
            Effects.TriggerFriendlyMinionDestroyedByEnemyTraps(state, enemyKilledOwners[i], events);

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
        for (int i = 0; i < state.Entities.Count; i++)
        {
            var e = state.Entities[i];
            if (e.OwnerSeat != p.Seat || e.Zone != Zone.Attached) continue;
            e.Zone = Zone.Removed;
            e.AttachedToId = 0;
            e.AttachmentKind = AttachmentKind.None;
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
