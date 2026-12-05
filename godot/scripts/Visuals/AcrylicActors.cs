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
    private static readonly Dictionary<string, Texture2D?> ReplayArtCache = new(StringComparer.Ordinal);
    private static IReadOnlyDictionary<string, byte[]>? _replayArtwork;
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
        if (_replayArtwork != null)
        {
            if (ReplayArtCache.TryGetValue(resPath, out var snapshot)) return snapshot;
            if (!_replayArtwork.TryGetValue(resPath, out var bytes)) return null;

            snapshot = ReplayArtwork.Load(bytes);
            ReplayArtCache[resPath] = snapshot;
            return snapshot;
        }
        if (ArtCache.TryGetValue(resPath, out var cached)) return cached;

        Texture2D? tex = null;
        if (ResourceLoader.Exists(resPath))
            tex = GD.Load<Texture2D>(resPath);

        if (tex == null && Godot.FileAccess.FileExists(resPath))
        {
            // Keep File 卡图以原始文件保存在 PCK 中，直接从 res:// 解码。
            using var image = new Image();
            if (image.Load(resPath) == Error.Ok)
                tex = ImageTexture.CreateFromImage(image);
        }

        ArtCache[resPath] = tex;
        return tex;
    }

    public static void SetReplayArtwork(IReadOnlyDictionary<string, byte[]>? artwork)
    {
        _replayArtwork = artwork;
        ReplayArtCache.Clear();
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
        bool isEchoCopy = false,
        bool forceTaunt = false)
    {
        // 拍立得收藏级亚克力卡砖比例：上方严格无遮挡 1:1 正方形插画视窗 + 下方独立精雕属性铭牌舱
        const float w = 1.52f, h = 2.02f, t = 0.086f;
        const float artSize = 1.32f;
        const float artCenterY = 0.25f;      // 正方形卡图严格占据 Y ∈ [-0.41, +0.91]
        const float footerCenterY = -0.71f;  // 底部铭牌舱位于 Y ∈ [-0.88, -0.54]，斜视也绝不遮挡正方形插画！

        var root = new Node3D { Name = $"HandSlab_{card.Id}_{entityId}" };

        if (isSelected || isPlayable)
        {
            var glowCol = isSelected
                ? StudioMaterials.PopYellow
                : (isEchoCopy ? new Color("38BDF8") : StudioMaterials.TeamACyan);
            var halo = new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(w + (isSelected ? 0.12f : 0.06f), h + (isSelected ? 0.12f : 0.06f), 0.020f, cornerRadius: 0.11f, bevel: 0.005f),
                Position = new Vector3(0f, 0f, -t * 0.5f - 0.016f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            var haloMat = StudioMaterials.CreatePopBadgeFill(glowCol);
            halo.SetSurfaceOverrideMaterial(0, haloMat);
            halo.SetSurfaceOverrideMaterial(1, haloMat);
            root.AddChild(halo);
        }

        // 缎面深曜石内胆底板（带真实 PBR 微反光质感，回响复制牌转为深海灵体蓝）
        var matCardBacking = isEchoCopy
            ? StudioMaterials.CreateAnodizedMetal(new Color("1346A8"), 0.18f)
            : StudioMaterials.CreateMatteResin(new Color("111726"), 0.36f);
        var backingMesh = new QuadMesh { Size = new Vector2(w - 0.07f, h - 0.07f) };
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
                Rarity.Mythic => StudioMaterials.RarityMythic,
                _ => new Color("94A3B8"),
            };

        // 1:1 正方形插画外层阳极氧化金属镶框 + 内层亮银/亮金细线衬边
        var metalRimMat = StudioMaterials.CreateAnodizedMetal(rarityFrameCol, card.Rarity == Rarity.Common ? 0.03f : 0.16f);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + 0.062f, artSize + 0.062f) },
            Position = new Vector3(0f, artCenterY, +0.002f),
            MaterialOverride = metalRimMat,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + 0.018f, artSize + 0.018f) },
            Position = new Vector3(0f, artCenterY, +0.008f),
            MaterialOverride = StudioMaterials.CreateMatteResin(new Color("090D16"), 0.30f),
        });

        var tex = LoadCardArt(card.Art) ?? (card.Rarity == Rarity.Mythic ? StudioMaterials.GetMythicPlaceholderTexture() : null);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, artSize) },
            Position = new Vector3(0f, artCenterY, +0.014f),
            MaterialOverride = isEchoCopy
                ? StudioMaterials.CreateSquareArtMaterial(tex, new Color("1D4ED8"), tint: new Color(0.28f, 0.66f, 1.0f))
                : StudioMaterials.CreateSquareArtMaterial(tex, new Color("2B3245")),
        });

        // 卡图外下方精雕铭牌托槽与分隔金属细线
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize, 0.018f) },
            Position = new Vector3(0f, -0.465f, +0.008f),
            MaterialOverride = metalRimMat,
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(artSize + 0.02f, 0.34f, 0.012f, cornerRadius: 0.07f, bevel: 0.003f, cornerSegments: 4),
            Position = new Vector3(0f, footerCenterY, +0.004f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreateMatteResin(isEchoCopy ? new Color("0E3278") : new Color("0B101D"), 0.42f),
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
            Mesh = AcrylicSlabMesh.Create(w, h, t, cornerRadius: 0.088f, bevel: 0.015f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, isEchoCopy ? StudioMaterials.CreateEchoBlueFace(enableRefraction) : StudioMaterials.CreateClearAcrylicFace(enableRefraction));
        shell.SetSurfaceOverrideMaterial(1, isEchoCopy ? StudioMaterials.CreateEchoBlueEdge() : StudioMaterials.CreateAcrylicEdge(card.Rarity));
        root.AddChild(shell);

        // 紧贴亚克力前表层镶嵌精致八角/圆形法力晶章与攻血铭牌（彻底消除悬浮贴纸视差遮挡）
        float badgeZ = t * 0.5f + 0.010f;
        int shownCost = overrideCost ?? card.Cost;
        Color costFill = shownCost < card.Cost
            ? new Color("10B981")
            : shownCost > card.Cost ? new Color("EF4444") : new Color("0284C7");

        AddPopDiscBadge(
            root,
            shownCost.ToString(),
            new Vector3(-0.49f, +0.74f, badgeZ),
            radius: 0.215f,
            fillColor: costFill,
            textColor: Colors.White,
            outlineColor: StudioMaterials.InkBlack,
            outlineSize: 5,
            rimColor: rarityFrameCol);

        // 手牌上的动态关键词（如太古的白石给青眼牌贴的守护）没有卡面文字，用角标提示
        if (forceTaunt)
        {
            AddPopPillBadge(
                root,
                "守",
                new Vector3(+0.47f, +0.74f, badgeZ),
                width: 0.34f, height: 0.28f,
                fillColor: StudioMaterials.PopYellow,
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);
        }

        if (card.Type == CardType.Minion || card.IsEquipment)
        {
            int shownAtk = overrideAtk ?? card.Attack ?? 0;
            int shownHp = overrideHp ?? (card.IsEquipment ? card.Durability ?? 0 : card.Health ?? 0);
            AddPopPillBadge(
                root,
                shownAtk.ToString(),
                new Vector3(-0.44f, footerCenterY, badgeZ),
                width: 0.45f, height: 0.29f,
                fillColor: new Color("F59E0B"),
                textColor: StudioMaterials.InkBlack,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 0);

            AddPopPillBadge(
                root,
                shownHp.ToString(),
                new Vector3(+0.44f, footerCenterY, badgeZ),
                width: 0.45f, height: 0.29f,
                fillColor: card.IsEquipment ? StudioMaterials.IceCyan : new Color("E11D48"),
                textColor: card.IsEquipment ? StudioMaterials.InkBlack : Colors.White,
                outlineColor: StudioMaterials.InkBlack,
                outlineSize: 5);
        }
        else
        {
            Color tagCol = card.SpellKind switch
            {
                SpellKind.Trap => StudioMaterials.TeamBMagenta,
                SpellKind.Amulet => StudioMaterials.TeamACyan,
                _ => new Color("10B981"),
            };
            var spellBarMat = StudioMaterials.CreateAnodizedMetal(tagCol, 0.20f);
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.36f, 0.075f, 0.020f, cornerRadius: 0.03f, bevel: 0.004f, cornerSegments: 4),
                Position = new Vector3(-0.38f, footerCenterY, badgeZ - 0.004f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = spellBarMat,
            });
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.36f, 0.075f, 0.020f, cornerRadius: 0.03f, bevel: 0.004f, cornerSegments: 4),
                Position = new Vector3(+0.38f, footerCenterY, badgeZ - 0.004f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = spellBarMat,
            });
        }

        // 铭牌舱正中央镶嵌精致切面稀有度宝石
        AddRarityGem3D(root, card.Rarity, new Vector3(0f, footerCenterY, badgeZ + 0.006f), scale: 0.88f);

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
        bool canActRush = false,
        bool isHighlightedTarget = false,
        bool isStealth = false,
        bool isSpellproof = false,
        bool isDeathtouch = false,
        bool isLifesteal = false,
        int multiStrike = 1,
        bool isDormant = false)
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
            : isDormant ? new Color("64748B")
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

        // 可攻击状态：普通可攻击为弱绿光圈，突袭当回合可攻击为弱黄光圈
        if (canAct || canActRush)
            AddReadyGlowRing(root, canActRush ? StudioMaterials.PopYellow : StudioMaterials.PopGreen);


        const float sq = 1.38f, slabT = 0.096f;
        const float shieldW = 1.48f, shieldH = 1.62f;
        float standeeH = hasTaunt ? shieldH : sq;
        var standee = hasTaunt
            ? CreateShieldAcrylicBlock(card.Art, card.Rarity, shieldW, shieldH, slabT, enableRefraction, isStealth)
            : CreateSquareAcrylicBlock(card.Art, card.Rarity, sq, slabT, enableRefraction, isStealth);
        standee.Position = new Vector3(0f, baseH + standeeH * (hasTaunt ? 0.44f : 0.43f), -0.08f);
        standee.RotationDegrees = new Vector3(-25f, 0f, 0f);
        root.AddChild(standee);

        // 休眠：整体压暗 + 顶部「休眠」铭牌（双方都无法触及）
        if (isDormant)
            AddDormantVeil(root, hasTaunt ? shieldW : sq, standeeH, baseH);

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

        AttachPickArea(root, card, new Vector3(baseW + 0.16f, standeeH + baseH, baseD + 0.34f), new Vector3(0f, (standeeH + baseH) * 0.5f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity);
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
        bool isHighlightedTarget = false,
        bool canAct = false)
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
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(isHighlightedTarget ? StudioMaterials.PopYellow : canAct ? StudioMaterials.PopGreen : teamColor),
        });

        // 英雄形象改为平铺镶嵌于底座正上方（-90° 平放亚克力砖），彻底消除对上方英雄技能按钮的遮挡
        const float sq = 1.40f, slabT = 0.082f;
        string artPath = LoadCardArt(hero.Art) != null ? hero.Art : (fallbackArtPath ?? hero.Art);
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

    public static Node3D CreateHeroPowerToken(HeroDef hero, int seat, bool usable, bool usedThisTurn, int strongLuckCharges = 0)
    {
        var root = new Node3D { Name = $"HeroPower_{seat}" };
        AddContactShadow(root, new Vector2(1.15f, 1.15f));

        bool isPassive = hero.HeroPower.Passive;
        Color rimCol = isPassive
            ? (!usedThisTurn ? new Color("10B981") : new Color("475569"))
            : (usable ? new Color("F59E0B") : new Color("64748B"));
        Color coreCol = usedThisTurn ? new Color("1E2433") : new Color("111827");

        // 双层金属奖章式英雄技能台座（摆脱暗灰冰球感）
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.52f, BottomRadius = 0.56f, Height = 0.11f, RadialSegments = 36 },
            Position = new Vector3(0f, 0.055f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(coreCol, 0.36f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.45f, OuterRadius = 0.54f, Rings = 36, RingSegments = 14 },
            Position = new Vector3(0f, 0.105f, 0f),
            MaterialOverride = StudioMaterials.CreateAnodizedMetal(rimCol, (!usedThisTurn && (usable || isPassive)) ? 0.28f : 0.04f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.38f, BottomRadius = 0.38f, Height = 0.025f, RadialSegments = 32 },
            Position = new Vector3(0f, 0.112f, 0f),
            MaterialOverride = StudioMaterials.CreateAnodizedMetal(usedThisTurn ? new Color("334155") : new Color("1E3A8A"), 0.12f),
        });

        // 技能图标：方形贴图按内切圆裁切，直径顶到金属外环内圈（只保留外圈一道环，不再套内层小环）
        string hpIconPath = hero.HeroPower.Icon;
        if (!string.IsNullOrEmpty(hpIconPath) && LoadCardArt(hpIconPath) is { } hpIconTex)
        {
            root.AddChild(new MeshInstance3D
            {
                Mesh = new QuadMesh { Size = new Vector2(0.90f, 0.90f) },
                Position = new Vector3(0f, 0.134f, 0f),
                RotationDegrees = new Vector3(-90f, 0f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreateCircularIconMaterial(hpIconTex, new Color("0B1220")),
            });
        }

        if (!usedThisTurn)
        {
            // 费用/被动章挪到外环前缘（技能图标已放大到内圈，贴在内侧会挡住图案）
            var rig = new Node3D { Position = new Vector3(0f, 0.165f, 0.525f), RotationDegrees = new Vector3(-52f, 0f, 0f) };
            root.AddChild(rig);
            if (isPassive)
            {
                string passiveTag = hero.HeroPower.PassiveId == "StrongLuck"
                    ? (strongLuckCharges > 0 ? $"运{strongLuckCharges}" : "运")
                    : "被";
                AddPopDiscBadge(rig, passiveTag, Vector3.Zero, radius: strongLuckCharges >= 10 ? 0.21f : 0.17f,
                    fillColor: StudioMaterials.PopGreen, textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
            }
            else
            {
                AddPopDiscBadge(rig, hero.HeroPower.Cost.ToString(), Vector3.Zero, radius: 0.17f,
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
            Text = hero.HeroPower.PassiveId == "StrongLuck"
                ? $"{hero.HeroPower.Text}（剩余重掷：{strongLuckCharges} 次）"
                : hero.HeroPower.Text,
        };
        AttachPickArea(root, pseudo, new Vector3(1.20f, 0.42f, 1.20f), new Vector3(0f, 0.14f, 0f), entityId: seat, pickKind: PickTargetKind.HeroPower);
        return root;
    }

    /// <summary>
    /// 棋盘右侧 3D 立体「结束回合」实体按钮（仿炉石物理按键手感）：
    /// - 敌方回合：暗灰压下态；
    /// - 我方回合仍有可执行操作：亮金浮起态；
    /// - 我方回合无任何可执行操作（无牌可出/技能不可用/无未攻击随从）：按键变为墨绿色并环绕一圈发光呼吸绿环！
    /// </summary>
    public static Node3D CreateEndTurnButton3D(EndTurnVisualState state)
    {
        var root = new Node3D { Name = "EndTurnButton3D" };
        AddContactShadow(root, new Vector2(2.65f, 1.22f));

        bool isNoActions = state == EndTurnVisualState.PlayerNoActions;
        bool isEnemy = state == EndTurnVisualState.EnemyTurn;

        // 1. 底部深墨黑拉丝金属底座槽
        var housing = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(2.38f, 1.04f, 0.11f, cornerRadius: 0.46f, bevel: 0.022f, cornerSegments: 8),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.055f, 0f),
        };
        housing.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.42f));
        housing.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAnodizedMetal(
            isNoActions ? new Color("22C55E") : isEnemy ? new Color("475569") : StudioMaterials.PopYellow,
            isNoActions ? 0.45f : isEnemy ? 0.03f : 0.22f));
        root.AddChild(housing);

        // 2. 无可执行操作时：外围亮起一圈清晰醒目的霓虹绿光环（含外层柔光扩散圈，_Process 呼吸脉动）
        if (isNoActions)
        {
            var glowGroup = new Node3D { Name = "EndTurnGreenGlow" };
            root.AddChild(glowGroup);

            var innerGlowRim = new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.CreateSlotTray(2.60f, 1.24f, rimWidth: 0.14f, height: 0.072f, cornerRadius: 0.55f),
                Position = new Vector3(0f, 0.075f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    AlbedoColor = new Color("39FF7A"),
                },
            };
            glowGroup.AddChild(innerGlowRim);

            var outerHalo = new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.CreateSlotTray(2.90f, 1.54f, rimWidth: 0.19f, height: 0.032f, cornerRadius: 0.66f),
                Position = new Vector3(0f, 0.038f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    AlbedoColor = new Color(0.14f, 0.96f, 0.44f, 0.58f),
                },
            };
            glowGroup.AddChild(outerHalo);
        }

        // 3. 立体圆角按钮键帽（敌方回合略微下陷，我方回合弹起；无操作时呈沉稳墨绿色）
        float capY = isEnemy ? 0.115f : 0.165f;
        Color capFill = state switch
        {
            EndTurnVisualState.PlayerNoActions => new Color("0F5132"), // 浓郁墨绿色
            EndTurnVisualState.PlayerHasActions => new Color("F5B800"), // 饱满暖金黄
            _ => new Color("334155"),
        };
        Color capEmit = state switch
        {
            EndTurnVisualState.PlayerNoActions => new Color("15803D"),
            EndTurnVisualState.PlayerHasActions => new Color("FFD600"),
            _ => new Color("1E293B"),
        };
        Color capRim = state switch
        {
            EndTurnVisualState.PlayerNoActions => new Color("4ADE80"),
            EndTurnVisualState.PlayerHasActions => new Color("FEF08A"),
            _ => new Color("64748B"),
        };

        var capMat = new StandardMaterial3D
        {
            AlbedoColor = capFill,
            Metallic = isEnemy ? 0.18f : 0.16f,
            Roughness = isEnemy ? 0.46f : 0.24f,
            ClearcoatEnabled = !isEnemy,
            Clearcoat = 0.55f,
            ClearcoatRoughness = 0.18f,
            EmissionEnabled = !isEnemy,
            Emission = capEmit,
            EmissionEnergyMultiplier = isNoActions ? 0.30f : 0.36f,
        };

        var cap = new MeshInstance3D
        {
            Name = "ButtonCap",
            Mesh = AcrylicSlabMesh.Create(2.08f, 0.78f, 0.12f, cornerRadius: 0.35f, bevel: 0.025f, cornerSegments: 8),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, capY, 0f),
        };
        cap.SetSurfaceOverrideMaterial(0, capMat);
        cap.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(capRim));
        root.AddChild(cap);

        // 4. 键帽正面高清晰立体中文铭文
        string labelText = isEnemy ? "敌方回合" : "结束回合";
        Color textCol = state switch
        {
            EndTurnVisualState.PlayerNoActions => new Color("ECFDF5"),
            EndTurnVisualState.PlayerHasActions => StudioMaterials.InkBlack,
            _ => new Color("94A3B8"),
        };
        var lbl = new Label3D
        {
            Text = labelText,
            Font = HeavyFont,
            FontSize = 68,
            PixelSize = 0.0050f,
            Modulate = textCol,
            OutlineModulate = StudioMaterials.InkBlack,
            OutlineSize = state == EndTurnVisualState.PlayerHasActions ? 0 : 12,
            Billboard = BaseMaterial3D.BillboardModeEnum.Disabled,
            NoDepthTest = false,
            Shaded = false,
            Position = new Vector3(0f, capY + 0.085f, 0.01f),
            RotationDegrees = new Vector3(-84f, 0f, 0f),
            RenderPriority = 12,
        };
        root.AddChild(lbl);

        var pseudo = new CardDef
        {
            Id = "END_TURN_3D",
            Name = labelText,
            Type = CardType.Spell,
            Text = isEnemy
                ? "当前为对手回合，请等待对手结束行动。"
                : isNoActions
                    ? "当前已无任何可执行操作，点击结束回合。"
                    : "点击结束你的当前回合（仍存在可执行的出牌、技能或攻击操作）。",
        };
        AttachPickArea(root, pseudo, new Vector3(2.60f, 0.65f, 1.30f), new Vector3(0f, 0.18f, 0f), entityId: 0, pickKind: PickTargetKind.EndTurnButton);
        return root;
    }

    /// <summary>
    /// 棋盘 3D 法力水晶托盘（左侧立体切割蓝宝石法力水晶 + 右侧高对比数字牌 + 底部 10 颗实体小水晶槽位）。
    /// </summary>
    public static Node3D CreateManaCrystalActor3D(int currentMana, int maxMana, int lockedMana, bool isEnemy)
    {
        var root = new Node3D { Name = isEnemy ? "EnemyManaCrystal3D" : "PlayerManaCrystal3D" };
        float trayW = isEnemy ? 1.88f : 2.38f;
        float trayD = isEnemy ? 0.82f : 0.96f;
        AddContactShadow(root, new Vector2(trayW + 0.25f, trayD + 0.25f));

        // 1. 深邃蓝黑斜角亚克力托盘
        var baseTray = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(trayW, trayD, 0.10f, cornerRadius: 0.28f, bevel: 0.020f, cornerSegments: 6),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.050f, 0f),
        };
        baseTray.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(new Color("0D1628"), 0.36f));
        baseTray.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAnodizedMetal(
            currentMana > 0 ? StudioMaterials.TeamACyan : new Color("475569"),
            currentMana > 0 ? 0.32f : 0.04f));
        root.AddChild(baseTray);

        // 2. 左侧立体多面体切割蓝宝石主法力水晶
        float crystalX = -trayW * 0.30f;
        float crystalZ = isEnemy ? 0f : -0.08f;
        var gemNode = CreateRarityCrystalNode3D(currentMana > 0 ? Rarity.Rare : Rarity.Common, scale: isEnemy ? 1.85f : 2.15f);
        gemNode.Position = new Vector3(crystalX, 0.16f, crystalZ);
        gemNode.RotationDegrees = new Vector3(-55f, 0f, 0f);
        root.AddChild(gemNode);

        // 3. 右侧法力数字（如 6 / 10）
        string txt = $"{currentMana}/{maxMana}";
        var numLbl = new Label3D
        {
            Text = txt,
            Font = HeavyFont,
            FontSize = isEnemy ? 66 : 74,
            PixelSize = 0.0052f,
            Modulate = currentMana > 0 ? Colors.White : new Color("94A3B8"),
            OutlineModulate = StudioMaterials.InkBlack,
            OutlineSize = 14,
            Billboard = BaseMaterial3D.BillboardModeEnum.Disabled,
            Shaded = false,
            Position = new Vector3(+trayW * 0.16f, 0.145f, crystalZ + 0.02f),
            RotationDegrees = new Vector3(-78f, 0f, 0f),
            RenderPriority = 12,
        };
        root.AddChild(numLbl);

        // 4. 我方托盘前缘 10 颗微缩 3D 水晶粒（直观展示可用/已消耗/过载锁定槽位）
        if (!isEnemy)
        {
            var pipMesh = new BoxMesh { Size = new Vector3(0.14f, 0.055f, 0.14f) };
            var activeMat = StudioMaterials.CreateAnodizedMetal(StudioMaterials.TeamACyan, 0.45f);
            var spentMat = StudioMaterials.CreateMatteResin(new Color("1E293B"), 0.50f);
            var lockMat = StudioMaterials.CreateAnodizedMetal(new Color("F59E0B"), 0.35f);
            var emptyMat = StudioMaterials.CreateMatteResin(new Color("0F172A"), 0.65f);

            const float spanX = 1.96f;
            int unlockedMax = Math.Max(0, maxMana - lockedMana);
            for (int i = 0; i < 10; i++)
            {
                float px = -spanX * 0.5f + spanX * i / 9f;
                Material pm = i < currentMana ? activeMat
                    : i < unlockedMax ? spentMat
                    : i < maxMana ? lockMat
                    : emptyMat;
                root.AddChild(new MeshInstance3D
                {
                    Mesh = pipMesh,
                    Position = new Vector3(px, 0.115f, +0.29f),
                    RotationDegrees = new Vector3(0f, 45f, 0f),
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    MaterialOverride = pm,
                });
            }
        }

        if (lockedMana > 0)
        {
            var lockRig = new Node3D { Position = new Vector3(+trayW * 0.44f, 0.18f, -trayD * 0.36f), RotationDegrees = new Vector3(-52f, 0f, 0f) };
            root.AddChild(lockRig);
            AddPopDiscBadge(lockRig, $"锁{lockedMana}", Vector3.Zero, radius: 0.21f,
                fillColor: new Color("F59E0B"), textColor: StudioMaterials.InkBlack, outlineColor: StudioMaterials.InkBlack, outlineSize: 0);
        }

        string lockDesc = lockedMana > 0 ? $"（含过载锁定 {lockedMana} 点）" : "";
        var pseudo = new CardDef
        {
            Id = isEnemy ? "MANA_1" : "MANA_0",
            Name = isEnemy ? $"敌方法力水晶（{currentMana}/{maxMana}）" : $"我方法力水晶（{currentMana}/{maxMana}）",
            Type = CardType.Spell,
            Text = $"当前可用 {currentMana} 点法力，上限 {maxMana} 点{lockDesc}。每回合上限 +1（最高 10 点）并自动回满。",
        };
        AttachPickArea(root, pseudo, new Vector3(trayW + 0.15f, 0.45f, trayD + 0.15f), new Vector3(0f, 0.14f, 0f), entityId: isEnemy ? 1 : 0, pickKind: PickTargetKind.DeckInfo);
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

        AttachPickArea(root, trapCard, new Vector3(1.40f, 0.30f, 1.40f), new Vector3(0f, 0.10f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity, backrow: true);
        return root;
    }

    /// <summary>后援区放置的装备牌亚克力立牌（攻击=亮黄，耐久=电光青，右上「装」标）。</summary>
    public static Node3D CreateEquipmentToken(CardDef card, Color teamColor, int attack, int durability, int entityId = 0, bool isHighlightedTarget = false)
    {
        var root = new Node3D { Name = $"Equipment_{card.Id}_{entityId}" };
        AddContactShadow(root, new Vector2(1.22f, 0.96f));

        const float baseW = 1.06f, baseD = 0.72f, baseH = 0.095f;
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: 0.14f, bevel: 0.018f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.5f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(isHighlightedTarget ? StudioMaterials.PopYellow : teamColor));
        root.AddChild(pedestal);

        const float sq = 0.96f, slabT = 0.068f;
        var standee = CreateSquareAcrylicBlock(card.Art, card.Rarity, sq, slabT, false);
        standee.Position = new Vector3(0f, baseH + sq * 0.44f, -0.05f);
        standee.RotationDegrees = new Vector3(-24f, 0f, 0f);
        root.AddChild(standee);

        // 右上角醒目「装」徽标，与陷阱「陷」/ 护符清晰区分
        var tagRig = new Node3D { Position = new Vector3(+0.42f, baseH + sq * 0.78f, +0.08f), RotationDegrees = new Vector3(-24f, 0f, 0f) };
        root.AddChild(tagRig);
        AddPopDiscBadge(tagRig, "装", Vector3.Zero, radius: 0.16f,
            fillColor: new Color("F59E0B"), textColor: StudioMaterials.InkBlack,
            outlineColor: StudioMaterials.InkBlack, outlineSize: 0);

        var atkRig = new Node3D { Position = new Vector3(-0.34f, 0.14f, 0.22f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(atkRig);
        AddPopDiscBadge(atkRig, attack.ToString(), Vector3.Zero, radius: 0.17f,
            fillColor: StudioMaterials.PopYellow, textColor: StudioMaterials.InkBlack,
            outlineColor: StudioMaterials.InkBlack, outlineSize: 5);

        var durRig = new Node3D { Position = new Vector3(+0.34f, 0.14f, 0.22f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(durRig);
        AddPopDiscBadge(durRig, durability.ToString(), Vector3.Zero, radius: 0.17f,
            fillColor: StudioMaterials.IceCyan, textColor: StudioMaterials.InkBlack,
            outlineColor: StudioMaterials.InkBlack, outlineSize: 5);

        var pseudo = new CardDef
        {
            Id = card.Id, Name = card.Name, Type = CardType.Spell, SpellKind = SpellKind.Equipment,
            Rarity = card.Rarity, Cost = card.Cost, Attack = card.Attack, Durability = card.Durability,
            Text = card.Text, Art = card.Art,
        };
        AttachPickArea(root, pseudo, new Vector3(1.36f, 0.90f, 1.22f), new Vector3(0f, 0.32f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity, backrow: true);
        return root;
    }

    /// <summary>协同后援的小型卡牌立牌（可点击取消协同）。</summary>
    public static Node3D CreateSupportToken(CardDef card, Color teamColor, int entityId = 0, bool isHighlightedTarget = false)
    {
        var root = new Node3D { Name = $"Support_{card.Id}_{entityId}" };
        AddContactShadow(root, new Vector2(0.82f, 0.62f));

        const float baseW = 0.66f, baseD = 0.46f, baseH = 0.065f;
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: 0.10f, bevel: 0.012f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(StudioMaterials.InkBlack, 0.5f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(isHighlightedTarget ? StudioMaterials.PopYellow : teamColor));
        root.AddChild(pedestal);

        const float sq = 0.60f, slabT = 0.046f;
        var standee = CreateSquareAcrylicBlock(card.Art, card.Rarity, sq, slabT, false);
        standee.Position = new Vector3(0f, baseH + sq * 0.40f, -0.04f);
        standee.RotationDegrees = new Vector3(-24f, 0f, 0f);
        root.AddChild(standee);

        var badge = new Node3D { Position = new Vector3(0f, 0.11f, 0.18f), RotationDegrees = new Vector3(-48f, 0f, 0f) };
        root.AddChild(badge);
        AddPopDiscBadge(badge, "后", Vector3.Zero, radius: 0.14f,
            fillColor: new Color("34D399"), textColor: StudioMaterials.InkBlack,
            outlineColor: StudioMaterials.InkBlack, outlineSize: 5);

        AttachPickArea(root, card, new Vector3(0.94f, 0.62f, 0.80f), new Vector3(0f, 0.24f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity, backrow: true);
        return root;
    }

    public static Node3D CreateAmuletStandee(CardDef amuletCard, Color teamColor, bool enableRefraction, int? currentDurability = null, int entityId = 0, bool isHighlightedTarget = false, bool permanent = false)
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

        if (permanent)
        {
            // 地标无耐久：底部加一条金色常驻饰条代替耐久点
            root.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(0.86f, 0.10f, 0.05f, cornerRadius: 0.04f, bevel: 0.01f),
                Position = new Vector3(0f, 0.045f, 0.40f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.PopYellow),
            });
            return root;
        }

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

        AttachPickArea(root, amuletCard, new Vector3(baseW + 0.34f, sq + baseH + 0.10f, baseD + 0.34f), new Vector3(0f, (sq + baseH) * 0.5f, 0f), entityId: entityId, pickKind: PickTargetKind.BoardEntity, backrow: true);
        return root;
    }

    /// <summary>可行动/可召唤提示：围绕底座的一圈较弱光环。</summary>
    public static void AddReadyGlowRing(Node3D parent, Color color, float radius = 0.93f, float y = 0.045f)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = radius - 0.055f, OuterRadius = radius + 0.035f, Rings = 36, RingSegments = 8 },
            Position = new Vector3(0f, y, -0.02f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreateTranslucentPopFill(color, 0.34f, renderPriority: 4),
        });
    }

    /// <summary>休眠表现：半透明灰纱罩住卡砖 + 顶部「休眠」铭牌。</summary>
    public static void AddDormantVeil(Node3D root, float width, float height, float baseH)
    {
        var veil = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(width + 0.10f, height + 0.10f, 0.14f, cornerRadius: 0.12f, bevel: 0.02f),
            Position = new Vector3(0f, baseH + height * 0.44f, -0.08f),
            RotationDegrees = new Vector3(-25f, 0f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        veil.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateTranslucentPopFill(new Color("1E293B"), 0.55f));
        veil.SetSurfaceOverrideMaterial(1, StudioMaterials.CreatePopBadgeFill(new Color("64748B")));
        root.AddChild(veil);

        root.AddChild(new Label3D
        {
            Text = "休眠",
            Font = HeavyFont,
            FontSize = 46,
            PixelSize = 0.0046f,
            Modulate = new Color("CBD5E1"),
            OutlineModulate = StudioMaterials.InkBlack,
            OutlineSize = 10,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Shaded = false,
            NoDepthTest = false,
            Position = new Vector3(0f, baseH + height + 0.30f, -0.06f),
            RenderPriority = 14,
        });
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
        var tex = LoadCardArt(artPath) ?? (rarity == Rarity.Mythic ? StudioMaterials.GetMythicPlaceholderTexture() : null);
        float innerBorder = squareSize - 0.09f;
        float artSize = squareSize - 0.15f;

        Color rarityFrameCol = rarity switch
        {
            Rarity.Rare => StudioMaterials.RarityRare,
            Rarity.Epic => StudioMaterials.RarityEpic,
            Rarity.Legendary => StudioMaterials.RarityLegendary,
            Rarity.Mythic => StudioMaterials.RarityMythic,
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
                : StudioMaterials.CreateMatteResin(new Color("111726"), 0.36f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(artSize + framePad, artSize + framePad) },
            Position = new Vector3(0f, 0f, +0.004f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(rarityFrameCol, 0.44f, renderPriority: 0)
                : StudioMaterials.CreateAnodizedMetal(rarityFrameCol, rarity == Rarity.Common ? 0.03f : 0.16f),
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
        var tex = LoadCardArt(artPath) ?? (rarity == Rarity.Mythic ? StudioMaterials.GetMythicPlaceholderTexture() : null);
        float backW = width - 0.08f, backH = height - 0.08f;
        float framePad = rarity == Rarity.Common ? 0.055f : 0.085f;
        float artW = width - 0.22f, artH = height - 0.22f;

        Color rarityFrameCol = rarity switch
        {
            Rarity.Rare => StudioMaterials.RarityRare,
            Rarity.Epic => StudioMaterials.RarityEpic,
            Rarity.Legendary => StudioMaterials.RarityLegendary,
            Rarity.Mythic => StudioMaterials.RarityMythic,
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
                : StudioMaterials.CreateMatteResin(new Color("111726"), 0.36f),
        });
        root.AddChild(new MeshInstance3D
        {
            Mesh = frameMesh,
            Position = new Vector3(0f, 0f, +0.004f),
            CastShadow = isStealth ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On,
            MaterialOverride = isStealth
                ? StudioMaterials.CreateTranslucentPopFill(rarityFrameCol, 0.44f, renderPriority: 0)
                : StudioMaterials.CreateAnodizedMetal(rarityFrameCol, rarity == Rarity.Common ? 0.03f : 0.16f),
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

    public static Node3D CreateRarityCrystalNode3D(Rarity rarity, float scale = 1.0f)
    {
        var holder = new Node3D { Scale = Vector3.One * scale };
        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateCrystalBezel(rarity),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreateCrystalBezelMaterial(),
        });
        holder.AddChild(new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.CreateCrystalGem(rarity),
            Position = new Vector3(0f, 0f, 0.004f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreateCrystalGemMaterial(rarity),
        });
        return holder;
    }

    private static void AddRarityGem3D(Node3D parent, Rarity rarity, Vector3 pos, float scale = 1.0f)
    {
        var holder = CreateRarityCrystalNode3D(rarity, scale);
        holder.Position = pos;
        parent.AddChild(holder);
    }

    private static void AddPopDiscBadge(
        Node3D parent,
        string text,
        Vector3 pos,
        float radius,
        Color fillColor,
        Color textColor,
        Color outlineColor,
        int outlineSize = 16,
        Color? rimColor = null)
    {
        var holder = new Node3D { Position = pos };
        parent.AddChild(holder);

        if (rimColor is { } rc)
        {
            float dRim = radius * 2.12f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(dRim, dRim, 0.024f, cornerRadius: dRim * 0.34f, bevel: 0.004f, cornerSegments: 4),
                Position = new Vector3(0f, 0f, -0.004f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreateAnodizedMetal(rc, 0.16f),
            });
            float dInk = radius * 1.94f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(dInk, dInk, 0.032f, cornerRadius: dInk * 0.34f, bevel: 0.004f, cornerSegments: 4),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
            });
            float dCore = radius * 1.66f;
            holder.AddChild(new MeshInstance3D
            {
                Mesh = AcrylicSlabMesh.Create(dCore, dCore, 0.044f, cornerRadius: dCore * 0.32f, bevel: 0.004f, cornerSegments: 4),
                Position = new Vector3(0f, 0f, 0.008f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor),
            });
            AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.036f), radius * 1.18f, textColor, outlineColor, outlineSize);
            return;
        }

        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = 0.032f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(StudioMaterials.InkBlack),
        });

        holder.AddChild(new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius * 0.84f, BottomRadius = radius * 0.84f, Height = 0.044f, RadialSegments = 28 },
            RotationDegrees = new Vector3(90f, 0f, 0f),
            Position = new Vector3(0f, 0f, 0.007f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = StudioMaterials.CreatePopBadgeFill(fillColor),
        });

        AddCrispNumberLabel(holder, text, new Vector3(0f, 0f, 0.034f), radius * 1.18f, textColor, outlineColor, outlineSize);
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

    /// <summary>判定层：前场（随从/英雄/按钮等）。</summary>
    public const uint PickLayerFront = 1u << 0;
    /// <summary>
    /// 判定层：后援区（陷阱/护符/装备/协同）。拾取时这一层优先，
    /// 否则前场随从高耸的判定体会把后场目标完全挡住。
    /// </summary>
    public const uint PickLayerBackrow = 1u << 1;

    private static void AttachPickArea(
        Node3D parent,
        CardDef? card,
        Vector3 boxSize,
        Vector3 offset,
        int entityId = 0,
        PickTargetKind pickKind = PickTargetKind.BoardEntity,
        int slotIndex = -1,
        bool backrow = false)
    {
        var area = new CardPickArea3D
        {
            Card = card,
            EntityId = entityId,
            Kind = pickKind,
            SlotIndex = slotIndex,
            InputRayPickable = true,
            CollisionLayer = backrow ? PickLayerBackrow : PickLayerFront,
            CollisionMask = 0,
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

public enum EndTurnVisualState
{
    EnemyTurn,
    PlayerHasActions,
    PlayerNoActions,
}

public enum PickTargetKind
{
    BoardEntity,
    HandCard,
    HeroPower,
    EndTurnButton,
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
