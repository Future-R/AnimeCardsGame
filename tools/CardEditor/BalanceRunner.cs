using System.Collections.Concurrent;
using System.Diagnostics;
using CardGame.Core.AI;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardEditor;

public sealed record StressTestRequest(
    string Mode = "round_robin",
    List<int>? DeckIndices = null,
    int DeckAIndex = 0,
    int DeckBIndex = 1,
    int GamesPerPair = 40,
    ulong Seed = 20261128UL);

public sealed record DeckBalanceStats(
    int DeckIndex,
    string Name,
    string HeroId,
    string HeroName,
    int Games,
    int Wins,
    int Losses,
    int Draws,
    double WinRate,
    int FirstGames,
    int FirstWins,
    double FirstWinRate,
    int SecondGames,
    int SecondWins,
    double SecondWinRate,
    double AvgTurns,
    double AvgHeroPowersPerGame,
    double AvgFusionsPerGame);

public sealed record MatchupStats(
    int DeckAIndex,
    string DeckAName,
    int DeckBIndex,
    string DeckBName,
    int Games,
    int DeckAWins,
    int DeckBWins,
    int Draws,
    double DeckAWinRate,
    double AvgTurns);

public sealed record CardTelemetryRow(
    string CardId,
    string Name,
    int Cost,
    string Type,
    string Rarity,
    string Tribes,
    bool IsFusion,
    int DeckAppearances,
    int DrawnGames,
    int PlayedGames,
    int TotalPlays,
    double PlayRateWhenDrawn,
    double DrawnWinRate,
    double PlayedWinRate,
    double AvgTurnPlayed);

public sealed record StressTestReport(
    int TotalGames,
    int CompletedGames,
    int DrawsOrTimeouts,
    int Errors,
    bool DeterminismPassed,
    double FirstPlayerWinRate,
    double SecondPlayerWinRate,
    double AvgTurns,
    long ElapsedMs,
    List<DeckBalanceStats> Decks,
    List<MatchupStats> Matchups,
    List<CardTelemetryRow> Cards,
    List<string> ErrorSamples);

