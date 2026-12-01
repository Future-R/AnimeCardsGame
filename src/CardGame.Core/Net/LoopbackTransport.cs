namespace CardGame.Core.Net;

/// <summary>无需网络和线程的可靠有序双端通道，用于锁步测试。</summary>
public sealed class LoopbackTransport : ITransport
{
    private readonly Queue<byte[]> _received = new();
    private LoopbackTransport? _peer;
    private bool _closed;

    public bool IsHost { get; }
    public event Action<byte[]>? Received;
    public event Action<string>? Disconnected;

    private LoopbackTransport(bool isHost) => IsHost = isHost;

    public static (LoopbackTransport Host, LoopbackTransport Guest) CreatePair()
    {
        var host = new LoopbackTransport(isHost: true);
        var guest = new LoopbackTransport(isHost: false);
        host._peer = guest;
        guest._peer = host;
        return (host, guest);
    }

    public void Send(byte[] packet)
    {
        if (_closed || _peer is not { _closed: false } peer) throw new IOException("连接已断开");
        peer._received.Enqueue((byte[])packet.Clone());
    }

    public void Poll()
    {
        while (!_closed && _received.TryDequeue(out var packet)) Received?.Invoke(packet);
        if (!_closed && _peer is { _closed: true })
        {
            Dispose();
            Disconnected?.Invoke("对方已断开连接");
        }
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _received.Clear();
    }
}
