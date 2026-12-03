using AnimeCardsGame.App;
using AnimeCardsGame.Battle;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using CardGame.Core.Rogue;
using Godot;

namespace AnimeCardsGame.Rogue;

public partial class RogueScene
{
    private bool _choosingAscension;

    /// <summary>
    /// 英雄选择后的二级确认与进阶难度页：
    /// 左栏为暖米白盲盒底衬进阶词条磁贴列表；右栏为潮玩斜纹机能出战档案舱（收纳冒险技能、决斗技能、初始角色包卡池预览与开局按钮）。
    /// </summary>
    private void RenderAscensionSelection(AdventureHeroConfig heroConfig, HeroDef hero, Color accent)
    {
        ClearContent();
        _choosingAscension = true;
        RefreshTopBar(forceHeroSelect: true);
        _topHeroLbl.Text = $"出战确认 · {hero.Name}";

        int unlocked = GameApp.RogueMeta.GetUnlockedAscension(hero.Id);
        int selected = unlocked;
        var starterPack = Cat.GetPack(heroConfig.StarterPackId);

        var columns = new HBoxContainer
        {
            AnchorRight = 1f,
            AnchorBottom = 1f,
        };
        columns.AddThemeConstantOverride("separation", 18);
        _contentHost.AddChild(columns);

        // ================= 左栏：暖米白进阶难度磁贴舞台 =================
        var (stagePanel, stageBody) = ToyUiKit.CreateCreamStagePanel("选择进阶难度", padX: 18, padY: 14, showHalftone: true);
        stagePanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        stagePanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        stagePanel.SizeFlagsStretchRatio = 1.38f;
        columns.AddChild(stagePanel);

        var subRow = new HBoxContainer();
        subRow.AddThemeConstantOverride("separation", 10);
        subRow.AddChild(ToyUiKit.MakeBodyLabel("进阶词条逐级累加 · 通关当前最高等级可解锁下一阶", 16, ToyUiKit.TextMutedOnCream));
        subRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        subRow.AddChild(ToyUiKit.MakePillBadge($"已解锁至 进阶 {unlocked}", ToyUiKit.PopYellow, ToyUiKit.ComicInk, fontSize: 15));
        stageBody.AddChild(subRow);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
        };
        stageBody.AddChild(scroll);

        var levels = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        levels.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(levels);

        // ================= 右栏：潮玩斜纹机能出战确认舱 =================
        var (dockOuter, dockBody) = ToyUiKit.CreateHazardDockPanel(accent, "决斗者出战档案", innerPadX: 16, innerPadY: 14);
        dockOuter.CustomMinimumSize = new Vector2(560f, 0f);
        dockOuter.SizeFlagsVertical = SizeFlags.ExpandFill;
        columns.AddChild(dockOuter);

        var identity = new HBoxContainer();
        identity.AddThemeConstantOverride("separation", 16);
        dockBody.AddChild(identity);

