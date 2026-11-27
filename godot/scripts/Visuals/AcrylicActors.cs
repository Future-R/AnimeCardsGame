using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 程序化组装 3D 波普亚克力模玩实体（1:1 正方形立牌、拍立得式方图手牌砖、高对比不透明珐琅数值徽章）。
/// 严格遵循 docs/08_美术与UI规范.md：正方形卡图零裁切，费用与攻防徽章高反差放大且零遮挡。
/// </summary>
public static class AcrylicActors
{
    private static readonly Dictionary<string, Texture2D?> ArtCache = new(StringComparer.Ordinal);
    private static StandardMaterial3D? _sharedContactShadow;
    private static Font? _heavyDisplayFont;

    public static Font HeavyFont => _heavyDisplayFont ??= new FontVariation
    {
        VariationEmbolden = 0.45f,
    };

    public static Texture2D? LoadCardArt(string resPath)
    {
        if (string.IsNullOrEmpty(resPath)) return null;
        if (ArtCache.TryGetValue(resPath, out var cached)) return cached;

        Texture2D? tex = null;
        if (ResourceLoader.Exists(resPath))
            tex = GD.Load<Texture2D>(resPath);

        if (tex == null)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            if (Godot.FileAccess.FileExists(abs))
            {
                var img = new Image();
                if (img.Load(abs) == Error.Ok)
                {
                    img.GenerateMipmaps();
                    tex = ImageTexture.CreateFromImage(img);
                }
            }
        }

