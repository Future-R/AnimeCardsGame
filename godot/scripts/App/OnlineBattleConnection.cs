using System;
using AnimeCardsGame.Net;
using CardGame.Core.Net;

namespace AnimeCardsGame.App;

public sealed record OnlineBattleConnection(LockstepSession Session, EnetLanConnection Connection) : IDisposable
{
    public void Dispose() => Session.Dispose();
}
