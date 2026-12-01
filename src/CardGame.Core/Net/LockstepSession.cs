using CardGame.Core.Commands;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Net;

/// <summary>仅房主定序。两端应用同样的命令，每步都核对状态哈希。</summary>
public sealed class LockstepSession : IBattleSession, IDisposable
{
    private const int ChoiceTimeoutMilliseconds = 30_000;
    private const int MaxUnverifiedCommands = 128;
    private readonly ITransport _transport;
    private readonly Queue<(long Sequence, ulong Hash)> _pendingHashes = new();
    private readonly int _turnDuration;
    private readonly int _choiceDuration;
    private long _nextRequestId = 1;
    private long _awaitingRequest;
    private long _lastGuestRequestId;
    private int _turnRemaining;
    private int _choiceRemaining;
    private int _sinceClockSync;
    private bool _ordering;
    private bool _completed;
    private CommandRequestMessage? _deferredRequest;

    public GameEngine Engine { get; }
    public GameState State { get; }
    public bool IsHost => _transport.IsHost;
    public int LocalSeat => IsHost ? 0 : 1;
    public bool EnableTurnTimer => true;
    public bool IsClosed { get; private set; }
    public bool IsAwaitingCommand => _awaitingRequest != 0 && !_completed && !IsClosed;
    public string? CloseReason { get; private set; }
    public long Sequence { get; private set; }

    public int ClockDurationMilliseconds => IsClosed || State.Phase == GamePhase.GameOver ? 0
        : State.PendingChoice == null ? _turnDuration : _choiceDuration;
    public int RemainingMilliseconds => ClockDurationMilliseconds == 0 ? 0
        : State.PendingChoice == null ? _turnRemaining : _choiceRemaining;

    public event Action<GameCommand, IReadOnlyList<GameEvent>>? CommandApplied;
    public event Action<string>? Closed;
    public event Action<string>? Rejected;

    internal LockstepSession(GameEngine engine, GameState state, ITransport transport)
    {
        Engine = engine;
        State = state;
        _transport = transport;
        _turnDuration = checked(state.Config.TurnDurationSeconds * 1000);
        _choiceDuration = Math.Min(_turnDuration, ChoiceTimeoutMilliseconds);
        _turnRemaining = _turnDuration;
        _choiceRemaining = _choiceDuration;
        _transport.Received += Receive;
        _transport.Disconnected += OnDisconnected;
    }

    public string? Submit(GameCommand cmd)
    {
        if (IsClosed) return CloseReason ?? "联机对局已关闭";
        if (cmd.Seat != LocalSeat) return "只能提交自己座位的指令";
        if (IsAwaitingCommand || _ordering) return "正在等待上一条指令结算";
        var error = Engine.Validate(State, cmd);
        if (error != null) return error;

        if (IsHost)
            return Order(cmd, 0) ? null : CloseReason ?? "出牌指令发送失败";

        _awaitingRequest = _nextRequestId++;
        return Send(new CommandRequestMessage(_awaitingRequest, Sequence, cmd)) ? null : CloseReason ?? "出牌指令发送失败";
    }

    /// <summary>客户端只推进显示用倒计时，由房主统一提交超时指令。</summary>
    public void Tick(int elapsedMilliseconds)
    {
        if (elapsedMilliseconds <= 0 || ClockDurationMilliseconds == 0) return;

        if (State.PendingChoice == null)
            _turnRemaining = Math.Max(0, _turnRemaining - elapsedMilliseconds);
        else
            _choiceRemaining = Math.Max(0, _choiceRemaining - elapsedMilliseconds);

        if (!IsHost) return;
        if (RemainingMilliseconds == 0)
        {
            ResolveTimeout();
        }
        else
        {
            _sinceClockSync += Math.Min(elapsedMilliseconds, 1000);
            if (_sinceClockSync < 1000) return;
            _sinceClockSync = 0;
            Send(new ClockMessage(Sequence, RemainingMilliseconds));
        }
    }

    private void ResolveTimeout()
    {
        if (State.Phase == GamePhase.Mulligan)
        {
            for (int seat = 0; seat < 2 && !IsClosed && State.Phase == GamePhase.Mulligan; seat++)
                if (!State.Players[seat].MulliganDone) Order(new MulliganCmd(seat), 0);
            return;
        }

        GameCommand command = State.PendingChoice is { } choice
            ? new ChooseCmd(choice.Seat, 0)
            : new EndTurnCmd(State.CurrentTeam);
        if (Engine.Validate(State, command) == null)
            Order(command, 0);
        else
            Close("对局无法处理超时指令");
    }

    private void Receive(byte[] packet)
    {
        if (IsClosed) return;

        switch (NetWire.Decode(packet))
        {
            case CommandRequestMessage request when IsHost:
                if (!_ordering)
                    HandleRequest(request);
                else if (_deferredRequest == null)
                    _deferredRequest = request;
                else
                    Close("上一条指令尚未处理完毕");
                break;
            case OrderedCommandMessage ordered when !IsHost:
                ApplyOrdered(ordered);
                break;
            case CommandAckMessage ack when IsHost:
                if (!_pendingHashes.TryDequeue(out var expected) || ack.Sequence != expected.Sequence || ack.Hash != expected.Hash)
                    Close($"同步校验失败（指令 {ack.Sequence}）");
                break;
            case CommandRejectedMessage rejected when !IsHost && rejected.RequestId == _awaitingRequest && _awaitingRequest != 0:
                _awaitingRequest = 0;
                if (!_completed) Rejected?.Invoke(rejected.Reason);
                break;
            case ClockMessage clock when !IsHost && clock.Sequence == Sequence:
                if (ValidRemaining(clock.RemainingMilliseconds)) SetRemaining(clock.RemainingMilliseconds);
                else Close("收到无效的回合计时");
                break;
            case AbortMessage abort:
                Close(abort.Reason, notifyPeer: false);
                break;
            default:
                Close("收到无效或时序错误的对局消息");
                break;
        }
    }

