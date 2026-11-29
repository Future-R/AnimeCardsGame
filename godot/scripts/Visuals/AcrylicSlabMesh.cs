using System;
using System.Collections.Generic;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 程序化生成圆角倒角亚克力砖/底座网格（双材质面：Surface 0 正反主平面，Surface 1 倒角与侧边）。
/// 原点位于几何中心，主平面朝向 +Z / -Z（立起时正面朝 +Z，平放时绕 X 轴旋转 -90°）。
/// </summary>
public static class AcrylicSlabMesh
{
    public static ArrayMesh Create(
        float width,
        float height,
        float thickness,
        float cornerRadius = 0.08f,
        float bevel = 0.012f,
        int cornerSegments = 6)
    {
        cornerRadius = Mathf.Clamp(cornerRadius, 0.002f, Mathf.Min(width, height) * 0.48f);
        bevel = Mathf.Clamp(bevel, 0.001f, Mathf.Min(thickness * 0.45f, cornerRadius * 0.8f));
        cornerSegments = Math.Max(2, cornerSegments);

        int ringCount = cornerSegments * 4;
        var innerPts = BuildRoundedRectRing(width - bevel * 2f, height - bevel * 2f, Math.Max(0.001f, cornerRadius - bevel), cornerSegments, out _);
        var outerPts = BuildRoundedRectRing(width, height, cornerRadius, cornerSegments, out var ringNormals);

        float hz = thickness * 0.5f;
        float innerZ = hz - bevel;

        // Surface 0: 正反高透平面
        var stFaces = new SurfaceTool();
        stFaces.Begin(Mesh.PrimitiveType.Triangles);
        AddCap(stFaces, innerPts, +hz, +1f, width, height);
        AddCap(stFaces, innerPts, -hz, -1f, width, height);
        stFaces.GenerateTangents();
        var mesh = stFaces.Commit();

        // Surface 1: 前倒角 + 侧面抛光边 + 后倒角（承载稀有度边缘色与高光）
        var stEdge = new SurfaceTool();
        stEdge.Begin(Mesh.PrimitiveType.Triangles);

        var frontBevelNormals = new Vector3[ringCount];
        var sideNormals = new Vector3[ringCount];
        var backBevelNormals = new Vector3[ringCount];
        const float invSqrt2 = 0.70710678f;
        for (int i = 0; i < ringCount; i++)
        {
            var n2 = ringNormals[i];
            frontBevelNormals[i] = new Vector3(n2.X * invSqrt2, n2.Y * invSqrt2, +invSqrt2).Normalized();
            sideNormals[i] = new Vector3(n2.X, n2.Y, 0f);
            backBevelNormals[i] = new Vector3(n2.X * invSqrt2, n2.Y * invSqrt2, -invSqrt2).Normalized();
        }

        AddStrip(stEdge, innerPts, +hz, outerPts, +innerZ, frontBevelNormals, width, height);
        AddStrip(stEdge, outerPts, +innerZ, outerPts, -innerZ, sideNormals, width, height);
        AddStrip(stEdge, outerPts, -innerZ, innerPts, -hz, backBevelNormals, width, height);

        stEdge.GenerateTangents();
        stEdge.Commit(mesh);
        return mesh;
    }

    /// <summary>生成内层卡图平面（夹在亚克力内部 Z=0 处，双面：正面卡图、背面磨砂/卡背色）。</summary>
    public static QuadMesh CreateInnerPrintQuad(float width, float height, float margin = 0.045f)
    {
        return new QuadMesh
        {
            Size = new Vector2(Math.Max(0.05f, width - margin * 2f), Math.Max(0.05f, height - margin * 2f)),
        };
    }

