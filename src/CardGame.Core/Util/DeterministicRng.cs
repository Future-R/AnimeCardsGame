namespace CardGame.Core.Util;

/// <summary>
/// 确定性随机数（Xoshiro128**）。规则逻辑中唯一允许的随机源；可克隆、可序列化（4 个 uint）。
/// </summary>
public sealed class DeterministicRng
{
    public uint S0, S1, S2, S3;

    public DeterministicRng(ulong seed)
    {
        // SplitMix64 扩展种子
        ulong x = seed;
        S0 = (uint)Next(ref x); S1 = (uint)Next(ref x);
        S2 = (uint)Next(ref x); S3 = (uint)Next(ref x);
        if ((S0 | S1 | S2 | S3) == 0) S0 = 1;

        static ulong Next(ref ulong z)
        {
            z += 0x9E3779B97F4A7C15UL;
            ulong r = z;
            r = (r ^ (r >> 30)) * 0xBF58476D1CE4E5B9UL;
            r = (r ^ (r >> 27)) * 0x94D049BB133111EBUL;
            return r ^ (r >> 31);
        }
    }

    public DeterministicRng(uint s0, uint s1, uint s2, uint s3)
    {
        S0 = s0; S1 = s1; S2 = s2; S3 = s3;
        if ((S0 | S1 | S2 | S3) == 0) S0 = 1;
    }

    private DeterministicRng() { }

    public DeterministicRng Clone() => new() { S0 = S0, S1 = S1, S2 = S2, S3 = S3 };

    public ulong NextUlong() => ((ulong)NextUInt() << 32) | NextUInt();

    public uint NextUInt()
    {
        uint result = Rotl(S1 * 5, 7) * 9;
        uint t = S1 << 9;
        S2 ^= S0; S3 ^= S1; S1 ^= S2; S0 ^= S3;
        S2 ^= t;
        S3 = Rotl(S3, 11);
        return result;
    }

    /// <summary>返回 [0, maxExclusive) 的整数（无偏）。</summary>
    public int NextInt(int maxExclusive)
    {
        if (maxExclusive <= 0) throw new ArgumentOutOfRangeException(nameof(maxExclusive));
        uint bound = (uint)maxExclusive;
        uint threshold = (uint)(-(int)bound) % bound;
        while (true)
        {
            uint r = NextUInt();
            if (r >= threshold) return (int)(r % bound);
        }
    }

    /// <summary>Fisher–Yates 洗牌。</summary>
    public void Shuffle<T>(IList<T> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private static uint Rotl(uint x, int k) => (x << k) | (x >> (32 - k));
}