    private void HandleRequest(CommandRequestMessage request)
    {
        if (request.RequestId != _lastGuestRequestId + 1)
        {
            Close("收到重复或乱序的玩家指令");
            return;
        }
        _lastGuestRequestId = request.RequestId;

        if (request.Command.Seat != 1)
        {
            Send(new CommandRejectedMessage(request.RequestId, "不能代替另一名玩家提交指令"));
            return;
        }
        // 换牌各自进行，房主已提交换牌不影响另一端原本合法的换牌选择。
        bool simultaneousMulligan = State.Phase == GamePhase.Mulligan && request.Command is MulliganCmd
            && request.BaseSequence == 0 && Sequence == 1;
        if (request.BaseSequence != Sequence && !simultaneousMulligan)
        {
            Send(new CommandRejectedMessage(request.RequestId, "对局状态已经更新，请重新操作"));
            return;
        }
        var error = Engine.Validate(State, request.Command);
        if (error != null)
        {
            Send(new CommandRejectedMessage(request.RequestId, error));
            return;
        }

        Order(request.Command, request.RequestId);
    }

    private bool Order(GameCommand command, long requestId)
    {
        if (IsClosed) return false;
        if (_pendingHashes.Count >= MaxUnverifiedCommands)
        {
            Close("对方长时间未确认同步状态");
            return false;
        }

        var events = Apply(command);
        if (events == null) return false;
        Sequence++;
        ulong hash = StateHasher.Hash(State);
        _pendingHashes.Enqueue((Sequence, hash));

        _ordering = true;
        bool sent;
        try
        {
            sent = Send(new OrderedCommandMessage(Sequence, requestId, command, hash, RemainingMilliseconds));
            if (sent) PublishApplied(command, events);
        }
        finally
        {
            _ordering = false;
        }

        if (sent && !IsClosed && _deferredRequest is { } request)
        {
            _deferredRequest = null;
            HandleRequest(request);
        }
        return sent;
    }

    private void ApplyOrdered(OrderedCommandMessage ordered)
    {
        if (ordered.Sequence != Sequence + 1 || Engine.Validate(State, ordered.Command) != null
            || (ordered.RequestId != 0 && (ordered.Command.Seat != LocalSeat || ordered.RequestId != _awaitingRequest)))
        {
            Close($"收到非法指令或同步顺序错误（指令 {ordered.Sequence}）");
            return;
        }

        var events = Apply(ordered.Command);
        if (events == null) return;
        Sequence = ordered.Sequence;
        ulong hash = StateHasher.Hash(State);
        if (hash != ordered.Hash || !ValidRemaining(ordered.RemainingMilliseconds))
        {
            Close($"同步校验失败（指令 {Sequence}）");
            return;
        }

        if (ordered.RequestId != 0) _awaitingRequest = 0;
        SetRemaining(ordered.RemainingMilliseconds);
        if (Send(new CommandAckMessage(Sequence, hash))) PublishApplied(ordered.Command, events);
    }

    private void PublishApplied(GameCommand command, IReadOnlyList<GameEvent> events)
    {
        _completed = State.Phase == GamePhase.GameOver;
        CommandApplied?.Invoke(command, events);
    }

    private List<GameEvent>? Apply(GameCommand command)
    {
        var previousPhase = State.Phase;
        int previousTurn = State.TurnNumber;
        var previousChoice = State.PendingChoice;
        try
        {
            var events = Engine.Apply(State, command);
            if (State.Phase != previousPhase || State.TurnNumber != previousTurn) _turnRemaining = _turnDuration;
            if (!ReferenceEquals(previousChoice, State.PendingChoice)) _choiceRemaining = _choiceDuration;
            _sinceClockSync = 0;
            return events;
        }
        catch (InvalidOperationException ex)
        {
            Close($"对局结算失败：{ex.Message}");
            return null;
        }
    }

    private bool ValidRemaining(int milliseconds) => milliseconds >= 0 && milliseconds <= ClockDurationMilliseconds;

    private void SetRemaining(int milliseconds)
    {
        if (State.PendingChoice == null) _turnRemaining = milliseconds;
        else _choiceRemaining = milliseconds;
    }

    private bool Send(NetMessage message)
    {
        if (IsClosed) return false;
        if (NetWire.TrySend(_transport, message)) return !IsClosed;
        Close("连接中断，无法发送对局消息", notifyPeer: false);
        return false;
    }

    private void OnDisconnected(string reason) => Close(reason, notifyPeer: false, report: !_completed);

    private void Close(string reason, bool notifyPeer = true, bool report = true)
    {
        if (IsClosed) return;
        IsClosed = true;
        CloseReason = reason;
        _awaitingRequest = 0;
        Unsubscribe();
        if (notifyPeer) NetWire.TrySend(_transport, new AbortMessage(reason));
        _transport.Dispose();
        if (report) Closed?.Invoke(reason);
    }

    private void Unsubscribe()
    {
        _transport.Received -= Receive;
        _transport.Disconnected -= OnDisconnected;
    }

    public void Dispose()
    {
        if (IsClosed) return;
        IsClosed = true;
        _awaitingRequest = 0;
        Unsubscribe();
        _transport.Dispose();
    }
}
