using System;
using System.IO;
using System.Linq;
using CardGame.Core.Data;

namespace CardGame.Core.Tests;

public class DeckCodecTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static CardDatabase LoadDb()
    {
        string dataDir = Path.Combine(RepoRoot(), "godot", "data");
        var cardFiles = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(cardFiles.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    }

    [Fact]
    public void StarterDecks_AreValid_And_RoundTripBase64DeckCode()
    {
        var db = LoadDb();
        var starters = DeckCodec.CreateStarterDecks(db);
        Assert.Equal(2, starters.Count);

        foreach (var deck in starters)
        {
            Assert.Empty(DeckCodec.ValidateDeck(db, deck));
            string code = DeckCodec.Encode(deck);
            Assert.True(DeckCodec.TryDecode(db, code, out var decoded, out var err), err);
            Assert.NotNull(decoded);
            Assert.Equal(deck.HeroId, decoded!.HeroId);
            Assert.Equal(deck.Name, decoded.Name);
            Assert.Equal(30, decoded.CardIds.Count);
        }
    }

    [Fact]
    public void InvalidDeck_ExceedingLegendaryLimit_IsRejected()
    {
        var db = LoadDb();
        var deck = DeckCodec.CreateStarterDecks(db)[0];
        string bewdId = db.FindByName("青眼白龙")!.Id;
        deck.CardIds[29] = bewdId; // 第 2 张传说牌
        var errs = DeckCodec.ValidateDeck(db, deck);
        Assert.NotEmpty(errs);
    }
}
