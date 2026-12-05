using System;
using System.IO;
using System.Linq;
using System.Text;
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
        Assert.Equal(3, starters.Count);
        Assert.Equal(new[] { "H-KAIBA", "H-YUGI", "H-JOEY" }, starters.Select(s => s.HeroId).ToArray());

        foreach (var deck in starters)
        {
            Assert.Empty(DeckCodec.ValidateDeck(db, deck));
            string code = DeckCodec.Encode(deck);
            Assert.True(DeckCodec.TryDecode(db, code, out var decoded, out var err), err);
            Assert.NotNull(decoded);
            Assert.Equal(deck.HeroId, decoded!.HeroId);
            Assert.Equal(deck.Name, decoded.Name);
            Assert.Equal(30, decoded.CardIds.Count);
            Assert.Equal(deck.ExtraCardIds, decoded.ExtraCardIds);
        }
    }

    [Fact]
    public void InvalidDeck_ExceedingLegendaryLimit_IsRejected()
    {
        var db = LoadDb();
        var deck = DeckCodec.CreateStarterDecks(db)[0];
        string bewdId = db.FindByName("青眼白龙")!.Id;
        int replaceIdx = deck.CardIds.FindIndex(id => id != bewdId);
        deck.CardIds[replaceIdx] = bewdId; // 第 2 张传说牌
        var errs = DeckCodec.ValidateDeck(db, deck);
        Assert.NotEmpty(errs);
    }

    [Fact]
    public void NonLegendary_ThreeCopiesAllowed_FourRejected()
    {
        var db = LoadDb();
        var deck = DeckCodec.CreateStarterDecks(db)[0];
        string id = db.FindByName("栗子球")!.Id;
        deck.CardIds.RemoveAll(x => x == id);
        while (deck.CardIds.Count > 27) deck.CardIds.RemoveAt(deck.CardIds.Count - 1);
        while (deck.CardIds.Count < 27)
            deck.CardIds.Add(db.All.First(c => c.Collectible && !c.IsFusion && c.Rarity != Rarity.Legendary && c.Id != id && deck.CardIds.Count(x => x == c.Id) < 3).Id);
        deck.CardIds.AddRange(new[] { id, id, id });
        Assert.Empty(DeckCodec.ValidateDeck(db, deck));
        deck.CardIds[deck.CardIds.FindIndex(x => x != id)] = id;
        Assert.Contains(DeckCodec.ValidateDeck(db, deck), e => e.Contains("最多携带 3 张"));
    }

    [Fact]
    public void ExtraDeck_RoundTrips_And_LegacyCodesRemainValid()
    {
        var db = LoadDb();
        var deck = DeckCodec.CreateStarterDecks(db)[0];
        deck.ExtraCardIds.Clear();
        string oldCode = DeckCodec.Encode(deck);
        Assert.Equal(4, Encoding.UTF8.GetString(Convert.FromBase64String(oldCode)).Split('|').Length);
        Assert.True(DeckCodec.TryDecode(db, oldCode, out var legacy, out var legacyError), legacyError);
        Assert.Empty(legacy!.ExtraCardIds);

        string fusionId = db.All.First(c => c.IsFusion).Id;
        deck.ExtraCardIds.AddRange(new[] { fusionId, fusionId, fusionId });
        Assert.Empty(DeckCodec.ValidateDeck(db, deck));
        Assert.True(DeckCodec.TryDecode(db, DeckCodec.Encode(deck), out var decoded, out var error), error);
        Assert.Equal(deck.ExtraCardIds, decoded!.ExtraCardIds);
        Assert.Equal(deck.ExtraCardIds, DeckCodec.AutoCompleteDeck(db, deck).ExtraCardIds);
        Assert.DoesNotContain(DeckCodec.AutoCompleteDeck(db, new DeckDefinition()).CardIds, id => db.Get(id).IsFusion);
    }

    [Fact]
    public void ExtraDeck_RejectsWrongZones_CopyLimit_AndCapacity()
    {
        var db = LoadDb();
        var deck = DeckCodec.CreateStarterDecks(db)[0];
        var fusionIds = db.All.Where(c => c.IsFusion).Select(c => c.Id).ToArray();
        deck.CardIds[0] = fusionIds[0];
        deck.ExtraCardIds.Add(db.FindByName("栗子球")!.Id);
        Assert.Contains(DeckCodec.ValidateDeck(db, deck), e => e.Contains("融合/地标牌只能"));
        Assert.Contains(DeckCodec.ValidateDeck(db, deck), e => e.Contains("只能放入融合牌或地标牌"));
        deck.ExtraCardIds = Enumerable.Repeat(fusionIds[0], 4).ToList();
        Assert.Contains(DeckCodec.ValidateDeck(db, deck), e => e.Contains("最多携带 3 张"));
        deck.ExtraCardIds = Enumerable.Range(0, 11).Select(i => fusionIds[i % fusionIds.Length]).ToList();
        Assert.Contains(DeckCodec.ValidateDeck(db, deck), e => e.Contains("额外卡组最多 10"));
        Assert.Contains(DeckCodec.ValidateDeck(db, deck, new RulesConfig { ExtraDeckSize = 2 }), e => e.Contains("额外卡组最多 2"));
    }
}
