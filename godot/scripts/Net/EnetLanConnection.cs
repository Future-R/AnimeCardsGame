using System;
using System.IO;
using System.Net;
using CardGame.Core.Net;
using Godot;

namespace AnimeCardsGame.Net;

/// <summary>通过同一 ENet 可靠有序通道传送房间消息和对局命令。</summary>
public sealed class EnetLanConnection : ITransport
{
    public const int DefaultPort = 29310;
    private const int HostPeerId = 1;
    private const int MaxPacketBytes = 64 * 1024;
    private const int MaxPacketsPerPoll = 64;
    private const ulong ConnectTimeoutMs = 12_000;

    private readonly ENetMultiplayerPeer _peer;
    private readonly ulong _connectStartedAt = Time.GetTicksMsec();
    private int _remotePeerId;
    private bool _peerLost;
    private bool _connected;
    private bool _closed;

    public bool IsHost { get; }
    public bool IsConnected => _connected && !_closed;
    public event Action? Connected;
    public event Action<byte[]>? Received;
    public event Action<string>? Disconnected;

    private EnetLanConnection(ENetMultiplayerPeer peer, bool isHost)
    {
        _peer = peer;
        IsHost = isHost;
        _peer.TransferMode = MultiplayerPeer.TransferModeEnum.Reliable;
        _peer.TransferChannel = 0;
        _peer.PeerConnected += OnPeerConnected;
        _peer.PeerDisconnected += OnPeerDisconnected;
    }

    public static EnetLanConnection Host(int port = DefaultPort)
    {
        ValidatePort(port);
        var peer = new ENetMultiplayerPeer();
        var result = peer.CreateServer(port, maxClients: 1);
        if (result != Error.Ok)
        {
            peer.Dispose();
            throw new InvalidOperationException($"无法监听 UDP 端口 {port}（{result}）。");
        }
        return new EnetLanConnection(peer, isHost: true);
    }

    public static EnetLanConnection Join(string address, int port = DefaultPort)
    {
        ValidatePort(port);
        if (!IPAddress.TryParse(address?.Trim(), out var ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            throw new ArgumentException("请输入有效的房主 IP 地址。", nameof(address));
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        var peer = new ENetMultiplayerPeer();
        var result = peer.CreateClient(ip.ToString(), port);
        if (result != Error.Ok)
        {
            peer.Dispose();
            throw new InvalidOperationException($"无法连接 {ip} 的 UDP 端口 {port}（{result}）。");
        }
        return new EnetLanConnection(peer, isHost: false);
    }

    public void Poll()
    {
        if (_closed) return;
        _peer.Poll();

        var status = _peer.GetConnectionStatus();
        if (_peerLost || status == MultiplayerPeer.ConnectionStatus.Disconnected)
        {
            Fail(_connected ? "对方已断开连接。" : "无法连接房间。");
            return;
        }

        if (!_connected)
        {
            if (!IsHost && status == MultiplayerPeer.ConnectionStatus.Connected)
                _remotePeerId = HostPeerId;

            if (_remotePeerId == 0)
            {
                if (!IsHost && Time.GetTicksMsec() - _connectStartedAt >= ConnectTimeoutMs)
                    Fail("连接超时，请检查房主地址及端口。");
                return;
            }

            if (IsHost) _peer.RefuseNewConnections = true;
            _peer.GetPeer(_remotePeerId).SetTimeout(timeout: 16, timeoutMin: 4_000, timeoutMax: 15_000);
            _connected = true;
            Connected?.Invoke();
        }

        for (int i = 0; i < MaxPacketsPerPoll && !_closed && _peer.GetAvailablePacketCount() > 0; i++)
        {
            int from = _peer.GetPacketPeer();
            var packet = _peer.GetPacket();
            if (from != _remotePeerId) continue;
            if (_peer.GetPacketError() != Error.Ok || packet.Length is 0 or > MaxPacketBytes)
            {
                Fail("收到的联机数据包无效。");
                return;
            }
            Received?.Invoke(packet);
        }
    }

    public void Send(byte[] packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        if (!IsConnected) throw new IOException("联机连接已关闭。");
        if (packet.Length is 0 or > MaxPacketBytes) throw new ArgumentException("联机数据包长度不合法。", nameof(packet));

        _peer.SetTargetPeer(_remotePeerId);
        var result = _peer.PutPacket(packet);
        if (result != Error.Ok)
        {
            string reason = $"发送联机数据失败（{result}）。";
            Fail(reason);
            throw new IOException(reason);
        }
        _peer.Host.Flush();
    }

    private void OnPeerConnected(long id)
    {
        if (IsHost && _remotePeerId == 0) _remotePeerId = checked((int)id);
    }

    private void OnPeerDisconnected(long id)
    {
        if (id == _remotePeerId) _peerLost = true;
    }

    private void Fail(string reason)
    {
        Dispose();
        Disconnected?.Invoke(reason);
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        _peer.PeerConnected -= OnPeerConnected;
        _peer.PeerDisconnected -= OnPeerDisconnected;
        _peer.Close();
        _peer.Dispose();
    }

    internal static void ValidatePort(int port)
    {
        if (port is < 1 or > 65535) throw new ArgumentOutOfRangeException(nameof(port), "端口须在 1 到 65535 之间。");
    }
}
