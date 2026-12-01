using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Net;

/// <summary>双人房间握手。成功开局后由 LockstepSession 接管传输层。</summary>
public sealed class LockstepRoom : IDisposable
{
    private readonly CardDatabase _db;
    private readonly ITransport _transport;
    private readonly string _fingerprint;
    private readonly string? _localDeckError;
    private readonly string? _deckCode;
    private readonly DeckDefinition? _localDeck;
    private DeckDefinition? _remoteDeck;
    private GameState? _prepared;
    private ulong _initialHash;
    private bool _sentHello;
    private bool _helloAccepted;
    private bool _handedOff;

    public bool IsClosed { get; private set; }
    public bool IsReady => !IsClosed && _sentHello && _helloAccepted && _remoteDeck != null;
    public bool IsStarting => !IsClosed && _prepared != null;
    public bool CanStart => _transport.IsHost && IsReady && !IsStarting && !_handedOff;
    public DeckDefinition? RemoteDeck => _remoteDeck == null ? null : new DeckDefinition
    {
        Name = _remoteDeck.Name,
        HeroId = _remoteDeck.HeroId,
        CardIds = new List<string>(_remoteDeck.CardIds),
        ExtraCardIds = new List<string>(_remoteDeck.ExtraCardIds),
    };

    public event Action? Changed;
    public event Action<LockstepSession>? Started;
    public event Action<string>? Failed;

    public LockstepRoom(CardDatabase db, ITransport transport, DeckDefinition localDeck)
    {
        _db = db;
        _transport = transport;
        _fingerprint = NetWire.Fingerprint(db);
        if (localDeck.Name == null || localDeck.CardIds == null || localDeck.ExtraCardIds == null
            || localDeck.CardIds.Any(string.IsNullOrEmpty) || localDeck.ExtraCardIds.Any(string.IsNullOrEmpty))
        {
            _localDeckError = "卡组数据不完整";
        }
        else
        {
            // 双方使用同一份解码数据和卡牌顺序，不依赖本地卡组选中顺序。
            _deckCode = DeckCodec.Encode(localDeck);
            if (_deckCode.Length > NetWire.MaxDeckCodeLength)
                _localDeckError = "卡组码过长";
            else if (!DeckCodec.TryDecode(db, _deckCode, out _localDeck, out _localDeckError))
                _localDeckError ??= "卡组无效";
        }

        _transport.Received += Receive;
        _transport.Disconnected += OnDisconnected;
    }

    public void Connect()
    {
        if (IsClosed || _handedOff || _sentHello) return;
        if (_localDeckError != null)
        {
            Fail(_localDeckError);
            return;
        }

        _sentHello = true;
        Send(new HelloMessage(NetWire.Version, _fingerprint, _deckCode!));
        if (!IsClosed && !_handedOff) Changed?.Invoke();
    }

    public string? Start(ulong seed)
    {
        if (!CanStart) return "需要双方就绪后由房主开始对战";

        _prepared = CreateGame(seed);
        _initialHash = StateHasher.Hash(_prepared);
        Changed?.Invoke();
        return Send(new StartOfferMessage(seed, _initialHash)) ? null : "无法发送开局消息";
    }

    private GameState CreateGame(ulong seed)
    {
        var host = _transport.IsHost ? _localDeck! : _remoteDeck!;
        var guest = _transport.IsHost ? _remoteDeck! : _localDeck!;
        return GameEngine.Create1v1(_db, seed, host.HeroId, host.CardIds, guest.HeroId, guest.CardIds,
            extraDeck0: host.ExtraCardIds, extraDeck1: guest.ExtraCardIds, firstTeam: (int)(seed & 1UL));
    }

    private void Receive(byte[] packet)
    {
        if (IsClosed || _handedOff) return;

        switch (NetWire.Decode(packet))
        {
            case HelloMessage hello when _remoteDeck == null:
                ReceiveHello(hello);
                break;
            case HelloAckMessage when _sentHello && !_helloAccepted:
                _helloAccepted = true;
                Changed?.Invoke();
                break;
            case StartOfferMessage offer when !_transport.IsHost && IsReady && !IsStarting:
                _prepared = CreateGame(offer.Seed);
                _initialHash = StateHasher.Hash(_prepared);
                if (_initialHash != offer.Hash)
                {
                    Fail("初始对局状态不一致");
                    break;
                }
                Changed?.Invoke();
                Send(new StartAckMessage(_initialHash));
                break;
            case StartAckMessage ack when _transport.IsHost && IsStarting:
                if (ack.Hash != _initialHash)
                    Fail("初始对局状态不一致");
                else
                    Handoff(isHost: true);
                break;
            case StartCommitMessage when !_transport.IsHost && IsStarting:
                Handoff(isHost: false);
                break;
            case AbortMessage abort:
                Fail(abort.Reason, notifyPeer: false);
                break;
            default:
                Fail("收到无效或时序错误的房间消息");
                break;
        }
    }

    private void ReceiveHello(HelloMessage hello)
    {
        if (hello.Version != NetWire.Version || hello.RulesFingerprint != _fingerprint)
        {
            Fail("双方游戏版本或卡牌数据不一致");
            return;
        }
        if (hello.DeckCode.Length > NetWire.MaxDeckCodeLength
            || !DeckCodec.TryDecode(_db, hello.DeckCode, out _remoteDeck, out _))
        {
            Fail("对方卡组不符合构筑规则");
            return;
        }

        if (Send(new HelloAckMessage()) && !_handedOff) Changed?.Invoke();
    }

    private void Handoff(bool isHost)
    {
        _handedOff = true;
        Unsubscribe();
        var session = new LockstepSession(new GameEngine(_db), _prepared!, _transport);
        _prepared = null;
        if (isHost && !NetWire.TrySend(_transport, new StartCommitMessage()))
        {
            session.Dispose();
            IsClosed = true;
            Failed?.Invoke("连接中断，无法开始对战");
            return;
        }

        Started?.Invoke(session);
    }

    private bool Send(NetMessage message)
    {
        if (IsClosed) return false;
        if (NetWire.TrySend(_transport, message)) return !IsClosed;
        Fail("连接中断，无法发送房间消息", notifyPeer: false);
        return false;
    }

    private void OnDisconnected(string reason) => Fail(reason, notifyPeer: false);

    private void Fail(string reason, bool notifyPeer = true)
    {
        if (IsClosed || _handedOff) return;
        IsClosed = true;
        Unsubscribe();
        if (notifyPeer) NetWire.TrySend(_transport, new AbortMessage(reason));
        _transport.Dispose();
        Failed?.Invoke(reason);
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
        Unsubscribe();
        if (!_handedOff) _transport.Dispose();
    }
}
