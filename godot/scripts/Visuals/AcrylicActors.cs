using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 程序化组装 3D 模玩亚克力实体（手牌卡砖、随从立牌、英雄立牌、陷阱盖牌、护符立牌、牌库叠放）。
/// 所有模型零外部网格依赖，严格遵循 docs/08_美术与UI规范.md（卡面无长文本，数值嵌于底座亚克力块）。
/// </summary>
public static class AcrylicActors
{
    private static readonly Dictionary<string, Texture2D?> ArtCache = new(StringComparer.Ordinal);
    private static StandardMaterial3D? _sharedContactShadow;

    public static void ClearCaches()
    {
        ArtCache.Clear();
        _sharedContactShadow = null;
    }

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

    /// <summary>手牌亚克力卡砖（卡面仅显示卡图、费用、随从攻/血，长文本留给悬停/长按浮层）。</summary>
    public static Node3D CreateHandSlab(CardDef card, bool enableRefraction)
    {
        const float w = 1.24f, h = 1.76f, t = 0.082f;
        var root = CreateSandwichedSlab(card.Art, card.Rarity, w, h, t, enableRefraction, new Color(0.24f, 0.27f, 0.34f));
        root.Name = $"HandSlab_{card.Id}";

        // 左上角费用小亚克力块
        AddNumberTile(root, card.Cost.ToString(), new Vector3(-w * 0.36f, h * 0.39f, t * 0.5f + 0.014f),
            new Color(0.22f, 0.48f, 0.86f, 0.82f), Colors.White, 0.24f);

        if (card.Type == CardType.Minion)
        {
            AddNumberTile(root, (card.Attack ?? 0).ToString(), new Vector3(-w * 0.36f, -h * 0.39f, t * 0.5f + 0.014f),
                new Color(0.85f, 0.62f, 0.20f, 0.85f), Colors.White, 0.24f);
            AddNumberTile(root, (card.Health ?? 0).ToString(), new Vector3(+w * 0.36f, -h * 0.39f, t * 0.5f + 0.014f),
                new Color(0.82f, 0.28f, 0.26f, 0.85f), Colors.White, 0.24f);
        }

        AttachPickArea(root, card, new Vector3(w, h, t + 0.06f), Vector3.Zero);
        return root;
    }

    /// <summary>随从亚克力立牌 + 哑光底座 + 嵌块攻/血（费用在场上隐藏）。</summary>
    public static Node3D CreateMinionStandee(
        CardDef card,
        Color teamColor,
        bool enableRefraction,
        int? overrideAtk = null,
        int? overrideHp = null,
        bool forceDivineShield = false)
    {
        var root = new Node3D { Name = $"Minion_{card.Id}" };

        // 接触阴影贴花
        AddContactShadow(root, new Vector2(1.75f, 1.15f));

        // 哑光底座（若有嘲讽则外圈加厚成盾型倒角底座）
        bool hasTaunt = card.Keywords.Contains(Keyword.Taunt);
        float baseW = hasTaunt ? 1.54f : 1.40f;
        float baseD = hasTaunt ? 0.88f : 0.78f;
        const float baseH = 0.14f;

        var pedestalMesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: hasTaunt ? 0.12f : 0.18f, bevel: 0.024f);
        var resinMat = StudioMaterials.CreateMatteResin(hasTaunt ? new Color(0.30f, 0.31f, 0.34f) : new Color(0.24f, 0.25f, 0.27f), 0.58f);
        var trimMat = StudioMaterials.CreateMatteResin(teamColor, 0.38f);
        var pedestal = new MeshInstance3D
        {
            Mesh = pedestalMesh,
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, resinMat);
        pedestal.SetSurfaceOverrideMaterial(1, trimMat);
        root.AddChild(pedestal);

        // 立起的亚克力牌（微向后倾 5°，让顶部柔光箱高光扫过立面）
        const float slabW = 1.16f, slabH = 1.58f, slabT = 0.074f;
        var standee = CreateSandwichedSlab(card.Art, card.Rarity, slabW, slabH, slabT, enableRefraction, new Color(0.28f, 0.30f, 0.36f));
        standee.Position = new Vector3(0f, baseH + slabH * 0.48f, -0.04f);
        standee.RotationDegrees = new Vector3(-5f, 0f, 0f);
        root.AddChild(standee);

