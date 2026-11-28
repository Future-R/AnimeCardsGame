using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.App;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// M0.5 LookDev 样张场景（3D 波普亚克力模玩风格 + 1:1 正方形卡图 + 高对比珐琅数值徽章）。
/// 支持环境变量 LOOKDEV_CAPTURE / LOOKDEV_QUALITY 自动导出多档画质实机截图供可读性自检。
/// </summary>
public partial class LookDevScene : Node3D
{
    private static readonly Dictionary<Keyword, string> KeywordGlossary = new()
    {
        [Keyword.Taunt] = "嘲讽：敌人必须先攻击具有嘲讽的随从",
        [Keyword.DivineShield] = "屏障：抵消下一次受到的伤害",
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
    private readonly Vector3 _baseRigRotationDeg = new(-48f, 0f, 0f);
    private readonly List<Button> _qualityButtons = new();
    private string? _capturePath;
    private int _captureFramesLeft = -1;

    public override void _Ready()
    {
        _db = MainMenu.LoadDatabase();
        BuildStudioStage();
        BuildMinimalHud();

        string? envQual = System.Environment.GetEnvironmentVariable("LOOKDEV_QUALITY");
        if (!string.IsNullOrEmpty(envQual) && Enum.TryParse<QualityTier>(envQual, true, out var eq))
            _quality = eq;

        ApplyQuality(_quality);

        string? envCap = System.Environment.GetEnvironmentVariable("LOOKDEV_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            _captureFramesLeft = 12;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
    }

    public override void _Process(double delta)
    {
        if (string.IsNullOrEmpty(_capturePath))
        {
            var vp = GetViewport();
            var size = vp.GetVisibleRect().Size;
            if (size.X > 1f && size.Y > 1f)
            {
                var mp = vp.GetMousePosition();
                float nx = Mathf.Clamp((mp.X / size.X - 0.5f) * 2f, -1f, 1f);
                float ny = Mathf.Clamp((mp.Y / size.Y - 0.5f) * 2f, -1f, 1f);
                var targetRot = _baseRigRotationDeg + new Vector3(-ny * 0.8f, -nx * 1.0f, 0f);
                _cameraRig.RotationDegrees = _cameraRig.RotationDegrees.Lerp(targetRot, (float)Math.Min(1.0, delta * 6.0));
            }
            UpdateHoverTooltip();
        }

        if (_captureFramesLeft > 0)
        {
            _captureFramesLeft--;
            if (_captureFramesLeft == 0 && !string.IsNullOrEmpty(_capturePath))
            {
                var img = GetViewport().GetTexture().GetImage();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_capturePath)!);
                img.SavePng(_capturePath);
                GetTree().Quit(0);
            }
        }
    }

