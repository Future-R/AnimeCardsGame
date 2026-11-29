using CardGame.Core.Commands;
using CardGame.Core.Model;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using CardGame.Core.Util;

namespace CardGame.Core.AI;

/// <summary>
/// 肉鸽模式可调性格与难度的确定性战术 AI（复用 <see cref="TacticalAi"/>，支持艾克佐迪亚/融合/多步前瞻、性格权重与低层失误率）。
/// </summary>
public sealed class RogueAiAgent : IAgent
{
    private readonly AiProfile _profile;
    private readonly DeterministicRng _aiRng;

    public RogueAiAgent(AiProfile? profile, ulong seed = 0x517CC1B727220A95UL)
    {
        _profile = profile?.Clone() ?? new AiProfile();
        _aiRng = new DeterministicRng(seed == 0 ? 1UL : seed);
    }

    public GameCommand Decide(GameEngine engine, GameState state, int seat) =>
        TacticalAi.Decide(engine, state, seat, _profile, _aiRng, beamWidth: _profile.MistakePercent > 10 ? 2 : 4);
}