        ArtCache[resPath] = tex;
        return tex;
    }

    /// <summary>
    /// 手牌波普亚克力卡砖（宽 1.50 × 高 1.84）：
    /// 上方完整无裁切 1:1 正方形卡图视窗 + 墨黑内框，下方高对比波普色块底栏承载攻防，左上角跨框大号电光蓝费用圆章。
    /// </summary>
    public static Node3D CreateHandSlab(CardDef card, bool enableRefraction)
    {
        const float w = 1.50f, h = 1.84f, t = 0.088f;
        const float artSize = 1.32f;
        const float artCenterY = 0.17f; // 上移留出底部 0.36 高对比信息底栏

        var root = new Node3D { Name = $"HandSlab_{card.Id}" };

        // 1. 内层墨黑拍立得衬底板（正面与背面）
        var matCardBacking = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.42f);
        var backingMesh = new QuadMesh { Size = new Vector2(w - 0.08f, h - 0.08f) };
        root.AddChild(new MeshInstance3D { Mesh = backingMesh, Position = new Vector3(0f, 0f, 0.001f), MaterialOverride = matCardBacking });
        root.AddChild(new MeshInstance3D
        {
            Mesh = backingMesh,
            Position = new Vector3(0f, 0f, -0.002f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            MaterialOverride = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamACyan, StudioMaterials.TeamBMagenta),
        });

        // 2. 完整 1:1 正方形卡图（外加一圈亮白波普细内衬线提亮对比）
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + 0.03f, artSize + 0.03f) },
            Position = new Vector3(0f, artCenterY, 0.003f),
            MaterialOverride = StudioMaterials.CreateMatteResin(new Color("F4F6FB"), 0.5f),
        });
        var tex = LoadCardArt(card.Art);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, artSize) },
            Position = new Vector3(0f, artCenterY, 0.005f),
            MaterialOverride = StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });

        // 3. 外层高透清漆亚克力壳 + 稀有度荧光导光切边
        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w, h, t, cornerRadius: 0.095f, bevel: 0.016f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(enableRefraction));
        shell.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(card.Rarity));
        root.AddChild(shell);

        float badgeZ = t * 0.5f + 0.022f;

        // 4. 左上角大号波普费用圆章（深电光蓝实心底 + 墨黑粗边 + 纯白无杂边粗体字）
        AddPopDiscBadge(
            root,
            card.Cost.ToString(),
            new Vector3(-w * 0.38f, h * 0.40f, badgeZ),
            radius: 0.24f,
            fillColor: StudioMaterials.PopBlue,
            textColor: Colors.White,
            outlineColor: StudioMaterials.InkBlack,
            outlineSize: 6);

        // 5. 底部信息栏：随从显示左右高反差攻/血大徽章；法术显示类型高饱和波普色条
        if (card.Type == CardType.Minion)
        {
            AddPopPillBadge(
                root,
                (card.Attack ?? 0).ToString(),
                new Vector3(-w * 0.30f, -h * 0.365f, badgeZ),
                width: 0.56f, height: 0.36f,
                fillColor: StudioMaterials.PopYellow,
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);

            AddPopPillBadge(
                root,
                (card.Health ?? 0).ToString(),
                new Vector3(+w * 0.30f, -h * 0.365f, badgeZ),
                width: 0.56f, height: 0.36f,
                fillColor: StudioMaterials.PopRed,
                textColor: Colors.White,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 6);
        }
        else
        {
            Color tagCol = card.SpellKind switch
            {
                SpellKind.Trap => StudioMaterials.TeamBMagenta,
                SpellKind.Amulet => StudioMaterials.TeamACyan,
                _ => StudioMaterials.PopGreen,
            };
            var bar = new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.92f, 0.15f, 0.024f, cornerRadius: 0.05f, bevel: 0.005f, cornerSegments: 4),
                Position = new Vector3(0f, -h * 0.365f, badgeZ - 0.006f),
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(tagCol, 0.22f),
            };
            root.AddChild(bar);
        }

        AttachPickArea(root, card, new Vector3(w + 0.1f, h + 0.1f, t + 0.1f), Vector3.Zero);
        return root;
    }

    /// <summary>
    /// 随从 1:1 正方形亚克力立牌（后仰 25° 迎向俯视镜头，完整展示正方形卡图）+
    /// 深墨黑波普底座 + 正前方左右不透明高对比攻/血大号珐琅徽章（绝不被圣盾或前排遮挡）。
    /// </summary>
    public static Node3D CreateMinionStandee(
        CardDef card,
        Color teamColor,
        bool enableRefraction,
        int? overrideAtk = null,
        int? overrideHp = null,
        bool forceDivineShield = false)
    {
        var root = new Node3D { Name = $"Minion_{card.Id}" };
        AddContactShadow(root, new Vector2(1.95f, 1.45f));

        bool hasTaunt = card.Keywords.Contains(Keyword.Taunt);
        float baseW = hasTaunt ? 1.72f : 1.56f;
        float baseD = hasTaunt ? 1.06f : 0.96f;
        const float baseH = 0.14f;

        // 哑光墨黑底座 + 高饱和撞色侧边条（嘲讽随从用醒目的波普亮黄护盾外圈）
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: hasTaunt ? 0.10f : 0.20f, bevel: 0.026f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.52f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(hasTaunt ? StudioMaterials.PopYellow : teamColor, 0.25f));
        root.AddChild(pedestal);

        // 1:1 正方形亚克力立牌（1.38 × 1.38），后仰 -25° 正迎向镜头
        const float sq = 1.38f, slabT = 0.088f;
        var standee = CreateSquareAcrylicBlock(card.Art, card.Rarity, sq, slabT, enableRefraction);
        standee.Position = new Vector3(0f, baseH + sq * 0.43f, -0.08f);
        standee.RotationDegrees = new Vector3(-25f, 0f, 0f);
        root.AddChild(standee);

        // 圣盾：环绕正方形立牌外圈的电光金透亮边框（中心完全通透，且位于数值徽章后方）
        if (forceDivineShield || card.Keywords.Contains(Keyword.DivineShield))
        {
            var shieldMesh = AcrylicSlabMesh.Create(sq + 0.16f, sq + 0.16f, slabT + 0.05f, cornerRadius: 0.12f, bevel: 0.024f);
            var (sFace, sRim) = StudioMaterials.CreateDivineShieldMaterials();
            var shield = new MeshInstance3D { Mesh = shieldMesh };
            shield.SetSurfaceOverrideMaterial(0, sFace);
            shield.SetSurfaceOverrideMaterial(1, sRim);
            standee.AddChild(shield);
        }

        // 高对比度攻/血珐琅大徽章：位于底座正前缘左右两侧，直接以 -48° 垂直对准镜头视线！
        int atk = overrideAtk ?? card.Attack ?? 0;
        int hp = overrideHp ?? card.Health ?? 0;
        var badgeRigL = new Node3D { Position = new Vector3(-0.49f, baseH + 0.17f, baseD * 0.42f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        var badgeRigR = new Node3D { Position = new Vector3(+0.49f, baseH + 0.17f, baseD * 0.42f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(badgeRigL);
        root.AddChild(badgeRigR);

        AddPopPillBadge(badgeRigL, atk.ToString(), Vector3.Zero, 0.58f, 0.38f,
            fillColor: StudioMaterials.PopYellow, textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
        AddPopPillBadge(badgeRigR, hp.ToString(), Vector3.Zero, 0.58f, 0.38f,
            fillColor: StudioMaterials.PopRed, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);

        AttachPickArea(root, card, new Vector3(baseW, sq + baseH, baseD + 0.2f), new Vector3(0f, (sq + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>
    /// 英雄 1:1 大号正方形立牌 + 圆形墨黑撞色底座 + 左右侧翼大号生命/护甲徽章（避开正前方中轴线，彻底杜绝被中心随从遮挡）。
    /// </summary>
    public static Node3D CreateHeroStandee(HeroDef hero, Color teamColor, bool enableRefraction, int armor = 0, string? fallbackArtPath = null)
    {
        var root = new Node3D { Name = $"Hero_{hero.Id}" };
        AddContactShadow(root, new Vector2(2.7f, 2.3f));

        const float radius = 1.08f, baseH = 0.16f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius + 0.04f, Height = baseH, RadialSegments = 40 },
            Position = new Vector3(0f, baseH * 0.5f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.50f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = radius - 0.04f, OuterRadius = radius + 0.025f, Rings = 40, RingSegments = 14 },
            Position = new Vector3(0f, baseH * 0.88f, 0f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(teamColor, 0.30f),
        });

        const float sq = 1.62f, slabT = 0.10f;
        string artPath = ResourceLoader.Exists(hero.Art) ? hero.Art : (fallbackArtPath ?? hero.Art);
        var standee = CreateSquareAcrylicBlock(artPath, Rarity.Legendary, sq, slabT, enableRefraction);
        standee.Position = new Vector3(0f, baseH + sq * 0.43f, -0.10f);
        standee.RotationDegrees = new Vector3(-26f, 0f, 0f);
        root.AddChild(standee);

        // 生命徽章放右侧翼、护甲徽章放左侧翼（一目了然且永不被正前方 2 号槽随从挡住）
        var hpRig = new Node3D { Position = new Vector3(+1.14f, baseH + 0.28f, 0.26f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(hpRig);
        AddPopDiscBadge(hpRig, hero.Health.ToString(), Vector3.Zero, radius: 0.31f,
            fillColor: StudioMaterials.PopRed, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);

        if (armor > 0)
        {
            var armorRig = new Node3D { Position = new Vector3(-1.14f, baseH + 0.28f, 0.26f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
            root.AddChild(armorRig);
            AddPopDiscBadge(armorRig, armor.ToString(), Vector3.Zero, radius: 0.28f,
                fillColor: new Color("DCE6F2"), textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
        }

        var pseudoCard = new CardDef
        {
            Id = hero.Id,
            Name = hero.Name,
            Type = CardType.Hero,
            Rarity = Rarity.Legendary,
            Cost = hero.HeroPower.Cost,
            Text = $"{hero.HeroPower.Name}（{hero.HeroPower.Cost}）：{hero.HeroPower.Text}",
        };
        AttachPickArea(root, pseudoCard, new Vector3(radius * 2.4f, sq + baseH, radius * 2f), new Vector3(0f, (sq + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>陷阱：放入法术凹槽的墨黑+品红波普斜纹盖牌。</summary>
    public static Node3D CreateTrapTile(CardDef trapCard, Color teamColor)
    {
        var root = new Node3D { Name = $"Trap_{trapCard.Id}" };

        var printBack = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.98f, 0.98f) },
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.042f, 0f),
            MaterialOverride = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow),
        };
        root.AddChild(printBack);

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(1.08f, 1.08f, 0.065f, cornerRadius: 0.09f, bevel: 0.014f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.045f, 0f),
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(false));
        shell.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(Rarity.Epic));
        root.AddChild(shell);

        AttachPickArea(root, trapCard, new Vector3(1.14f, 0.22f, 1.14f), new Vector3(0f, 0.08f, 0f));
        return root;
    }

    /// <summary>护符：紧凑 1:1 正方形小立牌（后仰 30° 压低高度，绝不遮挡后排随从徽章）+ 墨黑底座上的高对比亮青耐久豆。</summary>
    public static Node3D CreateAmuletStandee(CardDef amuletCard, Color teamColor, bool enableRefraction, int? currentDurability = null)
    {
        var root = new Node3D { Name = $"Amulet_{amuletCard.Id}" };
        AddContactShadow(root, new Vector2(1.35f, 1.05f));

        const float baseW = 1.16f, baseD = 0.80f, baseH = 0.11f;
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: 0.14f, bevel: 0.020f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.52f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(teamColor, 0.25f));
        root.AddChild(pedestal);

        const float sq = 0.96f, slabT = 0.072f;
        var standee = CreateSquareAcrylicBlock(amuletCard.Art, amuletCard.Rarity, sq, slabT, enableRefraction);
        standee.Position = new Vector3(0f, baseH + sq * 0.40f, -0.06f);
        standee.RotationDegrees = new Vector3(-30f, 0f, 0f);
        root.AddChild(standee);

        int maxDur = Math.Max(1, amuletCard.Durability ?? 1);
        int curDur = Math.Clamp(currentDurability ?? maxDur, 0, maxDur);
        float spacing = 0.24f;
        float startX = -(maxDur - 1) * spacing * 0.5f;
        var activeMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow, 0.35f);
        var spentMat = StudioMaterials.CreateMatteResin(new Color("323645"), 0.65f);
        var pipMesh = new CylinderMesh { TopRadius = 0.078f, BottomRadius = 0.084f, Height = 0.055f, RadialSegments = 20 };

        for (int i = 0; i < maxDur; i++)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = pipMesh,
                Position = new Vector3(startX + i * spacing, baseH + 0.028f, baseD * 0.34f),
                MaterialOverride = i < curDur ? activeMat : spentMat,
            });
        }

        AttachPickArea(root, amuletCard, new Vector3(baseW, sq + baseH, baseD), new Vector3(0f, (sq + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>牌库：波普墨黑斜纹卡背的 1:1 正方形亚克力麻将砖叠放。</summary>
    public static Node3D CreateCardStack(int cardCount)
    {
        var root = new Node3D { Name = "CardStack" };
        AddContactShadow(root, new Vector2(1.75f, 1.75f));
        int visibleSlices = Math.Clamp((cardCount + 2) / 3, 1, 9);

        var slabMesh = AcrylicSlabMesh.Create(1.34f, 1.34f, 0.055f, cornerRadius: 0.09f, bevel: 0.012f);
        var clearFace = StudioMaterials.CreateClearAcrylicFace(false);
        var cyanEdge = StudioMaterials.CreateAcrylicEdge(Rarity.Rare);
        var popBackMat = StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamACyan, StudioMaterials.PopYellow);
        var innerQuad = new QuadMesh { Size = new Vector2(1.22f, 1.22f) };

        for (int i = 0; i < visibleSlices; i++)
        {
            float y = 0.030f + i * 0.060f;
            float yaw = (i % 2 == 0) ? 0.8f : -0.7f;

            var print = new MeshInstance3D
            {
                Mesh = innerQuad,
                RotationDegrees = new Vector3(-90f, yaw, 0f),
                Position = new Vector3(0f, y, 0f),
                MaterialOverride = popBackMat,
            };
            root.AddChild(print);

            var slice = new MeshInstance3D
            {
                Mesh = slabMesh,
                RotationDegrees = new Vector3(-90f, yaw, 0f),
                Position = new Vector3(0f, y, 0f),
            };
            slice.SetSurfaceOverrideMaterial(0, clearFace);
            slice.SetSurfaceOverrideMaterial(1, cyanEdge);
            root.AddChild(slice);
        }
        return root;
    }

    // ======================== 内部高对比几何与徽章构建器 ========================

    private static Node3D CreateSquareAcrylicBlock(string artPath, Rarity rarity, float squareSize, float thickness, bool enableRefraction)
    {
        var root = new Node3D();
        var tex = LoadCardArt(artPath);
        float innerBorder = squareSize - 0.09f;
        float artSize = squareSize - 0.15f;

        // 墨黑波普描边衬底 + 亮白细内线 + 1:1 完整正方形卡图
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(innerBorder, innerBorder) },
            Position = new Vector3(0f, 0f, 0.001f),
            MaterialOverride = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.45f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + 0.024f, artSize + 0.024f) },
            Position = new Vector3(0f, 0f, 0.003f),
            MaterialOverride = StudioMaterials.CreateMatteResin(new Color("F4F6FB"), 0.5f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, artSize) },
            Position = new Vector3(0f, 0f, 0.005f),
            MaterialOverride = StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(innerBorder, innerBorder) },
            Position = new Vector3(0f, 0f, -0.002f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.50f),
        });

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(squareSize, squareSize, thickness, cornerRadius: 0.095f, bevel: 0.016f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(enableRefraction));
        shell.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(rarity));
        root.AddChild(shell);

        return root;
    }

    /// <summary>不透明双层波普圆章（墨黑粗底座 + 高饱和实心珐琅芯 + 900 字重高对比数字）。</summary>
    private static void AddPopDiscBadge(
        Node3D parent,
        string text,
        Vector3 pos,
        float radius,
        Color fillColor,
        Color textColor,
        Color outlineColor,
        int outlineSize = 16)
    {
        var holder = new Node3D { Position = pos };
        parent.AddChild(holder);

        var outerBezel = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = 0.036f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.35f),
        };
        holder.AddChild(outerBezel);

        var innerCore = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius * 0.82f, BottomRadius = radius * 0.82f, Height = 0.044f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            Position = new Vector3(0f, 0f, 0.005f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor, 0.26f),
        };
        holder.AddChild(innerCore);

        AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.032f), radius * 1.22f, textColor, outlineColor, outlineSize);
    }

    /// <summary>不透明双层波普胶囊圆角块（墨黑外框 + 亮黄/烈红实心芯 + 高反差数字）。</summary>
    private static void AddPopPillBadge(
        Node3D parent,
        string text,
        Vector3 pos,
        float width,
        float height,
        Color fillColor,
        Color textColor,
        Color outlineColor,
        int outlineSize = 14)
    {
        var holder = new Node3D { Position = pos };
        parent.AddChild(holder);

        float cr = height * 0.44f;
        var bezel = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width, height, 0.036f, cornerRadius: cr, bevel: 0.006f, cornerSegments: 5),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var inkMat = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.35f);
        bezel.SetSurfaceOverrideMaterial(0, inkMat);
        bezel.SetSurfaceOverrideMaterial(1, inkMat);
        holder.AddChild(bezel);

        var core = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width - 0.075f, height - 0.075f, 0.042f, cornerRadius: Math.Max(0.03f, cr - 0.035f), bevel: 0.005f, cornerSegments: 5),
            Position = new Vector3(0f, 0f, 0.006f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        var coreMat = StudioMaterials.CreatePopBadgeFill(fillColor, 0.26f);
        core.SetSurfaceOverrideMaterial(0, coreMat);
        core.SetSurfaceOverrideMaterial(1, coreMat);
        holder.AddChild(core);

        AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.033f), height * 0.78f, textColor, outlineColor, outlineSize);
    }

    private static void AddCrispNumberLabel(
        Node3D parent,
        string text,
        Vector3 pos,
        float worldHeight,
        Color textColor,
        Color outlineColor,
        int outlineSize)
    {
        const int fontPx = 112;
        float pixelSize = worldHeight / fontPx;
        var label = new Label3D
        {
            Font = HeavyFont,
            Text = text,
            FontSize = fontPx,
            PixelSize = pixelSize,
            Modulate = textColor,
            OutlineModulate = outlineColor,
            OutlineSize = outlineSize,
            Shaded = false,
            DoubleSided = false,
            AlphaCut = Label3D.AlphaCutMode.Disabled,
            RenderPriority = 12,
            Position = pos,
        };
        parent.AddChild(label);
    }

    private static void AddContactShadow(Node3D parent, Vector2 size)
    {
        _sharedContactShadow ??= StudioMaterials.CreateContactShadowMaterial();
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size },
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.003f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _sharedContactShadow,
        });
    }

    private static void AttachPickArea(Node3D parent, CardDef card, Vector3 boxSize, Vector3 offset)
    {
        var area = new CardPickArea3D { Card = card, InputRayPickable = true };
        area.AddChild(new CollisionShape3D
        {
            Position = offset,
            Shape = new BoxShape3D { Size = boxSize },
        });
        parent.AddChild(area);
    }
}

/// <summary>供 Camera3D 射线拾取的碰撞体，携带卡牌定义用于悬停/长按详情浮层。</summary>
public sealed partial class CardPickArea3D : Area3D
{
    public CardDef? Card { get; set; }
}
