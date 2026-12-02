using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

/// <summary>敌方技能「发条整备」（E-01-B 工坊学徒，4 费）：将墓地所有机械牌洗入牌库，抽 1 张牌。</summary>
public class ClockworkMaintenanceTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        string data = Path.Combine(RepoRoot(), "godot", "data");
        return CardDatabase.Load(
            Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
                .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
                .Select(File.ReadAllText),
            File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static readonly Lazy<RogueCatalog> Catalog = new(() =>
    {
        string rDir = Path.Combine(RepoRoot(), "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    });

    /// <summary>用 E-01-B 的敌方技能建一局：座位 0 携带该技能。</summary>
    private static (GameEngine Engine, GameState State) Match()
    {
        var power = Catalog.Value.GetEnemy("E-01-B").HeroPower!;
        var engine = new GameEngine(Db.Value);
        var filler = Enumerable.Repeat(Db.Value.FindByName("巨斧袭击者")!.Id, 12).ToArray();
        var seats = new[]
        {
            new SeatSetup(0, 0, "H-KAIBA", filler, null, HeroPowerOverride: power),
            new SeatSetup(1, 1, "H-YUGI", filler, null),
        };
        var state = GameEngine.CreateGame(Db.Value, 20261202UL, seats);
        engine.Apply(state, new MulliganCmd(0));
        engine.Apply(state, new MulliganCmd(1));
        foreach (var p in state.Players)
        {
            foreach (int id in p.Hand.Concat(p.Deck)) state.GetEntity(id).Zone = Zone.Removed;
            p.Hand.Clear();
            p.Deck.Clear();
            p.Mana = p.MaxMana = 10;
        }
        return (engine, state);
    }

    private static Entity Give(GameEngine engine, GameState state, int seat, string name, Zone zone)
    {
        var ent = engine.CreateCardEntity(state, Db.Value.FindByName(name)!, seat, zone);
        var p = state.Players[seat];
        switch (zone)
        {
            case Zone.Hand: p.Hand.Add(ent.Id); break;
            case Zone.Deck: p.Deck.Add(ent.Id); break;
            case Zone.Graveyard: p.Graveyard.Add(ent.Id); break;
        }
        return ent;
    }

    [Fact]
    public void ClockworkMaintenance_IsFourCostAndDescibedAsShuffleMechsThenDraw()
    {
        var power = Catalog.Value.GetEnemy("E-01-B").HeroPower!;
        Assert.Equal("发条整备", power.Name);
        Assert.Equal(4, power.Cost);
        Assert.False(power.Passive);
        Assert.Contains("机械", power.Text, StringComparison.Ordinal);
        Assert.Contains("抽", power.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ClockworkMaintenance_ShufflesAllMechsFromGraveyardIntoDeckAndDrawsOne()
    {
        var (engine, state) = Match();
        var mechA = Give(engine, state, 0, "双管手枪龙", Zone.Graveyard);
        var mechB = Give(engine, state, 0, "加农炮兵", Zone.Graveyard);
        var warrior = Give(engine, state, 0, "巨斧袭击者", Zone.Graveyard);
        Give(engine, state, 0, "巨斧袭击者", Zone.Deck); // 牌库里本来有一张，用来验证是「抽 1 张」而不是抽回洗进去的机械

        engine.Apply(state, new HeroPowerCmd(0, 0));

        Assert.Equal(6, state.Players[0].Mana); // 10 - 4
        Assert.Equal(Zone.Graveyard, warrior.Zone); // 非机械留在墓地
        Assert.DoesNotContain(state.Players[0].Graveyard, id => id == mechA.Id || id == mechB.Id);
        Assert.True(mechA.Zone is Zone.Deck or Zone.Hand, $"机械A 实际区域：{mechA.Zone}");
        Assert.True(mechB.Zone is Zone.Deck or Zone.Hand, $"机械B 实际区域：{mechB.Zone}");
        Assert.Single(state.Players[0].Hand); // 洗入后抽 1 张
        Assert.Equal(3, state.Players[0].Deck.Count + state.Players[0].Hand.Count);
    }

    [Fact]
    public void ClockworkMaintenance_StillDrawsWhenGraveyardHasNoMech()
    {
        var (engine, state) = Match();
        var warrior = Give(engine, state, 0, "巨斧袭击者", Zone.Graveyard);
        Give(engine, state, 0, "巨斧袭击者", Zone.Deck);

        engine.Apply(state, new HeroPowerCmd(0, 0));

        Assert.Equal(6, state.Players[0].Mana);
        Assert.Equal(Zone.Graveyard, warrior.Zone);
        Assert.Single(state.Players[0].Hand);
    }

    [Fact]
    public void ClockworkMaintenance_CannotBeUsedWithoutEnoughMana()
    {
        var (engine, state) = Match();
        state.Players[0].Mana = state.Players[0].MaxMana = 3;

        Assert.NotNull(engine.Validate(state, new HeroPowerCmd(0, 0)));
    }
}
