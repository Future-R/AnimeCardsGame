using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// M0.5 LookDev 样张场景：验证 3D 模玩亚克力材质、摄影棚柔光反射、画质分级与极简浮层交互。
/// 规范见 docs/08_美术与UI规范.md。
/// </summary>
public partial class LookDevScene : Node3D
{
    private static readonly Dictionary<Keyword, string> KeywordGlossary = new()
    {
        [Keyword.Taunt] = "嘲讽：敌人必须先攻击具有嘲讽的随从",
        [Keyword.DivineShield] = "圣盾：抵消下一次受到的伤害",
        [Keyword.Rush] = "突袭：召唤当回合可攻击随从",
        [Keyword.Charge] = "冲锋：召唤当回合可攻击任意目标",
        [Keyword.Windfury] = "风怒：每回合可攻击两次",
        [Keyword.Tradeable] = "可交易：花 1 费洗回牌库并抽一张牌",
        [Keyword.Echo] = "回响：本回合可重复打出临时复制",
        [Keyword.Immune] = "免疫：不会受到伤害",
    };

    private CardDatabase _db = null!;
    private WorldEnvironment _worldEnv = null!;
    private DirectionalLight3D _keyLight = null!;
    private ReflectionProbe _probe = null!;
    private Camera3D _camera = null!;
    private Node3D _cameraRig = null!;
    private Node3D _actorsRoot = null!;
    private PanelContainer _tooltipPanel = null!;
    private Label _tooltipTitle = null!;
    private Label _tooltipBody = null!;
    private Label _tooltipKeywords = null!;

    private QualityTier _quality = OS.HasFeature("mobile") ? QualityTier.Medium : QualityTier.High;
    private Vector3 _baseRigRotationDeg = new(-50f, 0f, 0f);
    private readonly List<Button> _qualityButtons = new();

    public override void _Ready()
    {
        _db = MainMenu.LoadDatabase();
        BuildStudioStage();
        BuildMinimalHud();
        ApplyQuality(_quality);
    }

    public override void _Process(double delta)
    {
        // 轻微呼吸视差（±1°），营造微缩模型摄影感
        var vp = GetViewport();
        var size = vp.GetVisibleRect().Size;
        if (size.X > 1f && size.Y > 1f)
        {
            var mp = vp.GetMousePosition();
            float nx = Mathf.Clamp((mp.X / size.X - 0.5f) * 2f, -1f, 1f);
            float ny = Mathf.Clamp((mp.Y / size.Y - 0.5f) * 2f, -1f, 1f);
            var targetRot = _baseRigRotationDeg + new Vector3(-ny * 0.9f, -nx * 1.1f, 0f);
            _cameraRig.RotationDegrees = _cameraRig.RotationDegrees.Lerp(targetRot, (float)Math.Min(1.0, delta * 6.0));
        }

        UpdateHoverTooltip();
    }

