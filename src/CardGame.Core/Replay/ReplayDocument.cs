using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rogue;

namespace CardGame.Core.Replay;

/// <summary>录像记录的是原局结算后的画面数据，回放时无需重新执行规则。</summary>
public sealed class ReplayDocument
{
    public const int CurrentVersion = 1;

    public required int Version { get; init; }
    public required int LocalSeat { get; init; }
    public required RulesConfig Rules { get; init; }
    public required CardDef[] Cards { get; init; }
    public required HeroDef[] Heroes { get; init; }
    public required RelicDef[] Relics { get; init; }
    public required ReplayFrame[] Frames { get; init; }
    public Dictionary<string, byte[]> Artwork { get; init; } = new(StringComparer.Ordinal);

    public static string HeroFallbackArtworkPath(string heroId) => $"res://replay/hero/{heroId}.webp";

    public IReadOnlyList<string> GetArtworkPaths()
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
        }

        foreach (var card in Cards) Add(card.Art);
        foreach (var hero in Heroes)
        {
            Add(hero.Art);
            Add(hero.HeroPower.Icon);
        }
        foreach (var relic in Relics) Add(relic.Icon);
        foreach (var frame in Frames)
            foreach (var player in frame.Players)
            {
                Add(player.HeroArtOverride);
                Add(player.CustomHeroPower?.Icon);
            }
        return paths.ToArray();
    }
}

public sealed class ReplayFrame
{
    public GameCommand? Command { get; init; }
    public required GamePhase Phase { get; init; }
    public required int FirstTeam { get; init; }
    public required int CurrentTeam { get; init; }
    public required int TurnNumber { get; init; }
    public int? WinningTeam { get; init; }
    public string WinReason { get; init; } = "";
    public required uint[] RngState { get; init; }
    public int NextPlayOrder { get; init; } = 1;
    public int NextEnchantmentId { get; init; } = 1;
    public required PlayerState[] Players { get; init; }
    public required Entity[] Entities { get; init; }
    public required ReplayEntityStats[] Stats { get; init; }
    public required bool[] RevealEnemyHiddenZones { get; init; }
    public PendingChoice? PendingChoice { get; init; }
    public List<QueuedAction> ActionQueue { get; init; } = new();
    public List<string> DeadMinionCardIds { get; init; } = new();
}

public readonly record struct ReplayEntityStats(
    int Cost, int Attack, int Health, int MaxHealth, KeywordFlags Keywords, int MaxAttacks);
