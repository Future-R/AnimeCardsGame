using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum QualityTier { High, Medium, Low }

/// <summary>
/// 3D 模玩亚克力材质与摄影棚环境生成器（规范见 docs/08_美术与UI规范.md）。
/// 统一在一处控制 PBR 参数与画质分级，避免散落在场景节点中。
/// </summary>
public static class StudioMaterials
{
    public static readonly Color TeamABlue = new("7FB8FF");
    public static readonly Color TeamBCoral = new("FF8A7A");
    public static readonly Color StudioBackdrop = new("E9E6E1");

    /// <summary>亚克力正反主平面材质（高透 + 清漆反射 + 菲涅尔边缘提亮）。</summary>
    public static StandardMaterial3D CreateClearAcrylicFace(bool enableRefraction, int renderPriority = 1)
    {
        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.98f, 0.99f, 1.0f, 0.14f),
            Metallic = 0.0f,
            Roughness = 0.06f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.03f,
            RimEnabled = true,
            Rim = 0.30f,
            RimTint = 0.15f,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            RenderPriority = renderPriority,
        };
        if (enableRefraction)
        {
            mat.RefractionEnabled = true;
            mat.RefractionScale = 0.012f;
        }
        return mat;
    }

    /// <summary>亚克力倒角与抛光边缘材质（只用边缘颜色区分稀有度，不加花纹边框）。</summary>
    public static StandardMaterial3D CreateAcrylicEdge(Rarity rarity, int renderPriority = 1)
    {
        Color edgeColor = rarity switch
        {
            Rarity.Rare => new Color(0.60f, 0.82f, 1.00f, 0.46f),      // 淡蓝
            Rarity.Epic => new Color(0.80f, 0.64f, 1.00f, 0.46f),      // 淡紫
            Rarity.Legendary => new Color(1.00f, 0.84f, 0.46f, 0.50f), // 淡金
            _ => new Color(0.95f, 0.97f, 1.00f, 0.36f),                // 普通透明
        };
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = edgeColor,
            Metallic = 0.0f,
            Roughness = 0.11f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.04f,
            RimEnabled = true,
            Rim = 0.55f,
            RimTint = 0.35f,
            RenderPriority = renderPriority,
        };
    }

    /// <summary>磨砂亚克力（陷阱盖牌、法术凹槽、冻结外壳）。</summary>
    public static StandardMaterial3D CreateFrostedAcrylic(Color? tint = null, float alpha = 0.62f, int renderPriority = 1)
    {
        var baseCol = tint ?? new Color(0.93f, 0.95f, 0.98f);
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(baseCol.R, baseCol.G, baseCol.B, alpha),
            Metallic = 0.0f,
            Roughness = 0.45f,
            ClearcoatEnabled = true,
            Clearcoat = 0.45f,
            ClearcoatRoughness = 0.22f,
            RimEnabled = true,
            Rim = 0.40f,
            RimTint = 0.20f,
            RenderPriority = renderPriority,
        };
    }

    /// <summary>圣盾薄壳材质（极薄高反透明壳）。</summary>
    public static StandardMaterial3D CreateDivineShieldShell()
    {
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.95f, 0.72f, 0.16f),
            Metallic = 0.0f,
            Roughness = 0.04f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.02f,
            RimEnabled = true,
            Rim = 0.75f,
            RimTint = 0.5f,
            RenderPriority = 2,
        };
    }

    /// <summary>哑光树脂（底座、桌面外框）。</summary>
    public static StandardMaterial3D CreateMatteResin(Color color, float roughness = 0.60f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Metallic = 0.04f,
            Roughness = roughness,
        };
    }

    /// <summary>内层印刷卡图材质（不透明，带裁切防拉伸 UV）。</summary>
    public static StandardMaterial3D CreateInnerPrintMaterial(Texture2D? art, float targetAspect, Color fallbackColor)
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = art != null ? Colors.White : fallbackColor,
            AlbedoTexture = art,
            Roughness = 0.38f,
            Metallic = 0.0f,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        if (art != null && art.GetHeight() > 0)
        {
            float texAspect = (float)art.GetWidth() / art.GetHeight();
            if (texAspect > targetAspect)
            {
                float scaleX = targetAspect / texAspect;
                mat.Uv1Scale = new Vector3(scaleX, 1f, 1f);
                mat.Uv1Offset = new Vector3((1f - scaleX) * 0.5f, 0f, 0f);
            }
            else
            {
                float scaleY = texAspect / targetAspect;
                mat.Uv1Scale = new Vector3(1f, scaleY, 1f);
                mat.Uv1Offset = new Vector3(0f, (1f - scaleY) * 0.5f, 0f);
            }
        }
        return mat;
    }

    /// <summary>底座下的烘焙接触阴影贴花材质（中低画质无 SSAO 时也保持模玩落地分量感）。</summary>
    public static StandardMaterial3D CreateContactShadowMaterial()
    {
        const int size = 64;
        var img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x + 0.5f) / size * 2f - 1f;
                float ny = (y + 0.5f) / size * 2f - 1f;
                float d = Mathf.Sqrt(nx * nx + ny * ny);
                float a = Mathf.Clamp(1f - d, 0f, 1f);
                a = a * a * 0.34f;
                img.SetPixel(x, y, new Color(0.08f, 0.07f, 0.06f, a));
            }
        }
        var tex = ImageTexture.CreateFromImage(img);
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoTexture = tex,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            RenderPriority = -1,
        };
    }

    /// <summary>
    /// 程序化生成摄影棚柔光箱 HDR 全景贴图（RgbaF 浮点高动态范围）。
    /// 提供干净锐利的柔光箱高光反射，同时背景只显示纯净暖灰底色。
    /// </summary>
    public static Godot.Environment CreateStudioEnvironment(QualityTier tier)
    {
        const int w = 256, h = 128;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgbaf);
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;             // 0 = 天顶, 1 = 地面
            float theta = v * Mathf.Pi;
            float sinT = Mathf.Sin(theta);
            float cosT = Mathf.Cos(theta);

            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float phi = (u - 0.5f) * Mathf.Tau;
                var dir = new Vector3(sinT * Mathf.Sin(phi), cosT, sinT * Mathf.Cos(phi));

                // 棚拍柔和基底
                float hemi = Mathf.Clamp(dir.Y * 0.5f + 0.5f, 0f, 1f);
                var col = new Color(0.36f, 0.35f, 0.33f).Lerp(new Color(0.82f, 0.80f, 0.77f), hemi);

                // 顶部主柔光箱（给亚克力倒角与桌面打出通透条形反射）
                if (dir.Y > 0.35f)
                {
                    float sx = dir.X / Mathf.Max(0.2f, dir.Y);
                    float sz = (dir.Z + 0.25f) / Mathf.Max(0.2f, dir.Y);
                    float box = SoftBox(sx, sz, 0.85f, 0.45f, 0.12f);
                    col += new Color(3.4f, 3.3f, 3.15f) * box;
                }

                // 左前冷调补光条
                float leftStrip = SoftBox(dir.X + 0.72f, dir.Y - 0.32f, 0.22f, 0.30f, 0.10f) * (dir.Z > -0.2f ? 1f : 0f);
                col += new Color(1.5f, 1.65f, 1.9f) * leftStrip;

                // 右后暖调轮廓光条
                float rimStrip = SoftBox(dir.X - 0.68f, dir.Y - 0.38f, 0.20f, 0.34f, 0.10f) * (dir.Z < 0.2f ? 1f : 0f);
                col += new Color(2.2f, 1.95f, 1.65f) * rimStrip;

                col.A = 1f;
                img.SetPixel(x, y, col);
            }
        }

        var hdrTex = ImageTexture.CreateFromImage(img);
        var skyMat = new PanoramaSkyMaterial { Panorama = hdrTex };
        var sky = new Sky { SkyMaterial = skyMat, RadianceSize = Sky.RadianceSizeEnum.Size256 };

        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = StudioBackdrop,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.85f,
            AmbientLightEnergy = 0.95f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.02f,
            SsaoEnabled = tier == QualityTier.High,
            SsaoRadius = 0.35f,
            SsaoIntensity = 1.2f,
            SsrEnabled = tier == QualityTier.High,
            SsrMaxSteps = 48,
            SsrFadeIn = 0.12f,
            SsrFadeOut = 2.0f,
            GlowEnabled = false,
        };
        return env;
    }

    private static float SoftBox(float x, float y, float halfW, float halfH, float feather)
    {
        float dx = Mathf.Max(Mathf.Abs(x) - halfW, 0f);
        float dy = Mathf.Max(Mathf.Abs(y) - halfH, 0f);
        float dist = Mathf.Sqrt(dx * dx + dy * dy);
        return 1f - Mathf.SmoothStep(0f, feather, dist);
    }
}
