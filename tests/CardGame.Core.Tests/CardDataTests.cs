using CardGame.Core.Data;
using CardGame.Core.Effects;

namespace CardGame.Core.Tests;

public class CardDataTests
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
        var cardFiles = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal);
        return CardDatabase.Load(cardFiles.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
    });

    [Fact]
    public void AllCards_PassValidation()
    {
        var errors = Db.Value.Validate();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
    }

    [Fact]
    public void Set1_HasExpectedCards()
    {
        Assert.Equal(90, Db.Value.All.Count(c => c.Set == "S1" && c.Collectible));
        Assert.Equal(5, Db.Value.Heroes.Count);
        Assert.Contains(Db.Value.Heroes, h => h.Id == "H-ANZU" && h.HeroPower.Cost == 2);
        Assert.Contains(Db.Value.Heroes, h => h.Id == "H-KYARU" && h.HeroPower.Name == "闪电球" && h.HeroPower.Cost == 1);
        Assert.Contains(Db.Value.Heroes, h => h.Id == "H-JOEY" && h.Name == "城之内克也" && h.HeroPower.Passive);
    }

    [Fact]
    public void BlueEyes_HasRushAndBurst10()
    {
        var c = Db.Value.FindByName("青眼白龙")!;
        Assert.Equal(CardType.Minion, c.Type);
        Assert.Equal(Rarity.Legendary, c.Rarity);
        Assert.Contains(Keyword.Rush, c.Keywords);
        Assert.DoesNotContain(Keyword.DivineShield, c.Keywords); // 圣盾来自爆裂效果，不是静态关键词
        Assert.Equal(10, c.Burst);
        Assert.Contains("Dragon", c.Tribes);
    }

    [Fact]
    public void Importer_DetectsSpellKindsAndParams()
    {
        Assert.Equal(1, Db.Value.FindByName("强欲之壶")!.Overload);
        var sword = Db.Value.FindByName("光之护封剑")!;
        Assert.Equal(SpellKind.Amulet, sword.SpellKind);
        Assert.Equal(3, sword.Durability);
        Assert.Equal(SpellKind.Trap, Db.Value.FindByName("魔法筒")!.SpellKind);
        Assert.Equal(4, Db.Value.FindByName("黑魔术师")!.SpellDamage);
        Assert.Contains(Keyword.Tradeable, Db.Value.FindByName("暗黑骑士盖亚")!.Keywords);
        Assert.Contains(Keyword.Taunt, Db.Value.FindByName("栗子球")!.Keywords);
    }

    [Fact]
    public void Dsl_ParsesTriggerArraysAndValueObjects()
    {
        var stone = Db.Value.FindByName("太古的白石")!;
        Assert.Equal(new[] { Trigger.OnDiscard, Trigger.Deathrattle }, stone.Effects[0].Trigger);

        var blast = Db.Value.FindByName("毁灭之爆裂疾风弹")!;
        var amount = blast.Effects[0].Actions[0].Amount!;
        Assert.Equal(1, amount.Base);
        Assert.Equal(2, amount.Bonus);
        Assert.NotNull(amount.BonusIf);
    }

    [Fact]
    public void Token_SheepExistsAndIsNotCollectible()
    {
        var sheep = Db.Value.Get("S1-T01");
        Assert.False(sheep.Collectible);
        Assert.Contains(Keyword.Taunt, sheep.Keywords);
    }
}
