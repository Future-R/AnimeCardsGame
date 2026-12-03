using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>融合条件的中文显示 + 神话牌「黑莲花」。</summary>
public class FusionTextAndBlackLotusTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
                .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(File.ReadAllText),
            File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static (GameEngine Engine, GameState State) Board()
    {
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 20).ToArray();
        var state = GameEngine.Create1v1(Db.Value, 20261204, "H-KAIBA", filler, "H-YUGI", filler);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck).Concat(p.ExtraDeck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
        }
        return (engine, state);
    }

    [Fact]
    public void DiamondDragon_FusionRecipe_ShowsChineseTribes()
    {
        var diamond = Db.Value.FindByName("钻石龙")!;
        Assert.Equal("岩石随从 + 龙随从", diamond.FormatFusionRecipe());
        Assert.DoesNotContain("Rock", diamond.FormatFusionRecipe());
        Assert.DoesNotContain("Dragon", diamond.FormatFusionRecipe());
    }

    [Fact]
    public void FusionRuleDescribe_UsesChineseNames()
    {
        var rule = new FusionMaterialRule { Count = 2, Tribe = "Beast" };
        Assert.Equal("2×野兽随从", rule.Describe());
        Assert.Equal("野兽", CardDatabase.TribeZhName("Beast"));
    }

    [Fact]
    public void AutoCompleteDeck_NeverPadsWithMythicCards()
    {
        var deck = DeckCodec.AutoCompleteDeck(Db.Value, new DeckDefinition { Name = "补位测试", HeroId = "H-KAIBA" }, 30);
        Assert.Equal(30, deck.CardIds.Count);
        Assert.All(deck.CardIds, id => Assert.NotEqual(Rarity.Mythic, Db.Value.Get(id).Rarity));
        Assert.DoesNotContain("MY-012", deck.CardIds);
    }

    [Fact]
    public void BlackLotus_GainsThreeEmptyManaCrystals()
    {
        var (engine, state) = Board();
        var p = state.Players[0];
        p.MaxMana = 4;
        p.Mana = 2;

        var lotus = engine.CreateCardEntity(state, Db.Value.FindByName("黑莲花")!, 0, Zone.Hand);
        p.Hand.Add(lotus.Id);
        Assert.Null(engine.Validate(state, new PlayCardCmd(0, lotus.Id)));
        engine.Apply(state, new PlayCardCmd(0, lotus.Id));

        Assert.Equal(7, p.MaxMana); // 4 + 3
        Assert.Equal(2, p.Mana);   // 只加空水晶，不补当前法力
    }

    [Fact]
    public void BlackLotus_DoesNotExceedManaCap()
    {
        var (engine, state) = Board();
        var p = state.Players[0];
        p.MaxMana = state.Config.MaxMana;
        p.Mana = 3;

        var lotus = engine.CreateCardEntity(state, Db.Value.FindByName("黑莲花")!, 0, Zone.Hand);
        p.Hand.Add(lotus.Id);
        engine.Apply(state, new PlayCardCmd(0, lotus.Id));

        Assert.Equal(state.Config.MaxMana, p.MaxMana);
        Assert.Equal(3, p.Mana);
    }
}
