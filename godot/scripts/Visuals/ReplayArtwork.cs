using System;
using System.Buffers.Binary;
using CardGame.Core.Replay;
using Godot;

namespace AnimeCardsGame.Visuals;

internal static class ReplayArtwork
{
    private const int MaxEdge = 2048;

    public static byte[]? Capture(string source)
    {
        var texture = AcrylicActors.LoadCardArt(source);
        if (texture == null) return null;
        if (texture is ImageTexture && source.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
        {
            byte[] original = FileAccess.GetFileAsBytes(source);
            if (ValidWebp(original)) return original;
        }

        using var image = texture.GetImage();
        if (image == null || image.IsEmpty()) return null;
        if (image.IsCompressed() && image.Decompress() != Error.Ok) return null;
        image.ClearMipmaps();
        Vector2I size = image.GetSize();
        int edge = Math.Max(size.X, size.Y);
        if (edge > MaxEdge)
            image.Resize(Math.Max(1, size.X * MaxEdge / edge), Math.Max(1, size.Y * MaxEdge / edge),
                Image.Interpolation.Lanczos);
        byte[] encoded = image.SaveWebpToBuffer(lossy: false);
        return ValidWebp(encoded) ? encoded : null;
    }

    public static Texture2D? Load(byte[] bytes)
    {
        if (!ValidWebp(bytes)) return null;
        using var image = new Image();
        return image.LoadWebpFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }

    // Check the actual image dimensions before asking the decoder to allocate pixels.
    private static bool ValidWebp(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 25 or > ReplayFile.MaxArtworkBytes || !bytes[..4].SequenceEqual("RIFF"u8)
            || !bytes.Slice(8, 4).SequenceEqual("WEBP"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..8]) != bytes.Length - 8)
            return false;

        bool hasImage = false;
        for (int offset = 12; offset + 8 <= bytes.Length;)
        {
            var type = bytes.Slice(offset, 4);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset + 4, 4));
            offset += 8;
            if (length + (ulong)(length & 1) > (ulong)(bytes.Length - offset)) return false;
            var chunk = bytes.Slice(offset, (int)length);
            offset += (int)length + (int)(length & 1);

            if (type.SequenceEqual("VP8X"u8))
            {
                if (chunk.Length != 10 || (chunk[0] & 2) != 0
                    || !InBounds(Read24(chunk[4..7]) + 1, Read24(chunk[7..10]) + 1)) return false;
            }
            else if (type.SequenceEqual("VP8L"u8))
            {
                if (hasImage || chunk.Length < 5 || chunk[0] != 0x2f) return false;
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(chunk[1..5]);
                if (!InBounds((int)(bits & 0x3fff) + 1, (int)((bits >> 14) & 0x3fff) + 1)) return false;
                hasImage = true;
            }
            else if (type.SequenceEqual("VP8 "u8))
            {
                if (hasImage || chunk.Length < 10 || !InBounds(
                        BinaryPrimitives.ReadUInt16LittleEndian(chunk[6..8]) & 0x3fff,
                        BinaryPrimitives.ReadUInt16LittleEndian(chunk[8..10]) & 0x3fff)) return false;
                hasImage = true;
            }
        }
        return hasImage;
    }

    private static int Read24(ReadOnlySpan<byte> bytes) => bytes[0] | (bytes[1] << 8) | (bytes[2] << 16);

    private static bool InBounds(int width, int height) => width is > 0 and <= MaxEdge && height is > 0 and <= MaxEdge;
}
