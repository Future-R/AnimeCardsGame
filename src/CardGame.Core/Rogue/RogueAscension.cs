namespace CardGame.Core.Rogue;

public sealed record RogueAscensionLevel(int Level, string Name, string Effect);

public static class RogueAscension
{
    public const string CurseCardId = "S3-T09";

    public static IReadOnlyList<RogueAscensionLevel> Levels { get; } = Array.AsReadOnly(new[]
    {
        new RogueAscensionLevel(0, "基础难度", "常规冒险。"),
        new RogueAscensionLevel(1, "强韧敌人", "第 1–4 关的敌人生命上限 +5，第 5–8 关 +10。"),
        new RogueAscensionLevel(2, "初级诅咒", "每场决斗的第一个回合开始时，将一张「诅咒」置入你的手牌。"),
        new RogueAscensionLevel(3, "不留喘息", "从第 3 关起，胜利后只恢复已损失生命的一半（向上取整）。"),
        new RogueAscensionLevel(4, "弹尽援绝", "获得的决斗点减少 25%。"),
    });

    public static int MaxLevel => Levels.Count - 1;

    public static int GetEnemyHealthBonus(int level, int floor) => level < 1 ? 0 : floor <= 4 ? 5 : 10;

    internal static bool AddsOpeningCurse(int level) => level >= 2;

    internal static int GetCarriedDamage(int level, int floor, int healthLost) =>
        level >= 3 && floor >= 3 ? healthLost / 2 : 0;

    internal static int AdjustDp(int level, int gained) => level >= 4 ? (int)((long)gained * 3 / 4) : gained;
}
