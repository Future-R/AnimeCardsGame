using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 程序化组装 3D 波普亚克力模玩实体（1:1 正方形立牌、拍立得式方图手牌砖、高对比锁色徽章、立体屏障护罩与冰棱冻结、墓地交互摞）。
/// 内部各平面留足 10mm 纵深间距，彻底杜绝远距俯视下的深度缓冲共面频闪（Z-Fighting）。
/// </summary>
public static class AcrylicActors
{
    private static readonly Dictionary<string, Texture2D?> ArtCache = new(StringComparer.Ordinal);
    private static StandardMaterial3D? _sharedContactShadow;
    private static Font? _heavyDisplayFont;
    private static Font? _cjkBadgeFont;

    public static Font HeavyFont => _heavyDisplayFont ??= new FontVariation
    {
        VariationEmbolden = 0.45f,
    };

    public static Font CjkBadgeFont => _cjkBadgeFont ??= new FontVariation
    {
        VariationEmbolden = 0.08f,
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

    public static Node3D CreateHandSlab(
        CardDef card,
        bool enableRefraction,
        int entityId = 0,
        int? overrideCost = null,
        int? overrideAtk = null,
        int? overrideHp = null,
        bool isPlayable = false,
        bool isSelected = false,
        bool isEchoCopy = false)
    {
        const float w = 1.50f, h = 1.84f, t = 0.096f;
        const float artSize = 1.32f;
        const float artCenterY = 0.17f;

        var root = new Node3D { Name = $"HandSlab_{card.Id}_{entityId}" };

        if (isSelected || isPlayable)
        {
            var glowCol = isSelected
                ? StudioMaterials.PopYellow
                : (isEchoCopy ? new Color("38BDF8") : StudioMaterials.TeamACyan);
            var halo = new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(w + (isSelected ? 0.14f : 0.08f), h + (isSelected ? 0.14f : 0.08f), 0.024f, cornerRadius: 0.12f, bevel: 0.006f),
                Position = new Vector3(0f, 0f, -t * 0.5f - 0.018f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            var haloMat = StudioMaterials.CreatePopBadgeFill(glowCol);
            halo.SetSurfaceOverrideMaterial(0, haloMat);
            halo.SetSurfaceOverrideMaterial(1, haloMat);
            root.AddChild(halo);
        }

        // 各内层平面间隔 10mm，彻底避免远距深度缓冲闪烁；回响复制牌整体转为鲜明灵体蓝
        var matCardBacking = StudioMaterials.CreatePopBadgeFill(isEchoCopy ? new Color("1346A8") : StudioMaterials.InkBlack);
        var backingMesh = new QuadMesh { Size = new Vector2(w - 0.08f, h - 0.08f) };
        root.AddChild(new MeshInstance3D { Mesh = backingMesh, Position = new Vector3(0f, 0f, -0.008f), MaterialOverride = matCardBacking });
        root.AddChild(new MeshInstance3D
        {
            Mesh = backingMesh,
            Position = new Vector3(0f, 0f, -0.018f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            MaterialOverride = isEchoCopy
                ? StudioMaterials.CreatePopCardBackMaterial(new Color("38BDF8"), new Color("2563EB"))
                : StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamACyan, StudioMaterials.TeamBMagenta),
        });

        Color rarityFrameCol = isEchoCopy
            ? new Color("60A5FA")
            : card.Rarity switch
            {
                Rarity.Rare => StudioMaterials.RarityRare,
                Rarity.Epic => StudioMaterials.RarityEpic,
                Rarity.Legendary => StudioMaterials.RarityLegendary,
                _ => new Color("CBD5E1"),
            };
        float framePad = (card.Rarity == Rarity.Common && !isEchoCopy) ? 0.036f : 0.068f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + framePad, artSize + framePad) },
            Position = new Vector3(0f, artCenterY, +0.003f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(rarityFrameCol),
        });
        var tex = LoadCardArt(card.Art);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, artSize) },
            Position = new Vector3(0f, artCenterY, +0.014f),
            MaterialOverride = isEchoCopy
                ? StudioMaterials.CreateSquareArtMaterial(tex, new Color("1D4ED8"), tint: new Color(0.28f, 0.66f, 1.0f))
                : StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });
        if (isEchoCopy)
        {
            // 叠加全卡面通透幽蓝灵体光膜，使任何暖色插画的回响复制牌都能一眼识别“整体变蓝”
            root.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(w - 0.06f, h - 0.06f) },
                Position = new Vector3(0f, 0f, +0.024f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreateEchoBlueFace(enableRefraction),
            });
        }

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w, h, t, cornerRadius: 0.095f, bevel: 0.016f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, isEchoCopy ? StudioMaterials.CreateEchoBlueFace(enableRefraction) : StudioMaterials.CreateClearAcrylicFace(enableRefraction));
        shell.SetSurfaceOverrideMaterial(1, isEchoCopy ? StudioMaterials.CreateEchoBlueEdge() : StudioMaterials.CreateAcrylicEdge(card.Rarity));
        root.AddChild(shell);

        float badgeZ = t * 0.5f + 0.025f;
        int shownCost = overrideCost ?? card.Cost;
        Color costFill = shownCost < card.Cost
            ? StudioMaterials.PopGreen
            : shownCost > card.Cost ? StudioMaterials.PopRed : StudioMaterials.PopBlue;

        AddPopDiscBadge(
            root,
            shownCost.ToString(),
            new Vector3(-w * 0.38f, h * 0.40f, badgeZ),
            radius: 0.24f,
            fillColor: costFill,
            textColor: shownCost < card.Cost ? StudioMaterials.InkBlack : Colors.White,
            outlineColor: StudioMaterials.InkBlack,
            outlineSize: shownCost < card.Cost ? 0 : 6);

        if (card.Type == CardType.Minion)
        {
            int shownAtk = overrideAtk ?? card.Attack ?? 0;
            int shownHp = overrideHp ?? card.Health ?? 0;
            AddPopPillBadge(
                root,
                shownAtk.ToString(),
                new Vector3(-w * 0.30f, -h * 0.365f, badgeZ),
                width: 0.56f, height: 0.36f,
                fillColor: StudioMaterials.PopYellow,
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);

            AddPopPillBadge(
                root,
                shownHp.ToString(),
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
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.92f, 0.15f, 0.024f, cornerRadius: 0.05f, bevel: 0.005f, cornerSegments: 4),
                Position = new Vector3(0f, -h * 0.365f, badgeZ - 0.006f),
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(tagCol),
            });
        }

        // 手牌正下方中央镶嵌醒目立体稀有度宝石（银灰圆晶 / 电光蓝菱晶 / 霓虹紫菱晶 / 璀璨金双层王冠晶）
        AddRarityGem3D(root, card.Rarity, new Vector3(0f, -h * 0.365f, badgeZ + 0.012f), scale: 1.0f);

        AttachPickArea(root, card, new Vector3(w + 0.1f, h + 0.1f, t + 0.1f), Vector3.Zero, entityId: entityId, pickKind: PickTargetKind.HandCard);
        return root;
    }

    public static Node3D CreateMinionStandee(
        CardDef card,
        Color teamColor,
        bool enableRefraction,
        int? overrideAtk = null,
        int? overrideHp = null,
        bool forceDivineShield = false,
        int entityId = 0,
        bool? hasTauntOverride = null,
        bool isFrozen = false,
        bool canAct = false,
        bool isHighlightedTarget = false,
        bool isStealth = false,
        bool isSpellproof = false,
        bool isDeathtouch = false,
        bool isLifesteal = false,
        int multiStrike = 1)
    {
        var root = new Node3D { Name = $"Minion_{card.Id}_{entityId}" };
        AddContactShadow(root, new Vector2(1.95f, 1.45f));

        bool hasTaunt = hasTauntOverride ?? card.Keywords.Contains(Keyword.Taunt);
        bool hasShield = forceDivineShield || (hasTauntOverride == null && card.Keywords.Contains(Keyword.DivineShield));
        float baseW = hasTaunt ? 1.72f : 1.56f;
        float baseD = hasTaunt ? 1.06f : 0.96f;
        const float baseH = 0.14f;

        Color rimCol = isHighlightedTarget
            ? StudioMaterials.PopRed
            : isFrozen ? StudioMaterials.IceCyan
            : canAct ? StudioMaterials.PopGreen
            : (hasTaunt ? StudioMaterials.PopYellow : teamColor);

        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: hasTaunt ? 0.10f : 0.20f, bevel: 0.026f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
        };
        pedestal.SetSurfaceOverrideMaterial(0, isStealth
            ? StudioMaterials.CreateTranslucentPopFill(StudioMaterials.InkBlack, 0.44f)
            : StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.52f));
        pedestal.SetSurfaceOverrideMaterial(1, isStealth
            ? StudioMaterials.CreateTranslucentPopFill(rimCol, 0.62f)
            : StudioMaterials.CreatePopBadgeFill(rimCol));
        root.AddChild(pedestal);

        const float sq = 1.38f, slabT = 0.096f;
        const float shieldW = 1.48f, shieldH = 1.62f;
        float standeeH = hasTaunt ? shieldH : sq;
        var standee = hasTaunt
            ? CreateShieldAcrylicBlock(card.Art, card.Rarity, shieldW, shieldH, slabT, enableRefraction, isStealth)
            : CreateSquareAcrylicBlock(card.Art, card.Rarity, sq, slabT, enableRefraction, isStealth);
        standee.Position = new Vector3(0f, baseH + standeeH * (hasTaunt ? 0.44f : 0.43f), -0.08f);
        standee.RotationDegrees = new Vector3(-25f, 0f, 0f);
        root.AddChild(standee);

        // ================= 强化冻结表现：冰蓝光环圈 + 两侧双色波普冰棱晶簇（避开前缘攻血章）+ 左上角「冰」徽章 =================
        if (isFrozen)
        {
            var (frostGlaze, _) = StudioMaterials.CreateFreezeMaterials();
            var glazeMesh = hasTaunt
                ? AcrylicSlabMesh.CreateShield(shieldW + 0.08f, shieldH + 0.08f, slabT + 0.03f, bevel: 0.015f)
                : AcrylicSlabMesh.Create(sq + 0.08f, sq + 0.08f, slabT + 0.03f, cornerRadius: 0.10f, bevel: 0.015f);
            var glaze = new MeshInstance3D { Mesh = glazeMesh };
            glaze.SetSurfaceOverrideMaterial(0, frostGlaze);
            glaze.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopBlue));
            standee.AddChild(glaze);

            // 底座外围冰封深电光青双环（在浅白桌面上形成鲜明对比）
            root.AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.85f, OuterRadius = 0.98f, Rings = 32, RingSegments = 10 },
                Position = new Vector3(0f, 0.05f, -0.02f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(new Color("0095FF")),
            });

            // 左右两侧刺出的深浅双色波普冰棱晶柱（Z 控制在 <= 0.02f，绝不遮挡前方的攻/血徽章！）
            var outerPrism = new PrismMesh { Size = new Vector3(0.42f, 0.86f, 0.22f) };
            var innerPrism = new PrismMesh { Size = new Vector3(0.30f, 0.72f, 0.25f) };
            var darkIceMat = StudioMaterials.CreatePopBadgeFill(new Color("0077FF"));
            var brightIceMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.IceCyan);

            (Vector3 Pos, Vector3 Rot, Vector3 Scale)[] shards =
            {
                (new Vector3(-0.80f, 0.44f, -0.02f), new Vector3(-16f, 10f, 28f), new Vector3(1.0f, 1.15f, 1.0f)),
                (new Vector3(+0.80f, 0.46f, -0.02f), new Vector3(-16f, -10f, -28f), new Vector3(1.0f, 1.20f, 1.0f)),
                (new Vector3(-0.68f, 0.92f, -0.14f), new Vector3(-20f, 6f, 36f), new Vector3(0.75f, 0.82f, 0.85f)),
                (new Vector3(+0.68f, 0.92f, -0.14f), new Vector3(-20f, -6f, -36f), new Vector3(0.75f, 0.82f, 0.85f)),
            };
            foreach (var (sPos, sRot, sScale) in shards)
            {
                root.AddChild(new MeshInstance3D
                {
                    Mesh = outerPrism,
                    Position = sPos,
                    RotationDegrees = sRot,
                    Scale = sScale,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = darkIceMat,
                });
                root.AddChild(new MeshInstance3D
                {
                    Mesh = innerPrism,
                    Position = sPos + new Vector3(0f, 0.02f, 0.02f),
                    RotationDegrees = sRot,
                    Scale = sScale,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = brightIceMat,
                });
            }

            // 左上醒目「冰」波普状态章
            AddPopDiscBadge(
                standee,
                "冰",
                new Vector3(-sq * 0.42f, +standeeH * 0.39f, slabT * 0.5f + 0.045f),
                radius: 0.25f,
                fillColor: StudioMaterials.IceCyan,
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);
        }

        // ================= 强化屏障表现：金色通透力场外罩 + 外扩光环圈 + 右上角「盾」波普徽章 =================
        if (hasShield)
        {
            var (sFace, sRim) = StudioMaterials.CreateDivineShieldMaterials();
            var shieldMesh = hasTaunt
                ? AcrylicSlabMesh.CreateShield(shieldW + 0.22f, shieldH + 0.22f, slabT + 0.08f, bevel: 0.030f)
                : AcrylicSlabMesh.Create(sq + 0.24f, sq + 0.24f, slabT + 0.08f, cornerRadius: 0.18f, bevel: 0.032f);
            var shield = new MeshInstance3D { Mesh = shieldMesh };
            shield.SetSurfaceOverrideMaterial(0, sFace);
            shield.SetSurfaceOverrideMaterial(1, sRim);
            standee.AddChild(shield);

            // 底座外围金色屏障光环圈（一眼与普通传说卡牌的金切边区分开！）
            root.AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.86f, OuterRadius = 0.96f, Rings = 32, RingSegments = 10 },
                Position = new Vector3(0f, 0.05f, -0.02f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow),
            });

            // 右上醒目「盾」波普状态章
            AddPopDiscBadge(
                standee,
                "盾",
                new Vector3(+sq * 0.42f, +standeeH * 0.39f, slabT * 0.5f + 0.05f),
                radius: 0.24f,
                fillColor: StudioMaterials.PopYellow,
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);
        }

        // 魔免奥术底座外环
        if (isSpellproof)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = new TorusMesh { InnerRadius = 0.78f, OuterRadius = 0.85f, Rings = 28, RingSegments = 10 },
                Position = new Vector3(0f, 0.08f, -0.02f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(new Color("A855F7")),
            });
        }

        // 连击X 环绕疾风流光丝带（动态旋转，多段交错）
        if (multiStrike > 1)
        {
            var (windPrimary, windSecondary) = StudioMaterials.CreateWindSwirlMaterials();
            var windGroup = new Node3D
            {
                Name = "WindSwirlGroup",
                Position = new Vector3(0f, baseH + 0.66f, -0.06f),
            };
            windGroup.SetMeta("wind_speed", 2.5f + Math.Min(3, multiStrike - 2) * 0.85f);
            root.AddChild(windGroup);

            (float R, float H, float StartDeg, float SweepDeg, float Rise, float Y, Vector3 Rot, StandardMaterial3D Mat)[] ribbons =
            {
                (0.92f, 0.22f,   0f, 175f, 0.34f, -0.22f, new Vector3(10f, 0f, -8f), windPrimary),
                (1.03f, 0.18f, 135f, 165f, 0.30f, +0.06f, new Vector3(-8f, 0f, 11f), windSecondary),
                (0.88f, 0.16f, 250f, 155f, 0.28f, +0.28f, new Vector3( 6f, 0f,  9f), windPrimary),
            };
            foreach (var rb in ribbons)
            {
                windGroup.AddChild(new MeshInstance3D
                {
                    Mesh = AcrylicSlabMesh.CreateWindSwirlRibbon(rb.R, rb.H, rb.StartDeg, rb.SweepDeg, rb.Rise),
                    Position = new Vector3(0f, rb.Y, 0f),
                    RotationDegrees = rb.Rot,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = rb.Mat,
                });
            }
            if (multiStrike >= 3)
            {
                windGroup.AddChild(new MeshInstance3D
                {
                    Mesh = AcrylicSlabMesh.CreateWindSwirlRibbon(1.12f, 0.14f, 65f, 195f, 0.42f),
                    Position = new Vector3(0f, 0.02f, 0f),
                    RotationDegrees = new Vector3(-13f, 0f, -12f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = windPrimary,
                });
            }
        }

        var extraPills = new List<(string Txt, Color Fill)>();
        if (isStealth) extraPills.Add(("隐", new Color("C4B5FD")));
        if (isDeathtouch) extraPills.Add(("死", new Color("34D399")));
        if (isSpellproof) extraPills.Add(("免", new Color("38BDF8")));
        if (multiStrike > 1) extraPills.Add(($"×{multiStrike}", new Color("FB923C")));

        if (extraPills.Count > 0)
        {
            int showCnt = Math.Min(3, extraPills.Count);
            float stepX = 0.44f;
            float centerShiftX = (hasShield ? -0.20f : 0f) + (isFrozen ? +0.20f : 0f);
            float startX = centerShiftX - (showCnt - 1) * stepX * 0.5f;
            for (int i = 0; i < showCnt; i++)
            {
                var (txt, fill) = extraPills[i];
                AddPopDiscBadge(
                    standee,
                    txt,
                    new Vector3(startX + i * stepX, +standeeH * 0.39f, slabT * 0.5f + 0.055f),
                    radius: 0.22f,
                    fillColor: fill,
                    textColor: StudioMaterials.InkBlack,
                    outlineColor: StudioMaterials.InkBlack,
                    outlineSize: 0);
            }
        }

        int atk = overrideAtk ?? card.Attack ?? 0;
        int hp = overrideHp ?? card.Health ?? 0;
        var badgeRigL = new Node3D { Position = new Vector3(-0.49f, baseH + 0.17f, baseD * 0.42f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        var badgeRigR = new Node3D { Position = new Vector3(+0.49f, baseH + 0.17f, baseD * 0.42f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(badgeRigL);
        root.AddChild(badgeRigR);

        if (isLifesteal)
        {
            AddPopHeartBadge(badgeRigL, atk.ToString(), new Vector3(0f, 0.03f, 0.01f), width: 0.68f, height: 0.64f,
                fillColor: new Color("9333EA"), textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);
        }
        else
        {
            AddPopPillBadge(badgeRigL, atk.ToString(), Vector3.Zero, 0.58f, 0.38f,
                fillColor: StudioMaterials.PopYellow, textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
        }
        AddPopPillBadge(badgeRigR, hp.ToString(), Vector3.Zero, 0.58f, 0.38f,
            fillColor: StudioMaterials.PopRed, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);

        AttachPickArea(root, card, new Vector3(baseW, standeeH + baseH, baseD + 0.2f), new Vector3(0f, (standeeH + baseH) * 0.5f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity);
        return root;
    }

    public static Node3D CreateHeroStandee(
        HeroDef hero,
        Color teamColor,
        bool enableRefraction,
        int armor = 0,
        string? fallbackArtPath = null,
        int entityId = 0,
        int? currentHp = null,
        bool isHighlightedTarget = false)
    {
        var root = new Node3D { Name = $"Hero_{hero.Id}_{entityId}" };
        AddContactShadow(root, new Vector2(2.45f, 2.25f));

        const float radius = 1.04f, baseH = 0.12f;
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius + 0.04f, Height = baseH, RadialSegments = 40 },
            Position = new Vector3(0f, baseH * 0.5f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.50f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = radius - 0.05f, OuterRadius = radius + (isHighlightedTarget ? 0.065f : 0.028f), Rings = 40, RingSegments = 14 },
            Position = new Vector3(0f, baseH * 0.88f, 0f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(isHighlightedTarget ? StudioMaterials.PopYellow : teamColor),
        });

        // 英雄形象改为平铺镶嵌于底座正上方（-90° 平放亚克力砖），彻底消除对上方英雄技能按钮的遮挡
        const float sq = 1.40f, slabT = 0.082f;
        string artPath = ResourceLoader.Exists(hero.Art) ? hero.Art : (fallbackArtPath ?? hero.Art);
        var flatPortrait = CreateSquareAcrylicBlock(artPath, Rarity.Legendary, sq, slabT, enableRefraction);
        flatPortrait.Position = new Vector3(0f, baseH + slabT * 0.5f + 0.010f, 0f);
        flatPortrait.RotationDegrees = new Vector3(-90f, 0f, 0f);
        root.AddChild(flatPortrait);

        int hpVal = currentHp ?? hero.Health;
        var hpRig = new Node3D { Position = new Vector3(+1.06f, baseH + 0.18f, 0.20f), RotationDegrees = new Vector3(-50f, 0f, 0f) };
        root.AddChild(hpRig);
        AddPopDiscBadge(hpRig, hpVal.ToString(), Vector3.Zero, radius: 0.30f,
            fillColor: StudioMaterials.PopRed, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);

        if (armor > 0)
        {
            var armorRig = new Node3D { Position = new Vector3(-1.06f, baseH + 0.18f, 0.20f), RotationDegrees = new Vector3(-50f, 0f, 0f) };
            root.AddChild(armorRig);
            AddPopDiscBadge(armorRig, armor.ToString(), Vector3.Zero, radius: 0.27f,
                fillColor: new Color("DCE6F2"), textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
        }

        string powerCostTag = hero.HeroPower.Passive ? "被动" : $"{hero.HeroPower.Cost}费";
        var pseudoCard = new CardDef
        {
            Id = hero.Id,
            Name = hero.Name,
            Type = CardType.Hero,
            Rarity = Rarity.Legendary,
            Cost = hero.HeroPower.Cost,
            Text = $"{hero.HeroPower.Name}（{powerCostTag}）：{hero.HeroPower.Text}",
        };
        AttachPickArea(root, pseudoCard, new Vector3(radius * 2.25f, 0.36f, radius * 2.0f), new Vector3(0f, 0.18f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity);
        return root;
    }

    public static Node3D CreateHeroPowerToken(HeroDef hero, int seat, bool usable, bool usedThisTurn)
    {
        var root = new Node3D { Name = $"HeroPower_{seat}" };
        AddContactShadow(root, new Vector2(1.15f, 1.15f));

        bool isPassive = hero.HeroPower.Passive;
        Color rimCol = isPassive
            ? (!usedThisTurn ? StudioMaterials.PopGreen : new Color("3A4158"))
            : (usable ? StudioMaterials.PopYellow : new Color("3A4158"));
        Color coreCol = usedThisTurn ? new Color("252A38") : new Color("1D2436");

        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.50f, BottomRadius = 0.53f, Height = 0.11f, RadialSegments = 32 },
            Position = new Vector3(0f, 0.055f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(coreCol, 0.45f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.45f, OuterRadius = 0.52f, Rings = 32, RingSegments = 12 },
            Position = new Vector3(0f, 0.10f, 0f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(rimCol),
        });

        if (!usedThisTurn)
        {
            var rig = new Node3D { Position = new Vector3(0f, 0.16f, 0f), RotationDegrees = new Vector3(-52f, 0f, 0f) };
            root.AddChild(rig);
            if (isPassive)
            {
                AddPopDiscBadge(rig, "运", Vector3.Zero, radius: 0.23f,
                    fillColor: StudioMaterials.PopGreen, textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
            }
            else
            {
                AddPopDiscBadge(rig, hero.HeroPower.Cost.ToString(), Vector3.Zero, radius: 0.23f,
                    fillColor: StudioMaterials.PopBlue, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 6);
            }
        }

        var pseudo = new CardDef
        {
            Id = $"{hero.Id}_HP",
            Name = $"{(isPassive ? "被动技能" : "英雄技能")} · {hero.HeroPower.Name}",
            Type = CardType.Spell,
            SpellKind = SpellKind.Normal,
            Cost = hero.HeroPower.Cost,
            Text = hero.HeroPower.Text,
        };
        AttachPickArea(root, pseudo, new Vector3(1.20f, 0.42f, 1.20f), new Vector3(0f, 0.14f, 0f), entityId: seat, pickKind: PickTargetKind.HeroPower);
        return root;
    }

    public static Node3D CreateTrapTile(CardDef trapCard, Color teamColor, bool showOwnerArt = false, int entityId = 0, bool isHighlightedTarget = false)
    {
        var root = new Node3D { Name = $"Trap_{trapCard.Id}_{entityId}" };

        if (isHighlightedTarget)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.CreateSlotTray(1.26f, 1.26f, rimWidth: 0.085f, height: 0.038f, cornerRadius: 0.13f),
                Position = new Vector3(0f, 0.025f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow),
            });
        }

        Texture2D? ownerTex = showOwnerArt && !string.IsNullOrEmpty(trapCard.Art) ? LoadCardArt(trapCard.Art) : null;
        Material faceMat = ownerTex != null
            ? StudioMaterials.CreateSquareArtMaterial(ownerTex, new Color("2B223C"))
            : StudioMaterials.CreatePopCardBackMaterial(StudioMaterials.TeamBMagenta, StudioMaterials.PopYellow);

        var printFace = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.98f, 0.98f) },
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.052f, 0f),
            MaterialOverride = faceMat,
        };
        root.AddChild(printFace);

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(1.08f, 1.08f, 0.072f, cornerRadius: 0.09f, bevel: 0.014f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.045f, 0f),
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(false));
        shell.SetSurfaceOverrideMaterial(1, isHighlightedTarget
            ? StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow)
            : StudioMaterials.CreateAcrylicEdge(showOwnerArt ? Rarity.Rare : Rarity.Epic));
        root.AddChild(shell);

        // 己方盖放陷阱右上角保留醒目「陷」圆标，既能一眼辨认具体卡图，又能与直立护符清晰区分
        if (showOwnerArt)
        {
            var badgeRig = new Node3D { Position = new Vector3(+0.42f, 0.14f, -0.42f), RotationDegrees = new Vector3(-52f, 0f, 0f) };
            root.AddChild(badgeRig);
            AddPopDiscBadge(badgeRig, "陷", Vector3.Zero, radius: 0.19f,
                fillColor: StudioMaterials.TeamBMagenta, textColor: Colors.White, outlineColor: StudioMaterials.InkBlack, outlineSize: 5);
        }

        AttachPickArea(root, trapCard, new Vector3(1.18f, 0.28f, 1.18f), new Vector3(0f, 0.10f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity);
        return root;
    }

    public static Node3D CreateAmuletStandee(CardDef amuletCard, Color teamColor, bool enableRefraction, int? currentDurability = null, int entityId = 0, bool isHighlightedTarget = false)
    {
        var root = new Node3D { Name = $"Amulet_{amuletCard.Id}_{entityId}" };
        AddContactShadow(root, new Vector2(1.35f, 1.05f));

        const float baseW = 1.16f, baseD = 0.80f, baseH = 0.11f;
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: 0.14f, bevel: 0.020f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.52f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(isHighlightedTarget ? StudioMaterials.PopYellow : teamColor));
        root.AddChild(pedestal);

        if (isHighlightedTarget)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.CreateSlotTray(1.32f, 1.02f, rimWidth: 0.075f, height: 0.036f, cornerRadius: 0.15f),
                Position = new Vector3(0f, 0.025f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow),
            });
        }

        const float sq = 0.96f, slabT = 0.082f;
        var standee = CreateSquareAcrylicBlock(amuletCard.Art, amuletCard.Rarity, sq, slabT, enableRefraction);
        standee.Position = new Vector3(0f, baseH + sq * 0.40f, -0.06f);
        standee.RotationDegrees = new Vector3(-30f, 0f, 0f);
        root.AddChild(standee);

        int maxDur = Math.Max(1, amuletCard.Durability ?? 1);
        int curDur = Math.Clamp(currentDurability ?? maxDur, 0, maxDur);
        float spacing = 0.24f;
        float startX = -(maxDur - 1) * spacing * 0.5f;
        var activeMat = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow);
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

        AttachPickArea(root, amuletCard, new Vector3(baseW + 0.12f, sq + baseH, baseD + 0.12f), new Vector3(0f, (sq + baseH) * 0.5f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity);
        return root;
    }

    public static Node3D CreateCardStack(int cardCount, int seat = 0, bool attachPickArea = false)
    {
        var root = new Node3D { Name = $"CardStack_{seat}" };
        AddContactShadow(root, new Vector2(1.75f, 1.75f));
        Color teamAccent = seat == 0 ? StudioMaterials.TeamACyan : StudioMaterials.TeamBMagenta;

        // 牌库常驻底座托盘（即使抽空疲劳为 0 张也清晰标示牌库区与剩余数量）
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateSlotTray(1.48f, 1.48f, rimWidth: 0.060f, height: 0.028f, cornerRadius: 0.15f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(cardCount == 0 ? StudioMaterials.PopRed : teamAccent),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(1.34f, 1.34f, 0.016f, cornerRadius: 0.12f, bevel: 0.003f, cornerSegments: 4),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.008f, 0f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        float topY = 0.036f;
        if (cardCount > 0)
        {
            int visibleSlices = Math.Clamp((cardCount + 2) / 3, 1, 10);
            var slabMesh = AcrylicSlabMesh.Create(1.34f, 1.34f, 0.054f, cornerRadius: 0.09f, bevel: 0.012f);
            var clearFace = StudioMaterials.CreateClearAcrylicFace(false);
            var edgeMat = StudioMaterials.CreateAcrylicEdge(seat == 0 ? Rarity.Rare : Rarity.Epic);
            var popBackMat = StudioMaterials.CreatePopCardBackMaterial(teamAccent, StudioMaterials.PopYellow);
            var innerQuad = new QuadMesh { Size = new Vector2(1.22f, 1.22f) };

            for (int i = 0; i < visibleSlices; i++)
            {
                float y = 0.034f + i * 0.060f;
                float yaw = (i % 2 == 0) ? 0.8f : -0.7f;
                topY = y + 0.042f;

                root.AddChild(new MeshInstance3D
                {
                    Mesh = innerQuad,
                    RotationDegrees = new Vector3(-90f, yaw, 0f),
                    Position = new Vector3(0f, y + 0.008f, 0f),
                    MaterialOverride = popBackMat,
                });

                var slice = new MeshInstance3D
                {
                    Mesh = slabMesh,
                    RotationDegrees = new Vector3(-90f, yaw, 0f),
                    Position = new Vector3(0f, y, 0f),
                };
                slice.SetSurfaceOverrideMaterial(0, clearFace);
                slice.SetSurfaceOverrideMaterial(1, edgeMat);
                root.AddChild(slice);
            }
        }

        // 直观醒目的迎镜头余牌数大号胶囊徽章（0 张红底疲劳警示、≤5 张亮黄预警、常规阵营色高反差）
        Color badgeFill = cardCount == 0
            ? StudioMaterials.PopRed
            : cardCount <= 5
                ? StudioMaterials.PopYellow
                : teamAccent;
        Color badgeText = (cardCount == 0 || (cardCount > 5 && seat != 0))
            ? Colors.White
            : StudioMaterials.InkBlack;
        int outlineSz = badgeText == Colors.White ? 6 : 0;

        var countRig = new Node3D
        {
            Position = new Vector3(0f, topY + 0.16f, 0.34f),
            RotationDegrees = new Vector3(-52f, 0f, 0f),
        };
        root.AddChild(countRig);
        AddPopPillBadge(countRig, cardCount.ToString(), Vector3.Zero, 0.88f, 0.44f,
            fillColor: badgeFill, textColor: badgeText, outlineColor: StudioMaterials.InkBlack, outlineSize: outlineSz);

        if (attachPickArea)
        {
            string who = seat == 0 ? "我方牌库" : "敌方牌库";
            var pseudo = new CardDef
            {
                Id = $"DECK_{seat}",
                Name = $"{who}（剩余 {cardCount} 张）",
                Type = CardType.Spell,
                Text = cardCount > 0 ? "每回合开始抽一张牌。" : "牌库已空！每次抽牌将受到递增的疲劳伤害。",
            };
            AttachPickArea(root, pseudo, new Vector3(1.65f, 0.95f, 1.65f), new Vector3(0f, 0.35f, 0f), entityId: seat, pickKind: PickTargetKind.DeckInfo);
        }

        return root;
    }

    /// <summary>可点击查看的墓地底座与阵亡卡砖叠放（外部不挂文字角标，保持桌面极简清爽）。</summary>
    public static Node3D CreateGraveyardActor(int seat, int cardCount, string? topCardArt = null)
    {
        var root = new Node3D { Name = $"Graveyard_{seat}" };
        Color accent = seat == 0 ? new Color("9B59FF") : StudioMaterials.TeamBMagenta;

        // 深墨黑墓地托盘 + 紫色荧光外圈
        var tray = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateSlotTray(1.48f, 1.48f, rimWidth: 0.065f, height: 0.030f, cornerRadius: 0.16f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(accent),
        };
        root.AddChild(tray);

        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(1.34f, 1.34f, 0.016f, cornerRadius: 0.12f, bevel: 0.003f, cornerSegments: 4),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.008f, 0f),
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        if (cardCount == 0)
        {
            // 空墓地内嵌极简暗紫菱形刻纹，不显示任何文字角标
            var emblemMat = StudioMaterials.CreatePopBadgeFill(new Color("4C3378"));
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.46f, 0.46f, 0.014f, cornerRadius: 0.08f, bevel: 0.003f, cornerSegments: 4),
                RotationDegrees = new Vector3(-90f, 45f, 0f),
                Position = new Vector3(0f, 0.020f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = emblemMat,
            });
        }
        else
        {
            int slices = Math.Clamp((cardCount + 1) / 2, 1, 6);
            var slabMesh = AcrylicSlabMesh.Create(1.24f, 1.24f, 0.048f, cornerRadius: 0.08f, bevel: 0.010f);
            var edgeMat = StudioMaterials.CreateAcrylicEdge(Rarity.Epic);
            var clearFace = StudioMaterials.CreateClearAcrylicFace(false);
            var tex = topCardArt != null ? LoadCardArt(topCardArt) : null;
            var topPrintMat = StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B223C"));

            for (int i = 0; i < slices; i++)
            {
                float y = 0.036f + i * 0.054f;
                if (i == slices - 1 && tex != null)
                {
                    root.AddChild(new MeshInstance3D
                    {
                        Mesh = new QuadMesh { Size = new Vector2(1.12f, 1.12f) },
                        RotationDegrees = new Vector3(-90f, 0f, 0f),
                        Position = new Vector3(0f, y + 0.008f, 0f),
                        MaterialOverride = topPrintMat,
                    });
                }
                var slice = new MeshInstance3D
                {
                    Mesh = slabMesh,
                    RotationDegrees = new Vector3(-90f, i % 2 == 0 ? 1.5f : -1.2f, 0f),
                    Position = new Vector3(0f, y, 0f),
                };
                slice.SetSurfaceOverrideMaterial(0, clearFace);
                slice.SetSurfaceOverrideMaterial(1, edgeMat);
                root.AddChild(slice);
            }
        }

        string title = seat == 0 ? "我方墓地" : "敌方墓地";
        var pseudo = new CardDef
        {
            Id = $"GRAVE_{seat}",
            Name = $"{title}（{cardCount} 张）",
            Type = CardType.Spell,
            Text = "点击展开查看本局墓地中的全部随从与法术。",
        };
        AttachPickArea(root, pseudo, new Vector3(1.60f, 0.8f, 1.60f), new Vector3(0f, 0.25f, 0f), entityId: seat, pickKind: PickTargetKind.GraveyardZone);
        return root;
    }

    // ======================== 内部高对比几何与徽章构建器 ========================

    private static Node3D CreateSquareAcrylicBlock(string artPath, Rarity rarity, float squareSize, float thickness, bool enableRefraction, bool isStealth = false)
    {
        var root = new Node3D();
        var tex = LoadCardArt(artPath);
        float innerBorder = squareSize - 0.09f;
        float artSize = squareSize - 0.15f;

        Color rarityFrameCol = rarity switch
        {
            Rarity.Rare => StudioMaterials.RarityRare,
            Rarity.Epic => StudioMaterials.RarityEpic,
            Rarity.Legendary => StudioMaterials.RarityLegendary,
            _ => new Color("CBD5E1"),
        };
        float framePad = rarity == Rarity.Common ? 0.030f : 0.058f;

        // 各层相隔 10mm，完全杜绝共面深度闪烁；潜行时整个立牌变为半透明虚影
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(innerBorder, innerBorder) },
            Position = new Vector3(0f, 0f, -0.006f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(new Color("0E1324"), 0.34f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + framePad, artSize + framePad) },
            Position = new Vector3(0f, 0f, +0.004f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(rarityFrameCol, 0.44f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(rarityFrameCol),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, artSize) },
            Position = new Vector3(0f, 0f, +0.014f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245"), tint: new Color(0.84f, 0.88f, 1.0f), alpha: 0.44f, renderPriority: 1)
                : StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(innerBorder, innerBorder) },
            Position = new Vector3(0f, 0f, -0.016f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(new Color("0E1324"), 0.34f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(squareSize, squareSize, thickness, cornerRadius: 0.095f, bevel: 0.016f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(enableRefraction && !isStealth, renderPriority: isStealth ? 2 : 1));
        shell.SetSurfaceOverrideMaterial(1, isStealth ? StudioMaterials.CreateTranslucentAcrylicEdge(rarity, 0.42f) : StudioMaterials.CreateAcrylicEdge(rarity));
        root.AddChild(shell);

        // 场上立牌下沿中央镶嵌稀有度宝石（排除伪英雄卡面外，随从与护符立牌清晰展现稀有度）
        if (squareSize < 1.39f)
            AddRarityGem3D(root, rarity, new Vector3(0f, -squareSize * 0.43f, thickness * 0.5f + 0.022f), scale: 0.88f);

        return root;
    }

    /// <summary>生成「守护」专用盾牌轮廓亚克力立牌（卡图、边框、背板、透明外罩均严格贴合盾形）。</summary>
    private static Node3D CreateShieldAcrylicBlock(string artPath, Rarity rarity, float width, float height, float thickness, bool enableRefraction, bool isStealth = false)
    {
        var root = new Node3D();
        var tex = LoadCardArt(artPath);
        float backW = width - 0.08f, backH = height - 0.08f;
        float framePad = rarity == Rarity.Common ? 0.055f : 0.085f;
        float artW = width - 0.22f, artH = height - 0.22f;

        Color rarityFrameCol = rarity switch
        {
            Rarity.Rare => StudioMaterials.RarityRare,
            Rarity.Epic => StudioMaterials.RarityEpic,
            Rarity.Legendary => StudioMaterials.RarityLegendary,
            _ => new Color("CBD5E1"),
        };

        var backMesh = AcrylicSlabMesh.CreateShieldFace(backW, backH);
        var frameMesh = AcrylicSlabMesh.CreateShieldFace(artW + framePad, artH + framePad);
        var artMesh = AcrylicSlabMesh.CreateShieldFace(artW, artH);

        root.AddChild(new MeshInstance3D
        {
            Mesh = backMesh,
            Position = new Vector3(0f, 0f, -0.006f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(new Color("0E1324"), 0.34f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = frameMesh,
            Position = new Vector3(0f, 0f, +0.004f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(rarityFrameCol, 0.44f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(rarityFrameCol),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = artMesh,
            Position = new Vector3(0f, 0f, +0.014f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245"), tint: new Color(0.84f, 0.88f, 1.0f), alpha: 0.44f, renderPriority: 1)
                : StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = backMesh,
            Position = new Vector3(0f, 0f, -0.016f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(new Color("0E1324"), 0.34f, renderPriority: 0)
                : StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateShield(width, height, thickness, bevel: 0.018f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(enableRefraction && !isStealth, renderPriority: isStealth ? 2 : 1));
        shell.SetSurfaceOverrideMaterial(1, isStealth ? StudioMaterials.CreateTranslucentAcrylicEdge(rarity, 0.42f) : StudioMaterials.CreateAcrylicEdge(rarity));
        root.AddChild(shell);

        AddRarityGem3D(root, rarity, new Vector3(0f, -height * 0.37f, thickness * 0.5f + 0.022f), scale: 0.86f);
        return root;
    }

    private static void AddRarityGem3D(Node3D parent, Rarity rarity, Vector3 pos, float scale = 1.0f)
    {
        var holder = new Node3D { Position = pos, Scale = Vector3.One * scale };
        parent.AddChild(holder);

        Color gemCol = StudioMaterials.GetRarityColor(rarity);
        if (rarity == Rarity.Common)
        {
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.11f, BottomRadius = 0.11f, Height = 0.028f, RadialSegments = 18 },
                RotationDegrees = new Vector3(90f, 0f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
            });
            holder.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.072f, BottomRadius = 0.072f, Height = 0.036f, RadialSegments = 18 },
                RotationDegrees = new Vector3(90f, 0f, 0f),
                Position = new Vector3(0f, 0f, 0.006f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(gemCol),
            });
            return;
        }

        float outerSz = rarity == Rarity.Legendary ? 0.24f : 0.20f;
        float innerSz = rarity == Rarity.Legendary ? 0.165f : 0.135f;
        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(outerSz, outerSz, 0.030f, cornerRadius: 0.035f, bevel: 0.005f, cornerSegments: 3),
            RotationDegrees = new Vector3(0f, 0f, 45f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });
        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(innerSz, innerSz, 0.040f, cornerRadius: 0.025f, bevel: 0.005f, cornerSegments: 3),
            RotationDegrees = new Vector3(0f, 0f, 45f),
            Position = new Vector3(0f, 0f, 0.007f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(gemCol),
        });
        if (rarity == Rarity.Legendary)
        {
            // 传说额外镶嵌亮白星芒内芯 + 横向金翼点缀，一眼识别王牌传说
            holder.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.075f, 0.075f, 0.048f, cornerRadius: 0.015f, bevel: 0.003f, cornerSegments: 3),
                RotationDegrees = new Vector3(0f, 0f, 45f),
                Position = new Vector3(0f, 0f, 0.013f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(Colors.White),
            });
        }
    }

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

        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = 0.036f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius * 0.82f, BottomRadius = radius * 0.82f, Height = 0.048f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            Position = new Vector3(0f, 0f, 0.008f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor),
        });

        AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.038f), radius * 1.18f, textColor, outlineColor, outlineSize);
    }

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
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        };
        holder.AddChild(bezel);

        var core = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width - 0.075f, height - 0.075f, 0.046f, cornerRadius: Math.Max(0.03f, cr - 0.035f), bevel: 0.005f, cornerSegments: 5),
            Position = new Vector3(0f, 0f, 0.008f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor),
        };
        holder.AddChild(core);

        AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.038f), height * 0.76f, textColor, outlineColor, outlineSize);
    }

    /// <summary>「汲取」专属 3D 立体紫色心形攻击力徽章。</summary>
    private static void AddPopHeartBadge(
        Node3D parent,
        string text,
        Vector3 pos,
        float width,
        float height,
        Color fillColor,
        Color textColor,
        Color outlineColor,
        int outlineSize = 6)
    {
        var holder = new Node3D { Position = pos };
        parent.AddChild(holder);

        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateHeart(width, height, 0.036f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });
        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateHeart(width * 0.84f, height * 0.84f, 0.048f),
            Position = new Vector3(0f, 0f, 0.008f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor),
        });

        AddCrispNumberLabel(holder, text, new Vector3(0f, height * 0.04f, 0.040f), height * 0.48f, textColor, outlineColor, outlineSize);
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
        bool hasCjk = false;
        foreach (char ch in text)
        {
            if (ch >= '\u4E00') { hasCjk = true; break; }
        }
        var label = new Label3D
        {
            Font = hasCjk ? CjkBadgeFont : HeavyFont,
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
            Position = new Vector3(0f, 0.008f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _sharedContactShadow,
        });
    }

    private static void AttachPickArea(
        Node3D parent,
        CardDef? card,
        Vector3 boxSize,
        Vector3 offset,
        int entityId = 0,
        PickTargetKind pickKind = PickTargetKind.BoardEntity,
        int slotIndex = -1)
    {
        var area = new CardPickArea3D
        {
            Card = card,
            EntityId = entityId,
            Kind = pickKind,
            SlotIndex = slotIndex,
            InputRayPickable = true,
        };
        area.AddChild(new CollisionShape3D
        {
            Position = offset,
            Shape = new BoxShape3D { Size = boxSize },
        });
        parent.AddChild(area);
    }

    public static void AttachSlotPickArea(Node3D slotNode, PickTargetKind kind, int slotIndex, Vector3 size)
    {
        AttachPickArea(slotNode, null, size, new Vector3(0f, 0.1f, 0f), entityId: 0, pickKind: kind, slotIndex: slotIndex);
    }
}

public enum PickTargetKind
{
    BoardEntity,
    HandCard,
    HeroPower,
    FriendlyMinionSlot,
    FriendlySpellSlot,
    FriendlyDeckTrade,
    DeckInfo,
    GraveyardZone,
    ExtraDeckZone,
}

public sealed partial class CardPickArea3D : Area3D
{
    public CardDef? Card { get; set; }
    public int EntityId { get; set; }
    public PickTargetKind Kind { get; set; }
    public int SlotIndex { get; set; } = -1;
}
