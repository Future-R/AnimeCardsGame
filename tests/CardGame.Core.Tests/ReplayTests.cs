using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Replay;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class ReplayTests
{
    [Fact]
    public void CompleteDuel_RoundTripsStatesAndUsesRecordedDefinitions()
    {
        var session = CreateSession();
        var state = session.State;
        var player = state.Players[0];
        var minion = session.Engine.CreateCardEntity(state, session.Engine.GetCardDef("A"), 0, Zone.Board);
        minion.SlotIndex = 0;
        minion.Damage = 2;
        minion.Enchantments.Add(new Enchantment { Id = 1, AtkDelta = 4, HpDelta = 2, GrantedKeywords = KeywordFlags.Taunt });
        player.MinionSlots[0] = minion.Id;
        var backup = session.Engine.CreateCardEntity(state, session.Engine.GetCardDef("A"), 0, Zone.Attached);
        backup.AttachmentKind = AttachmentKind.Support;
        backup.AttachedToId = minion.Id;
        minion.SupportIds.Add(backup.Id);
        var catalog = RogueCatalog.Load(
            """[{"id":"R-10","name":"旧千年眼","icon":"res://assets/relics/eye.webp","effectKind":"MillenniumEye"}]""",
            "[]", "[]", "[]");
        using var recorder = new ReplayRecorder(session, catalog);
        var hashes = new List<ulong> { StateHasher.Hash(state) };
        var oldAttack = session.Engine.GetAttack(state, minion);
        var oldHealth = session.Engine.GetHealth(state, minion);
        session.CommandApplied += (_, _) => hashes.Add(StateHasher.Hash(state));

        Assert.Null(session.Submit(new MulliganCmd(0, new[] { player.Hand[0] })));
        Assert.Null(session.Submit(new MulliganCmd(1)));
        Assert.Null(session.Submit(new EndTurnCmd(0)));
        state.WinReason = "旧结算";
        Assert.Null(session.Submit(new ConcedeCmd(1)));
        var document = recorder.Build();
        Assert.DoesNotContain(document.Cards, card => card.Id == "unused");
        Assert.Equal("旧千年眼", Assert.Single(document.Relics).Name);
        Assert.Contains("res://assets/heroes/override.webp", document.GetArtworkPaths());
        Assert.Contains("res://assets/heroes/override-power.webp", document.GetArtworkPaths());
        Assert.Contains("res://assets/heroes/base-power.webp", document.GetArtworkPaths());
        document.Artwork.Add("res://assets/cards/a.webp", new byte[] { 1, 2, 3 });
        document.Artwork.Add(ReplayDocument.HeroFallbackArtworkPath("H1"), new byte[] { 3, 2, 1 });

        using var file = new MemoryStream();
        ReplayFile.Write(file, document);
        file.Position = 0;
        var reloaded = ReplayFile.Read(file);
        Assert.Equal(hashes.Count, reloaded.Frames.Length);
        Assert.Equal(new byte[] { 1, 2, 3 }, reloaded.Artwork["res://assets/cards/a.webp"]);
        Assert.IsType<MulliganCmd>(reloaded.Frames[1].Command);

        var playback = new ReplayPlaybackSession(reloaded);
        for (int i = reloaded.Frames.Length - 1; i >= 0; i--)
        {
            playback.Seek(i);
            Assert.Equal(hashes[i], StateHasher.Hash(playback.State));
        }
        Assert.Equal("旧英雄", playback.Database.GetHero("H1").Name);
        Assert.Equal("旧随从", playback.Database.Get("A").Name);
        Assert.Equal("旧技能覆盖", playback.Engine.GetHeroPower(playback.State.Players[0]).Name);
        Assert.True(playback.Engine.CanSeeEnemyHiddenZones(playback.State, 0));
        var earlierMinion = playback.State.GetEntity(minion.Id);
        Assert.Single(earlierMinion.SupportIds);
        // 当前引擎即使收到不同的字段，也显示录像记录下来的实际数值。
        earlierMinion.BaseAtk = 200;
        earlierMinion.Damage = 100;
        earlierMinion.Enchantments.Clear();
        Assert.Equal(oldAttack, playback.Engine.GetAttack(playback.State, earlierMinion));
        Assert.Equal(oldHealth, playback.Engine.GetHealth(playback.State, earlierMinion));
        Assert.True(playback.Engine.HasKeyword(playback.State, earlierMinion, KeywordFlags.Taunt));
        Assert.NotNull(playback.Submit(new EndTurnCmd(0)));
        Assert.Empty(playback.Engine.GetLegalCommands(playback.State, 0));
        playback.Seek(reloaded.Frames.Length - 1);
        Assert.Equal("旧结算", playback.State.WinReason);
        Assert.Equal(0, playback.State.WinningTeam);
    }

    [Fact]
    public void ReaderRejectsTruncatedFilesAndWriterRejectsBrokenFrameReferences()
    {
        var session = CreateSession(withRelic: false);
        using var recorder = new ReplayRecorder(session);
        Assert.Throws<InvalidOperationException>(() => recorder.Build());
        Assert.Null(session.Submit(new ConcedeCmd(1)));
        var document = recorder.Build();

        using var file = new MemoryStream();
        ReplayFile.Write(file, document);
        var bytes = file.ToArray();
        Assert.Throws<InvalidDataException>(() => ReplayFile.Read(new MemoryStream(bytes[..^8])));
        Assert.Throws<InvalidDataException>(() => ReplayFile.Read(new MemoryStream(new byte[] { 1, 2, 3 })));
        document.Frames[0].Players[0].Hand.Add(document.Frames[0].Players[0].HeroEntityId);
        Assert.Throws<InvalidDataException>(() => ReplayFile.Write(new MemoryStream(), document));
    }

    private static LocalBattleSession CreateSession(bool withRelic = true)
    {
        var db = CardDatabase.Load(new[]
        {
            """
            [{"id":"A","name":"旧随从","type":"Minion","cost":1,"attack":2,"health":3,"art":"res://assets/cards/a.webp"},
             {"id":"unused","name":"未使用","type":"Minion","cost":4,"attack":3,"health":4}]
            """,
        }, """[{"id":"H1","name":"旧英雄","heroPower":{"name":"旧技能","icon":"res://assets/heroes/base-power.webp"}}]""");
        var cards = Enumerable.Repeat("A", 10).ToArray();
        var setup = new[]
        {
            new SeatSetup(0, 0, "H1", cards, RelicIds: withRelic ? new[] { "R-10" } : null,
                HeroPowerOverride: new HeroPowerDef { Name = "旧技能覆盖", Icon = "res://assets/heroes/override-power.webp" },
                HeroArtOverride: "res://assets/heroes/override.webp"),
            new SeatSetup(1, 1, "H1", cards),
        };
        var engine = new GameEngine(db);
        var state = GameEngine.CreateGame(db, 103UL, setup, firstTeam: 0);
        return new LocalBattleSession(engine, state);
    }
}