        // 圣盾：立牌外罩一层薄透明亚克力壳
        if (forceDivineShield || card.Keywords.Contains(Keyword.DivineShield))
        {
            var shieldMesh = AcrylicSlabMesh.Create(slabW + 0.14f, slabH + 0.14f, slabT + 0.09f, cornerRadius: 0.11f, bevel: 0.02f);
            var shieldMat = StudioMaterials.CreateDivineShieldShell();
            var shield = new MeshInstance3D { Mesh = shieldMesh };
            shield.SetSurfaceOverrideMaterial(0, shieldMat);
            shield.SetSurfaceOverrideMaterial(1, shieldMat);
            standee.AddChild(shield);
        }

        // 底座正面嵌入两颗小亚克力数字块：攻击 / 生命
        int atk = overrideAtk ?? card.Attack ?? 0;
        int hp = overrideHp ?? card.Health ?? 0;
        AddBaseStatBlock(root, atk.ToString(), new Vector3(-0.34f, baseH + 0.025f, baseD * 0.36f),
            new Color(0.90f, 0.66f, 0.22f, 0.86f));
        AddBaseStatBlock(root, hp.ToString(), new Vector3(+0.34f, baseH + 0.025f, baseD * 0.36f),
            new Color(0.85f, 0.30f, 0.28f, 0.86f));

