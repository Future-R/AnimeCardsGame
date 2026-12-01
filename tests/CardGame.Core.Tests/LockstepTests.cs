using System.Text.Json.Nodes;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Net;

namespace CardGame.Core.Tests;

public class LockstepTests
{
    private static readonly Lazy<CardDatabase> Db = new(LoadDatabase);

    [Fact]
    public void HundredCompleteGames_KeepEveryOrderedStateIdentical()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            using var pair = Match.Start(seed);
            var host = pair.Host;
            var guest = pair.Guest;
            Assert.Equal((int)(seed & 1), host.State.FirstTeam);
            Assert.NotEmpty(host.State.Players[0].ExtraDeck);
            Assert.NotEmpty(host.State.Players[1].ExtraDeck);
            Assert.Equal(StateHasher.Hash(host.State), StateHasher.Hash(guest.State));

            Assert.Null(guest.Submit(new MulliganCmd(1, new[] { guest.State.Players[1].Hand[0] })));
            Assert.Null(host.Submit(new MulliganCmd(0, new[] { host.State.Players[0].Hand[0] })));
            pair.Flush();
            Assert.Equal(GamePhase.Main, host.State.Phase);
            Assert.Equal(2, host.Sequence);

            int actions = 0;
            while (host.State.Phase != GamePhase.GameOver)
            {
                Assert.True(++actions < 500, "未在合理的动作数内分出胜负");
                int seat = host.State.PendingChoice?.Seat ?? host.State.CurrentTeam;
                var session = seat == 0 ? host : guest;
                var legal = session.Engine.GetLegalCommands(session.State, seat);
                // 优先攻击和打牌，双方都能无行动时切换回合。
                var move = legal.FirstOrDefault(c => c is ChooseCmd or AttackCmd or FusionSummonCmd or PlayCardCmd)
                    ?? new EndTurnCmd(seat);
                Assert.Null(session.Submit(move));
                pair.Flush();
                Assert.False(host.IsClosed, host.CloseReason);
                Assert.False(guest.IsClosed, guest.CloseReason);
                Assert.Equal(host.Sequence, guest.Sequence);
                Assert.Equal(StateHasher.Hash(host.State), StateHasher.Hash(guest.State));
            }

