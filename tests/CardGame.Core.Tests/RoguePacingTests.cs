using System;
using System.IO;
using System.Linq;
using CardGame.Core.Data;
using CardGame.Core.Rogue;

namespace CardGame.Core.Tests;

/// <summary>肉鸽节奏：开局不自动填卡组 + 英雄生命 15 起步、每关 +5。</summary>
public class RoguePacingTests
{
    private static readonly Lazy<CardDatabase> Db = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string data = Path.Combine(root!.FullName, "godot", "data");
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal)
            .Select(File.ReadAllText), File.ReadAllText(Path.Combine(data, "heroes.json")));
    });

    private static readonly Lazy<RogueCatalog> Catalog = new(() =>
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        string rDir = Path.Combine(root!.FullName, "godot", "data", "rogue");
        return RogueCatalog.Load(
            File.ReadAllText(Path.Combine(rDir, "relics.json")),
            File.ReadAllText(Path.Combine(rDir, "packs.json")),
            File.ReadAllText(Path.Combine(rDir, "enemies.json")),
            File.ReadAllText(Path.Combine(rDir, "heroes.json")),
            File.ReadAllText(Path.Combine(rDir, "economy.json")));
    });

    [Fact]
    public void HeroBaseHealth_StartsAt15_AndGrowsFivePerFloor()
    {
        int[] expected = { 15, 20, 25, 30, 35, 40, 45, 50 };
        for (int floor = 1; floor <= RunState.TotalFloors; floor++)
            Assert.Equal(expected[floor - 1], RunState.GetHeroBaseHealth(floor));

        // 牌组张数仍保持 10 / 20 / 30 三档
        Assert.Equal(10, RunState.GetRequiredDeckSize(1));
        Assert.Equal(20, RunState.GetRequiredDeckSize(4));
        Assert.Equal(30, RunState.GetRequiredDeckSize(7));
    }

    [Fact]
    public void InitialPacks_DoNotAutoFillPlayerDeck()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-KAIBA", 555UL);
        while (run.PendingPackIds.Count > 0)
        {
            ctrl.OpenNextPendingPack(run);
            ctrl.FinishCurrentPackReveal(run);
        }

        Assert.Equal(RunPhase.ChooseEnemy, run.Phase);
        Assert.All(run.Decks, d => Assert.Empty(d.CardIds));
        Assert.True(ctrl.CountUsableMainCards(run) >= RunState.GetRequiredDeckSize(1),
            "收藏里必须有足够可编入的牌，玩家的「一键补齐」才用得上");
        Assert.NotEmpty(ctrl.ValidateRogueDeck(run, run.Decks[0]));
    }

    [Fact]
    public void FirstBattle_HeroHealthMatchesFloorFormula()
    {
        var ctrl = new RogueRunController(Db.Value, Catalog.Value);
        var run = ctrl.StartNewRun("H-KAIBA", 556UL);
        while (run.PendingPackIds.Count > 0)
        {
            ctrl.OpenNextPendingPack(run);
            ctrl.FinishCurrentPackReveal(run);
        }
        ctrl.AutoCompleteDeck(run, 0, floorOverride: 1);

        var (state, _) = ctrl.CreateBattleForEnemy(run, run.Floors[0].CandidateEnemyIds[0]);
        var hero = state.GetEntity(state.Players[0].HeroEntityId);
        Assert.Equal(15, hero.BaseHp);
    }
}
