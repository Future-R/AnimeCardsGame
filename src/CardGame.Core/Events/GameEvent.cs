using System.Collections.Generic;
using CardGame.Core.Data;
using CardGame.Core.Model;

namespace CardGame.Core.Events;

/// <summary>
/// 规则引擎结算产出的表现事件流。UI 的 EventAnimator 按顺序消费播放动画，禁止反向修改状态。
/// </summary>
public abstract record GameEvent;

public sealed record MulliganCompletedEvt(int Seat, int ReplacedCount) : GameEvent;
public sealed record TurnStartedEvt(int Team, int TurnNumber) : GameEvent;
public sealed record ManaUpdatedEvt(int Seat, int Mana, int MaxMana, int OverloadLocked, int OverloadNext) : GameEvent;
public sealed record CardDrawnEvt(int Seat, int EntityId, string CardId, bool FromDeck = false) : GameEvent;
public sealed record CardBurnedEvt(int Seat, int EntityId, string CardId) : GameEvent;
public sealed record CardDiscardedEvt(int Seat, int EntityId, string CardId) : GameEvent;
public sealed record FatigueEvt(int Seat, int Damage) : GameEvent;
public sealed record CardPlayedEvt(int Seat, int EntityId, string CardId, int ManaPaid, bool UsedBurst) : GameEvent;
public sealed record MinionSummonedEvt(int Seat, int EntityId, string CardId, int SlotIndex) : GameEvent;
public sealed record FusionMaterialUsedEvt(int Seat, int EntityId, int SlotIndex) : GameEvent;
public sealed record SpellPlacedEvt(int Seat, int EntityId, string CardId, SpellKind Kind, int SlotIndex) : GameEvent;
/// <summary>地标被新地标替换/消灭。</summary>
public sealed record LandmarkDestroyedEvt(int Seat, int EntityId, string CardId, int SlotIndex) : GameEvent;
public sealed record EquipmentAttachedEvt(int Seat, int EntityId, string CardId, int HostId) : GameEvent;
public sealed record EquipmentDurabilityEvt(int EntityId, int Remaining) : GameEvent;
public sealed record EquipmentDestroyedEvt(int EntityId, int HostId) : GameEvent;
public sealed record SupportAttachedEvt(int Seat, int EntityId, string CardId, int HostId) : GameEvent;
public sealed record SupportDetachedEvt(int Seat, int EntityId, int SlotIndex) : GameEvent;
public sealed record SupportSacrificedEvt(int EntityId, int HostId) : GameEvent;
public sealed record WheelSpunEvt(int Seat, int OptionIndex, string Label, string Source = "") : GameEvent;
public sealed record TrapTriggeredEvt(int Seat, int EntityId, string CardId, int SlotIndex) : GameEvent;
public sealed record AttackRedirectedEvt(int AttackerId, int OldTargetId, int NewTargetId) : GameEvent;
public sealed record AmuletTickedEvt(int Seat, int EntityId, int RemainingDurability) : GameEvent;
public sealed record AmuletExpiredEvt(int Seat, int EntityId, int SlotIndex) : GameEvent;
public sealed record EchoCreatedEvt(int Seat, int CopyEntityId, string CardId) : GameEvent;
public sealed record EchoExpiredEvt(int Seat, int EntityId) : GameEvent;
public sealed record CardTradedEvt(int Seat, int TradedEntityId, int? DrawnEntityId) : GameEvent;
public sealed record HeroPowerUsedEvt(int Seat, int TargetId) : GameEvent;
/// <summary>英雄被替换（如「猫耳魔法使 凯露」）：实体卡牌与英雄技能一同更换，生命与护甲保留。</summary>
public sealed record HeroSwappedEvt(int Seat, int EntityId, string NewHeroId) : GameEvent;
public sealed record AttackDeclaredEvt(int AttackerId, int TargetId) : GameEvent;
public sealed record DivineShieldPoppedEvt(int EntityId) : GameEvent;
public sealed record DamagedEvt(int EntityId, int Amount, int ArmorAbsorbed, int HealthDamage) : GameEvent;
public sealed record HealedEvt(int EntityId, int Amount) : GameEvent;
public sealed record ArmorGainedEvt(int Seat, int Amount, int TotalArmor) : GameEvent;
public sealed record BuffedEvt(int EntityId, int AtkDelta, int HpDelta) : GameEvent;
public sealed record StatsSwappedEvt(int EntityId, int NewAtk, int NewHp) : GameEvent;
public sealed record KeywordGrantedEvt(int EntityId, Keyword Keyword) : GameEvent;
public sealed record MultiStrikeGrantedEvt(int EntityId, int MultiStrike) : GameEvent;
public sealed record MinionEvolvedEvt(int Seat, int EntityId, int OptionIndex, string OptionLabel) : GameEvent;
public sealed record StrongLuckUsedEvt(int Seat, string TargetKind) : GameEvent;
public sealed record ControlChangedEvt(int EntityId, int NewOwnerSeat, int NewSlotIndex) : GameEvent;
public sealed record ReturnedToHandEvt(int Seat, int EntityId, string CardId) : GameEvent;
public sealed record JoustRevealedEvt(int Seat, string? FriendlyCardId, string? EnemyCardId, bool Won, int FriendlyCost = 0, int EnemyCost = 0) : GameEvent;
public sealed record ChoiceRequestedEvt(int Seat, ChoiceKind Kind, IReadOnlyList<string> OptionCardIds, IReadOnlyList<int> OptionEntityIds) : GameEvent;
public sealed record FrozenEvt(int EntityId) : GameEvent;
/// <summary>随从进入休眠（DormantTurns 为剩余回合数）。</summary>
public sealed record DormantEvt(int Seat, int EntityId, string CardId, int Turns) : GameEvent;
/// <summary>休眠随从苏醒（苏醒当回合仍不能攻击）。</summary>
public sealed record DormantWokeEvt(int Seat, int EntityId, string CardId) : GameEvent;
/// <summary>共鸣状态变化（仅 Active=true 时产生事件）。</summary>
public sealed record ResonanceChangedEvt(int Seat, bool Active) : GameEvent;
/// <summary>英雄技能被替换。</summary>
public sealed record HeroPowerReplacedEvt(int Seat, string Name, bool Passive) : GameEvent;
public sealed record UnfrozenEvt(int EntityId) : GameEvent;
public sealed record DestroyedEvt(int EntityId) : GameEvent;
/// <summary>“消灭”被免疫（如千年龙：只能被伤害消灭）。</summary>
public sealed record DestroyPreventedEvt(int EntityId, string CardId, int OwnerSeat) : GameEvent;
public sealed record EntityDiedEvt(int EntityId, string CardId, int OwnerSeat, int SlotIndex) : GameEvent;
public sealed record HeroEliminatedEvt(int Seat) : GameEvent;
public sealed record TurnEndedEvt(int Seat) : GameEvent;
public sealed record RelicTriggeredEvt(int Seat, string RelicId) : GameEvent;
public sealed record TurnSkippedEvt(int SkippedTeam) : GameEvent;
public sealed record CardAddedToCollectionEvt(int Seat, string CardId) : GameEvent;
public sealed record GameOverEvt(int WinningTeam) : GameEvent;