        AttachPickArea(root, card, new Vector3(baseW, slabH + baseH, baseD), new Vector3(0f, (slabH + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>英雄立牌 + 圆形底座 + 生命值块 + 灰色亚克力护甲片。</summary>
    public static Node3D CreateHeroStandee(HeroDef hero, Color teamColor, bool enableRefraction, int armor = 0, string? fallbackArtPath = null)
    {
        var root = new Node3D { Name = $"Hero_{hero.Id}" };
        AddContactShadow(root, new Vector2(2.45f, 2.45f));

        // 圆形哑光底座 + 队伍色细环
        const float radius = 0.98f, baseH = 0.16f;
        var baseCyl = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius + 0.03f, Height = baseH, RadialSegments = 36 },
            Position = new Vector3(0f, baseH * 0.5f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(new Color(0.22f, 0.23f, 0.25f), 0.56f),
        };
        root.AddChild(baseCyl);

        var teamRing = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = radius - 0.035f, OuterRadius = radius + 0.015f, Rings = 36, RingSegments = 12 },
            Position = new Vector3(0f, baseH * 0.85f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(teamColor, 0.35f),
        };
        root.AddChild(teamRing);

        // 大号立牌
        const float slabW = 1.50f, slabH = 1.98f, slabT = 0.092f;
        string artPath = ResourceLoader.Exists(hero.Art) ? hero.Art : (fallbackArtPath ?? hero.Art);
        var standee = CreateSandwichedSlab(artPath, Rarity.Legendary, slabW, slabH, slabT, enableRefraction, new Color(0.26f, 0.24f, 0.32f));
        standee.Position = new Vector3(0f, baseH + slabH * 0.48f, -0.08f);
        standee.RotationDegrees = new Vector3(-5f, 0f, 0f);
        root.AddChild(standee);

        // 底座前方生命数字块
        AddBaseStatBlock(root, hero.Health.ToString(), new Vector3(armor > 0 ? -0.28f : 0f, baseH + 0.03f, radius * 0.72f),
            new Color(0.84f, 0.27f, 0.26f, 0.88f), scale: 1.15f);

        // 护甲：叠在底座上的一片灰色亚克力
        if (armor > 0)
        {
            AddBaseStatBlock(root, armor.ToString(), new Vector3(+0.32f, baseH + 0.035f, radius * 0.70f),
                new Color(0.58f, 0.62f, 0.68f, 0.86f), scale: 1.05f);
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
        AttachPickArea(root, pseudoCard, new Vector3(radius * 2f, slabH + baseH, radius * 2f), new Vector3(0f, (slabH + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>陷阱：放入法术凹槽的磨砂亚克力片（背面朝上）。</summary>
    public static Node3D CreateTrapTile(CardDef trapCard, Color teamColor)
    {
        var root = new Node3D { Name = $"Trap_{trapCard.Id}" };
        var slabMesh = AcrylicSlabMesh.Create(0.98f, 0.72f, 0.055f, cornerRadius: 0.07f, bevel: 0.012f);
        var frosted = StudioMaterials.CreateFrostedAcrylic(new Color(0.90f, 0.86f, 0.95f), alpha: 0.66f);
        var edge = StudioMaterials.CreateFrostedAcrylic(teamColor, alpha: 0.72f);

        var meshInst = new MeshInstance3D
        {
            Mesh = slabMesh,
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.038f, 0f),
        };
        meshInst.SetSurfaceOverrideMaterial(0, frosted);
        meshInst.SetSurfaceOverrideMaterial(1, edge);
        root.AddChild(meshInst);

        AttachPickArea(root, trapCard, new Vector3(1.04f, 0.20f, 0.78f), new Vector3(0f, 0.08f, 0f));
        return root;
    }

    /// <summary>护符：立起的小亚克力牌 + 底座上的耐久点数块。</summary>
    public static Node3D CreateAmuletStandee(CardDef amuletCard, Color teamColor, bool enableRefraction, int? currentDurability = null)
    {
        var root = new Node3D { Name = $"Amulet_{amuletCard.Id}" };
        AddContactShadow(root, new Vector2(1.22f, 0.88f));

        const float baseW = 1.02f, baseD = 0.68f, baseH = 0.10f;
        var pedestal = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(baseW, baseD, baseH, cornerRadius: 0.12f, bevel: 0.018f),
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, baseH * 0.5f, 0f),
        };
        pedestal.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateMatteResin(new Color(0.25f, 0.26f, 0.29f), 0.58f));
        pedestal.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateMatteResin(teamColor, 0.38f));
        root.AddChild(pedestal);

        const float slabW = 0.86f, slabH = 1.18f, slabT = 0.062f;
        var standee = CreateSandwichedSlab(amuletCard.Art, amuletCard.Rarity, slabW, slabH, slabT, enableRefraction, new Color(0.32f, 0.36f, 0.42f));
        standee.Position = new Vector3(0f, baseH + slabH * 0.48f, -0.04f);
        standee.RotationDegrees = new Vector3(-5f, 0f, 0f);
        root.AddChild(standee);

        // 耐久用底座正面的小亚克力圆点显示，不写多余文字
        int maxDur = Math.Max(1, amuletCard.Durability ?? 1);
        int curDur = Math.Clamp(currentDurability ?? maxDur, 0, maxDur);
        float spacing = 0.20f;
        float startX = -(maxDur - 1) * spacing * 0.5f;
        var activeMat = StudioMaterials.CreateFrostedAcrylic(new Color(0.45f, 0.86f, 1.0f), alpha: 0.88f);
        var spentMat = StudioMaterials.CreateMatteResin(new Color(0.16f, 0.17f, 0.19f), 0.7f);
        var pipMesh = new CylinderMesh { TopRadius = 0.062f, BottomRadius = 0.068f, Height = 0.045f, RadialSegments = 18 };
        for (int i = 0; i < maxDur; i++)
        {
            var pip = new MeshInstance3D
            {
                Mesh = pipMesh,
                Position = new Vector3(startX + i * spacing, baseH + 0.02f, baseD * 0.33f),
                MaterialOverride = i < curDur ? activeMat : spentMat,
            };
            root.AddChild(pip);
        }

        AttachPickArea(root, amuletCard, new Vector3(baseW, slabH + baseH, baseD), new Vector3(0f, (slabH + baseH) * 0.5f, 0f));
        return root;
    }

    /// <summary>牌库/墓地：一摞亚克力卡砖，高度随张数变化，不显示数字。</summary>
    public static Node3D CreateCardStack(int cardCount, Color tint)
    {
        var root = new Node3D { Name = "CardStack" };
        AddContactShadow(root, new Vector2(1.55f, 1.95f));
        int visibleSlices = Math.Clamp((cardCount + 2) / 3, 1, 10);
        var slabMesh = AcrylicSlabMesh.Create(1.18f, 1.66f, 0.048f, cornerRadius: 0.08f, bevel: 0.010f);
        var faceMat = StudioMaterials.CreateFrostedAcrylic(tint, alpha: 0.72f);
        var edgeMat = StudioMaterials.CreateAcrylicEdge(Rarity.Common);

        for (int i = 0; i < visibleSlices; i++)
        {
            var slice = new MeshInstance3D
            {
                Mesh = slabMesh,
                RotationDegrees = new Vector3(-90f, (i % 2 == 0 ? 0.6f : -0.5f), 0f),
                Position = new Vector3(0f, 0.026f + i * 0.052f, 0f),
            };
            slice.SetSurfaceOverrideMaterial(0, faceMat);
            slice.SetSurfaceOverrideMaterial(1, edgeMat);
            root.AddChild(slice);
        }
        return root;
    }

    private static Node3D CreateSandwichedSlab(string artPath, Rarity rarity, float w, float h, float t, bool enableRefraction, Color fallback)
    {
        var root = new Node3D();
        var tex = LoadCardArt(artPath);
        var printQuad = AcrylicSlabMesh.CreateInnerPrintQuad(w, h, margin: 0.048f);
        float aspect = printQuad.Size.X / printQuad.Size.Y;

        // 内层正面卡图
        var frontPrint = new MeshInstance3D
        {
            Mesh = printQuad,
            Position = new Vector3(0f, 0f, 0.002f),
            MaterialOverride = StudioMaterials.CreateInnerPrintMaterial(tex, aspect, fallback),
        };
        root.AddChild(frontPrint);

        // 内层背面哑光衬底（防止从背后穿透看到反字）
        var backPrint = new MeshInstance3D
        {
            Mesh = printQuad,
            Position = new Vector3(0f, 0f, -0.002f),
            RotationDegrees = new Vector3(0f, 180f, 0f),
            MaterialOverride = StudioMaterials.CreateMatteResin(new Color(0.18f, 0.20f, 0.24f), 0.50f),
        };
        root.AddChild(backPrint);

        // 外层圆角倒角亚克力壳
        var shell = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(w, h, t, cornerRadius: 0.085f, bevel: 0.015f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        };
        shell.SetSurfaceOverrideMaterial(0, StudioMaterials.CreateClearAcrylicFace(enableRefraction));
        shell.SetSurfaceOverrideMaterial(1, StudioMaterials.CreateAcrylicEdge(rarity));
        root.AddChild(shell);

        return root;
    }

    private static void AddNumberTile(Node3D parent, string text, Vector3 pos, Color tileColor, Color textColor, float size)
    {
        var tile = new MeshInstance3D
        {
            Mesh = AcrylicSlabMesh.Create(size, size, 0.024f, cornerRadius: size * 0.28f, bevel: 0.005f, cornerSegments: 4),
            Position = pos,
        };
        var mat = StudioMaterials.CreateFrostedAcrylic(tileColor, alpha: tileColor.A, renderPriority: 2);
        tile.SetSurfaceOverrideMaterial(0, mat);
        tile.SetSurfaceOverrideMaterial(1, mat);
        parent.AddChild(tile);

        var label = new Label3D
        {
            Text = text,
            FontSize = 64,
            PixelSize = 0.0024f,
            Modulate = textColor,
            OutlineSize = 0,
            Shaded = false,
            DoubleSided = false,
            NoDepthTest = false,
            RenderPriority = 3,
            Position = new Vector3(0f, 0f, 0.015f),
        };
        tile.AddChild(label);
    }

    private static void AddBaseStatBlock(Node3D parent, string text, Vector3 pos, Color tileColor, float scale = 1.0f)
    {
        var holder = new Node3D
        {
            Position = pos,
            RotationDegrees = new Vector3(-38f, 0f, 0f), // 迎向俯视镜头角度
            Scale = Vector3.One * scale,
        };
        parent.AddChild(holder);
        AddNumberTile(holder, text, Vector3.Zero, tileColor, Colors.White, 0.30f);
    }

    private static void AddContactShadow(Node3D parent, Vector2 size)
    {
        _sharedContactShadow ??= StudioMaterials.CreateContactShadowMaterial();
        var shadow = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size },
            RotationDegrees = new Vector3(-90f, 0f, 0f),
            Position = new Vector3(0f, 0.003f, 0f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _sharedContactShadow,
        };
        parent.AddChild(shadow);
    }

    private static void AttachPickArea(Node3D parent, CardDef card, Vector3 boxSize, Vector3 offset)
    {
        var area = new CardPickArea3D { Card = card, InputRayPickable = true };
        var shape = new CollisionShape3D
        {
            Position = offset,
            Shape = new BoxShape3D { Size = boxSize },
        };
        area.AddChild(shape);
        parent.AddChild(area);
    }
}

/// <summary>供 Camera3D 射线拾取的碰撞体，携带卡牌定义用于悬停/长按详情浮层。</summary>
public sealed partial class CardPickArea3D : Area3D
{
    public CardDef? Card { get; set; }
}