    private void BuildStudioStage()
    {
        _worldEnv = new WorldEnvironment();
        AddChild(_worldEnv);

        // 三点布光：主柔光 + 电青冷补光 + 波普暖粉轮廓光
        _keyLight = new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-58f, -24f, 0f),
            LightColor = new Color(1.0f, 0.99f, 0.96f),
            LightEnergy = 1.05f,
            ShadowEnabled = true,
            ShadowBlur = 1.6f,
            DirectionalShadowMaxDistance = 34f,
        };
        AddChild(_keyLight);

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-36f, 54f, 0f),
            LightColor = new Color(0.82f, 0.95f, 1.0f),
            LightEnergy = 0.42f,
            ShadowEnabled = false,
        });

        AddChild(new DirectionalLight3D
        {
            RotationDegrees = new Vector3(-34f, 160f, 0f),
            LightColor = new Color(1.0f, 0.86f, 0.92f),
            LightEnergy = 0.55f,
            ShadowEnabled = false,
        });

        // 镜头机位：俯角 -48°、长焦 FOV 30°，对准桌面几何中心 Z=+0.55f，留出宽裕纵深间距防止行间遮挡
        _cameraRig = new Node3D
        {
            Position = new Vector3(0f, 0f, 0.55f),
            RotationDegrees = _baseRigRotationDeg,
        };
        AddChild(_cameraRig);
        _camera = new Camera3D
        {
            Position = new Vector3(0f, 0f, 16.6f),
            Fov = 30f,
            Near = 0.2f,
            Far = 60f,
            Current = true,
        };
        _cameraRig.AddChild(_camera);

        // 展台外框：深墨黑哑光树脂底座 + 亮黄波普内倒角边（四边完整收在取景框内）
        var outerTable = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(15.6f, 9.8f, 0.30f, cornerRadius: 0.36f, bevel: 0.055f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, -0.15f, -0.60f),
        };
        outerTable.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, roughness: 0.55f));
        outerTable.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow));
        AddChild(outerTable);

        // 中央清漆波普网点桌垫板（夹印半调圆点与对角撞色斜纹）
        var centerBoard = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(14.5f, 8.9f, 0.042f, cornerRadius: 0.24f, bevel: 0.012f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.010f, -0.60f),
        };
        centerBoard.SetSurfaceOverrideMaterial(0, StudioMaterials.CreatePopPlaymatMaterial());
        centerBoard.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(Rarity.Rare));
        AddChild(centerBoard);

        // 5 个随从槽定位框 (Z = -0.85f) + 5 个法术凹槽框 (Z = +1.45f)，清晰勾勒 5+5 战术格
        var minionTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.74f, 1.12f, rimWidth: 0.050f, height: 0.020f, cornerRadius: 0.16f);
        var minionTrayMat = StudioMaterials.CreateMatteResin(new Color("323A52"), 0.45f);
        var spellTrayMesh = AcrylicSlabMesh.CreateSlotTray(1.26f, 1.26f, rimWidth: 0.048f, height: 0.022f, cornerRadius: 0.14f);
        var spellTrayMat = StudioMaterials.CreateMatteResin(new Color("3E4A68"), 0.45f);

        for (int i = 0; i < 5; i++)
        {
            float x = (i - 2) * 2.05f;
            AddChild(new MeshInstance3D
            {
                Mesh = minionTrayMesh,
                Position = new Vector3(x, 0.030f, -0.85f),
                MaterialOverride = minionTrayMat,
            });

            AddChild(new MeshInstance3D
            {
                Mesh = spellTrayMesh,
                Position = new Vector3(x, 0.030f, 1.45f),
                MaterialOverride = spellTrayMat,
            });
        }

        _probe = new ReflectionProbe
        {
            Position = new Vector3(0f, 2.5f, -0.2f),
            Size = new Vector3(18f, 9f, 14f),
            UpdateMode = ReflectionProbe.UpdateModeEnum.Once,
            Intensity = 0.78f,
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

        // 1. 远侧敌方英雄立牌（Z = -3.58f，左右侧翼展示 30 血与 3 护甲，绝不被中路随从挡住）
        var heroActor = AcrylicActors.CreateHeroStandee(kaiba, StudioMaterials.TeamBMagenta, enableRefraction, armor: 3, fallbackArtPath: blueEyes.Art);
        heroActor.Position = new Vector3(0f, 0.030f, -3.58f);
        _actorsRoot.AddChild(heroActor);

        // 2. 三个随从 1:1 正方形立牌（Z = -0.85f：嘲讽黑黄护盾栗子球、爆裂 12/12 屏障青眼白龙、传说金边黑魔术师）
        var m0 = AcrylicActors.CreateMinionStandee(kuriboh, StudioMaterials.TeamACyan, enableRefraction);
        m0.Position = new Vector3(-2.05f, 0.030f, -0.85f);
        _actorsRoot.AddChild(m0);

        var m1 = AcrylicActors.CreateMinionStandee(blueEyes, StudioMaterials.TeamACyan, enableRefraction, overrideAtk: 12, overrideHp: 12, forceDivineShield: true);
        m1.Position = new Vector3(0f, 0.030f, -0.85f);
        _actorsRoot.AddChild(m1);

        var m2 = AcrylicActors.CreateMinionStandee(darkMagician, StudioMaterials.TeamACyan, enableRefraction);
        m2.Position = new Vector3(+2.05f, 0.030f, -0.85f);
        _actorsRoot.AddChild(m2);

        // 3. 法术凹槽（Z = +1.45f：左槽波普斜纹盖牌陷阱、中槽 3 耐久护符立牌——验证正前方护符也不挡后排青眼白龙的 12/12！）
        var trap = AcrylicActors.CreateTrapTile(mirrorForce, StudioMaterials.TeamACyan);
        trap.Position = new Vector3(-2.05f, 0.032f, 1.45f);
        _actorsRoot.AddChild(trap);

        var amulet = AcrylicActors.CreateAmuletStandee(swordsOfLight, StudioMaterials.TeamACyan, enableRefraction, currentDurability: 3);
        amulet.Position = new Vector3(0f, 0.032f, 1.45f);
        _actorsRoot.AddChild(amulet);

        // 4. 右侧牌库：波普墨黑斜纹 1:1 亚克力砖摞
        var deck = AcrylicActors.CreateCardStack(24);
        deck.Position = new Vector3(5.65f, 0.030f, 1.15f);
        _actorsRoot.AddChild(deck);

        // 5. 前景手牌拍立得方图亚克力砖（Z = +3.85f，直接迎向镜头 -46° 展开，费用与攻防一眼读清）
        var handCard1 = AcrylicActors.CreateHandSlab(potOfGreed, enableRefraction);
        handCard1.Position = new Vector3(-1.05f, 0.72f, 3.85f);
        handCard1.RotationDegrees = new Vector3(-46f, 5f, 4f);
        _actorsRoot.AddChild(handCard1);

        var handCard2 = AcrylicActors.CreateHandSlab(swordsman, enableRefraction);
        handCard2.Position = new Vector3(+1.05f, 0.72f, 3.85f);
        handCard2.RotationDegrees = new Vector3(-46f, -5f, -4f);
        _actorsRoot.AddChild(handCard2);
    }

    private void ApplyQuality(QualityTier tier)
    {
        _quality = tier;
        _worldEnv.Environment = StudioMaterials.CreateStudioEnvironment(tier);

        if (tier == QualityTier.High)
        {
            _camera.Attributes = new CameraAttributesPractical
            {
                DofBlurFarEnabled = true,
                DofBlurFarDistance = 22.0f,
                DofBlurFarTransition = 8.0f,
                DofBlurAmount = 0.03f,
            };
        }
        else
        {
            _camera.Attributes = null;
        }

        _keyLight.ShadowEnabled = tier != QualityTier.Low;
        var vp = GetViewport();
        vp.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Fxaa;
        vp.Msaa3D = tier switch
        {
            QualityTier.High => Viewport.Msaa.Msaa2X,
            QualityTier.Medium => Viewport.Msaa.Msaa2X,
            _ => Viewport.Msaa.Disabled,
        };

        RebuildActors(enableRefraction: tier == QualityTier.High);
        _probe.UpdateMode = ReflectionProbe.UpdateModeEnum.Once;

        UpdateQualityButtonStyles();
    }

    private void BuildMinimalHud()
    {
        var hud = new CanvasLayer { Layer = 5 };
        AddChild(hud);

        // 右上角波普墨黑高对比控制胶囊
        var bar = new PanelContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f,
            OffsetLeft = -440f, OffsetTop = 24f, OffsetRight = -24f, OffsetBottom = 88f,
        };
        bar.AddThemeStyleboxOverride("panel", MakePopPanelStyle(StudioMaterials.InkBlack, StudioMaterials.TeamACyan));
        hud.AddChild(bar);

        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 10);
        bar.AddChild(row);

        string[] names = { "高画质", "中画质", "低画质" };
        for (int i = 0; i < 3; i++)
        {
            var tier = (QualityTier)i;
            var btn = MakePopButton(names[i]);
            btn.Pressed += () => ApplyQuality(tier);
            _qualityButtons.Add(btn);
            row.AddChild(btn);
        }

        var backBtn = MakePopButton("返回");
        backBtn.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        row.AddChild(backBtn);

        // 右下角极简波普法力胶囊预览（展示高对比战斗常驻 HUD 的可读性）
        var manaBar = new PanelContainer
        {
            AnchorLeft = 1f, AnchorRight = 1f, AnchorTop = 1f, AnchorBottom = 1f,
            OffsetLeft = -220f, OffsetTop = -92f, OffsetRight = -24f, OffsetBottom = -24f,
        };
        manaBar.AddThemeStyleboxOverride("panel", MakePopPanelStyle(StudioMaterials.InkBlack, StudioMaterials.PopBlue));
        hud.AddChild(manaBar);

        var manaLabel = new Label
        {
            Text = "◆ 10 / 10",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        manaLabel.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        manaLabel.AddThemeFontSizeOverride("font_size", 28);
        manaLabel.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        manaBar.AddChild(manaLabel);

        // 悬停/长按详情浮层
        _tooltipPanel = new PanelContainer
        {
            Visible = false,
            CustomMinimumSize = new Vector2(380f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipPanel.AddThemeStyleboxOverride("panel", MakePopPanelStyle(StudioMaterials.InkBlack, StudioMaterials.PopYellow));
        hud.AddChild(_tooltipPanel);

        var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        vbox.AddThemeConstantOverride("separation", 8);
        _tooltipPanel.AddChild(vbox);

        _tooltipTitle = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _tooltipTitle.AddThemeFontSizeOverride("font_size", 28);
        _tooltipTitle.AddThemeColorOverride("font_color", StudioMaterials.PopYellow);
        vbox.AddChild(_tooltipTitle);

        _tooltipBody = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(348f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipBody.AddThemeFontSizeOverride("font_size", 24);
        _tooltipBody.AddThemeColorOverride("font_color", Colors.White);
        vbox.AddChild(_tooltipBody);

        _tooltipKeywords = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(348f, 0f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _tooltipKeywords.AddThemeFontSizeOverride("font_size", 22);
        _tooltipKeywords.AddThemeColorOverride("font_color", StudioMaterials.TeamACyan);
        vbox.AddChild(_tooltipKeywords);
    }

    private void UpdateQualityButtonStyles()
    {
        var activeStyle = new StyleBoxFlat
        {
            BgColor = StudioMaterials.PopYellow,
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 4, ContentMarginBottom = 4,
        };
        var idleStyle = new StyleBoxEmpty
        {
            ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 4, ContentMarginBottom = 4,
        };

        for (int i = 0; i < _qualityButtons.Count; i++)
        {
            bool active = (QualityTier)i == _quality;
            var btn = _qualityButtons[i];
            btn.AddThemeStyleboxOverride("normal", active ? activeStyle : idleStyle);
            btn.AddThemeStyleboxOverride("hover", active ? activeStyle : idleStyle);
            btn.AddThemeStyleboxOverride("pressed", active ? activeStyle : idleStyle);
            btn.AddThemeColorOverride("font_color", active ? StudioMaterials.InkBlack : Colors.White);
            btn.AddThemeColorOverride("font_hover_color", active ? StudioMaterials.InkBlack : StudioMaterials.PopYellow);
        }
    }

    private void UpdateHoverTooltip()
    {
        var vp = GetViewport();
        var mousePos = vp.GetMousePosition();
        var from = _camera.ProjectRayOrigin(mousePos);
        var to = from + _camera.ProjectRayNormal(mousePos) * 40f;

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

    private static StyleBoxFlat MakePopPanelStyle(Color bg, Color borderColor) => new()
    {
        BgColor = bg,
        BorderColor = borderColor,
        BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 3,
        CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16,
        CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
        ContentMarginLeft = 16, ContentMarginRight = 16, ContentMarginTop = 8, ContentMarginBottom = 8,
    };

    private static Button MakePopButton(string text)
    {
        var btn = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        btn.AddThemeFontSizeOverride("font_size", 22);
        btn.AddThemeColorOverride("font_color", Colors.White);
        var empty = new StyleBoxEmpty { ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 4, ContentMarginBottom = 4 };
        btn.AddThemeStyleboxOverride("normal", empty);
        btn.AddThemeStyleboxOverride("hover", empty);
        btn.AddThemeStyleboxOverride("pressed", empty);
        return btn;
    }
}
