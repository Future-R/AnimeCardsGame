using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Rules;

namespace CardGame.Core.Tests;

public class NewCardsAndFusionTests
{
    private static CardDatabase LoadRealDb()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln")))
            {
                string dataDir = Path.Combine(dir.FullName, "godot", "data");
                var files = Directory.GetFiles(Path.Combine(dataDir, "cards"), "*.json")
                    .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f, StringComparer.Ordinal);
                return CardDatabase.Load(files.Select(File.ReadAllText), File.ReadAllText(Path.Combine(dataDir, "heroes.json")));
            }
        }
        throw new InvalidOperationException("找不到仓库根目录");
    }

    private static (GameEngine Engine, GameState State) NewReadyBattle(CardDatabase db, IReadOnlyList<string>? extra0 = null)
    {
        var deck = Enumerable.Repeat(db.FindByName("宝贝龙")!.Id, 30).ToList();
        var eng = new GameEngine(db);
        var state = GameEngine.Create1v1(db, 12345UL, "H-KAIBA", deck, "H-YUGI", deck, extraDeck0: extra0);
        eng.Apply(state, new MulliganCmd(0));
        eng.Apply(state, new MulliganCmd(1));
        state.Players[0].Mana = 10;
        state.Players[0].MaxMana = 10;
        state.Players[0].Hand.Clear();
        return (eng, state);
    }

    [Fact]
    public void CannonSoldier_DestroysFriendlyMinion_AndDeals4ToEnemyHero()
    {
        var db = LoadRealDb();
        var (eng, state) = NewReadyBattle(db);

        var sacrifice = eng.CreateCardEntity(state, db.FindByName("白骨")!, 0, Zone.Board);
        sacrifice.SlotIndex = 0;
        state.Players[0].MinionSlots[0] = sacrifice.Id;

        var cannon = eng.CreateCardEntity(state, db.FindByName("加农炮兵")!, 0, Zone.Hand);
        state.Players[0].Hand.Add(cannon.Id);

        int hpBefore = eng.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId));
        eng.Apply(state, new PlayCardCmd(0, cannon.Id, SlotIndex: 1, TargetId: sacrifice.Id));

        Assert.Equal(Zone.Graveyard, sacrifice.Zone);
        Assert.Equal(0, state.Players[0].MinionSlots[0]);
        Assert.Equal(cannon.Id, state.Players[0].MinionSlots[1]);
        Assert.Equal(hpBefore - 4, eng.GetHealth(state, state.GetEntity(state.Players[1].HeroEntityId)));
    }

    [Fact]
    public void BlueEyesUltimateDragon_ConditionalFusion_Requires3BlueEyesCost7Plus_AndHas3MultiStrike()
    {
        var db = LoadRealDb();
        var ultimateDef = db.FindByName("青眼究极龙")!;
        var (eng, state) = NewReadyBattle(db, extra0: new[] { ultimateDef.Id });

        var bewd1 = eng.CreateCardEntity(state, db.FindByName("青眼白龙")!, 0, Zone.Board);
        bewd1.SlotIndex = 0;
        state.Players[0].MinionSlots[0] = bewd1.Id;

        var bewd2 = eng.CreateCardEntity(state, db.FindByName("青眼亚白龙")!, 0, Zone.Board);
        bewd2.SlotIndex = 1;
        state.Players[0].MinionSlots[1] = bewd2.Id;

        // 青眼的贤士费用为2（不满足>=7），不能作为第3个融合素材
        var sage = eng.CreateCardEntity(state, db.FindByName("青眼的贤士")!, 0, Zone.Board);
        sage.SlotIndex = 2;
        state.Players[0].MinionSlots[2] = sage.Id;

        int fusionEntityId = state.Players[0].ExtraDeck[0];
        Assert.NotNull(eng.Validate(state, new FusionSummonCmd(0, fusionEntityId, new[] { bewd1.Id, bewd2.Id, sage.Id }, SlotIndex: 0)));

        // 再放第3只法力>=7的「青眼」随从（青眼亚白龙 7费），融合成功！
        var bewd3 = eng.CreateCardEntity(state, db.FindByName("青眼亚白龙")!, 0, Zone.Board);
        bewd3.SlotIndex = 3;
        state.Players[0].MinionSlots[3] = bewd3.Id;

        var legalFusions = eng.GetLegalCommands(state, 0).OfType<FusionSummonCmd>().ToList();
        Assert.NotEmpty(legalFusions);

        eng.Apply(state, new FusionSummonCmd(0, fusionEntityId, new[] { bewd1.Id, bewd2.Id, bewd3.Id }, SlotIndex: 0));
        var fused = state.GetEntity(fusionEntityId);
        Assert.Equal(Zone.Board, fused.Zone);
        Assert.Equal(9 + 7 + 7, eng.GetAttack(state, fused));
        Assert.Equal(9 + 7 + 7, eng.GetHealth(state, fused));
        Assert.Equal(3, eng.GetMaxAttacks(state, fused));

        // 消除召唤失调后验证3连击可以攻击3次
        fused.SummonedThisTurn = false;
        var enemyHero = state.GetEntity(state.Players[1].HeroEntityId);
        enemyHero.Damage = -100; // 确保足够血量承受3次攻击
        for (int i = 0; i < 3; i++)
        {
            Assert.Null(eng.Validate(state, new AttackCmd(0, fused.Id, enemyHero.Id)));
            eng.Apply(state, new AttackCmd(0, fused.Id, enemyHero.Id));
        }
        Assert.NotNull(eng.Validate(state, new AttackCmd(0, fused.Id, enemyHero.Id)));
    }

    [Fact]
    public void Create1v1_WithSecondTeamGoingFirst_GivesPlayer0CoinAndStartsTurn1OnTeam1()
    {
        var db = LoadRealDb();
        var deck = Enumerable.Repeat(db.FindByName("宝贝龙")!.Id, 30).ToList();
        var eng = new GameEngine(db);
        var state = GameEngine.Create1v1(db, 999UL, "H-KAIBA", deck, "H-YUGI", deck, firstTeam: 1);

        Assert.Equal(1, state.FirstTeam);
        Assert.Equal(4, state.Players[0].Hand.Count); // 玩家 0 后手抽 4 张
        Assert.Equal(3, state.Players[1].Hand.Count); // 敌方 1 先手抽 3 张

        eng.Apply(state, new MulliganCmd(0));
        eng.Apply(state, new MulliganCmd(1));

        Assert.Equal(GamePhase.Main, state.Phase);
        Assert.Equal(1, state.CurrentTeam);
        Assert.Equal(1, state.TurnNumber);
        Assert.Contains(state.Players[0].Hand, id => state.GetEntity(id).CardId == RulesConfig.CoinCardId);
        Assert.DoesNotContain(state.Players[1].Hand, id => state.GetEntity(id).CardId == RulesConfig.CoinCardId);
        Assert.Equal(1, state.Players[1].Mana);
        Assert.Equal(0, state.Players[0].Mana);
    }
}
