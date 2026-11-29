using System;
using System.Collections.Generic;
using Godot;

namespace AnimeCardsGame.Visuals;

/// <summary>
/// 程序化 3D TCG 铝箔补充包模型与撕包演出控制器：
/// - 1:2 竖长鼓胀枕形铝箔袋身（正面完整 UV 映射补充包封面贴图，背面金属箔拉丝高光）
/// - 上下锯齿压纹热封边（TopTearStrip 独立节点，撕开时沿虚线撕飞旋转，内部爆发出金青光柱）
/// </summary>
public sealed partial class BoosterPack3D : Node3D
{
    public const float PackWidth = 1.62f;
    public const float PackHeight = 3.16f;
    public const float PackBulgeZ = 0.20f;
    private const float TearLineRatio = 0.43f; // 顶部撕裂线位于 +0.43 * PackHeight

    private Node3D _bodyNode = null!;
    private Node3D _topStripNode = null!;
    private MeshInstance3D _seamGlow = null!;
    private MeshInstance3D _innerBurst = null!;
    private OmniLight3D _burstLight = null!;

    private float _idleTime;
    private bool _ripping;
    private float _ripElapsed;
    private bool _ripDoneFired;
    private Vector2 _hoverTilt;
    private Color _accent = StudioMaterials.TeamACyan;

    public event Action? RipAnimationCompleted;

    public bool IsRipping => _ripping;

    public static BoosterPack3D Create(string coverArtPath, Color accentColor)
    {
        var pack = new BoosterPack3D { _accent = accentColor };
        pack.BuildMeshes(coverArtPath, accentColor);
        return pack;
    }

    public void SetHoverTilt(Vector2 normalizedCursor)
    {
        _hoverTilt = new Vector2(Mathf.Clamp(normalizedCursor.X, -1f, 1f), Mathf.Clamp(normalizedCursor.Y, -1f, 1f));
    }

    public void TriggerRip()
    {
        if (_ripping) return;
        _ripping = true;
        _ripElapsed = 0f;
        _ripDoneFired = false;
        _innerBurst.Visible = true;
        _burstLight.Visible = true;
    }

    public void SnapIdlePose()
    {
        _ripping = false;
        _ripElapsed = 0f;
        _bodyNode.Position = Vector3.Zero;
        _bodyNode.RotationDegrees = Vector3.Zero;
        _topStripNode.Position = Vector3.Zero;
        _topStripNode.RotationDegrees = Vector3.Zero;
        Position = Vector3.Zero;
        RotationDegrees = new Vector3(-4f, -20f, 2.5f);
        _innerBurst.Visible = false;
        _burstLight.Visible = false;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (!_ripping)
        {
            _idleTime += dt;
            float bobY = Mathf.Sin(_idleTime * 2.2f) * 0.06f;
            float swayY = Mathf.Sin(_idleTime * 1.45f) * 14f + _hoverTilt.X * 18f;
            float swayX = Mathf.Cos(_idleTime * 1.15f) * 4f - _hoverTilt.Y * 12f;
            Position = new Vector3(0f, bobY, 0f);
            RotationDegrees = new Vector3(swayX, swayY, Mathf.Sin(_idleTime * 1.2f) * 2.5f);

            // 顶部撕裂虚线呼吸提示光
            float pulse = 0.65f + 0.35f * Mathf.Sin(_idleTime * 4.5f);
            if (_seamGlow.MaterialOverride is StandardMaterial3D sm)
                sm.EmissionEnergyMultiplier = 1.0f + pulse * 1.1f;
            return;
        }

        _ripElapsed += dt;
        const float ripDur = 0.62f;
        float t = Mathf.Clamp(_ripElapsed / ripDur, 0f, 1f);
        float easeOut = 1f - Mathf.Pow(1f - t, 3f);

        // 1. 顶部铝箔封条沿虚线撕飞、翻滚并向右上飞离
        _topStripNode.Position = new Vector3(easeOut * 2.4f, easeOut * 1.55f, easeOut * 0.65f);
        _topStripNode.RotationDegrees = new Vector3(easeOut * 42f, -easeOut * 65f, -easeOut * 78f);
        _topStripNode.Scale = Vector3.One * Mathf.Lerp(1f, 0.4f, easeOut);

        // 2. 撕口喷出耀眼金青光柱冲击
        float burstPeak = Mathf.Sin(Mathf.Min(1f, t * 1.35f) * Mathf.Pi);
        _innerBurst.Scale = new Vector3(0.6f + burstPeak * 1.35f, 0.25f + burstPeak * 2.6f, 0.6f + burstPeak * 1.35f);
        _burstLight.LightEnergy = 2.0f + burstPeak * 7.5f;

        // 3. 袋身微震后下沉退场，为 5 张卡腾出舞台
        float shake = t < 0.25f ? Mathf.Sin(t * 70f) * 0.05f : 0f;
        float drop = t > 0.42f ? Mathf.Pow((t - 0.42f) / 0.58f, 2f) * 2.6f : 0f;
        _bodyNode.Position = new Vector3(shake, -drop, 0f);
        RotationDegrees = new Vector3(easeOut * 12f, Mathf.Lerp(RotationDegrees.Y, 0f, dt * 8f), 0f);

        if (t >= 1f && !_ripDoneFired)
        {
            _ripDoneFired = true;
            RipAnimationCompleted?.Invoke();
        }
    }

