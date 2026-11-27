using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Events;
using CardGame.Core.Model;

namespace CardGame.Core.Rules;

public sealed record SeatSetup(int Seat, int Team, string HeroId, IReadOnlyList<string> DeckCardIds);

/// <summary>
/// 确定性核心规则引擎（M1 完整规则 + 光环与关键词计算）。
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

    public GameEngine(CardDatabase db)
    {
        Db = db;
    }

    public CardDef GetCardDef(string cardId) =>
        cardId == RulesConfig.CoinCardId ? CoinDef : Db.Get(cardId);

    // ======================== 对局初始化 ========================

    public static GameState Create1v1(CardDatabase db, ulong seed, string hero0, IReadOnlyList<string> deck0, string hero1, IReadOnlyList<string> deck1, RulesConfig? config = null) =>
        CreateGame(db, seed, new[]
        {
            new SeatSetup(0, 0, hero0, deck0),
            new SeatSetup(1, 1, hero1, deck1),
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
        }

        // 抽起手牌（先手队 3 张，后手队 4 张；幸运币在换牌结束后发给后手队）
        var discardEvts = new List<GameEvent>();
        for (int i = 0; i < players.Length; i++)
        {
            int count = players[i].Team == 0 ? cfg.FirstTeamStartHand : cfg.SecondTeamStartHand;
            for (int c = 0; c < count; c++)
                engine.DrawOneCard(state, players[i], discardEvts);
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

    public int GetCost(GameState state, Entity cardEntity)
    {
        var def = GetCardDef(cardEntity.CardId);
        int cost = cardEntity.BaseCost;
        for (int i = 0; i < cardEntity.Enchantments.Count; i++)
            cost += cardEntity.Enchantments[i].CostDelta;

        // 场上随从的费用修正光环（如黑魔术少女、人造人-念力震慑者）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var mDef = GetCardDef(state.GetEntity(mid).CardId);
                for (int ei = 0; ei < mDef.Effects.Count; ei++)
                {
                    var eff = mDef.Effects[ei];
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
        return Math.Max(0, cost);
    }

    /// <summary>计算指定座位当前的法术伤害加成。</summary>
    public int GetSpellDamage(GameState state, int seat)
    {
        var p = state.Players[seat];
        if (!p.IsAlive) return 0;
        int bonus = 0;
        for (int i = 0; i < p.MinionSlots.Length; i++)
        {
            int mid = p.MinionSlots[i];
            if (mid == 0) continue;
            var def = GetCardDef(state.GetEntity(mid).CardId);
            if (def.SpellDamage is { } sd) bonus += sd;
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

        // PendingChoice 挂起时只允许对应玩家提交 ChooseCmd
        if (state.PendingChoice != null)
        {
            if (cmd is not ChooseCmd ch) return "当前有待处理的选择";
            if (ch.Seat != state.PendingChoice.Seat) return "不是需要做出选择的玩家";
            int optCount = Math.Max(state.PendingChoice.OptionLabels.Count,
                Math.Max(state.PendingChoice.OptionCardIds.Count, state.PendingChoice.OptionEntityIds.Count));
            if (ch.OptionIndex < 0 || ch.OptionIndex >= optCount) return "无效选项索引";
            return null;
        }

        if (p.Team != state.CurrentTeam) return "不是本队回合";
        if (p.TurnEnded) return "你已结束本回合";

        return cmd switch
        {
            EndTurnCmd => null,
            PlayCardCmd play => ValidatePlayCard(state, p, play),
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

        // 费用 / 爆裂支付检查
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

        if (def.Type == CardType.Minion)
        {
            if (cmd.SlotIndex < 0 || cmd.SlotIndex >= p.MinionSlots.Length) return "必须选择合法随从槽位";
            if (p.MinionSlots[cmd.SlotIndex] != 0) return "该随从槽位已被占用";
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

        if (attacker.SummonedThisTurn && hasRush && !hasCharge && target.Zone == Zone.HeroZone)
            return "突袭随从在召唤当回合不能攻击英雄";

        // 嘲讽检查（免疫+嘲讽不生效）
        if (!IsEffectiveTaunt(state, target) && HasAnyBlockingTaunt(state, p.Team, targetOwner.Seat))
            return "必须先攻击具有嘲讽的随从";

        return null;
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
        return null;
    }

    private bool IsEffectiveTaunt(GameState state, Entity e) =>
        e.Zone == Zone.Board && HasKeyword(state, e, KeywordFlags.Taunt) && !HasKeyword(state, e, KeywordFlags.Immune);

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

    /// <summary>枚举指定座位当前所有合法命令（UI 高亮与 AI 决策共用）。</summary>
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
                int optCount = Math.Max(state.PendingChoice.OptionLabels.Count,
                    Math.Max(state.PendingChoice.OptionCardIds.Count, state.PendingChoice.OptionEntityIds.Count));
                for (int i = 0; i < optCount; i++) list.Add(new ChooseCmd(seat, i));
            }
            return list;
        }

        if (p.Team != state.CurrentTeam || p.TurnEnded) return list;

        // 1. 手牌：出牌（含爆裂分支）与交易
        for (int hi = 0; hi < p.Hand.Count; hi++)
        {
            int eid = p.Hand[hi];
            var ent = state.GetEntity(eid);
            var def = GetCardDef(ent.CardId);

            foreach (bool burst in def.Burst.HasValue ? new[] { false, true } : new[] { false })
            {
                if (def.Type == CardType.Minion)
                {
                    for (int slot = 0; slot < p.MinionSlots.Length; slot++)
                    {
                        var cmd = new PlayCardCmd(seat, eid, SlotIndex: slot, UseBurst: burst);
                        if (Validate(state, cmd) == null) list.Add(cmd);
                    }
                }
                else if (def.SpellKind is SpellKind.Trap or SpellKind.Amulet)
                {
                    for (int slot = 0; slot < p.SpellSlots.Length; slot++)
                    {
                        var cmd = new PlayCardCmd(seat, eid, SlotIndex: slot, UseBurst: burst);
                        if (Validate(state, cmd) == null) list.Add(cmd);
                    }
                }
                else
                {
                    var cmd = new PlayCardCmd(seat, eid, UseBurst: burst);
                    if (Validate(state, cmd) == null) list.Add(cmd);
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
        var hpCmd = new HeroPowerCmd(seat);
        if (Validate(state, hpCmd) == null) list.Add(hpCmd);

        // 4. 结束回合
        list.Add(new EndTurnCmd(seat));
        return list;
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

            case PlayCardCmd play:
                ExecutePlayCard(state, p, play, events);
                ProcessDeathsAndWin(state, events);
                break;

            case AttackCmd atk:
                ExecuteAttack(state, atk, events);
                ProcessDeathsAndWin(state, events);
                break;

            case TradeCmd tr:
                ExecuteTrade(state, p, tr, events);
                ProcessDeathsAndWin(state, events);
                break;

            case HeroPowerCmd hp:
                ExecuteHeroPower(state, p, hp, events);
                ProcessDeathsAndWin(state, events);
                break;

            case EndTurnCmd:
                ExecuteEndTurnForSeat(state, p, events);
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
            // 先从剩余牌库抽等量新牌，再将换掉的牌洗回牌库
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
            // 后手队每位玩家获得一张「幸运币」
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
            p.HeroPowerUsedThisTurn = false;
            p.MaxMana = Math.Min(state.Config.MaxMana, p.MaxMana + 1);
            p.OverloadLocked = p.OverloadNext;
            p.OverloadNext = 0;
            p.Mana = Math.Max(0, p.MaxMana - p.OverloadLocked);
            events.Add(new ManaUpdatedEvt(p.Seat, p.Mana, p.MaxMana, p.OverloadLocked, p.OverloadNext));

            // 随从解除召唤失调、重置攻击计数
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                m.SummonedThisTurn = false;
                m.AttacksThisTurn = 0;
            }

            // 护符耐久 -1，归零销毁
            for (int slot = 0; slot < p.SpellSlots.Length; slot++)
            {
                int sid = p.SpellSlots[slot];
                if (sid == 0) continue;
                var se = state.GetEntity(sid);
                var sDef = GetCardDef(se.CardId);
                if (sDef.SpellKind != SpellKind.Amulet) continue;

                se.Durability--;
                events.Add(new AmuletTickedEvt(p.Seat, se.Id, se.Durability));
                if (se.Durability <= 0)
                {
                    p.SpellSlots[slot] = 0;
                    se.Zone = Zone.Graveyard;
                    se.SlotIndex = -1;
                    p.Graveyard.Add(se.Id);
                    events.Add(new AmuletExpiredEvt(p.Seat, se.Id, slot));
                }
            }

            // 回合开始抽 1 张牌
            DrawOneCard(state, p, events);
        }

        ProcessDeathsAndWin(state, events);
        if (state.Phase == GamePhase.Main && AllTeamMembersEnded(state, state.CurrentTeam))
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
        bool hadEcho = HasKeyword(state, ent, KeywordFlags.Echo);
        events.Add(new CardPlayedEvt(p.Seat, ent.Id, def.Id, manaPaid, cmd.UseBurst));

        if (def.Type == CardType.Minion)
        {
            p.MinionSlots[cmd.SlotIndex] = ent.Id;
            ent.Zone = Zone.Board;
            ent.SlotIndex = cmd.SlotIndex;
            ent.SummonedThisTurn = true;
            ent.AttacksThisTurn = 0;
            ent.PlayOrder = state.NextPlayOrder++;
            events.Add(new MinionSummonedEvt(p.Seat, ent.Id, def.Id, cmd.SlotIndex));
        }
        else if (def.Type == CardType.Spell)
        {
            if (def.Id != RulesConfig.CoinCardId)
                p.SpellsCastHistory.Add(def.Id);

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
            }
        }

        // 回响：生成一张临时复制加入手牌（回合结束自动消失）
        if (hadEcho && p.Hand.Count < state.Config.MaxHandSize)
        {
            var echoCopy = CreateCardEntity(state, def, p.Seat, Zone.Hand);
            echoCopy.IsEchoCopy = true;
            p.Hand.Add(echoCopy.Id);
            events.Add(new EchoCreatedEvt(p.Seat, echoCopy.Id, def.Id));
        }
    }

    private void ExecuteAttack(GameState state, AttackCmd cmd, List<GameEvent> events)
    {
        var attacker = state.GetEntity(cmd.AttackerId);
        var target = state.GetEntity(cmd.TargetId);
        attacker.AttacksThisTurn++;
        events.Add(new AttackDeclaredEvt(attacker.Id, target.Id));

        int atkDmg = GetAttack(state, attacker);
        int counterDmg = target.Zone == Zone.Board ? GetAttack(state, target) : 0;

        DealDamage(state, target, atkDmg, events);
        if (counterDmg > 0)
            DealDamage(state, attacker, counterDmg, events);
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
    }

    private void ExecuteEndTurnForSeat(GameState state, PlayerState p, List<GameEvent> events)
    {
        p.TurnEnded = true;

        // 1. 回响临时牌消失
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

        // 2. 本回合临时附魔到期
        ExpireTemporaryEnchantments(state.GetEntity(p.HeroEntityId));
        for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            if (p.MinionSlots[slot] != 0) ExpireTemporaryEnchantments(state.GetEntity(p.MinionSlots[slot]));

        // 3. 冻结解除（若该角色本回合原本拥有未使用的攻击机会）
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

    // ======================== 抽牌 / 伤害 / 冻结 / 死亡与胜负 ========================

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
            // 爆牌：直接进入墓地，不触发“弃置”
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

    public void DealDamage(GameState state, Entity target, int amount, List<GameEvent> events)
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
        events.Add(new DamagedEvt(target.Id, amount, armorAbsorbed, hpDamage));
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
        // 1. 收集所有生命 ≤ 0 的随从，按上场顺序移入墓地
        var dyingMinions = new List<Entity>();
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            for (int slot = 0; slot < p.MinionSlots.Length; slot++)
            {
                int mid = p.MinionSlots[slot];
                if (mid == 0) continue;
                var m = state.GetEntity(mid);
                if (GetHealth(state, m) <= 0) dyingMinions.Add(m);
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
            owner.Graveyard.Add(m.Id);
            state.DeadMinionCardIds.Add(m.CardId);
            events.Add(new EntityDiedEvt(m.Id, m.CardId, m.OwnerSeat, oldSlot));
        }

        // 2. 检查英雄阵亡（2v2 中清空阵亡玩家的随从区与法术区）
        for (int s = 0; s < state.Players.Length; s++)
        {
            var p = state.Players[s];
            if (!p.IsAlive) continue;
            if (GetHealth(state, state.GetEntity(p.HeroEntityId)) <= 0)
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
