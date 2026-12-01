namespace CardGame.Core.Net;

/// <summary>已连接的双人可靠有序通道。回调在拥有会话的线程上处理。</summary>
public interface ITransport : IDisposable
{
    bool IsHost { get; }
    event Action<byte[]>? Received;
    event Action<string>? Disconnected;

    /// <summary>向另一端发送完整数据包。连接失效时可抛出 IOException 或 InvalidOperationException。</summary>
    void Send(byte[] packet);
}
