using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;

namespace CardGame.Core.Replay;

public static class ReplayFile
{
    public const int MaxFileBytes = 64 * 1024 * 1024;
    public const int MaxArtworkBytes = 8 * 1024 * 1024;
    public const int MaxFrames = 4096;
    internal const int MaxFrameEntities = 8192;
    internal const int MaxTotalEntities = 500_000;
    private const int MaxExpandedBytes = 192 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new(CardDatabase.JsonOptions)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        MaxDepth = 64,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static void Write(Stream destination, ReplayDocument document)
    {
        Validate(document);
        using var compressed = new GZipStream(new LimitedStream(destination, MaxFileBytes), CompressionLevel.Optimal);
        JsonSerializer.Serialize(new LimitedStream(compressed, MaxExpandedBytes), document, Options);
    }

    public static ReplayDocument Read(Stream source)
    {
        if (source.CanSeek && source.Length - source.Position > MaxFileBytes)
            throw new InvalidDataException("录像文件过大");

        try
        {
            var file = new LimitedStream(source, MaxFileBytes, trackTail: true);
            using var compressed = new GZipStream(file, CompressionMode.Decompress);
            var payload = new LimitedStream(compressed, MaxExpandedBytes);
            var document = JsonSerializer.Deserialize<ReplayDocument>(payload, Options)
                ?? throw new InvalidDataException("录像没有数据");
            // GZipStream 可能在缺少尾部但已产生完整 JSON 时返回 EOF。
            if (file.BytesProcessed < 18 || file.ExpectedUncompressedSize != payload.BytesProcessed)
                throw new InvalidDataException("录像文件未写完或已损坏");
            Validate(document);
            return document;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("录像文件格式无效或内容已损坏", ex);
        }
    }

    internal static T CloneDefinition<T>(T definition) =>
        JsonSerializer.SerializeToElement(definition, Options).Deserialize<T>(Options)!;

    internal static void Validate(ReplayDocument document)
    {
        if (document.Version != ReplayDocument.CurrentVersion)
            throw new InvalidDataException($"不支持的录像格式版本 {document.Version}");
        if (document.Rules == null || document.Frames is not { Length: >= 2 and <= MaxFrames }
            || document.Frames[0] is not { Command: null, Players.Length: 2 }
            || document.Frames[^1] is not { Phase: GamePhase.GameOver, WinningTeam: not null })
            throw new InvalidDataException("录像的对局帧不完整");

        int playerCount = document.Frames[0].Players.Length;
        if (document.LocalSeat < 0 || document.LocalSeat >= playerCount
            || document.Rules.MinionSlots != 5 || document.Rules.SpellSlots != 5)
            throw new InvalidDataException("录像中的座位或棋盘尺寸无效");

        var cards = ValidateIds(document.Cards, card => card.Id);
        var heroes = ValidateIds(document.Heroes, hero => hero.Id);
        var relics = ValidateIds(document.Relics, relic => relic.Id);
        foreach (var card in document.Cards)
            if (card.Name == null || card.Text == null || card.Art == null || card.Tribes == null
                || card.Keywords == null || card.FusionMaterials == null || card.FusionRules == null
                || card.FusionRules.Any(rule => rule == null) || card.Effects == null
                || card.Effects.Any(effect => effect == null)
                || (card.Synergy != null && card.Synergy.GrantKeywords == null))
                throw new InvalidDataException("录像中的卡牌资料不完整");
        foreach (var hero in document.Heroes)
            if (hero.Name == null || hero.HeroPower?.Name == null)
                throw new InvalidDataException("录像中的英雄资料不完整");

        int entityTotal = 0;
        for (int i = 0; i < document.Frames.Length; i++)
        {
            var frame = document.Frames[i];
            if (frame == null || !Enum.IsDefined(frame.Phase)
                || frame.Entities is not { Length: > 0 and <= MaxFrameEntities } || frame.Stats?.Length != frame.Entities.Length
                || frame.RngState is not { Length: 4 } || frame.RevealEnemyHiddenZones?.Length != playerCount
                || frame.Players?.Length != playerCount || frame.ActionQueue == null || frame.DeadMinionCardIds == null
                || frame.ActionQueue.Any(action => action?.Action == null)
                || frame.Command is MulliganCmd { ReplaceEntityIds: null } or FusionSummonCmd { MaterialIds: null }
                || (i > 0 && (frame.Command == null || frame.Command.Seat < 0 || frame.Command.Seat >= playerCount)))
                throw new InvalidDataException("录像帧内容不完整");

            int entityCount = frame.Entities.Length;
            entityTotal += entityCount;
            if (entityTotal > MaxTotalEntities) throw new InvalidDataException("录像的实体数据过多");
            for (int id = 1; id <= entityCount; id++)
            {
                var entity = frame.Entities[id - 1];
                if (entity == null || entity.Id != id || !Enum.IsDefined(entity.Zone)
                    || entity.OwnerSeat < 0 || entity.OwnerSeat >= playerCount
                    || !(entity.Zone == Zone.HeroZone ? heroes : cards).Contains(entity.CardId)
                    || entity.Enchantments == null || entity.Enchantments.Any(enchantment => enchantment == null)
                    || !ValidCards(entity.SupportIds, frame.Entities) || !ValidNames(entity.InheritedCardIds, cards)
                    || (entity.EquipmentId != 0 && !ValidCard(entity.EquipmentId, frame.Entities))
                    || !ValidOptionalRef(entity.AttachedToId, entityCount))
                    throw new InvalidDataException("录像里的实体资料或索引无效");
            }

            for (int seat = 0; seat < playerCount; seat++)
            {
                var player = frame.Players[seat];
                if (player == null || player.Seat != seat || !heroes.Contains(player.HeroId)
                    || !ValidRequiredRef(player.HeroEntityId, entityCount)
                    || frame.Entities[player.HeroEntityId - 1] is not { Zone: Zone.HeroZone } hero
                    || hero.OwnerSeat != seat || hero.CardId != player.HeroId
                    || player.MinionSlots?.Length != document.Rules.MinionSlots
                    || player.SpellSlots?.Length != document.Rules.SpellSlots
                    || !player.MinionSlots.All(id => id == 0 || ValidCard(id, frame.Entities))
                    || !player.SpellSlots.All(id => id == 0 || ValidCard(id, frame.Entities))
                    || !ValidCards(player.Deck, frame.Entities) || !ValidCards(player.ExtraDeck, frame.Entities)
                    || !ValidCards(player.Hand, frame.Entities) || !ValidCards(player.Graveyard, frame.Entities)
                    || player.Metrics == null || player.SpecialRules == null || player.SpellsCastHistory == null
                    || player.SpecialRules.Any(rule => rule == null)
                    || player.StolenToCollectionCardIds == null || player.TriggeredOnceRelics == null
                    || !ValidNames(player.RelicIds, relics))
                    throw new InvalidDataException("录像里的玩家资料或索引无效");
            }

            if (frame.PendingChoice is { } choice &&
                (choice.Seat < 0 || choice.Seat >= playerCount || !Enum.IsDefined(choice.Kind)
                 || choice.OptionLabels == null || choice.OptionEntityIds == null || choice.OptionCardIds == null
                 || !choice.OptionEntityIds.All(id => ValidOptionalRef(id, entityCount))
                 || !choice.OptionCardIds.All(id => id == "" || cards.Contains(id))))
                throw new InvalidDataException("录像里的待选择资料无效");
        }

        if (document.Artwork == null) throw new InvalidDataException("录像里的图片资料无效");
        var paths = document.GetArtworkPaths().ToHashSet(StringComparer.Ordinal);
        paths.UnionWith(document.Heroes.Select(hero => ReplayDocument.HeroFallbackArtworkPath(hero.Id)));
        foreach (var entry in document.Artwork)
            if (!paths.Contains(entry.Key) || !entry.Key.StartsWith("res://", StringComparison.Ordinal)
                || entry.Key.Contains("..", StringComparison.Ordinal) || entry.Value is not { Length: > 0 and <= MaxArtworkBytes })
                throw new InvalidDataException("录像里有无效的图片资料");
    }

