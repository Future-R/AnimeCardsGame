using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rules;

namespace CardGame.Core.Replay;

public sealed class ReplayPlaybackSession : IBattleSession
{
    public ReplayDocument Document { get; }
    public CardDatabase Database { get; }
    public GameEngine Engine { get; }
    public GameState State { get; private set; }
    public int FrameIndex { get; private set; }
    public int LocalSeat => Document.LocalSeat;
    public bool EnableTurnTimer => false;

    public event Action<GameCommand, IReadOnlyList<GameEvent>>? CommandApplied
    {
        add { }
        remove { }
    }

    public ReplayPlaybackSession(ReplayDocument document)
    {
        ReplayFile.Validate(document);
        Document = document;
        Database = CardDatabase.FromDefinitions(document.Cards, document.Heroes);
        Engine = new GameEngine(Database);
        State = GameState.FromReplay(document.Rules, document.Frames[0]);
    }

    public void Seek(int index)
    {
        if (index < 0 || index >= Document.Frames.Length) throw new ArgumentOutOfRangeException(nameof(index));
        State = GameState.FromReplay(Document.Rules, Document.Frames[index]);
        FrameIndex = index;
    }

    public string? Submit(GameCommand cmd) => "录像回放中";
}
