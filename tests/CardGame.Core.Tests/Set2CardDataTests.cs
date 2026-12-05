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

    [Fact]
    public void AllCards_AreSplitIntoS1AndS2()
    {
        Assert.NotEmpty(Db.Value.All);
        var s1 = Db.Value.All.Where(c => c.Set == "S1").ToList();
        var s2 = Db.Value.All.Where(c => c.Set == "S2").ToList();
        Assert.NotEmpty(s1);
        Assert.Equal(91, s2.Count);
        Assert.All(s1, c => Assert.StartsWith("S1-", c.Id));
        Assert.All(s2, c => Assert.StartsWith("S2-", c.Id));
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "godot", "data", "cards", "set2.json")));
    }

    [Theory]
    [InlineData("大风暴", "Spell", 4, -1, -1, "", "17980")]
    [InlineData("抵价购物", "Spell", 1, -1, -1, "", "17721")]
    [InlineData("蓝宝石龙", "Minion", 4, 5, 5, "Dragon", "17847")]
    [InlineData("深渊士兵", "Minion", 4, 1, 4, "Aquatic", "17848")]
    [InlineData("雷电娘娘", "Minion", 4, 5, 5, "Elemental", "17689")]
    [InlineData("双管手枪龙", "Minion", 3, 2, 4, "Mech", "17924")]
    [InlineData("激流葬", "Spell", 3, -1, -1, "", "17928")]
    [InlineData("杀手熊猫", "Minion", 2, 4, 1, "Beast", "17559")]
    [InlineData("外星人士兵", "Minion", 5, 6, 5, "Reptile", "17560")]
    [InlineData("暗之量产工厂", "Spell", 2, -1, -1, "", "17562")]
    [InlineData("阴阳士 姬塔子", "Minion", 3, 2, 2, "Warrior", "17515")]
    [InlineData("王座保卫者", "Minion", 4, 4, 5, "Spellcaster", "17497")]
    [InlineData("护城翼龙", "Minion", 8, 2, 6, "Dragon", "17343")]
    [InlineData("鹰身女郎", "Minion", 3, 3, 3, "Beast", "17342")]
    [InlineData("左轮手枪龙", "Minion", 7, 6, 5, "Mech", "17486")]
    [InlineData("惠雷之精灵", "Minion", 2, 1, 2, "Elemental", "17302")]
    [InlineData("地碎", "Spell", 5, -1, -1, "", "17204")]
    [InlineData("魔法石采掘", "Spell", 2, -1, -1, "", "17211")]
    [InlineData("逆转的女神", "Minion", 5, 5, 5, "Divine", "17216")]
    [InlineData("火焰操纵者", "Minion", 3, 1, 5, "Elemental", "16960")]
    [InlineData("火星", "Spell", 1, -1, -1, "", "15227")]
    [InlineData("传说的剑豪", "Minion", 4, 5, 4, "Warrior", "16962")]
    [InlineData("炎之剑士", "Minion", 4, -1, -1, "", "16956")]
    [InlineData("飞龙战士", "Minion", 4, 5, 4, "", "17217")]
    [InlineData("乘龙的飞龙", "Minion", 5, -1, -1, "", "17269")]
    [InlineData("我方英雄", "Minion", 1, 2, 1, "Warrior", "16780")]
    [InlineData("同胞英雄", "Minion", 2, -1, -1, "", "17311")]
    [InlineData("独眼白虎", "Minion", 3, 5, 1, "Beast", "16961")]
    [InlineData("红色药剂", "Spell", 1, -1, -1, "", "16916")]
    [InlineData("宝贝龙", "Minion", 3, 3, 4, "Dragon", "15786")]
    [InlineData("蓝色药剂", "Spell", 1, -1, -1, "", "15454")]
    [InlineData("白骨", "Minion", 0, 1, 1, "Undead", "15225")]
    [InlineData("战士生还", "Spell", 2, -1, -1, "", "16932")]
    [InlineData("哥布林暴发户", "Spell", 1, -1, -1, "", "16586")]
    [InlineData("恐龙 狂野迅猛龙", "Minion", 4, 3, 4, "Beast", "16580")]
    [InlineData("左手持剑右手持盾", "Spell", 1, -1, -1, "", "16175")]
    [InlineData("独眼巨人", "Minion", 4, 4, 5, "", "15787")]
    [InlineData("恶魔的召唤", "Minion", 6, 6, 6, "Demon", "15781")]
    [InlineData("鹰身少女", "Minion", 2, 1, 1, "Beast", "15424")]
    [InlineData("黑龙之雏", "Minion", 1, 1, 1, "Dragon", "15352")]
    [InlineData("落穴", "Spell", 2, -1, -1, "", "15913")]
    [InlineData("炸裂装甲", "Spell", 2, -1, -1, "", "16768")]
    [InlineData("多莉雅德", "Minion", 4, 3, 6, "", "15788")]
    [InlineData("加农炮兵", "Minion", 2, 2, 2, "Mech", "16925")]
    public void ImportedCard_PreservesDesignAndRequestedArt(string name, string type, int cost, int attack, int health, string tribe, string artNumber)
    {
        var card = Db.Value.FindByName(name);
        Assert.NotNull(card);
        Assert.Equal("S1", card!.Set);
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
    public void FusionRecipes_KeepMaterialRequirementsAndHaveNoFixedStats()
    {
        Assert.Equal(new[] { "火焰操纵者", "传说的剑豪" }, Db.Value.FindByName("炎之剑士")!.FusionMaterials);
        Assert.Equal(new[] { "宝贝龙", "飞龙战士" }, Db.Value.FindByName("乘龙的飞龙")!.FusionMaterials);
        var heroes = Db.Value.FindByName("同胞英雄")!;
        Assert.Equal(new[] { "我方英雄", "我方英雄" }, heroes.FusionMaterials);
        Assert.Equal(new[] { Keyword.Taunt, Keyword.DivineShield }, heroes.Keywords);
        Assert.Null(heroes.Attack);
        Assert.Null(heroes.Health);

        var ultimate = Db.Value.FindByName("青眼究极龙")!;
        Assert.Equal(10, ultimate.Cost);
        Assert.Equal(new[] { "Dragon" }, ultimate.Tribes);
        Assert.True(ultimate.IsFusion);
        Assert.Single(ultimate.FusionRules);
        Assert.Equal(3, ultimate.FusionRules[0].Count);
        Assert.Equal("青眼", ultimate.FusionRules[0].NameContains);
        Assert.Equal(7, ultimate.FusionRules[0].CostGte);
        Assert.Equal(3, ultimate.MultiStrike);
        Assert.Null(ultimate.Attack);
        Assert.Null(ultimate.Health);
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "godot", "assets", "cards", $"{ultimate.Id}.webp")));
    }

    [Fact]
    public void S2Cards_HaveArtAndCoreData()
    {
        var s2 = Db.Value.All.Where(c => c.Set == "S2").OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(91, s2.Count);
        Assert.All(s2, c =>
        {
            Assert.StartsWith("S2-", c.Id);
            Assert.False(string.IsNullOrWhiteSpace(c.Name));
            Assert.True(File.Exists(Path.Combine(RepoRoot(), "godot", "assets", "cards", Path.GetFileName(c.Art))),
                $"{c.Name} 缺少卡图 {c.Art}");
        });
    }

    [Fact]
    public void S2EquipmentSynergyAndFusion_AreImported()
    {
        var necklace = Db.Value.FindByName("黑项链")!;
        Assert.True(necklace.IsEquipment);
        Assert.Equal(1, necklace.Attack);
        Assert.Equal(5, necklace.Durability);
        Assert.True(necklace.CanEquipHero);

        var phoenix = Db.Value.FindByName("神剑 不死鸟之剑")!;
        Assert.True(phoenix.IsEquipment);
        Assert.Equal("Warrior", phoenix.EquipRequireTribe);
        Assert.False(phoenix.CanEquipHero);

        var riding = Db.Value.FindByName("骑龙")!;
        Assert.Contains(Keyword.Synergy, riding.Keywords);
        Assert.Contains(Keyword.Charge, riding.Synergy!.GrantKeywords);
        Assert.True(riding.Synergy.IgnoreTaunt);

        var darkness = Db.Value.FindByName("漆黑的斗龙")!;
        Assert.Equal("Warrior", darkness.Synergy!.RequireTribe);
        Assert.True(darkness.Synergy.Trample);

        var y = Db.Value.FindByName("Y-龙头")!;
        Assert.True(y.Synergy!.ImmuneWhileAttacking);
        var z = Db.Value.FindByName("Z-金属履带")!;
        Assert.Equal(2, z.Synergy!.MultiStrike);

        Assert.Equal(new[] { "鹰身女郎", "鹰身女郎", "鹰身女郎" }, Db.Value.FindByName("鹰身女郎三姐妹")!.FusionMaterials);
        Assert.Equal(new[] { "暗黑界的战士 暗黑之剑", "漆黑的斗龙" }, Db.Value.FindByName("暗黑界的龙骑士 暗黑之剑")!.FusionMaterials);
        Assert.Equal(new[] { "X-首领加农", "Y-龙头", "Z-金属履带" }, Db.Value.FindByName("XYZ-神龙炮")!.FusionMaterials);
    }

    [Fact]
    public void MythicCards_HaveArtPaths()
    {
        var mythics = Db.Value.All.Where(c => c.Set == "MYTHIC").ToList();
        Assert.NotEmpty(mythics);
        // 卡图未配的神话牌允许 art 留空（美术后续在编辑器里补），已配的必须是真实存在的文件
        Assert.All(mythics.Where(c => !string.IsNullOrWhiteSpace(c.Art)), c =>
        {
            string file = Path.Combine(RepoRoot(), "godot", "assets", "cards", Path.GetFileName(c.Art));
            Assert.True(File.Exists(file), $"{c.Name} 的卡图不存在：{c.Art}");
        });
        // 占位比例受控：不允许悄悄漏配一堆卡图
        Assert.True(mythics.Count(c => string.IsNullOrWhiteSpace(c.Art)) <= 3,
            "未配置卡图的神话牌超过 1 张");
    }

    [Fact]
    public void S2GravekeeperAndSaintElf_AreImported()
    {
        var elf = Db.Value.FindByName("圣精灵")!;
        Assert.Equal(CardType.Minion, elf.Type);
        Assert.Equal(Rarity.Rare, elf.Rarity);
        Assert.Equal(1, elf.Cost);
        Assert.Equal(1, elf.Attack);
        Assert.Equal(3, elf.Health);
        Assert.Empty(elf.Tribes);
        Assert.Contains(Trigger.OnAnyMinionHealed, elf.Effects[0].Trigger);

        var apostle = Db.Value.FindByName("守墓的使徒")!;
        Assert.Equal(2, apostle.Cost);
        Assert.Equal(1, apostle.Attack);
        Assert.Equal(1, apostle.Health);
        Assert.Equal(new[] { "Spellcaster" }, apostle.Tribes);
        Assert.Contains(Trigger.Deathrattle, apostle.Effects[0].Trigger);

        var medium = Db.Value.FindByName("守墓的灵术师")!;
        Assert.Equal(3, medium.Cost);
        Assert.Equal(2, medium.Attack);
        Assert.Equal(4, medium.Health);
        Assert.Equal(new[] { "Spellcaster" }, medium.Tribes);
        Assert.Contains(Trigger.OnFusionSummon, medium.Effects[0].Trigger);

        var maiden = Db.Value.FindByName("守墓的巫女")!;
        Assert.Equal(4, maiden.Cost);
        Assert.Equal(1, maiden.Attack);
        Assert.Equal(5, maiden.Health);
        Assert.Equal(new[] { "Spellcaster" }, maiden.Tribes);
        Assert.Contains(Trigger.Aura, maiden.Effects[0].Trigger);
        var auraBuff = maiden.Effects[0].Actions[0];
        Assert.Equal(ActionOp.Buff, auraBuff.Op);
        Assert.Equal(1, auraBuff.Atk);
        Assert.Equal(2, auraBuff.Hp);
        Assert.Equal(Scope.Friendly, auraBuff.Scope);
        Assert.True(auraBuff.Filter!.ExcludeSelf);
    }

    [Fact]
    public void NewStaticKeywordsAndValues_AreImported()
    {
        Assert.Equal(new[] { Keyword.Stealth, Keyword.Deathtouch }, Db.Value.FindByName("深渊士兵")!.Keywords);
        Assert.Equal(new[] { Keyword.Rush, Keyword.Lifesteal, Keyword.DivineShield }, Db.Value.FindByName("逆转的女神")!.Keywords);
        Assert.Equal(1, Db.Value.FindByName("雷电娘娘")!.Overload);
        Assert.Equal(1, Db.Value.FindByName("护城翼龙")!.CostPerHandCard);
        Assert.Equal(1, Db.Value.FindByName("火焰操纵者")!.SpellDamage);
        Assert.Equal(SpellKind.Trap, Db.Value.FindByName("激流葬")!.SpellKind);
        Assert.Contains(Trigger.TrapMinionSummoned, Db.Value.FindByName("激流葬")!.Effects[0].Trigger);
        Assert.Equal(SpellKind.Amulet, Db.Value.FindByName("红色药剂")!.SpellKind);
        Assert.Equal(1, Db.Value.FindByName("红色药剂")!.Durability);
        Assert.Equal(SpellKind.Amulet, Db.Value.FindByName("蓝色药剂")!.SpellKind);
        Assert.Equal(6, Db.Value.FindByName("蓝色药剂")!.Durability);
        Assert.Equal("", Db.Value.FindByName("宝贝龙")!.Text);
        Assert.Equal("", Db.Value.FindByName("白骨")!.Text);
        Assert.Equal("", Db.Value.FindByName("独眼巨人")!.Text);
        Assert.Equal(1, Db.Value.FindByName("恐龙 狂野迅猛龙")!.CostPerEnemyMinionLead);
        Assert.Contains(Keyword.Rush, Db.Value.FindByName("恐龙 狂野迅猛龙")!.Keywords);
        Assert.Contains(Keyword.Stealth, Db.Value.FindByName("恶魔的召唤")!.Keywords);

        var dice = Db.Value.FindByName("天使的骰子")!;
        Assert.Equal(1, dice.Cost);
        Assert.Equal("http://www.ygotoken.com/images/webp/4815.webp", dice.ArtSource);
        Assert.True(File.Exists(Path.Combine(RepoRoot(), "godot", "assets", "cards", $"{dice.Id}.webp")));

        var trapHole = Db.Value.FindByName("落穴")!;
        Assert.Equal(SpellKind.Trap, trapHole.SpellKind);
        Assert.Contains(Trigger.TrapEnemyMinionPlayed, trapHole.Effects[0].Trigger);

        var sakuretsu = Db.Value.FindByName("炸裂装甲")!;
        Assert.Equal(SpellKind.Trap, sakuretsu.SpellKind);
        Assert.Contains(Trigger.TrapEnemyMinionAttacks, sakuretsu.Effects[0].Trigger);

        var doriado = Db.Value.FindByName("多莉雅德")!;
        Assert.True(doriado.FreezeOnDamage);
    }
}
