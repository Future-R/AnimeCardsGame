using System;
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