    private static HashSet<string> ValidateIds<T>(T[] records, Func<T, string> id) where T : class
    {
        if (records == null || records.Length > 8192) throw new InvalidDataException("录像里的定义数量无效");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
            if (record == null || string.IsNullOrWhiteSpace(id(record)) || !ids.Add(id(record)))
                throw new InvalidDataException("录像里有空白或重复的定义");
        return ids;
    }

    private static bool ValidRequiredRef(int id, int count) => id > 0 && id <= count;
    private static bool ValidOptionalRef(int id, int count) => id == 0 || ValidRequiredRef(id, count);
    private static bool ValidCard(int id, Entity[] entities) =>
        ValidRequiredRef(id, entities.Length) && entities[id - 1] is { Zone: not Zone.HeroZone };
    private static bool ValidCards(List<int>? ids, Entity[] entities) =>
        ids != null && ids.All(id => ValidCard(id, entities));
    private static bool ValidNames(List<string>? ids, HashSet<string> known) =>
        ids != null && ids.All(known.Contains);

    // 上下两层分别限制实际文件和解压后的 JSON 大小，不关闭调用者的流。
    private sealed class LimitedStream(Stream inner, int limit, bool trackTail = false) : Stream
    {
        private int _remaining = limit;
        private readonly byte[]? _tail = trackTail ? new byte[8] : null;
        public int BytesProcessed { get; private set; }
        public uint ExpectedUncompressedSize => BinaryPrimitives.ReadUInt32LittleEndian(_tail!.AsSpan(4));
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer[..Math.Min(buffer.Length, _remaining + 1)]);
            Count(read);
            if (_tail != null && read > 0)
            {
                var readBytes = buffer[..read];
                if (read >= _tail.Length)
                    readBytes[^_tail.Length..].CopyTo(_tail);
                else
                {
                    _tail.AsSpan(read).CopyTo(_tail);
                    readBytes.CopyTo(_tail.AsSpan(_tail.Length - read));
                }
            }
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Count(buffer.Length);
            inner.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        private void Count(int count)
        {
            if (count > _remaining) throw new InvalidDataException("录像数据超出体积上限");
            _remaining -= count;
            BytesProcessed += count;
        }
    }
}
