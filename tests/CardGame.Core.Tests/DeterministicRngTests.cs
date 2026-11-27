using CardGame.Core.Util;

namespace CardGame.Core.Tests;

public class DeterministicRngTests
{
    [Fact]
    public void SameSeed_SameSequence()
    {
        var a = new DeterministicRng(42);
        var b = new DeterministicRng(42);
        for (int i = 0; i < 1000; i++) Assert.Equal(a.NextUInt(), b.NextUInt());
    }

    [Fact]
    public void Clone_ContinuesIdentically()
    {
        var a = new DeterministicRng(7);
        a.NextUInt();
        var b = a.Clone();
        for (int i = 0; i < 100; i++) Assert.Equal(a.NextInt(30), b.NextInt(30));
    }

    [Fact]
    public void NextInt_InRange()
    {
        var r = new DeterministicRng(1);
        for (int i = 0; i < 10000; i++) Assert.InRange(r.NextInt(5), 0, 4);
    }
}