        var portraitBox = new PanelContainer { CustomMinimumSize = new Vector2(104f, 104f) };
        portraitBox.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.ComicInk, accent, radius: 14, padX: 4, padY: 4, borderW: 3));
        portraitBox.AddChild(new TextureRect
        {
            Texture = LoadHeroPortrait(hero),
            CustomMinimumSize = new Vector2(96f, 96f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore,
        });
        identity.AddChild(portraitBox);

        var idCol = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        idCol.AddThemeConstantOverride("separation", 6);
        idCol.AddChild(ToyUiKit.MakeTitleLabel(hero.Name, 30, Colors.White));
        var roleBadges = new HBoxContainer();
        roleBadges.AddThemeConstantOverride("separation", 8);
        roleBadges.AddChild(ToyUiKit.MakePillBadge($"最高进阶 {unlocked}", new Color("252D42"), ToyUiKit.PopYellow, accent, fontSize: 15));
        idCol.AddChild(roleBadges);
        identity.AddChild(idCol);

        // 冒险技能铭牌卡（去除突兀的禁用 OptionButton 假下拉框）
        dockBody.AddChild(MakeSkillPlaqueCard(
            "★ 冒险被动技能",
            heroConfig.AdventureSkillName,
            heroConfig.AdventureSkillDesc,
            ToyUiKit.PopYellow,
            new Color("231F36")));

        // 决斗英雄技能铭牌卡
        string duelCost = hero.HeroPower.Passive ? "被动" : $"{hero.HeroPower.Cost} 费";
        dockBody.AddChild(MakeSkillPlaqueCard(
            $"⚡ 决斗英雄技能（{duelCost}）",
            hero.HeroPower.Name,
            hero.HeroPower.Text,
            ToyUiKit.ElectricCyan,
            new Color("152438")));

        // 初始角色补充包与卡池预览槽
        var capturedPack = starterPack;
        var packSlot = ToyUiKit.CreateBoosterPackSlot(
            starterPack.Name,
            $"开局赠送初始角色补充包 · {starterPack.CardsPerPack} 张 / 包",
            BoosterPack3D.LoadCoverTexture(starterPack.CoverArt),
            accent,
            discountStickerText: null,
            actionText: "",
            canAfford: true,
            isSold: false,
            onInspectPool: () => ShowPackPoolOverlay(capturedPack),
            onBuy: null,
            minWidth: 0f,
            minHeight: 146f);
        dockBody.AddChild(packSlot);

        dockBody.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var beginBtn = ToyUiKit.MakeKeycapButton(
            $"⚡ 开始冒险 · 进阶 {selected}",
            ToyBtnVariant.HazardLime,
            height: 56f,
            fontSize: 23);
        beginBtn.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            ulong seed = (ulong)Time.GetTicksUsec() ^ 0xA5A55A5AF00DBABEU;
            GameApp.ActiveRogueRun = Ctrl.StartNewRun(hero.Id, seed, selected, GameApp.RogueMeta);
            GameApp.SaveRogueRun();
            RenderCurrentPhase();
        };
        dockBody.AddChild(beginBtn);

        // 构建左侧进阶等级磁贴并支持选中高亮刷新
        var tileRefs = new System.Collections.Generic.List<(int Level, bool Locked, PanelContainer Card, Label Badge)>();
        void RefreshAscensionVisuals()
        {
            foreach (var (lvl, isLocked, card, badge) in tileRefs)
            {
                bool isSel = lvl == selected;
                Color bg = isLocked ? new Color("DCDAE0") : (isSel ? new Color("181F30") : Colors.White);
                Color bd = isLocked ? new Color("94A3B8") : (isSel ? accent : ToyUiKit.ComicInk);
                var st = new StyleBoxFlat
                {
                    BgColor = bg,
                    BorderColor = bd,
                    BorderWidthLeft = isSel ? 6 : 3,
                    BorderWidthRight = 3,
                    BorderWidthTop = 3,
                    BorderWidthBottom = isSel ? 5 : 4,
                    CornerRadiusTopLeft = 12,
                    CornerRadiusTopRight = 12,
                    CornerRadiusBottomLeft = 12,
                    CornerRadiusBottomRight = 12,
                    ContentMarginLeft = 14,
                    ContentMarginRight = 14,
                    ContentMarginTop = 10,
                    ContentMarginBottom = 10,
                };
                card.AddThemeStyleboxOverride("panel", st);
                foreach (var child in card.FindChildren("*", "Label", true, false))
                {
                    if (child is Label lb && lb != badge)
                    {
                        bool isHeader = lb.Name == "AscHeader";
                        lb.AddThemeColorOverride("font_color", isLocked
                            ? new Color("64748B")
                            : (isSel ? (isHeader ? ToyUiKit.PopYellow : new Color("E2E8F0"))
                                     : (isHeader ? ToyUiKit.ComicInk : ToyUiKit.TextMutedOnCream)));
                    }
                }
            }
            beginBtn.Text = $"⚡ 开始冒险 · 进阶 {selected}";
        }

        foreach (var entry in RogueAscension.Levels)
        {
            int lvl = entry.Level;
            bool locked = lvl > unlocked;

            var tilePanel = new PanelContainer
            {
                CustomMinimumSize = new Vector2(0f, 76f),
                MouseFilter = MouseFilterEnum.Stop,
            };

            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            row.AddThemeConstantOverride("separation", 14);
            tilePanel.AddChild(row);

            string pillTxt = locked ? $"🔒 进阶 {lvl}" : $"进阶 {lvl}";
            var badge = ToyUiKit.MakePillBadge(
                pillTxt,
                locked ? new Color("CBD5E1") : ToyUiKit.PopYellow,
                locked ? new Color("475569") : ToyUiKit.ComicInk,
                fontSize: 16);
            badge.CustomMinimumSize = new Vector2(108f, 36f);
            badge.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(badge);

            var details = new VBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                MouseFilter = MouseFilterEnum.Ignore,
            };
            details.AddThemeConstantOverride("separation", 2);
            row.AddChild(details);

            var nameLbl = ToyUiKit.MakeTitleLabel(
                locked ? $"{entry.Name}（未解锁）" : entry.Name,
                19,
                ToyUiKit.ComicInk);
            nameLbl.Name = "AscHeader";
            nameLbl.MouseFilter = MouseFilterEnum.Ignore;
            details.AddChild(nameLbl);

            var effLbl = ToyUiKit.MakeBodyLabel(entry.Effect, 15, ToyUiKit.TextMutedOnCream, wrap: true);
            effLbl.MouseFilter = MouseFilterEnum.Ignore;
            details.AddChild(effLbl);

            if (!locked)
            {
                tilePanel.GuiInput += ev =>
                {
                    if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                    {
                        SoundManager.Play(this, SfxId.UiClick);
                        selected = lvl;
                        RefreshAscensionVisuals();
                    }
                };
            }

            tileRefs.Add((lvl, locked, tilePanel, badge));
            levels.AddChild(tilePanel);
        }

        RefreshAscensionVisuals();
    }

    private static PanelContainer MakeSkillPlaqueCard(string category, string skillName, string desc, Color accent, Color bg)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(bg, accent, radius: 12, padX: 14, padY: 10, borderW: 2));

        var col = new VBoxContainer();
        col.AddThemeConstantOverride("separation", 4);
        panel.AddChild(col);

        var head = new HBoxContainer();
        head.AddThemeConstantOverride("separation", 8);
        head.AddChild(ToyUiKit.MakeBodyLabel(category, 14, accent));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        head.AddChild(ToyUiKit.MakePillBadge(skillName, ToyUiKit.ComicInk, accent, accent, fontSize: 15));
        col.AddChild(head);

        col.AddChild(ToyUiKit.MakeBodyLabel(desc, 15, new Color("E2E8F0"), wrap: true));
        return panel;
    }
}
