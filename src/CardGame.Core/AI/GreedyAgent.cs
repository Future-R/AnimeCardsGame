using CardGame.Core.Commands;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.AI;

public interface IAgent
{
    GameCommand Decide(GameEngine engine, GameState state, int seat);
}

/// <summary>
/// 确定性战术前瞻 AI（委托 <see cref="TacticalAi"/>，具备艾克佐迪亚/融合流派意识、2-ply 回合内多步前瞻与斩杀检测）。
/// </summary>
public sealed class GreedyAgent : IAgent
{
    public GameCommand Decide(GameEngine engine, GameState state, int seat) =>
        TacticalAi.Decide(engine, state, seat, profile: null, mistakeRng: null, beamWidth: 4);

    public static long Evaluate(GameEngine engine, GameState state, int myTeam, int mySeat) =>
        TacticalAi.Evaluate(engine, state, myTeam, mySeat, profile: null);
}
