using CardGame.Core.Data;
using CardGame.Core.Effects;

namespace CardGame.Core.Tests;

public class Set2CardDataTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        string dataDir = Path.Combine(RepoRoot(), "godot", "data");
        var files = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(files.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    });

    [Theory]
    [InlineData(1, "大风暴", "Spell", 4, -1, -1, "", "17980")]
    [InlineData(2, "抵价购物", "Spell", 2, -1, -1, "", "17721")]
    [InlineData(3, "蓝宝石龙", "Minion", 4, 5, 5, "Dragon", "17847")]
    [InlineData(4, "深渊士兵", "Minion", 4, 1, 3, "Aquatic", "17848")]
    [InlineData(5, "雷电娘娘", "Minion", 4, 5, 5, "Elemental", "17689")]
    [InlineData(6, "双管手枪龙", "Minion", 3, 2, 4, "", "17924")]
    [InlineData(7, "激流葬", "Spell", 3, -1, -1, "", "17928")]
    [InlineData(8, "杀手熊猫", "Minion", 2, 4, 1, "Beast", "17559")]
    [InlineData(9, "外星人士兵", "Minion", 5, 6, 5, "Reptile", "17560")]
    [InlineData(10, "暗之量产工厂", "Spell", 2, -1, -1, "", "17562")]
    [InlineData(11, "阴阳士 姬塔子", "Minion", 3, 2, 2, "Warrior", "17515")]
    [InlineData(12, "王座保卫者", "Minion", 4, 4, 5, "Spellcaster", "17497")]
    [InlineData(13, "护城翼龙", "Minion", 8, 2, 5, "Dragon", "17343")]
    [InlineData(14, "鹰身女郎", "Minion", 3, 3, 3, "Beast", "17342")]
    [InlineData(15, "左轮手枪龙", "Minion", 7, 6, 5, "Mech", "17486")]
    [InlineData(16, "惠雷之精灵", "Minion", 2, 1, 2, "Elemental", "17302")]
    [InlineData(17, "地碎", "Spell", 5, -1, -1, "", "17204")]
    [InlineData(18, "魔法石采掘", "Spell", 2, -1, -1, "", "17211")]
    [InlineData(19, "逆转的女神", "Minion", 6, 5, 5, "Divine", "17216")]
    [InlineData(20, "火焰操纵者", "Minion", 3, 1, 4, "Elemental", "16960")]
    [InlineData(21, "火星", "Spell", 1, -1, -1, "", "15227")]
    [InlineData(22, "传说的剑豪", "Minion", 4, 5, 4, "Warrior", "16962")]
    [InlineData(23, "炎之剑士", "Minion", 4, -1, -1, "", "16956")]
    [InlineData(24, "飞龙战士", "Minion", 4, 5, 4, "", "17217")]
    [InlineData(25, "乘龙的飞龙", "Minion", 5, -1, -1, "", "17269")]
    [InlineData(26, "我方英雄", "Minion", 1, 2, 1, "Warrior", "16780")]
    [InlineData(27, "同胞英雄", "Minion", 2, -1, -1, "", "17311")]
    public void ImportedCard_PreservesDesignAndRequestedArt(int number, string name, string type, int cost, int attack, int health, string tribe, string artNumber)
    {
        var card = Db.Value.Get($"S2-{number:D3}");
        Assert.Equal(name, card.Name);
        Assert.Equal(Enum.Parse<CardType>(type), card.Type);
        Assert.Equal(cost, card.Cost);
        Assert.Equal(attack < 0 ? null : (int?)attack, card.Attack);
        Assert.Equal(health < 0 ? null : (int?)health, card.Health);
        Assert.Equal(tribe.Length == 0 ? Array.Empty<string>() : new[] { tribe }, card.Tribes);
        Assert.Equal($"rush-duel/{artNumber}.png", card.ArtSource);
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "godot", "assets", "cards", $"{card.Id}.webp")));
        Assert.True(card.Collectible);
    }

    [Fact]
    public void FusionRecipes_KeepDuplicateMaterialRequirementsAndHaveNoFixedStats()
    {
        Assert.Equal(new[] { "火焰操纵者", "传说的剑豪" }, Db.Value.Get("S2-023").FusionMaterials);
        Assert.Equal(new[] { "宝贝龙", "飞龙战士" }, Db.Value.Get("S2-025").FusionMaterials);
        var heroes = Db.Value.Get("S2-027");
        Assert.Equal(new[] { "我方英雄", "我方英雄" }, heroes.FusionMaterials);
        Assert.Equal(new[] { Keyword.Taunt, Keyword.DivineShield }, heroes.Keywords);
        Assert.Null(heroes.Attack);
        Assert.Null(heroes.Health);
    }

    [Fact]
    public void NewStaticKeywordsAndValues_AreImported()
    {
        Assert.Equal(new[] { Keyword.Stealth, Keyword.Deathtouch }, Db.Value.Get("S2-004").Keywords);
        Assert.Equal(new[] { Keyword.Rush, Keyword.Lifesteal }, Db.Value.Get("S2-019").Keywords);
        Assert.Equal(1, Db.Value.Get("S2-005").Overload);
        Assert.Equal(1, Db.Value.Get("S2-013").CostPerHandCard);
        Assert.Equal(1, Db.Value.Get("S2-020").SpellDamage);
        Assert.Equal(SpellKind.Trap, Db.Value.Get("S2-007").SpellKind);
        Assert.Contains(Trigger.TrapMinionSummoned, Db.Value.Get("S2-007").Effects[0].Trigger);
    }
}
