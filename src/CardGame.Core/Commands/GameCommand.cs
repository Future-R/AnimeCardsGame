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
[JsonDerivedType(typeof(HeroPowerCmd), "HeroPower")]
[JsonDerivedType(typeof(TradeCmd), "Trade")]
[JsonDerivedType(typeof(ChooseCmd), "Choose")]
[JsonDerivedType(typeof(EndTurnCmd), "EndTurn")]
[JsonDerivedType(typeof(ConcedeCmd), "Concede")]
public abstract record GameCommand(int Seat);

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

public sealed record FusionSummonCmd(int Seat, int EntityId, int[] MaterialIds, int SlotIndex = -1, int TargetId = 0, int ChooseIndex = 0) : GameCommand(Seat);

public sealed record HeroPowerCmd(int Seat, int TargetId = 0) : GameCommand(Seat);

public sealed record TradeCmd(int Seat, int EntityId) : GameCommand(Seat);

public sealed record ChooseCmd(int Seat, int OptionIndex) : GameCommand(Seat);

public sealed record EndTurnCmd(int Seat) : GameCommand(Seat);

public sealed record ConcedeCmd(int Seat) : GameCommand(Seat);