            Assert.Equal(host.State.WinningTeam, guest.State.WinningTeam);
            Assert.Equal(0, host.RemainingMilliseconds);
            Assert.Equal(0, guest.RemainingMilliseconds);
        }
    }

    [Fact]
    public void GuestWaitsForAuthorityAndHostResolvesTimeouts()
    {
        using var pair = Match.Start(seed: 1);
        var host = pair.Host;
        var guest = pair.Guest;

        guest.Tick(guest.ClockDurationMilliseconds);
        Assert.Equal(0, guest.RemainingMilliseconds);
        Assert.Equal(0, guest.Sequence);
        Assert.Equal(GamePhase.Mulligan, guest.State.Phase);

        host.Tick(host.ClockDurationMilliseconds);
        pair.Flush();
        Assert.Equal(GamePhase.Main, guest.State.Phase);
        Assert.Equal(2, guest.Sequence);
        Assert.Equal(guest.ClockDurationMilliseconds, guest.RemainingMilliseconds);
        Assert.Equal(host.RemainingMilliseconds, guest.RemainingMilliseconds);

        host.Tick(1002);
        pair.Flush();
        Assert.Equal(host.RemainingMilliseconds, guest.RemainingMilliseconds);
        Assert.Null(guest.Submit(new EndTurnCmd(1)));
        Assert.True(guest.IsAwaitingCommand);
        Assert.Equal(1, guest.State.CurrentTeam);
        Assert.NotNull(guest.Submit(new EndTurnCmd(1)));
        pair.Flush();
        Assert.False(guest.IsAwaitingCommand);
        Assert.Equal(0, guest.State.CurrentTeam);

        host.Tick(host.ClockDurationMilliseconds);
        pair.Flush();
        Assert.Equal(1, guest.State.CurrentTeam);
        Assert.Equal(StateHasher.Hash(host.State), StateHasher.Hash(guest.State));
    }

    [Fact]
    public void AnotherSeatsCommand_IsRejectedWithoutChangingEitherGame()
    {
        using var pair = Match.Start();
        var host = pair.Host;
        var guest = pair.Guest;
        var initialHash = StateHasher.Hash(host.State);
        Assert.NotNull(guest.Submit(new ConcedeCmd(0)));

        pair.GuestWire.Filter = packet => Rewrite(packet, message =>
        {
            message["command"]!["seat"] = 0;
        });
        string? rejection = null;
        guest.Rejected += reason => rejection = reason;
        Assert.Null(guest.Submit(new ConcedeCmd(1)));
        pair.Flush();
        Assert.NotNull(rejection);
        Assert.False(guest.IsAwaitingCommand);
        Assert.Equal(0, host.Sequence);
        Assert.Equal(initialHash, StateHasher.Hash(host.State));
        Assert.Equal(initialHash, StateHasher.Hash(guest.State));
    }

    [Fact]
    public void UnexpectedStateHash_TerminatesBothSessions()
    {
        using var pair = Match.Start();
        pair.HostWire.Filter = packet => Rewrite(packet, message => message["hash"] = 1UL);
        string? guestClosed = null;
        pair.Guest.Closed += reason => guestClosed = reason;
        Assert.Null(pair.Host.Submit(new ConcedeCmd(0)));
        pair.Flush();
        Assert.True(pair.Guest.IsClosed);
        Assert.True(pair.Host.IsClosed);
        Assert.NotNull(guestClosed);
        Assert.Equal(GamePhase.GameOver, pair.Guest.State.Phase);
        Assert.Contains("同步校验失败", pair.Guest.CloseReason);
    }

    [Fact]
    public void GuestCommandRacingWithTimeout_IsRejectedAtTheOldSequence()
    {
        using var pair = Match.Start(seed: 1);
        var host = pair.Host;
        var guest = pair.Guest;
        host.Tick(host.ClockDurationMilliseconds);
        pair.Flush();
        Assert.Null(guest.Submit(new EndTurnCmd(1)));
        Assert.True(guest.IsAwaitingCommand);

        string? rejection = null;
        guest.Rejected += reason => rejection = reason;
        host.Tick(host.RemainingMilliseconds);
        pair.Flush();

        Assert.NotNull(rejection);
        Assert.False(guest.IsAwaitingCommand);
        Assert.Equal(3, host.Sequence);
        Assert.Equal(3, guest.Sequence);
        Assert.Equal(0, guest.State.CurrentTeam);
    }

    [Fact]
    public void MatchingTerminalState_IsNotReplacedByAnOldRejection()
    {
        using var pair = Match.Start();
        var host = pair.Host;
        var guest = pair.Guest;
        Assert.Null(guest.Submit(new ConcedeCmd(1)));
        Assert.Null(host.Submit(new ConcedeCmd(0)));
        pair.Flush();

        Assert.False(host.IsClosed);
        Assert.False(guest.IsClosed);
        Assert.False(guest.IsAwaitingCommand);
        Assert.Equal(1, host.State.WinningTeam);
        Assert.Equal(1, guest.State.WinningTeam);
    }

    [Fact]
    public void PendingChoiceHasSeparateClockAndTimeoutResumesTheTurn()
    {
        using var pair = Match.Start();
        var host = pair.Host;
        var guest = pair.Guest;
        host.Tick(host.ClockDurationMilliseconds);
        pair.Flush();
        int diceId = Prepare(host);
        Assert.Equal(diceId, Prepare(guest));
        host.Tick(4000);
        pair.Flush();
        int turnRemaining = host.RemainingMilliseconds;

        Assert.Null(host.Submit(new PlayCardCmd(0, diceId, TargetId: host.State.Players[0].MinionSlots[0])));
        pair.Flush();
        Assert.Equal(ChoiceKind.EvolveWheel, guest.State.PendingChoice?.Kind);
        Assert.Equal(30_000, guest.ClockDurationMilliseconds);
        Assert.Equal(30_000, guest.RemainingMilliseconds);

        host.Tick(host.RemainingMilliseconds);
        pair.Flush();
        Assert.Null(host.State.PendingChoice);
        Assert.Null(guest.State.PendingChoice);
        Assert.Equal(turnRemaining, host.RemainingMilliseconds);
        Assert.Equal(turnRemaining, guest.RemainingMilliseconds);
        Assert.Equal(StateHasher.Hash(host.State), StateHasher.Hash(guest.State));

        static int Prepare(LockstepSession session)
        {
            var db = session.Engine.Db;
            var player = session.State.Players[0];
            player.Mana = 10;
            var target = session.Engine.CreateCardEntity(session.State, db.FindByName("独眼巨人")!, 0, Zone.Board);
            target.SlotIndex = 0;
            player.MinionSlots[0] = target.Id;
            var dice = session.Engine.CreateCardEntity(session.State, db.FindByName("天使的骰子")!, 0, Zone.Hand);
            player.Hand.Add(dice.Id);
            return dice.Id;
        }
    }

    [Fact]
    public void DifferentRulesData_PreventsStartingTheRoom()
    {
        var (hostWire, guestWire) = LoopbackTransport.CreatePair();
        var hostDb = Db.Value;
        var guestDb = LoadDatabase(alterHero: true);
        using var hostRoom = new LockstepRoom(hostDb, hostWire, DeckCodec.CreateStarterDecks(hostDb).First());
        using var guestRoom = new LockstepRoom(guestDb, guestWire, DeckCodec.CreateStarterDecks(guestDb).First());
        string? reason = null;
        guestRoom.Failed += error => reason = error;
        hostRoom.Connect();
        guestRoom.Connect();
        guestWire.Poll();
        hostWire.Poll();
        Assert.Contains("版本或卡牌数据", reason);
        Assert.False(hostRoom.CanStart);
        Assert.False(guestRoom.IsReady);
        Assert.True(hostRoom.IsClosed);
    }

    [Fact]
    public void Disconnect_LeavesNoActiveTimerOrPendingRequest()
    {
        using var pair = Match.Start();
        string? reason = null;
        pair.Guest.Closed += message => reason = message;
        pair.Host.Dispose();
        pair.Flush();

        Assert.True(pair.Guest.IsClosed);
        Assert.NotNull(reason);
        Assert.False(pair.Guest.IsAwaitingCommand);
        Assert.Equal(0, pair.Guest.ClockDurationMilliseconds);
        Assert.NotNull(pair.Guest.Submit(new ConcedeCmd(1)));
    }

    private static byte[] Rewrite(byte[] packet, Action<JsonObject> change)
    {
        var message = JsonNode.Parse(packet)!.AsObject();
        change(message);
        return System.Text.Encoding.UTF8.GetBytes(message.ToJsonString());
    }

    private static CardDatabase LoadDatabase() => LoadDatabase(alterHero: false);

    private static CardDatabase LoadDatabase(bool alterHero)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "AnimeCardsGame.sln"))) root = root.Parent;
        var data = Path.Combine(root!.FullName, "godot", "data");
        string heroes = File.ReadAllText(Path.Combine(data, "heroes.json"));
        if (alterHero) heroes = heroes.Replace("\"health\": 30", "\"health\": 31", StringComparison.Ordinal);
        return CardDatabase.Load(Directory.GetFiles(Path.Combine(data, "cards"), "*.json")
            .Where(f => !f.EndsWith(".effects.json", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
            .Select(File.ReadAllText), heroes);
    }

    private sealed class TestTransport(LoopbackTransport inner) : ITransport
    {
        public Func<byte[], byte[]>? Filter { get; set; }
        public bool IsHost => inner.IsHost;
        public event Action<byte[]>? Received { add => inner.Received += value; remove => inner.Received -= value; }
        public event Action<string>? Disconnected { add => inner.Disconnected += value; remove => inner.Disconnected -= value; }
        public void Send(byte[] packet) => inner.Send(Filter?.Invoke(packet) ?? packet);
        public void Poll() => inner.Poll();
        public void Dispose() => inner.Dispose();
    }

    private sealed class Match(TestTransport hostWire, TestTransport guestWire) : IDisposable
    {
        public TestTransport HostWire { get; } = hostWire;
        public TestTransport GuestWire { get; } = guestWire;
        public LockstepSession Host { get; private set; } = null!;
        public LockstepSession Guest { get; private set; } = null!;

        public static Match Start(ulong seed = 0)
        {
            var db = Db.Value;
            var decks = DeckCodec.CreateStarterDecks(db);
            var wires = LoopbackTransport.CreatePair();
            var match = new Match(new TestTransport(wires.Host), new TestTransport(wires.Guest));
            using var hostRoom = new LockstepRoom(db, match.HostWire, decks[0]);
            using var guestRoom = new LockstepRoom(db, match.GuestWire, decks[2]);
            hostRoom.Started += session => match.Host = session;
            guestRoom.Started += session => match.Guest = session;
            guestRoom.Connect();
            match.HostWire.Poll(); // 房主较晚发出 Hello，仍须能够握手。
            hostRoom.Connect();
            match.Flush();
            Assert.True(hostRoom.CanStart);
            Assert.True(guestRoom.IsReady);
            Assert.Null(hostRoom.Start(seed));
            match.Flush();
            Assert.NotNull(match.Host);
            Assert.NotNull(match.Guest);
            return match;
        }

        public void Flush()
        {
            for (int i = 0; i < 4; i++)
            {
                HostWire.Poll();
                GuestWire.Poll();
            }
        }

        public void Dispose()
        {
            Host?.Dispose();
            Guest?.Dispose();
            HostWire.Dispose();
            GuestWire.Dispose();
        }
    }
}