/// <summary>
/// 高速多线程 AI 对弈压测与卡牌平衡遥测引擎：基于 Core 真实规则与 GreedyAgent 跑批量对局，
/// 统计先后手胜率、套牌对阵矩阵、单卡抽到胜率/打出胜率/打出率/平均打出回合，以及确定性哈希校验。
/// </summary>
public static class BalanceRunner
{
    public static StressTestReport Run(CardDatabase db, IReadOnlyList<DeckDefinition> allDecks, StressTestRequest req)
    {
        var sw = Stopwatch.StartNew();
        int gamesPerPair = Math.Clamp(req.GamesPerPair, 2, 3000);
        if (gamesPerPair % 2 != 0) gamesPerPair++; // 保证每对卡组先后手局数完全均衡

        var pairs = new List<(int A, int B)>();
        if (string.Equals(req.Mode, "matchup", StringComparison.OrdinalIgnoreCase))
        {
            int a = Math.Clamp(req.DeckAIndex, 0, Math.Max(0, allDecks.Count - 1));
            int b = Math.Clamp(req.DeckBIndex, 0, Math.Max(0, allDecks.Count - 1));
            pairs.Add((a, b));
        }
        else
        {
            var indices = (req.DeckIndices is { Count: >= 2 }
                ? req.DeckIndices.Where(i => i >= 0 && i < allDecks.Count).Distinct().ToList()
                : Enumerable.Range(0, allDecks.Count).ToList());
            if (indices.Count < 2 && allDecks.Count >= 1)
                pairs.Add((0, 0));
            else
            {
                for (int i = 0; i < indices.Count; i++)
                    for (int j = i + 1; j < indices.Count; j++)
                        pairs.Add((indices[i], indices[j]));
            }
        }

        // 构造全部对局任务（每对一半 A 先手，一半 B 先手）
        var jobs = new List<(int PairIdx, int Seat0Deck, int Seat1Deck, ulong Seed)>();
        ulong baseSeed = req.Seed == 0 ? 20261128UL : req.Seed;
        int seq = 0;
        for (int pIdx = 0; pIdx < pairs.Count; pIdx++)
        {
            var (a, b) = pairs[pIdx];
            int half = gamesPerPair / 2;
            for (int k = 0; k < half; k++)
                jobs.Add((pIdx, a, b, baseSeed + (ulong)(++seq) * 7919UL));
            for (int k = 0; k < half; k++)
                jobs.Add((pIdx, b, a, baseSeed + (ulong)(++seq) * 7919UL));
        }

        var results = new SingleGameResult[jobs.Count];
        var errorSamples = new ConcurrentBag<string>();

        Parallel.For(0, jobs.Count, i =>
        {
            var job = jobs[i];
            try
            {
                results[i] = RunSingleGame(db, allDecks[job.Seat0Deck], allDecks[job.Seat1Deck], job.Seat0Deck, job.Seat1Deck, job.PairIdx, job.Seed);
            }
            catch (Exception ex)
            {
                results[i] = SingleGameResult.Failed(job.PairIdx, job.Seat0Deck, job.Seat1Deck);
                if (errorSamples.Count < 10)
                    errorSamples.Add($"Seed={job.Seed} ({allDecks[job.Seat0Deck].Name} vs {allDecks[job.Seat1Deck].Name}): {ex.Message}");
            }
        });

        // 确定性复算抽检（重跑第 0 局验证终局 StateHasher 哈希完全一致）
        bool determinismOk = true;
        if (jobs.Count > 0 && !results[0].Errored)
        {
            try
            {
                var j0 = jobs[0];
                var replay = RunSingleGame(db, allDecks[j0.Seat0Deck], allDecks[j0.Seat1Deck], j0.Seat0Deck, j0.Seat1Deck, j0.PairIdx, j0.Seed);
                determinismOk = replay.FinalHash == results[0].FinalHash && replay.WinnerTeam == results[0].WinnerTeam;
            }
            catch
            {
                determinismOk = false;
            }
        }

        // 汇总全局、套牌、对阵与单卡遥测
        int totalGames = results.Length;
        int errors = results.Count(r => r.Errored);
        int completed = totalGames - errors;
        int draws = results.Count(r => !r.Errored && r.WinnerTeam < 0);
        int firstWins = results.Count(r => !r.Errored && r.WinnerTeam == 0);
        int secondWins = results.Count(r => !r.Errored && r.WinnerTeam == 1);
        int decided = firstWins + secondWins;
        double avgTurns = completed > 0 ? results.Where(r => !r.Errored).Average(r => r.Turns) : 0;

        var deckAcc = new Dictionary<int, DeckAcc>();
        var cardAcc = new Dictionary<string, CardAcc>(StringComparer.Ordinal);
        var pairAcc = Enumerable.Range(0, pairs.Count).Select(_ => new PairAcc()).ToArray();

        DeckAcc GetDeckAcc(int idx)
        {
            if (!deckAcc.TryGetValue(idx, out var acc)) deckAcc[idx] = acc = new DeckAcc();
            return acc;
        }
        CardAcc GetCardAcc(string cardId)
        {
            if (!cardAcc.TryGetValue(cardId, out var acc)) cardAcc[cardId] = acc = new CardAcc();
            return acc;
        }

        foreach (var r in results)
        {
            if (r.Errored) continue;

            var pa = pairAcc[r.PairIdx];
            pa.Games++;
            pa.TotalTurns += r.Turns;
            var (pairA, pairB) = pairs[r.PairIdx];
            if (r.WinnerTeam < 0) pa.Draws++;
            else
            {
                int winnerDeck = r.WinnerTeam == 0 ? r.Seat0Deck : r.Seat1Deck;
                if (winnerDeck == pairA) pa.AWins++;
                else if (winnerDeck == pairB) pa.BWins++;
            }

            for (int seat = 0; seat < 2; seat++)
            {
                int deckIdx = seat == 0 ? r.Seat0Deck : r.Seat1Deck;
                var da = GetDeckAcc(deckIdx);
                bool won = r.WinnerTeam == seat;
                bool lost = r.WinnerTeam >= 0 && r.WinnerTeam != seat;
                da.Games++;
                if (won) da.Wins++;
                else if (lost) da.Losses++;
                else da.Draws++;

                if (seat == 0) { da.FirstGames++; if (won) da.FirstWins++; }
                else { da.SecondGames++; if (won) da.SecondWins++; }
                da.TotalTurns += r.Turns;
                da.HeroPowers += seat == 0 ? r.HeroPowers0 : r.HeroPowers1;
                da.Fusions += seat == 0 ? r.Fusions0 : r.Fusions1;

                var deckDef = allDecks[deckIdx];
                foreach (var cid in deckDef.CardIds.Concat(deckDef.ExtraCardIds).Distinct(StringComparer.Ordinal))
                    GetCardAcc(cid).DeckAppearances++;

                var drawnSet = seat == 0 ? r.Drawn0 : r.Drawn1;
                foreach (var cid in drawnSet)
                {
                    var ca = GetCardAcc(cid);
                    ca.DrawnGames++;
                    if (won) ca.DrawnWins++;
                }

                var playedMap = seat == 0 ? r.Played0 : r.Played1;
                foreach (var (cid, stat) in playedMap)
                {
                    var ca = GetCardAcc(cid);
                    ca.PlayedGames++;
                    if (won) ca.PlayedWins++;
                    ca.TotalPlays += stat.Count;
                    ca.TotalPlayTurnSum += stat.TurnSum;
                }
            }
        }

        var deckStats = deckAcc.OrderBy(kv => kv.Key).Select(kv =>
        {
            var d = allDecks[kv.Key];
            var a = kv.Value;
            string heroName = db.Heroes.FirstOrDefault(h => h.Id == d.HeroId)?.Name ?? d.HeroId;
            return new DeckBalanceStats(
                kv.Key, d.Name, d.HeroId, heroName,
                a.Games, a.Wins, a.Losses, a.Draws,
                a.Games > 0 ? Math.Round(100.0 * a.Wins / a.Games, 1) : 0,
                a.FirstGames, a.FirstWins,
                a.FirstGames > 0 ? Math.Round(100.0 * a.FirstWins / a.FirstGames, 1) : 0,
                a.SecondGames, a.SecondWins,
                a.SecondGames > 0 ? Math.Round(100.0 * a.SecondWins / a.SecondGames, 1) : 0,
                a.Games > 0 ? Math.Round((double)a.TotalTurns / a.Games, 1) : 0,
                a.Games > 0 ? Math.Round((double)a.HeroPowers / a.Games, 2) : 0,
                a.Games > 0 ? Math.Round((double)a.Fusions / a.Games, 2) : 0);
        }).ToList();

        var matchupStats = pairs.Select((pair, idx) =>
        {
            var pa = pairAcc[idx];
            return new MatchupStats(
                pair.A, allDecks[pair.A].Name,
                pair.B, allDecks[pair.B].Name,
                pa.Games, pa.AWins, pa.BWins, pa.Draws,
                pa.Games > 0 ? Math.Round(100.0 * pa.AWins / pa.Games, 1) : 0,
                pa.Games > 0 ? Math.Round((double)pa.TotalTurns / pa.Games, 1) : 0);
        }).ToList();

        var cardRows = cardAcc
            .Where(kv => db.TryGet(kv.Key, out _))
            .Select(kv =>
            {
                var def = db.Get(kv.Key);
            var ca = kv.Value;
            string tribes = def.Tribes.Count > 0
                ? string.Join("/", def.Tribes.Select(t => CardRepository.TribeToZh.GetValueOrDefault(t, t)))
                : "";
            string typeStr = def.Type == CardType.Minion
                ? (def.IsFusion ? "融合随从" : "随从")
                : def.SpellKind switch { SpellKind.Trap => "陷阱", SpellKind.Amulet => "护符", _ => "法术" };
            int baseDrawn = def.IsFusion ? ca.DeckAppearances : ca.DrawnGames;
            return new CardTelemetryRow(
                def.Id, def.Name, def.Cost, typeStr, def.Rarity.ToString(), tribes, def.IsFusion,
                ca.DeckAppearances,
                ca.DrawnGames,
                ca.PlayedGames,
                ca.TotalPlays,
                baseDrawn > 0 ? Math.Round(100.0 * ca.PlayedGames / baseDrawn, 1) : 0,
                ca.DrawnGames > 0 ? Math.Round(100.0 * ca.DrawnWins / ca.DrawnGames, 1) : 0,
                ca.PlayedGames > 0 ? Math.Round(100.0 * ca.PlayedWins / ca.PlayedGames, 1) : 0,
                ca.TotalPlays > 0 ? Math.Round((double)ca.TotalPlayTurnSum / ca.TotalPlays, 1) : 0);
        })
        .OrderByDescending(c => c.PlayedWinRate)
        .ThenByDescending(c => c.TotalPlays)
        .ToList();

        sw.Stop();
        return new StressTestReport(
            totalGames, completed, draws, errors, determinismOk,
            decided > 0 ? Math.Round(100.0 * firstWins / decided, 1) : 50.0,
            decided > 0 ? Math.Round(100.0 * secondWins / decided, 1) : 50.0,
            Math.Round(avgTurns, 1),
            sw.ElapsedMilliseconds,
            deckStats, matchupStats, cardRows,
            errorSamples.ToList());
    }