    /// <summary>生成桌面法术凹槽边框（中空圆角矩形环，略微凸起或内嵌）。</summary>
    public static ArrayMesh CreateSlotTray(float width, float depth, float rimWidth = 0.04f, float height = 0.018f, float cornerRadius = 0.09f)
    {
        const int segs = 5;
        var outer = BuildRoundedRectRing(width, depth, cornerRadius, segs, out var norms);
        var inner = BuildRoundedRectRing(width - rimWidth * 2f, depth - rimWidth * 2f, Math.Max(0.01f, cornerRadius - rimWidth), segs, out _);

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        int n = outer.Length;
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            // 顶面环 (XZ 平面，法线 +Y)
            EmitQuadXZ(st, inner[i], height, outer[i], height, outer[next], height, inner[next], height, Vector3.Up);
            // 外侧壁
            var outN = new Vector3(norms[i].X, 0f, norms[i].Y);
            var outNNext = new Vector3(norms[next].X, 0f, norms[next].Y);
            EmitWallXZ(st, outer[i], height, outer[next], height, outer[next], 0f, outer[i], 0f, outN, outNNext);
            // 内侧壁
            EmitWallXZ(st, inner[next], height, inner[i], height, inner[i], 0.003f, inner[next], 0.003f, -outNNext, -outN);
        }
        // 槽底薄片
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            st.SetNormal(Vector3.Up);
            st.SetUV(new Vector2(0.5f, 0.5f));
            st.AddVertex(new Vector3(0f, 0.003f, 0f));
            st.SetNormal(Vector3.Up);
            st.SetUV(new Vector2(0.5f + inner[next].X / width, 0.5f + inner[next].Y / depth));
            st.AddVertex(new Vector3(inner[next].X, 0.003f, inner[next].Y));
            st.SetNormal(Vector3.Up);
            st.SetUV(new Vector2(0.5f + inner[i].X / width, 0.5f + inner[i].Y / depth));
            st.AddVertex(new Vector3(inner[i].X, 0.003f, inner[i].Y));
        }
        st.GenerateTangents();
        return st.Commit();
    }

    private static readonly Dictionary<Rarity, ArrayMesh> CrystalGemCache = new();
    private static readonly Dictionary<Rarity, ArrayMesh> CrystalBezelCache = new();

    /// <summary>生成四阶稀有度专属 3D 多面体切割水晶模型（独立三角面法线 + 切面明暗顶点色，立体折光棱角分明）。</summary>
    public static ArrayMesh CreateCrystalGem(Rarity rarity)
    {
        if (CrystalGemCache.TryGetValue(rarity, out var cached)) return cached;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        Color baseCol = rarity switch
        {
            Rarity.Common => new Color("94A3B8"),
            Rarity.Rare => new Color("0EA5E9"),
            Rarity.Epic => new Color("A855F7"),
            Rarity.Mythic => new Color("FF2E78"),
            _ => new Color("F59E0B"),
        };

        switch (rarity)
        {
            case Rarity.Common:
            {
                // 普通：8 切面银白石英立体多面体水晶（陡峭折光冠面，棱线分明）
                BuildCrownTableCrystal(st, sides: 8, rx: 0.110f, ry: 0.110f, zBase: 0.006f, zTable: 0.038f, zApex: 0.080f, tableScale: 0.50f, twistRad: Mathf.Pi / 8f, baseCol);
                break;
            }
            case Rarity.Rare:
            {
                // 稀有：8 切面电光蓝棱形蓝宝石（修长菱形轮廓 + 高耸折光冠锥）
                var girdle = new Vector2[]
                {
                    new( 0.000f, +0.165f),
                    new(-0.088f, +0.076f),
                    new(-0.146f,  0.000f),
                    new(-0.088f, -0.076f),
                    new( 0.000f, -0.165f),
                    new(+0.088f, -0.076f),
                    new(+0.146f,  0.000f),
                    new(+0.088f, +0.076f),
                };
                BuildCustomRingCrystal(st, girdle, zBase: 0.006f, zTable: 0.042f, zApex: 0.092f, tableScale: 0.46f, baseCol);
                break;
            }
            case Rarity.Epic:
            {
                // 史诗：12 切面祖母绿阶梯六方紫水晶（六角宽肩 + 高耸六棱冠锥）
                var girdle = new Vector2[]
                {
                    new( 0.000f, +0.165f),
                    new(-0.140f, +0.085f),
                    new(-0.140f, -0.085f),
                    new( 0.000f, -0.165f),
                    new(+0.140f, -0.085f),
                    new(+0.140f, +0.085f),
                };
                BuildCustomRingCrystal(st, girdle, zBase: 0.006f, zTable: 0.044f, zApex: 0.096f, tableScale: 0.48f, baseCol);
                break;
            }
            default:
            {
                // 传说：16 切面皇家八芒星冠金钻（交替星芒外尖与内谷，直达高耸八棱金钻星尖）
                const int pts = 8;
                var starRing = new Vector2[pts];
                for (int i = 0; i < pts; i++)
                {
                    float a = Mathf.Pi * 0.5f + i * Mathf.Tau / pts; // 逆时针（CCW），0号朝上
                    float r = (i % 2 == 0) ? 0.186f : 0.108f;
                    float stretchX = (i == 2 || i == 6) ? 1.12f : 1.0f;
                    starRing[i] = new Vector2(Mathf.Cos(a) * r * stretchX, Mathf.Sin(a) * r);
                }
                BuildCustomRingCrystal(st, starRing, zBase: 0.008f, zTable: 0.046f, zApex: 0.104f, tableScale: 0.40f, baseCol, brightStarApex: true);
                break;
            }
        }

        st.GenerateTangents();
        var mesh = st.Commit();
        CrystalGemCache[rarity] = mesh;
        return mesh;
    }

    /// <summary>生成承托 3D 稀有度水晶的立体斜切金属镶座。</summary>
    public static ArrayMesh CreateCrystalBezel(Rarity rarity)
    {
        if (CrystalBezelCache.TryGetValue(rarity, out var cached)) return cached;

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Color bezelCol = rarity switch
        {
            Rarity.Mythic => new Color("FDE047"),
            Rarity.Legendary => new Color("92400E"),
            _ => new Color("090D16"),
        };

        Vector2[] ring = rarity switch
        {
            Rarity.Common => BuildRegularCcwPolygon(8, 0.125f, 0.125f),
            Rarity.Rare => new Vector2[]
            {
                new(0f, +0.180f), new(-0.100f, +0.086f), new(-0.162f, 0f), new(-0.100f, -0.086f),
                new(0f, -0.180f), new(+0.100f, -0.086f), new(+0.162f, 0f), new(+0.100f, +0.086f),
            },
            Rarity.Epic => new Vector2[]
            {
                new(0f, +0.182f), new(-0.154f, +0.095f), new(-0.154f, -0.095f),
                new(0f, -0.182f), new(+0.154f, -0.095f), new(+0.154f, +0.095f),
            },
            _ => new Vector2[]
            {
                new(0f, +0.202f), new(-0.085f, +0.090f), new(-0.222f, 0f), new(-0.085f, -0.090f),
                new(0f, -0.202f), new(+0.085f, -0.090f), new(+0.222f, 0f), new(+0.085f, +0.090f),
            },
        };

        BuildCustomRingCrystal(st, ring, zBase: -0.012f, zTable: 0.012f, zApex: 0.012f, tableScale: 0.86f, bezelCol);
        st.GenerateTangents();
        var mesh = st.Commit();
        CrystalBezelCache[rarity] = mesh;
        return mesh;
    }

    private static Vector2[] BuildRegularCcwPolygon(int sides, float rx, float ry, float twistRad = 0f)
    {
        var pts = new Vector2[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Pi * 0.5f + i * Mathf.Tau / sides + twistRad;
            pts[i] = new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry);
        }
        return pts;
    }

    private static void BuildCrownTableCrystal(
        SurfaceTool st, int sides, float rx, float ry, float zBase, float zTable, float zApex, float tableScale, float twistRad, Color baseCol)
    {
        var girdle = BuildRegularCcwPolygon(sides, rx, ry, twistRad);
        BuildCustomRingCrystal(st, girdle, zBase, zTable, zApex, tableScale, baseCol);
    }

    private static void BuildCustomRingCrystal(
        SurfaceTool st,
        Vector2[] ccwGirdle,
        float zBase,
        float zTable,
        float zApex,
        float tableScale,
        Color baseCol,
        bool brightStarApex = false)
    {
        int n = ccwGirdle.Length;
        var G = new Vector3[n];
        var T = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            G[i] = new Vector3(ccwGirdle[i].X, ccwGirdle[i].Y, zBase);
            T[i] = new Vector3(ccwGirdle[i].X * tableScale, ccwGirdle[i].Y * tableScale, zTable);
        }
        Vector3 apex = new(0f, 0f, zApex);
        Vector3 lightDir = new Vector3(-0.62f, +0.58f, +0.52f).Normalized();

        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            Vector3 mid = (T[i] + T[next] + G[next] + G[i]) * 0.25f;
            Vector3 desiredOut = new Vector3(mid.X, mid.Y, Mathf.Max(0.25f, zTable - zBase)).Normalized();
            EmitOutwardFacet(st, T[i], T[next], G[next], desiredOut, baseCol, lightDir);
            EmitOutwardFacet(st, T[i], G[next], G[i], desiredOut, baseCol, lightDir);
        }

        // 顶部高耸冠锥切面：保留浓郁宝石本色，依靠陡峭法线差异产生强烈多面体折光明暗对比
        Color crownCol = brightStarApex ? baseCol.Lightened(0.14f) : baseCol;
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            EmitOutwardFacet(st, apex, T[i], T[next], Vector3.Back, crownCol, lightDir, isCrownTop: true);
        }
    }

    private static void EmitOutwardFacet(
        SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 desiredDir, Color col, Vector3 lightDir, bool isCrownTop = false)
    {
        // 在 Godot SurfaceTool 中，正面（CW）满足 (c - a).Cross(b - a) 与外法线同向
        Vector3 outN = (c - a).Cross(b - a);
        if (outN.LengthSquared() < 1e-10f) return;
        if (outN.Dot(desiredDir) < 0f)
        {
            (b, c) = (c, b);
            outN = -outN;
        }
        outN = outN.Normalized();

        float ndl = outN.Dot(lightDir);
        Color shaded = ndl > 0.72f
            ? col.Lightened(isCrownTop ? 0.56f : 0.48f)
            : ndl > 0.36f
                ? col.Lightened(0.22f)
                : ndl > 0.0f
                    ? col
                    : ndl > -0.35f
                        ? col.Darkened(0.24f)
                        : col.Darkened(0.44f);

        st.SetNormal(outN); st.SetColor(shaded); st.SetUV(new Vector2(0.5f, 0.0f)); st.AddVertex(a);
        st.SetNormal(outN); st.SetColor(shaded); st.SetUV(new Vector2(0.0f, 1.0f)); st.AddVertex(b);
        st.SetNormal(outN); st.SetColor(shaded); st.SetUV(new Vector2(1.0f, 1.0f)); st.AddVertex(c);
    }

    /// <summary>生成「守护」专用盾牌形倒角亚克力块（双材质面：Surface 0 正反平面，Surface 1 倒角与侧边）。</summary>
    public static ArrayMesh CreateShield(float width, float height, float thickness, float bevel = 0.016f)
    {
        bevel = Mathf.Clamp(bevel, 0.002f, thickness * 0.45f);
        var outerPts = BuildShieldRing(width, height, out var ringNormals);
        float shrinkX = Math.Max(0.70f, (width - bevel * 2f) / width);
        float shrinkY = Math.Max(0.70f, (height - bevel * 2f) / height);
        var innerPts = new Vector2[outerPts.Length];
        for (int i = 0; i < outerPts.Length; i++)
            innerPts[i] = new Vector2(outerPts[i].X * shrinkX, outerPts[i].Y * shrinkY);

        float hz = thickness * 0.5f;
        float innerZ = hz - bevel;

        var stFaces = new SurfaceTool();
        stFaces.Begin(Mesh.PrimitiveType.Triangles);
        AddCap(stFaces, innerPts, +hz, +1f, width, height);
        AddCap(stFaces, innerPts, -hz, -1f, width, height);
        stFaces.GenerateTangents();
        var mesh = stFaces.Commit();

        var stEdge = new SurfaceTool();
        stEdge.Begin(Mesh.PrimitiveType.Triangles);
        int n = outerPts.Length;
        var frontN = new Vector3[n];
        var sideN = new Vector3[n];
        var backN = new Vector3[n];
        const float invSqrt2 = 0.70710678f;
        for (int i = 0; i < n; i++)
        {
            var n2 = ringNormals[i];
            frontN[i] = new Vector3(n2.X * invSqrt2, n2.Y * invSqrt2, +invSqrt2).Normalized();
            sideN[i] = new Vector3(n2.X, n2.Y, 0f);
            backN[i] = new Vector3(n2.X * invSqrt2, n2.Y * invSqrt2, -invSqrt2).Normalized();
        }
        AddStrip(stEdge, innerPts, +hz, outerPts, +innerZ, frontN, width, height);
        AddStrip(stEdge, outerPts, +innerZ, outerPts, -innerZ, sideN, width, height);
        AddStrip(stEdge, outerPts, -innerZ, innerPts, -hz, backN, width, height);
        stEdge.GenerateTangents();
        stEdge.Commit(mesh);
        return mesh;
    }

    /// <summary>生成与盾牌轮廓完全贴合的单面平面网格（Godot CW 正面绕序，法线 +Z，确保卡图/边框绝不被背面剔除）。</summary>
    public static ArrayMesh CreateShieldFace(float width, float height)
    {
        var ring = BuildShieldRing(width, height, out _);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var normal = new Vector3(0f, 0f, +1f);
        int n = ring.Length;
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            st.SetNormal(normal);
            st.SetUV(new Vector2(0.5f, 0.5f));
            st.AddVertex(Vector3.Zero);
            // Godot 正面为顺时针（CW）：BuildShieldRing 为逆时针，故按 (center, next, cur) 排布使正面朝向 +Z
            AddPoint(st, ring[next], 0f, normal, width, height);
            AddPoint(st, ring[i], 0f, normal, width, height);
        }
        st.GenerateTangents();
        return st.Commit();
    }

    /// <summary>生成「汲取」攻击力徽章专用的 3D 立体心形网格。</summary>
    public static ArrayMesh CreateHeart(float width, float height, float thickness, int segments = 32)
    {
        var ring = BuildHeartRing(width, height, Math.Max(16, segments), out var ringNormals);
        float hz = thickness * 0.5f;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        AddCap(st, ring, +hz, +1f, width, height);
        AddCap(st, ring, -hz, -1f, width, height);
        var sideN = new Vector3[ring.Length];
        for (int i = 0; i < ring.Length; i++)
            sideN[i] = new Vector3(ringNormals[i].X, ringNormals[i].Y, 0f);
        AddStrip(st, ring, +hz, ring, -hz, sideN, width, height);
        st.GenerateTangents();
        return st.Commit();
    }

    /// <summary>生成「连击X」环绕随从的流线型螺旋风带（两头尖锐、中间舒展的曲面丝带）。</summary>
    public static ArrayMesh CreateWindSwirlRibbon(
        float radius,
        float maxRibbonHeight,
        float startDeg,
        float sweepDeg,
        float spiralRise = 0.24f,
        int segments = 22)
    {
        segments = Math.Max(8, segments);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);

        var topPts = new Vector3[segments + 1];
        var botPts = new Vector3[segments + 1];
        var norms = new Vector3[segments + 1];

        for (int i = 0; i <= segments; i++)
        {
            float u = (float)i / segments;
            float ang = Mathf.DegToRad(startDeg + u * sweepDeg);
            float taper = Mathf.Pow(Mathf.Sin(u * Mathf.Pi), 0.72f);
            float halfH = maxRibbonHeight * 0.5f * taper;
            float r = radius + Mathf.Sin(u * Mathf.Pi) * 0.08f;
            float cy = (u - 0.5f) * spiralRise;

            float cx = Mathf.Cos(ang) * r;
            float cz = Mathf.Sin(ang) * r;
            topPts[i] = new Vector3(cx, cy + halfH, cz);
            botPts[i] = new Vector3(cx, cy - halfH, cz);
            norms[i] = new Vector3(Mathf.Cos(ang), 0.15f, Mathf.Sin(ang)).Normalized();
        }

        for (int i = 0; i < segments; i++)
        {
            float u0 = (float)i / segments;
            float u1 = (float)(i + 1) / segments;
            st.SetNormal(norms[i]); st.SetUV(new Vector2(u0, 0f)); st.AddVertex(topPts[i]);
            st.SetNormal(norms[i + 1]); st.SetUV(new Vector2(u1, 0f)); st.AddVertex(topPts[i + 1]);
            st.SetNormal(norms[i + 1]); st.SetUV(new Vector2(u1, 1f)); st.AddVertex(botPts[i + 1]);

            st.SetNormal(norms[i]); st.SetUV(new Vector2(u0, 0f)); st.AddVertex(topPts[i]);
            st.SetNormal(norms[i + 1]); st.SetUV(new Vector2(u1, 1f)); st.AddVertex(botPts[i + 1]);
            st.SetNormal(norms[i]); st.SetUV(new Vector2(u0, 1f)); st.AddVertex(botPts[i]);
        }

        st.GenerateTangents();
        return st.Commit();
    }

    /// <summary>生成严格逆时针（CCW）且对原点星形的经典纹章盾牌轮廓。</summary>
    private static Vector2[] BuildShieldRing(float w, float h, out Vector2[] normals)
    {
        // 归一化轮廓（X ∈ [-0.5, 0.5], Y ∈ [-0.5, 0.5]），严格按逆时针顺序排列：
        // 右上角 -> 顶拱 -> 左上角 -> 左侧边 -> 左下收尖 -> 底尖 -> 右下收尖 -> 右侧边
        Vector2[] unit =
        {
            new(+0.48f, +0.42f),
            new(+0.34f, +0.465f),
            new(+0.18f, +0.492f),
            new( 0.00f, +0.50f),
            new(-0.18f, +0.492f),
            new(-0.34f, +0.465f),
            new(-0.48f, +0.42f),
            new(-0.50f, +0.34f),
            new(-0.49f, +0.16f),
            new(-0.46f, -0.02f),
            new(-0.39f, -0.18f),
            new(-0.28f, -0.32f),
            new(-0.14f, -0.43f),
            new( 0.00f, -0.50f),
            new(+0.14f, -0.43f),
            new(+0.28f, -0.32f),
            new(+0.39f, -0.18f),
            new(+0.46f, -0.02f),
            new(+0.49f, +0.16f),
            new(+0.50f, +0.34f),
        };

        var pts = new Vector2[unit.Length];
        for (int i = 0; i < unit.Length; i++)
            pts[i] = new Vector2(unit[i].X * w, unit[i].Y * h);
        normals = ComputeCcwRingNormals(pts);
        return pts;
    }

    /// <summary>生成严格逆时针（CCW）且对原点星形的心形轮廓。</summary>
    private static Vector2[] BuildHeartRing(float w, float h, int segs, out Vector2[] normals)
    {
        var pts = new Vector2[segs];
        for (int i = 0; i < segs; i++)
        {
            float t = (float)i / segs * Mathf.Tau;
            // x 取负使 t 递增时沿「顶凹 -> 左瓣 -> 底尖 -> 右瓣」逆时针行进
            float sinT = Mathf.Sin(t);
            float rawX = -16f * sinT * sinT * sinT;
            float rawY = 13f * Mathf.Cos(t) - 5f * Mathf.Cos(2f * t) - 2f * Mathf.Cos(3f * t) - Mathf.Cos(4f * t);
            // rawX ∈ [-16, 16] (跨度 32), rawY ∈ [-17, 11.9] (跨度 ~29, 中心约 -2.5)
            float nx = rawX / 32f;
            float ny = (rawY + 2.55f) / 29f;
            pts[i] = new Vector2(nx * w, ny * h);
        }
        normals = ComputeCcwRingNormals(pts);
        return pts;
    }

    private static Vector2[] ComputeCcwRingNormals(Vector2[] pts)
    {
        int n = pts.Length;
        var normals = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var prev = pts[(i - 1 + n) % n];
            var next = pts[(i + 1) % n];
            var tan = next - prev;
            // CCW 多边形的外法线为切线顺时针转 90°：(tan.Y, -tan.X)
            var outN = new Vector2(tan.Y, -tan.X);
            normals[i] = outN.LengthSquared() > 1e-6f ? outN.Normalized() : Vector2.Up;
        }
        return normals;
    }

    private static Vector2[] BuildRoundedRectRing(float w, float h, float r, int segs, out Vector2[] normals)
    {
        float cx = w * 0.5f - r;
        float cy = h * 0.5f - r;
        var centers = new[]
        {
            new Vector2(+cx, +cy),
            new Vector2(-cx, +cy),
            new Vector2(-cx, -cy),
            new Vector2(+cx, -cy),
        };
        var pts = new Vector2[segs * 4];
        normals = new Vector2[segs * 4];
        int idx = 0;
        for (int c = 0; c < 4; c++)
        {
            float baseAngle = c * Mathf.Pi * 0.5f;
            for (int s = 0; s < segs; s++)
            {
                float t = segs == 1 ? 0.5f : (float)s / (segs - 1);
                // 避免相邻象限首尾完全重合，略微错开采样角
                float angle = baseAngle + t * (Mathf.Pi * 0.5f * 0.98f) + 0.005f;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                pts[idx] = centers[c] + dir * r;
                normals[idx] = dir;
                idx++;
            }
        }
        return pts;
    }

    private static void AddCap(SurfaceTool st, Vector2[] ring, float z, float normalZ, float w, float h)
    {
        var normal = new Vector3(0f, 0f, normalZ);
        int n = ring.Length;
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            var a = ring[i];
            var b = ring[next];
            st.SetNormal(normal);
            st.SetUV(new Vector2(0.5f, 0.5f));
            st.AddVertex(new Vector3(0f, 0f, z));

            if (normalZ > 0f)
            {
                AddPoint(st, a, z, normal, w, h);
                AddPoint(st, b, z, normal, w, h);
            }
            else
            {
                AddPoint(st, b, z, normal, w, h);
                AddPoint(st, a, z, normal, w, h);
            }
        }
    }

    private static void AddStrip(SurfaceTool st, Vector2[] ringA, float zA, Vector2[] ringB, float zB, Vector3[] normals, float w, float h)
    {
        int n = ringA.Length;
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            var n0 = normals[i];
            var n1 = normals[next];

            AddPoint(st, ringA[i], zA, n0, w, h);
            AddPoint(st, ringB[i], zB, n0, w, h);
            AddPoint(st, ringB[next], zB, n1, w, h);

            AddPoint(st, ringA[i], zA, n0, w, h);
            AddPoint(st, ringB[next], zB, n1, w, h);
            AddPoint(st, ringA[next], zA, n1, w, h);
        }
    }

    private static void AddPoint(SurfaceTool st, Vector2 p, float z, Vector3 normal, float w, float h)
    {
        st.SetNormal(normal);
        st.SetUV(new Vector2(p.X / w + 0.5f, 0.5f - p.Y / h));
        st.AddVertex(new Vector3(p.X, p.Y, z));
    }

    private static void EmitQuadXZ(SurfaceTool st, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd, Vector3 n)
    {
        st.SetNormal(n); st.SetUV(Vector2.Zero); st.AddVertex(new Vector3(a.X, ya, a.Y));
        st.SetNormal(n); st.SetUV(Vector2.Right); st.AddVertex(new Vector3(c.X, yc, c.Y));
        st.SetNormal(n); st.SetUV(Vector2.Down); st.AddVertex(new Vector3(b.X, yb, b.Y));

        st.SetNormal(n); st.SetUV(Vector2.Zero); st.AddVertex(new Vector3(a.X, ya, a.Y));
        st.SetNormal(n); st.SetUV(Vector2.One); st.AddVertex(new Vector3(d.X, yd, d.Y));
        st.SetNormal(n); st.SetUV(Vector2.Right); st.AddVertex(new Vector3(c.X, yc, c.Y));
    }

    private static void EmitWallXZ(SurfaceTool st, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd, Vector3 n0, Vector3 n1)
    {
        st.SetNormal(n0); st.SetUV(Vector2.Zero); st.AddVertex(new Vector3(a.X, ya, a.Y));
        st.SetNormal(n1); st.SetUV(Vector2.One); st.AddVertex(new Vector3(c.X, yc, c.Y));
        st.SetNormal(n1); st.SetUV(Vector2.Right); st.AddVertex(new Vector3(b.X, yb, b.Y));

        st.SetNormal(n0); st.SetUV(Vector2.Zero); st.AddVertex(new Vector3(a.X, ya, a.Y));
        st.SetNormal(n0); st.SetUV(Vector2.Down); st.AddVertex(new Vector3(d.X, yd, d.Y));
        st.SetNormal(n1); st.SetUV(Vector2.One); st.AddVertex(new Vector3(c.X, yc, c.Y));
    }
}
