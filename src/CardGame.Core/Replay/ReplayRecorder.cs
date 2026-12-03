using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Events;
using CardGame.Core.Model;
using CardGame.Core.Net;
using CardGame.Core.Rogue;

namespace CardGame.Core.Replay;

public sealed class ReplayRecorder : IDisposable
{
    private static readonly KeywordFlags[] RecordedKeywords =
        Enum.GetValues<KeywordFlags>().Where(flag => flag != KeywordFlags.None).ToArray();

    private readonly IBattleSession _session;
    private readonly RogueCatalog? _catalog;
    private readonly Dictionary<string, CardDef> _cards = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HeroDef> _heroes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RelicDef> _relics = new(StringComparer.Ordinal);
    private readonly List<ReplayFrame> _frames = new();
    private int _recordedEntities;
    private bool _stopped;

    public ReplayRecorder(IBattleSession session, RogueCatalog? catalog = null)
    {
        _session = session;
        _catalog = catalog;
        TryCapture(null, Array.Empty<GameEvent>());
        if (!_stopped) _session.CommandApplied += OnCommandApplied;
    }

    public bool IsComplete => _frames.Count >= 2 && _frames[^1].Phase == GamePhase.GameOver;

    public ReplayDocument Build()
    {
        if (!IsComplete) throw new InvalidOperationException("录像尚未录完");
        return new ReplayDocument
        {
            Version = ReplayDocument.CurrentVersion,
            LocalSeat = _session.LocalSeat,
            Rules = _session.State.Config.Clone(),
            Cards = _cards.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value).ToArray(),
            Heroes = _heroes.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value).ToArray(),
            Relics = _relics.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => entry.Value).ToArray(),
            Frames = _frames.ToArray(),
        };
    }

    private void OnCommandApplied(GameCommand command, IReadOnlyList<GameEvent> events) => TryCapture(command, events);

    private void TryCapture(GameCommand? command, IReadOnlyList<GameEvent> events)
    {
        int entityCount = _session.State.Entities.Count;
        if (_frames.Count >= ReplayFile.MaxFrames || entityCount > ReplayFile.MaxFrameEntities
            || entityCount > ReplayFile.MaxTotalEntities - _recordedEntities)
        {
            StopIncompleteRecording();
            return;
        }

        try
        {
            Capture(command, events);
            _recordedEntities += entityCount;
        }
        catch (Exception)
        {
            StopIncompleteRecording();
        }
    }

    private void StopIncompleteRecording()
    {
        Dispose();
        _frames.Clear();
        _cards.Clear();
        _heroes.Clear();
        _relics.Clear();
    }

    private void Capture(GameCommand? command, IReadOnlyList<GameEvent> events)
    {
        var state = _session.State;
        var engine = _session.Engine;
        foreach (var player in state.Players)
        {
            CaptureHero(player.HeroId);
            foreach (string id in player.RelicIds) CaptureRelic(id);
        }

        foreach (var evt in events)
        {
            switch (evt)
            {
                case HeroSwappedEvt hero: CaptureHero(hero.NewHeroId); break;
                case RelicTriggeredEvt relic: CaptureRelic(relic.RelicId); break;
                case JoustRevealedEvt joust:
                    CaptureCard(joust.FriendlyCardId);
                    CaptureCard(joust.EnemyCardId);
                    break;
                case ChoiceRequestedEvt choice:
                    foreach (string id in choice.OptionCardIds) CaptureCard(id);
                    break;
            }
        }
        if (state.PendingChoice is { } pending)
            foreach (string id in pending.OptionCardIds) CaptureCard(id);

        var entities = new Entity[state.Entities.Count];
        var stats = new ReplayEntityStats[entities.Length];
        for (int i = 0; i < entities.Length; i++)
        {
            var entity = state.Entities[i];
            bool hero = entity.Zone == Zone.HeroZone;
            if (hero) CaptureHero(entity.CardId);
            else CaptureCard(entity.CardId);
            foreach (string id in entity.InheritedCardIds) CaptureCard(id);

            KeywordFlags keywords = KeywordFlags.None;
            foreach (var flag in RecordedKeywords)
                if (engine.HasKeyword(state, entity, flag)) keywords |= flag;
            int maxHealth = engine.GetMaxHealth(state, entity);
            stats[i] = new ReplayEntityStats(hero ? entity.BaseCost : engine.GetCost(state, entity),
                engine.GetAttack(state, entity), maxHealth - entity.Damage, maxHealth, keywords,
                engine.GetMaxAttacks(state, entity));
            entities[i] = entity.Clone();
        }

        _frames.Add(new ReplayFrame
        {
            Command = command switch
            {
                MulliganCmd mulligan => mulligan with { ReplaceEntityIds = (int[])mulligan.ReplaceEntityIds.Clone() },
                FusionSummonCmd fusion => fusion with { MaterialIds = (int[])fusion.MaterialIds.Clone() },
                _ => command,
            },
            Phase = state.Phase,
            FirstTeam = state.FirstTeam,
            CurrentTeam = state.CurrentTeam,
            TurnNumber = state.TurnNumber,
            WinningTeam = state.WinningTeam,
            WinReason = state.WinReason,
            RngState = new[] { state.Rng.S0, state.Rng.S1, state.Rng.S2, state.Rng.S3 },
            NextPlayOrder = state.NextPlayOrder,
            NextEnchantmentId = state.NextEnchantmentId,
            Players = state.Players.Select(player => player.Clone()).ToArray(),
            Entities = entities,
            Stats = stats,
            RevealEnemyHiddenZones = state.Players.Select(player => engine.CanSeeEnemyHiddenZones(state, player.Seat)).ToArray(),
            PendingChoice = state.PendingChoice?.Clone(),
            ActionQueue = state.ActionQueue.Select(action => action.Clone()).ToList(),
            DeadMinionCardIds = new List<string>(state.DeadMinionCardIds),
        });
        if (state.Phase == GamePhase.GameOver) Dispose();
    }

    private void CaptureCard(string? id)
    {
        if (string.IsNullOrEmpty(id) || _cards.ContainsKey(id)) return;
        var engine = _session.Engine;
        if (id == RulesConfig.CoinCardId || engine.Db.TryGet(id, out _))
            _cards.Add(id, ReplayFile.CloneDefinition(engine.GetCardDef(id)));
    }

    private void CaptureHero(string id)
    {
        if (!_heroes.ContainsKey(id))
            _heroes.Add(id, ReplayFile.CloneDefinition(_session.Engine.Db.GetHero(id)));
    }

    private void CaptureRelic(string id)
    {
        if (!_relics.ContainsKey(id))
            _relics.Add(id, _catalog?.TryGetRelic(id) is { } relic
                ? ReplayFile.CloneDefinition(relic)
                : new RelicDef { Id = id, Name = id });
    }

    public void Dispose()
    {
        if (_stopped) return;
        _stopped = true;
        _session.CommandApplied -= OnCommandApplied;
    }
}