    private static SingleGameResult RunSingleGame(
        CardDatabase db,
        DeckDefinition deck0,
        DeckDefinition deck1,
        int deck0Idx,
        int deck1Idx,
        int pairIdx,
        ulong seed)
    {
        var eng = new GameEngine(db);
        var state = GameEngine.Create1v1(db, seed, deck0.HeroId, deck0.CardIds, deck1.HeroId, deck1.CardIds,
            extraDeck0: deck0.ExtraCardIds, extraDeck1: deck1.ExtraCardIds);
        var ai0 = new GreedyAgent();
        var ai1 = new GreedyAgent();

        var drawn0 = new HashSet<string>(StringComparer.Ordinal);
        var drawn1 = new HashSet<string>(StringComparer.Ordinal);
        var played0 = new Dictionary<string, (int Count, int TurnSum)>(StringComparer.Ordinal);
        var played1 = new Dictionary<string, (int Count, int TurnSum)>(StringComparer.Ordinal);
        int heroPowers0 = 0, heroPowers1 = 0, fusions0 = 0, fusions1 = 0;

        // 统计起始手牌
        void RecordHandCards()
        {
            foreach (int eid in state.Players[0].Hand) drawn0.Add(state.GetEntity(eid).CardId);
            foreach (int eid in state.Players[1].Hand) drawn1.Add(state.GetEntity(eid).CardId);
        }

        // 调度阶段
        if (state.Phase == GamePhase.Mulligan)
        {
            eng.Apply(state, ai0.Decide(eng, state, 0));
            eng.Apply(state, ai1.Decide(eng, state, 1));
            RecordHandCards();
        }

        int steps = 0;
        const int maxSteps = 450;
        while (state.Phase != GamePhase.GameOver && steps++ < maxSteps && state.TurnNumber <= 60)
        {
            int actorSeat = state.PendingChoice?.Seat ?? state.CurrentTeam;
            var cmd = (actorSeat == 0 ? ai0 : ai1).Decide(eng, state, actorSeat);

            if (cmd is HeroPowerCmd hp)
            {
                if (hp.Seat == 0) heroPowers0++; else heroPowers1++;
            }
            else if (cmd is FusionSummonCmd fs)
            {
                if (fs.Seat == 0) fusions0++; else fusions1++;
                string cid = state.GetEntity(fs.EntityId).CardId;
                var map = fs.Seat == 0 ? played0 : played1;
                map.TryGetValue(cid, out var cur);
                map[cid] = (cur.Count + 1, cur.TurnSum + state.TurnNumber);
            }

            var evts = eng.Apply(state, cmd);
            foreach (var evt in evts)
            {
                if (evt is CardDrawnEvt dr)
                {
                    var ent = state.TryGetEntity(dr.EntityId);
                    if (ent != null)
                        (dr.Seat == 0 ? drawn0 : drawn1).Add(ent.CardId);
                }
                else if (evt is CardPlayedEvt cp)
                {
                    var map = cp.Seat == 0 ? played0 : played1;
                    map.TryGetValue(cp.CardId, out var cur);
                    map[cp.CardId] = (cur.Count + 1, cur.TurnSum + state.TurnNumber);
                }
            }
        }

        return new SingleGameResult
        {
            PairIdx = pairIdx,
            Seat0Deck = deck0Idx,
            Seat1Deck = deck1Idx,
            WinnerTeam = state.Phase == GamePhase.GameOver ? (state.WinningTeam ?? -1) : -1,
            Turns = state.TurnNumber,
            FinalHash = StateHasher.Hash(state),
            Drawn0 = drawn0,
            Drawn1 = drawn1,
            Played0 = played0,
            Played1 = played1,
            HeroPowers0 = heroPowers0,
            HeroPowers1 = heroPowers1,
            Fusions0 = fusions0,
            Fusions1 = fusions1,
        };
    }

    private sealed class DeckAcc
    {
        public int Games, Wins, Losses, Draws, FirstGames, FirstWins, SecondGames, SecondWins, TotalTurns, HeroPowers, Fusions;
    }

    private sealed class PairAcc
    {
        public int Games, AWins, BWins, Draws, TotalTurns;
    }

    private sealed class CardAcc
    {
        public int DeckAppearances, DrawnGames, DrawnWins, PlayedGames, PlayedWins, TotalPlays, TotalPlayTurnSum;
    }

    private sealed class SingleGameResult
    {
        public bool Errored;
        public int PairIdx, Seat0Deck, Seat1Deck, WinnerTeam, Turns;
        public ulong FinalHash;
        public HashSet<string> Drawn0 = new(), Drawn1 = new();
        public Dictionary<string, (int Count, int TurnSum)> Played0 = new(), Played1 = new();
        public int HeroPowers0, HeroPowers1, Fusions0, Fusions1;

        public static SingleGameResult Failed(int pairIdx, int d0, int d1) => new()
        {
            Errored = true, PairIdx = pairIdx, Seat0Deck = d0, Seat1Deck = d1, WinnerTeam = -1,
        };
    }
}
