using System;
using System.Text.Json.Serialization;

namespace CardGame.Core.Commands;

/// <summary>
/// 玩家或 AI 提交的唯一意图载体（可 JSON 多态序列化，供锁步联机与录像回放直接使用）。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(MulliganCmd), "Mulligan")]
[JsonDerivedType(typeof(PlayCardCmd), "PlayCard")]
[JsonDerivedType(typeof(FusionSummonCmd), "FusionSummon")]
[JsonDerivedType(typeof(AttackCmd), "Attack")]
[JsonDerivedType(typeof(AttachSupportCmd), "AttachSupport")]
[JsonDerivedType(typeof(DetachSupportCmd), "DetachSupport")]
[JsonDerivedType(typeof(HeroPowerCmd), "HeroPower")]
[JsonDerivedType(typeof(TradeCmd), "Trade")]
[JsonDerivedType(typeof(ChooseCmd), "Choose")]
[JsonDerivedType(typeof(EndTurnCmd), "EndTurn")]
[JsonDerivedType(typeof(ConcedeCmd), "Concede")]
[JsonDerivedType(typeof(PlayLandmarkCmd), "PlayLandmark")]
public abstract record GameCommand(int Seat);

[method: JsonConstructor]
public sealed record MulliganCmd(int Seat, int[] ReplaceEntityIds) : GameCommand(Seat)
{
    public MulliganCmd(int Seat) : this(Seat, Array.Empty<int>()) { }
}

public sealed record PlayCardCmd(
    int Seat,
    int EntityId,
    int SlotIndex = -1,
    int TargetId = 0,
    int ChooseIndex = 0,
    bool UseBurst = false) : GameCommand(Seat);

public sealed record AttackCmd(int Seat, int AttackerId, int TargetId) : GameCommand(Seat);

/// <summary>把场上的协同随从作为后援附着到另一个友方随从。</summary>
public sealed record AttachSupportCmd(int Seat, int SupporterId, int HostId) : GameCommand(Seat);

/// <summary>取消协同：后援变回随从，SlotIndex=-1 时自动选择最左空槽。</summary>
public sealed record DetachSupportCmd(int Seat, int SupporterId, int SlotIndex = -1) : GameCommand(Seat);

public sealed record FusionSummonCmd(int Seat, int EntityId, int[] MaterialIds, int SlotIndex = -1, int TargetId = 0, int ChooseIndex = 0) : GameCommand(Seat);

public sealed record HeroPowerCmd(int Seat, int TargetId = 0) : GameCommand(Seat);

public sealed record TradeCmd(int Seat, int EntityId) : GameCommand(Seat);

/// <summary>从额外牌组支付法力打出一张地标牌（占后援区，永久存在）。</summary>
public sealed record PlayLandmarkCmd(int Seat, int EntityId) : GameCommand(Seat);

public sealed record ChooseCmd(int Seat, int OptionIndex) : GameCommand(Seat);

public sealed record EndTurnCmd(int Seat) : GameCommand(Seat);

public sealed record ConcedeCmd(int Seat) : GameCommand(Seat);
