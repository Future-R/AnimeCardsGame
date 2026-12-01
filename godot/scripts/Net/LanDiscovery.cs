using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Godot;

namespace AnimeCardsGame.Net;

public sealed record LanRoom(string Address, int Port);

/// <summary>局域网 UDP 公告。房间是否可加入仍由 ENet 连接和房间握手确认。</summary>
public sealed class LanDiscovery : IDisposable
{
    public const int DiscoveryPort = 29311;
    private const ulong BroadcastIntervalMs = 1_000;
    private const ulong RoomLifetimeMs = 4_500;
    private const int MaxRooms = 64;
    private static ReadOnlySpan<byte> PacketMagic => "ACGLAN1"u8;

    private readonly PacketPeerUdp _socket;
    private readonly byte[]? _advertisement;
    private readonly Dictionary<LanRoom, ulong> _lastSeenAt = new();
    private ulong _broadcastNextAt;
    private bool _disposed;

    public IReadOnlyList<LanRoom> Rooms { get; private set; } = Array.Empty<LanRoom>();

    private LanDiscovery(PacketPeerUdp socket, byte[]? advertisement = null)
    {
        _socket = socket;
        _advertisement = advertisement;
    }

    public static LanDiscovery Advertise(int gamePort)
    {
        EnetLanConnection.ValidatePort(gamePort);
        var socket = new PacketPeerUdp();
        socket.SetBroadcastEnabled(true);
        var result = socket.SetDestAddress("255.255.255.255", DiscoveryPort);
        if (result != Error.Ok)
        {
            socket.Dispose();
            throw new InvalidOperationException($"无法开启房间广播（{result}）。");
        }
        var packet = new byte[PacketMagic.Length + sizeof(ushort)];
        PacketMagic.CopyTo(packet);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(PacketMagic.Length), (ushort)gamePort);
        return new LanDiscovery(socket, packet);
    }

    public static LanDiscovery Listen()
    {
        var socket = new PacketPeerUdp();
        var result = socket.Bind(DiscoveryPort, "0.0.0.0");
        if (result != Error.Ok)
        {
            socket.Dispose();
            throw new InvalidOperationException($"无法监听房间广播（{result}）。");
        }
        return new LanDiscovery(socket);
    }

    public void Poll()
    {
        if (_disposed) return;
        ulong now = Time.GetTicksMsec();
        if (_advertisement != null)
        {
            if (now < _broadcastNextAt) return;
            _broadcastNextAt = now + BroadcastIntervalMs;
            _socket.PutPacket(_advertisement);
            return;
        }

        bool listChanged = false;
        foreach (var room in _lastSeenAt.Where(pair => now - pair.Value >= RoomLifetimeMs).Select(pair => pair.Key).ToArray())
            listChanged |= _lastSeenAt.Remove(room);

        for (int i = 0; i < MaxRooms && _socket.GetAvailablePacketCount() > 0; i++)
        {
            byte[] packet = _socket.GetPacket();
            if (packet.Length != PacketMagic.Length + sizeof(ushort) || !packet.AsSpan().StartsWith(PacketMagic)) continue;
            int port = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(PacketMagic.Length));
            if (port == 0 || !IPAddress.TryParse(_socket.GetPacketIP(), out var ip)) continue;

            // 地址从 UDP 来源获取，报文不提供可指定任意目标的地址字段。
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            var room = new LanRoom(ip.ToString(), port);
            if (_lastSeenAt.ContainsKey(room)) _lastSeenAt[room] = now;
            else if (_lastSeenAt.Count < MaxRooms)
            {
                _lastSeenAt.Add(room, now);
                listChanged = true;
            }
        }

        if (listChanged)
            Rooms = _lastSeenAt.Keys.OrderBy(room => room.Address, StringComparer.Ordinal).ThenBy(room => room.Port).ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _socket.Close();
        _socket.Dispose();
        _lastSeenAt.Clear();
        Rooms = Array.Empty<LanRoom>();
    }
}
