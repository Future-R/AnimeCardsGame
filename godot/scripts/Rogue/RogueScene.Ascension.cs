using AnimeCardsGame.App;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using CardGame.Core.Rogue;
using Godot;

namespace AnimeCardsGame.Rogue;

public partial class RogueScene
{
    private bool _choosingAscension;

    private void RenderAscensionSelection(AdventureHeroConfig heroConfig, HeroDef hero, Color accent)
    {
        ClearContent();
        _choosingAscension = true;
        RefreshTopBar(forceHeroSelect: true);
        _topHeroLbl.Text = hero.Name;
        int unlocked = GameApp.RogueMeta.GetUnlockedAscension(hero.Id);
        int selected = 0;

        var root = new VBoxContainer { AnchorRight = 1f, AnchorBottom = 1f, OffsetBottom = -12f };
        root.AddThemeConstantOverride("separation", 14);
        _contentHost.AddChild(root);
        root.AddChild(MakeHeavyLabel("选择进阶", 38, Colors.White, HorizontalAlignment.Center));

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 18);
        root.AddChild(columns);

        var difficulty = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        difficulty.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("111827"), accent, 18, 22, 18));
        columns.AddChild(difficulty);
        var difficultyColumn = new VBoxContainer();
        difficultyColumn.AddThemeConstantOverride("separation", 10);
        difficulty.AddChild(difficultyColumn);
        difficultyColumn.AddChild(MakeBodyLabel("进阶效果逐级累加", 21, new Color("B7C5D9")));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        difficultyColumn.AddChild(scroll);
        var levels = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        levels.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(levels);
        var group = new ButtonGroup();

        var skillsPanel = new PanelContainer { CustomMinimumSize = new Vector2(560f, 0f) };
        skillsPanel.AddThemeStyleboxOverride("panel", MakeDarkPanelStyle(new Color("111827"), accent, 18, 24, 22));
        columns.AddChild(skillsPanel);
        var skills = new VBoxContainer();
        skills.AddThemeConstantOverride("separation", 16);
        skillsPanel.AddChild(skills);
        var identity = new HBoxContainer();
        identity.AddThemeConstantOverride("separation", 18);
        skills.AddChild(identity);
        identity.AddChild(new TextureRect
        {
            Texture = LoadHeroPortrait(hero),
            CustomMinimumSize = new Vector2(112f, 112f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        identity.AddChild(MakeHeavyLabel(hero.Name, 32, accent));
        skills.AddChild(new HSeparator());
        AddSkillChoice(skills, "冒险技能", heroConfig.AdventureSkillName, heroConfig.AdventureSkillDesc);
        string duelCost = hero.HeroPower.Passive ? "被动" : $"{hero.HeroPower.Cost} 费";
        AddSkillChoice(skills, "决斗技能", $"{hero.HeroPower.Name} · {duelCost}", hero.HeroPower.Text);
        skills.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var begin = MainMenu.MakePopActionBtn("开始进阶 0", accent, StudioMaterials.InkBlack,
            StudioMaterials.InkBlack, height: 58f, fontSize: 24);
        begin.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            ulong seed = (ulong)Time.GetTicksUsec() ^ 0xA5A55A5AF00DBABEU;
            GameApp.ActiveRogueRun = Ctrl.StartNewRun(hero.Id, seed, selected, GameApp.RogueMeta);
            GameApp.SaveRogueRun();
            RenderCurrentPhase();
        };
        skills.AddChild(begin);

        foreach (var entry in RogueAscension.Levels)
        {
            bool locked = entry.Level > unlocked;
            var option = new Button
            {
                ButtonGroup = group,
                ToggleMode = true,
                ButtonPressed = entry.Level == selected,
                Disabled = locked,
                CustomMinimumSize = new Vector2(0f, 86f),
                FocusMode = Control.FocusModeEnum.None,
            };
            option.AddThemeStyleboxOverride("normal", MakeDarkPanelStyle(new Color("202B3D"), new Color("41506A"), 12, 0, 0));
            option.AddThemeStyleboxOverride("hover", MakeDarkPanelStyle(new Color("28364C"), accent, 12, 0, 0));
            option.AddThemeStyleboxOverride("pressed", MakeDarkPanelStyle(new Color("26354C"), accent, 12, 0, 0));
            option.AddThemeStyleboxOverride("hover_pressed", MakeDarkPanelStyle(new Color("26354C"), accent, 12, 0, 0));
            option.AddThemeStyleboxOverride("disabled", MakeDarkPanelStyle(new Color("182131"), new Color("2C384A"), 12, 0, 0));
            levels.AddChild(option);

            var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            row.OffsetLeft = 16f;
            row.OffsetRight = -16f;
            row.AddThemeConstantOverride("separation", 14);
            option.AddChild(row);

            var number = MakeHeavyLabel($"进阶 {entry.Level}", 24, locked ? new Color("A1ADC0") : accent);
            number.MouseFilter = Control.MouseFilterEnum.Ignore;
            number.CustomMinimumSize = new Vector2(100f, 0f);
            row.AddChild(number);
            var details = new VBoxContainer
            {
                Alignment = BoxContainer.AlignmentMode.Center,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            details.AddThemeConstantOverride("separation", 3);
            row.AddChild(details);
            var name = MakeHeavyLabel(locked ? $"{entry.Name} · 未解锁" : entry.Name, 22, Colors.White);
            name.MouseFilter = Control.MouseFilterEnum.Ignore;
            details.AddChild(name);
            var text = MakeBodyLabel(entry.Effect, 19, new Color("BAC9DC"), wrap: true);
            text.MouseFilter = Control.MouseFilterEnum.Ignore;
            details.AddChild(text);

            option.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                selected = entry.Level;
                begin.Text = $"开始进阶 {selected}";
            };
        }
    }

    private static void AddSkillChoice(VBoxContainer column, string label, string name, string description)
    {
        var group = new VBoxContainer();
        group.AddThemeConstantOverride("separation", 8);
        column.AddChild(group);
        group.AddChild(MakeHeavyLabel(label, 22, Colors.White));
        var choice = new OptionButton
        {
            Disabled = true,
            CustomMinimumSize = new Vector2(0f, 52f),
        };
        choice.AddItem(name);
        choice.Select(0);
        choice.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        choice.AddThemeFontSizeOverride("font_size", 23);
        choice.AddThemeColorOverride("font_disabled_color", new Color("E4EEFA"));
        choice.AddThemeStyleboxOverride("disabled", MakeDarkPanelStyle(new Color("202B3D"), new Color("41506A"), 10, 12, 7));
        group.AddChild(choice);
        group.AddChild(MakeBodyLabel(description, 20, new Color("BBC9DB"), wrap: true));
    }
}
