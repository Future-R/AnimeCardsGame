using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Commands;
using CardGame.Core.Data;

namespace CardGame.Core.Net;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "t")]
[JsonDerivedType(typeof(HelloMessage), "hello")]
[JsonDerivedType(typeof(HelloAckMessage), "helloAck")]
[JsonDerivedType(typeof(StartOfferMessage), "start")]
[JsonDerivedType(typeof(StartAckMessage), "startAck")]
[JsonDerivedType(typeof(StartCommitMessage), "begin")]
[JsonDerivedType(typeof(CommandRequestMessage), "request")]
[JsonDerivedType(typeof(OrderedCommandMessage), "ordered")]
[JsonDerivedType(typeof(CommandAckMessage), "hash")]
[JsonDerivedType(typeof(CommandRejectedMessage), "rejected")]
[JsonDerivedType(typeof(ClockMessage), "clock")]
[JsonDerivedType(typeof(AbortMessage), "abort")]
internal abstract record NetMessage;

internal sealed record HelloMessage(int Version, string RulesFingerprint, string DeckCode) : NetMessage;
internal sealed record HelloAckMessage : NetMessage;
internal sealed record StartOfferMessage(ulong Seed, ulong Hash) : NetMessage;
internal sealed record StartAckMessage(ulong Hash) : NetMessage;
internal sealed record StartCommitMessage : NetMessage;
internal sealed record CommandRequestMessage(long RequestId, long BaseSequence, GameCommand Command) : NetMessage;
internal sealed record OrderedCommandMessage(long Sequence, long RequestId, GameCommand Command, ulong Hash, int RemainingMilliseconds) : NetMessage;
internal sealed record CommandAckMessage(long Sequence, ulong Hash) : NetMessage;
internal sealed record CommandRejectedMessage(long RequestId, string Reason) : NetMessage;
internal sealed record ClockMessage(long Sequence, int RemainingMilliseconds) : NetMessage;
internal sealed record AbortMessage(string Reason) : NetMessage;

internal static class NetWire
{
    internal const int Version = 1;
    internal const int MaxPacketBytes = 16 * 1024;
    internal const int MaxDeckCodeLength = 4096;

    private static readonly JsonSerializerOptions Options = new(CardDatabase.JsonOptions)
    {
        MaxDepth = 16,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    internal static byte[] Encode(NetMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Options);

    internal static NetMessage? Decode(byte[] packet)
    {
        if (packet.Length == 0 || packet.Length > MaxPacketBytes) return null;
        try
        {
            return JsonSerializer.Deserialize<NetMessage>(packet, Options);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    internal static string Fingerprint(CardDatabase db)
    {
        string? engineBuild = typeof(NetWire).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        // CardDatabase 已按 ID 排好卡牌和英雄，指纹与文件的排版、导入顺序无关。
        var ruleData = new { engineBuild, Cards = db.All, Heroes = db.Heroes, Rules = new RulesConfig() };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(ruleData, CardDatabase.JsonOptions)));
    }

    internal static bool TrySend(ITransport transport, NetMessage message)
    {
        try
        {
            transport.Send(Encode(message));
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return false;
        }
    }
}
