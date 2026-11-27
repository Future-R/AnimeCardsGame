using System;
using System.Collections.Generic;
using CardGame.Core.Commands;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Net;

/// <summary>
/// 统一对战会话接口：UI 只通过此接口读取状态、提交命令并订阅事件流；
/// 单机/肉鸽使用 LocalBattleSession，M5 联机使用 LockstepSession，UI 层零改动切换。
/// </summary>
public interface IBattleSession
{
    GameEngine Engine { get; }
    GameState State { get; }
    int LocalSeat { get; }
    /// <summary>是否启用回合倒计时（单机与肉鸽为 false，M5 联机锁步会话为 true）。</summary>
    bool EnableTurnTimer { get; }
    event Action<GameCommand, IReadOnlyList<GameEvent>>? CommandApplied;
    string? Submit(GameCommand cmd);
}

public sealed class LocalBattleSession : IBattleSession
{
    public GameEngine Engine { get; }
    public GameState State { get; }
    public int LocalSeat { get; }
    public bool EnableTurnTimer => false;

    public event Action<GameCommand, IReadOnlyList<GameEvent>>? CommandApplied;

    public LocalBattleSession(GameEngine engine, GameState state, int localSeat = 0)
    {
        Engine = engine;
        State = state;
        LocalSeat = localSeat;
    }

    public string? Submit(GameCommand cmd)
    {
        string? err = Engine.Validate(State, cmd);
        if (err != null) return err;
        var events = Engine.Apply(State, cmd);
        CommandApplied?.Invoke(cmd, events);
        return null;
    }
}