    private void BuildMeshes(string coverArtPath, Color accentColor)
    {
        _bodyNode = new Node3D { Name = "BodyNode" };
        AddChild(_bodyNode);

        _topStripNode = new Node3D { Name = "TopTearStrip" };
        AddChild(_topStripNode);

        Texture2D? coverTex = LoadCoverTexture(coverArtPath);
        float tearY = PackHeight * TearLineRatio;
        float halfH = PackHeight * 0.5f;

        // 1. 鼓胀袋身正面（映射 0..0.93 封面区域）
        var frontMat = new StandardMaterial3D
        {
            AlbedoTexture = coverTex,
            AlbedoColor = coverTex != null ? Colors.White : accentColor.Darkened(0.2f),
            Metallic = 0.24f,
            MetallicSpecular = 0.85f,
            Roughness = 0.16f,
            ClearcoatEnabled = true,
            Clearcoat = 0.92f,
            ClearcoatRoughness = 0.08f,
        };
        _bodyNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildPouchFaceMesh(PackWidth, -halfH, tearY, +1f, vBottom: 1.0f, vTop: 0.08f),
            MaterialOverride = frontMat,
        });

        // 2. 鼓胀袋身背面（深墨铝箔拉丝金属背板）
        var backMat = new StandardMaterial3D
        {
            AlbedoColor = new Color("151C2C"),
            Metallic = 0.72f,
            MetallicSpecular = 0.90f,
            Roughness = 0.24f,
            ClearcoatEnabled = true,
            Clearcoat = 0.7f,
            EmissionEnabled = true,
            Emission = accentColor.Darkened(0.75f),
            EmissionEnergyMultiplier = 0.35f,
        };
        _bodyNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildPouchFaceMesh(PackWidth, -halfH, tearY, -1f, vBottom: 1.0f, vTop: 0.08f),
            MaterialOverride = backMat,
        });

        // 3. 袋身左右金属热封压边 + 底部锯齿压纹热封边
        var crimpMat = new StandardMaterial3D
        {
            AlbedoColor = accentColor.Lerp(new Color("CBD5E1"), 0.45f),
            Metallic = 0.82f,
            MetallicSpecular = 0.95f,
            Roughness = 0.20f,
            ClearcoatEnabled = true,
            Clearcoat = 0.85f,
        };
        _bodyNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildCrimpBarMesh(PackWidth * 1.015f, 0.14f, 0.045f, teeth: 24, teethAtBottom: true),
            MaterialOverride = crimpMat,
            Position = new Vector3(0f, -halfH - 0.04f, 0f),
        });

        // 袋身左右严密贴合的金属压边条（随袋身整体旋转，不产生脱缝）
        var sideRimMat = new StandardMaterial3D
        {
            AlbedoColor = accentColor.Lerp(new Color("E2E8F0"), 0.35f),
            Metallic = 0.78f,
            Roughness = 0.16f,
            ClearcoatEnabled = true,
            Clearcoat = 0.9f,
            EmissionEnabled = true,
            Emission = accentColor,
            EmissionEnergyMultiplier = 0.25f,
        };
        float sideH = tearY + halfH;
        float sideMidY = (-halfH + tearY) * 0.5f;
        foreach (float sx in new[] { -PackWidth * 0.5f, +PackWidth * 0.5f })
        {
            _bodyNode.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.032f, sideH, 0.044f) },
                MaterialOverride = sideRimMat,
                Position = new Vector3(sx, sideMidY, 0f),
            });
        }
        // 顶部封条左右同色金属压边（与下部精准对齐）
        float topSideH = halfH - tearY;
        float topSideMidY = (tearY + halfH) * 0.5f;
        foreach (float sx in new[] { -PackWidth * 0.5f, +PackWidth * 0.5f })
        {
            _topStripNode.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(0.032f, topSideH, 0.044f) },
                MaterialOverride = sideRimMat,
                Position = new Vector3(sx, topSideMidY, 0f),
            });
        }

        // 4. 顶部可撕开锯齿封条（包含封面最顶 8% 贴图 + 顶部锯齿金属压边）
        _topStripNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildPouchFaceMesh(PackWidth, tearY, halfH, +1f, vBottom: 0.08f, vTop: 0.0f),
            MaterialOverride = frontMat,
        });
        _topStripNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildPouchFaceMesh(PackWidth, tearY, halfH, -1f, vBottom: 0.08f, vTop: 0.0f),
            MaterialOverride = backMat,
        });
        _topStripNode.AddChild(new MeshInstance3D
        {
            Mesh = BuildCrimpBarMesh(PackWidth * 1.015f, 0.15f, 0.048f, teeth: 24, teethAtBottom: false),
            MaterialOverride = crimpMat,
            Position = new Vector3(0f, halfH + 0.04f, 0f),
        });

        // 5. 撕裂虚线发光条（引导玩家划过/点击撕开）
        _seamGlow = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(PackWidth * 1.04f, 0.026f, 0.11f) },
            Position = new Vector3(0f, tearY, 0f),
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = StudioMaterials.PopYellow,
                EmissionEnabled = true,
                Emission = StudioMaterials.PopYellow,
                EmissionEnergyMultiplier = 1.6f,
            },
        };
        _bodyNode.AddChild(_seamGlow);

        // 6. 撕开瞬间从封口喷发的金青光柱（默认隐藏）
        _innerBurst = new MeshInstance3D
        {
            Mesh = new CylinderMesh { TopRadius = 0.65f, BottomRadius = 0.18f, Height = 1.8f, RadialSegments = 20 },
            Position = new Vector3(0f, tearY + 0.55f, 0.05f),
            Visible = false,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(1.0f, 0.90f, 0.35f, 0.78f),
                EmissionEnabled = true,
                Emission = accentColor.Lerp(StudioMaterials.PopYellow, 0.6f),
                EmissionEnergyMultiplier = 2.4f,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        };
        AddChild(_innerBurst);

        _burstLight = new OmniLight3D
        {
            Position = new Vector3(0f, tearY + 0.3f, 0.6f),
            LightColor = StudioMaterials.PopYellow,
            LightEnergy = 4.0f,
            OmniRange = 6.0f,
            Visible = false,
        };
        AddChild(_burstLight);
    }

    /// <summary>生成鼓胀枕形铝箔正面/背面曲面网格（自动校验 Godot CW 外法线绕序，100% 不剔除）。</summary>
    private static ArrayMesh BuildPouchFaceMesh(float width, float yMin, float yMax, float zSign, float vBottom, float vTop)
    {
        const int cols = 14;
        const int rows = 16;
        float halfW = width * 0.5f;
        float fullHalfH = PackHeight * 0.5f;

        var grid = new Vector3[rows + 1, cols + 1];
        var uvs = new Vector2[rows + 1, cols + 1];

        for (int r = 0; r <= rows; r++)
        {
            float ty = (float)r / rows;
            float y = Mathf.Lerp(yMin, yMax, ty);
            float ny = Mathf.Clamp(y / fullHalfH, -1f, 1f); // -1..+1 across whole pack
            float bulgeY = Mathf.Pow(Mathf.Cos(ny * Mathf.Pi * 0.5f), 0.75f);
            float v = Mathf.Lerp(vBottom, vTop, ty);

            for (int c = 0; c <= cols; c++)
            {
                float tx = (float)c / cols;
                float x = Mathf.Lerp(-halfW, +halfW, tx);
                float nx = (tx - 0.5f) * 2f; // -1..+1
                float bulgeX = Mathf.Pow(Mathf.Cos(nx * Mathf.Pi * 0.5f), 0.70f);
                float z = zSign * (0.018f + PackBulgeZ * bulgeX * bulgeY);

                grid[r, c] = new Vector3(x, y, z);
                float u = zSign > 0f ? tx : (1f - tx);
                uvs[r, c] = new Vector2(u, v);
            }
        }

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 desiredDir = new(0f, 0f, zSign);

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                EmitQuadOutward(st,
                    grid[r, c], uvs[r, c],
                    grid[r, c + 1], uvs[r, c + 1],
                    grid[r + 1, c + 1], uvs[r + 1, c + 1],
                    grid[r + 1, c], uvs[r + 1, c],
                    desiredDir);
            }
        }

        st.GenerateNormals();
        st.GenerateTangents();
        return st.Commit();
    }

    private static void EmitQuadOutward(
        SurfaceTool st,
        Vector3 p0, Vector2 uv0,
        Vector3 p1, Vector2 uv1,
        Vector3 p2, Vector2 uv2,
        Vector3 p3, Vector2 uv3,
        Vector3 desiredDir)
    {
        EmitTri(st, p0, uv0, p1, uv1, p2, uv2, desiredDir);
        EmitTri(st, p0, uv0, p2, uv2, p3, uv3, desiredDir);
    }

    private static void EmitTri(SurfaceTool st, Vector3 a, Vector2 uva, Vector3 b, Vector2 uvb, Vector3 c, Vector2 uvc, Vector3 desiredDir)
    {
        Vector3 outN = (c - a).Cross(b - a);
        if (outN.LengthSquared() < 1e-10f) return;
        if (outN.Dot(desiredDir) < 0f)
        {
            (b, c) = (c, b);
            (uvb, uvc) = (uvc, uvb);
        }
        st.SetUV(uva); st.AddVertex(a);
        st.SetUV(uvb); st.AddVertex(b);
        st.SetUV(uvc); st.AddVertex(c);
    }

    /// <summary>生成锯齿状金属热封压边（上/下边缘带实体立体锯齿）。</summary>
    private static ArrayMesh BuildCrimpBarMesh(float width, float height, float depth, int teeth, bool teethAtBottom)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float halfW = width * 0.5f;
        float halfH = height * 0.5f;
        float halfD = depth * 0.5f;
        float step = width / teeth;

        // 主体热封压条
        var box = new BoxMesh { Size = new Vector3(width, height * 0.72f, depth) };
        st.AppendFrom(box, 0, Transform3D.Identity);

        // 锯齿阵列
        float baseY = teethAtBottom ? -halfH * 0.72f : +halfH * 0.72f;
        float tipY = teethAtBottom ? -halfH * 1.18f : +halfH * 1.18f;
        for (int i = 0; i < teeth; i++)
        {
            float x0 = -halfW + i * step;
            float x1 = x0 + step;
            float xm = (x0 + x1) * 0.5f;

            // 正面齿三角
            EmitTri(st, new Vector3(x0, baseY, +halfD), Vector2.Zero, new Vector3(x1, baseY, +halfD), Vector2.Right, new Vector3(xm, tipY, 0f), Vector2.Up, Vector3.Back);
            // 背面齿三角
            EmitTri(st, new Vector3(x0, baseY, -halfD), Vector2.Zero, new Vector3(x1, baseY, -halfD), Vector2.Right, new Vector3(xm, tipY, 0f), Vector2.Up, Vector3.Forward);
        }

        st.GenerateNormals();
        return st.Commit();
    }

    private static readonly Dictionary<string, Texture2D> _coverCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 加载补充包封面贴图并自动按 1:2 补充包比例居中裁剪（避免 1:1 卡图在 3D 袋身被纵向拉扁或在 2D 槽位上下留黑边）。
    /// </summary>
    public static Texture2D? LoadCoverTexture(string resPath)
    {
        if (string.IsNullOrWhiteSpace(resPath)) return null;
        if (_coverCache.TryGetValue(resPath, out var cached)) return cached;

        Texture2D? rawTex = null;
        Image? img = null;

        if (ResourceLoader.Exists(resPath))
        {
            rawTex = GD.Load<Texture2D>(resPath);
            if (rawTex != null) img = rawTex.GetImage();
        }
        if (img == null)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            if (System.IO.File.Exists(abs))
            {
                var loaded = new Image();
                if (loaded.Load(abs) == Error.Ok) img = loaded;
            }
        }
        if (img == null) return rawTex;

        int w = img.GetWidth();
        int h = img.GetHeight();
        if (w <= 0 || h <= 0) return rawTex;

        const float targetRatio = PackWidth / PackHeight; // 约 1:2 (0.5126)
        float ratio = (float)w / h;

        Texture2D finalTex;
        if (Mathf.Abs(ratio - targetRatio) <= 0.06f)
        {
            finalTex = rawTex ?? ImageTexture.CreateFromImage(img);
        }
        else
        {
            if (img.IsCompressed())
                img.Decompress();

            Rect2I region;
            if (ratio > targetRatio)
            {
                // 图偏宽（如 1:1 卡牌原画）：保留全高，左右等距居中裁剪出 1:2 核心构图
                int cropW = Math.Clamp((int)Mathf.Round(h * targetRatio), 1, w);
                int cropX = (w - cropW) / 2;
                region = new Rect2I(cropX, 0, cropW, h);
            }
            else
            {
                // 图偏长：保留全宽，上下居中裁剪
                int cropH = Math.Clamp((int)Mathf.Round(w / targetRatio), 1, h);
                int cropY = (h - cropH) / 2;
                region = new Rect2I(0, cropY, w, cropH);
            }

            var cropped = img.GetRegion(region);
            finalTex = ImageTexture.CreateFromImage(cropped);
        }

        _coverCache[resPath] = finalTex;
        return finalTex;
    }
}