    private void BuildStudioStage()
    {
        _worldEnv = new WorldEnvironment();
        AddChild(_worldEnv);

        // 三点布光：主柔光 + 冷补光 + 轮廓高光（让亚克力倒角边缘出亮线）
        _keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-56f, -28f, 0f),
            LightColor = new Color(1.0f, 0.98f, 0.94f),
            LightEnergy = 1.15f,
            ShadowEnabled = true,
            ShadowBlur = 1.8f,
            DirectionalShadowMaxDistance = 28f,
        };
        AddChild(_keyLight);

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-38f, 52f, 0f),
            LightColor = new Color(0.88f, 0.94f, 1.0f),
            LightEnergy = 0.42f,
            ShadowEnabled = false,
        });

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-32f, 162f, 0f),
            LightColor = new Color(1.0f, 0.92f, 0.80f),
            LightEnergy = 0.65f,
            ShadowEnabled = false,
        });

        // 固定俯角 50° + 长焦 FOV 32°（模玩摄影感）
        _cameraRig = new Node3D { RotationDegrees = _baseRigRotationDeg };
        AddChild(_cameraRig);
        _camera = new Camera3D
        {
            Position = new Vector3(0f, 0f, 13.4f),
            Fov = 32f,
            Near = 0.2f,
            Far = 50f,
            Current = true,
        };
        _cameraRig.AddChild(_camera);

        // 桌面：哑光暖灰外台面 + 中央薄亚克力反射面板
        var outerTable = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(16.0f, 10.2f, 0.28f, cornerRadius: 0.35f, bevel: 0.04f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, -0.15f, 0f),
        };
        var matteTableMat = StudioMaterials.CreateMatteResin(new Color("DCD8D0"), roughness: 0.64f);
        outerTable.SetSurfaceOverrideMaterial(0, matteTableMat);
        outerTable.SetSurfaceOverrideMaterial(1, matteTableMat);
        AddChild(outerTable);

        var centerBoard = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(10.8f, 6.2f, 0.036f, cornerRadius: 0.22f, bevel: 0.010f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.008f, -0.35f),
        };
        var boardPanelMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("E5E2DC"),
            Roughness = 0.11f,
            Metallic = 0.02f,
            ClearcoatEnabled = true,
            Clearcoat = 0.85f,
            ClearcoatRoughness = 0.06f,
        };
        centerBoard.SetSurfaceOverrideMaterial(0, boardPanelMat);
        centerBoard.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(Rarity.Common));
        AddChild(centerBoard);

        // 5 个随从槽定位垫 + 5 个法术凹槽
        var slotPadMesh = AcrylicSlabMesh.Create(1.48f, 0.86f, 0.016f, cornerRadius: 0.16f, bevel: 0.005f);
        var slotPadMat = StudioMaterials.CreateMatteResin(new Color("D2CEC6"), 0.52f);
        var spellTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.16f, 0.84f);
        var spellTrayMat = StudioMaterials.CreateFrostedAcrylic(new Color("CFD5DF"), alpha: 0.45f);

        for (int i = 0; i < 5; i++)
        {
            float x = (i - 2) * 1.72f;
            var pad = new MeshInstance3D
            {
                Mesh = slotPadMesh,
                RotationDegrees = new Vector3(-90f, 0f, 0f),
                Position = new Vector3(x, 0.028f, -0.15f),
            };
            pad.SetSurfaceOverrideMaterial(0, slotPadMat);
            pad.SetSurfaceOverrideMaterial(1, slotPadMat);
            AddChild(pad);

            var tray = new MeshInstance3D
            {
                Mesh = spellTrayMesh,
                Position = new Vector3(x, 0.026f, 1.32f),
                MaterialOverride = spellTrayMat,
            };
            AddChild(tray);
        }

        // ReflectionProbe 覆盖整个桌面
        _probe = new ReflectionProbe
        {
            Position = new Vector3(0f, 2.2f, 0f),
            Size = new Vector3(16f, 8f, 12f),
            UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            Intensity = 0.85f,
            BoxProjection = true,
        };
        AddChild(_probe);

        _actorsRoot = new Node3D { Name = "Actors" };
        AddChild(_actorsRoot);
    }

    private void RebuildActors(bool enableRefraction)
    {
        foreach (var child in _actorsRoot.GetChildren()) child.QueueFree();

        var blueEyes = _db.FindByName("青眼白龙") ?? _db.All[0];
        var darkMagician = _db.FindByName("黑魔术师") ?? _db.All[0];
        var kuriboh = _db.FindByName("栗子球") ?? _db.All[0];
        var swordsman = _db.FindByName("精灵剑士") ?? _db.All[0];
        var mirrorForce = _db.FindByName("神圣防护罩-反射镜力-") ?? _db.All[0];
        var swordsOfLight = _db.FindByName("光之护封剑") ?? _db.All[0];
        var potOfGreed = _db.FindByName("强欲之壶") ?? _db.All[0];
        var kaiba = _db.Heroes.First();

        // 1. 远侧英雄立牌（圆形底座 + 30 血 + 3 护甲灰色亚克力片）
        var heroActor = AcrylicActors.CreateHeroStandee(kaiba, StudioMaterials.TeamBCoral, enableRefraction, armor: 3, fallbackArtPath: blueEyes.Art);
        heroActor.Position = new Vector3(0f, 0.026f, -2.35f);
        _actorsRoot.AddChild(heroActor);

        // 2. 三个随从立牌（传说金边/爆裂圣盾、嘲讽加厚底座、普通圣盾薄壳）
        var m0 = AcrylicActors.CreateMinionStandee(kuriboh, StudioMaterials.TeamABlue, enableRefraction);
        m0.Position = new Vector3(-1.72f, 0.026f, -0.15f);
        _actorsRoot.AddChild(m0);

        var m1 = AcrylicActors.CreateMinionStandee(blueEyes, StudioMaterials.TeamABlue, enableRefraction, overrideAtk: 12, overrideHp: 12, forceDivineShield: true);
        m1.Position = new Vector3(0f, 0.026f, -0.15f);
        _actorsRoot.AddChild(m1);

        var m2 = AcrylicActors.CreateMinionStandee(darkMagician, StudioMaterials.TeamABlue, enableRefraction);
        m2.Position = new Vector3(+1.72f, 0.026f, -0.15f);
        _actorsRoot.AddChild(m2);

        // 3. 法术凹槽：1 张背面朝上的磨砂陷阱 + 1 个带 3 点耐久的护符立牌
        var trap = AcrylicActors.CreateTrapTile(mirrorForce, StudioMaterials.TeamABlue);
        trap.Position = new Vector3(-1.72f, 0.028f, 1.32f);
        _actorsRoot.AddChild(trap);

        var amulet = AcrylicActors.CreateAmuletStandee(swordsOfLight, StudioMaterials.TeamABlue, enableRefraction, currentDurability: 3);
        amulet.Position = new Vector3(0f, 0.028f, 1.32f);
        _actorsRoot.AddChild(amulet);

        // 4. 右侧牌库亚克力卡砖摞（纯高度表达剩余张数，无文字数字）
        var deck = AcrylicActors.CreateCardStack(24, new Color(0.86f, 0.90f, 0.96f));
        deck.Position = new Vector3(4.55f, 0.026f, 0.85f);
        _actorsRoot.AddChild(deck);

        // 5. 前景手牌亚克力卡砖（迎向镜头微倾）
        var handCard1 = AcrylicActors.CreateHandSlab(potOfGreed, enableRefraction);
        handCard1.Position = new Vector3(-0.78f, 1.15f, 3.35f);
        handCard1.RotationDegrees = new Vector3(-42f, 6f, 4f);
        _actorsRoot.AddChild(handCard1);

        var handCard2 = AcrylicActors.CreateHandSlab(swordsman, enableRefraction);
        handCard2.Position = new Vector3(+0.78f, 1.15f, 3.35f);
        handCard2.RotationDegrees = new Vector3(-42f, -6f, -4f);
        _actorsRoot.AddChild(handCard2);
    }

    private void ApplyQuality(QualityTier tier)
    {
        _quality = tier;
        _worldEnv.Environment = StudioMaterials.CreateStudioEnvironment(tier);

        // 景深：仅高画质开启远端微虚化，增强微缩摄影质感
        if (tier == QualityTier.High)
        {
            _camera.Attributes = new CameraAttributesPractical
            {
                DofBlurFarEnabled = true,
                DofBlurFarDistance = 16.5f,
                DofBlurFarTransition = 6.0f,
                DofBlurAmount = 0.04f,
            };
        }
        else
        {
            _camera.Attributes = null;
        }

        _keyLight.ShadowEnabled = tier != QualityTier.Low;
        GetViewport().Msaa3D = tier switch
        {
            QualityTier.High => Viewport.Msaa.Msaa4X,
            QualityTier.Medium => Viewport.Msaa.Msaa2X,
            _ => Viewport.Msaa.Disabled,
        };

        RebuildActors(enableRefraction: tier == QualityTier.High);
        _probe.UpdateMode = ReflectionProbe.UpdateModeEnum.Once;

        for (int i = 0; i < _qualityButtons.Count; i++)
            _qualityButtons[i].Modulate = (QualityTier)i == tier ? new Color(1f, 1f, 1f, 1f) : new Color(1f, 1f, 1f, 0.55f);
    }

    private void BuildMinimalHud()
    {
        var hud = new CanvasLayer { Layer = 5 };
        AddChild(hud);

        // 右上角极简画质切换与返回条（无引导废话，字号 ≥ 24px，16px 圆角半透明磨砂底）
        var bar = new PanelContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f,
            OffsetLeft = -460f, OffsetTop = 24f, OffsetRight = -24f, OffsetBottom = 84f,
        };
        bar.AddThemeStyleboxOverride("panel", MakeGlassStyle(new Color(0.14f, 0.15f, 0.17f, 0.76f)));
        hud.AddChild(bar);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 12);
        bar.AddChild(row);

        string[] names = { "高", "中", "低" };
        for (int i = 0; i < 3; i++)
        {
            var tier = (QualityTier)i;
            var btn = MakeFlatButton(names[i]);
            btn.Pressed += () => ApplyQuality(tier);
            _qualityButtons.Add(btn);
            row.AddChild(btn);
        }

        var backBtn = MakeFlatButton("返回");
        backBtn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        row.AddChild(backBtn);

        // 悬停/长按详情浮层（仅指向实体时显示）
        _tooltipPanel = new PanelContainer
        {
            Visible = false,
            CustomMinimumSize = new Vector2(360f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipPanel.AddThemeStyleboxOverride("panel", MakeGlassStyle(new Color(0.12f, 0.13f, 0.15f, 0.86f)));
        hud.AddChild(_tooltipPanel);

        var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 8);
        _tooltipPanel.AddChild(vbox);

        _tooltipTitle = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _tooltipTitle.AddThemeFontSizeOverride("font_size", 28);
        _tooltipTitle.AddThemeColorOverride("font_color", new Color("F2F0EC"));
        vbox.AddChild(_tooltipTitle);

        _tooltipBody = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(340f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipBody.AddThemeFontSizeOverride("font_size", 24);
        _tooltipBody.AddThemeColorOverride("font_color", new Color("DFDDD8"));
        vbox.AddChild(_tooltipBody);

        _tooltipKeywords = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(340f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipKeywords.AddThemeFontSizeOverride("font_size", 22);
        _tooltipKeywords.AddThemeColorOverride("font_color", new Color("9CC4FF"));
        vbox.AddChild(_tooltipKeywords);
    }

    private void UpdateHoverTooltip()
    {
        var vp = GetViewport();
        var mousePos = vp.GetMousePosition();
        var from = _camera.ProjectRayOrigin(mousePos);
        var to = from + _camera.ProjectRayNormal(mousePos) * 35f;

        var query = PhysicsRayQueryParameters3D.Create(from, to);
        query.CollideWithAreas = true;
        query.CollideWithBodies = false;

        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count > 0 && hit["collider"].AsGodotObject() is CardPickArea3D { Card: { } card })
        {
            _tooltipTitle.Text = card.Name;
            _tooltipBody.Text = string.IsNullOrEmpty(card.Text) ? "—" : card.Text;
            _tooltipBody.Visible = !string.IsNullOrEmpty(card.Text);

            var kwNotes = card.Keywords
                .Where(KeywordGlossary.ContainsKey)
                .Select(k => KeywordGlossary[k])
                .ToList();
            if (card.Burst is { } b) kwNotes.Add($"爆裂{b}：剩余法力≥{b}时可改为支付{b}费触发");
            _tooltipKeywords.Text = string.Join("\n", kwNotes);
            _tooltipKeywords.Visible = kwNotes.Count > 0;

            _tooltipPanel.Visible = true;
            var screenSize = vp.GetVisibleRect().Size;
            float px = Mathf.Clamp(mousePos.X + 24f, 24f, Math.Max(24f, screenSize.X - _tooltipPanel.Size.X - 24f));
            float py = Mathf.Clamp(mousePos.Y - 20f, 24f, Math.Max(24f, screenSize.Y - _tooltipPanel.Size.Y - 24f));
            _tooltipPanel.Position = new Vector2(px, py);
        }
        else
        {
            _tooltipPanel.Visible = false;
        }
    }

    private static StyleBoxFlat MakeGlassStyle(Color bg) => new()
    {
        BgColor = bg,
        CornerRadiusTopLeft = 16,
        CornerRadiusTopRight = 16,
        CornerRadiusBottomLeft = 16,
        CornerRadiusBottomRight = 16,
        ContentMarginLeft = 20,
        ContentMarginRight = 20,
        ContentMarginTop = 12,
        ContentMarginBottom = 12,
    };

    private static Button MakeFlatButton(string text)
    {
        var btn = new Button { Text = text, Flat = true, FocusMode = Control.FocusModeEnum.None };
        btn.AddThemeFontSizeOverride("font_size", 24);
        btn.AddThemeColorOverride("font_color", new Color("F2F0EC"));
        return btn;
    }
}
