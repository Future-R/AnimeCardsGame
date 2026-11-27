using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum QualityTier { High, Medium, Low }

/// <summary>
/// 3D 波普亚克力模玩材质、程序化波普网点桌垫纹理与摄影棚环境生成器（规范见 docs/08_美术与UI规范.md）。
/// </summary>
public static class StudioMaterials
{
    // 高饱和波普核心色板
    public static readonly Color InkBlack = new("121521");
    public static readonly Color TeamACyan = new("00D8FF");
    public static readonly Color TeamBMagenta = new("FF2A6D");
    public static readonly Color PopYellow = new("FFD600");
    public static readonly Color PopRed = new("FF1E46");
    public static readonly Color PopBlue = new("0077FF");
    public static readonly Color PopGreen = new("00E070");
    public static readonly Color StudioBackdrop = new("E6ECF7");

    /// <summary>亚克力正反主平面材质：高通透清漆层，不遮盖卡图本身的鲜艳色彩。</summary>
    public static StandardMaterial3D CreateClearAcrylicFace(bool enableRefraction, int renderPriority = 1)
    {
        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 1.0f, 1.0f, 0.035f),
            Metallic = 0.0f,
            Roughness = 0.05f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
            ClearcoatEnabled = true,
            Clearcoat = 0.85f,
            ClearcoatRoughness = 0.03f,
            RimEnabled = true,
            Rim = 0.20f,
            RimTint = 0.1f,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            RenderPriority = renderPriority,
        };
        if (enableRefraction)
        {
            mat.RefractionEnabled = true;
            mat.RefractionScale = 0.005f;
        }
        return mat;
    }

    /// <summary>集光荧光亚克力倒角与切边材质（波普高饱和导光切边）。</summary>
    public static StandardMaterial3D CreateAcrylicEdge(Rarity rarity, int renderPriority = 1)
    {
        var (edgeCol, emitCol, emitEnergy) = rarity switch
        {
            Rarity.Rare => (new Color(0.00f, 0.85f, 1.00f, 0.82f), new Color("00D8FF"), 0.55f),      // 电光青
            Rarity.Epic => (new Color(1.00f, 0.16f, 0.78f, 0.82f), new Color("FF2AE0"), 0.55f),      // 波普品红
            Rarity.Legendary => (new Color(1.00f, 0.82f, 0.00f, 0.86f), new Color("FFC800"), 0.62f), // 荧光金
            _ => (new Color(0.70f, 0.94f, 1.00f, 0.68f), new Color("8CEBFF"), 0.28f),                // 冰透青白
        };
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = edgeCol,
            Metallic = 0.0f,
            Roughness = 0.08f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.03f,
            EmissionEnabled = true,
            Emission = emitCol,
            EmissionEnergyMultiplier = emitEnergy,
            RenderPriority = renderPriority,
        };
    }

    /// <summary>
    /// 波普高饱和纯色徽章芯材质（Unshaded 锁色，彻底杜绝顶光冲淡导致蓝底白字/红底白字反差下降）。
    /// </summary>
    public static StandardMaterial3D CreatePopBadgeFill(Color color, float emissionBoost = 0f)
    {
        return new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color,
        };
    }

    /// <summary>哑光树脂材质（深墨黑底座与展台外框）。</summary>
    public static StandardMaterial3D CreateMatteResin(Color color, float roughness = 0.56f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Metallic = 0.04f,
            Roughness = roughness,
        };
    }

    /// <summary>磨砂亚克力材质。</summary>
    public static StandardMaterial3D CreateFrostedAcrylic(Color tint, float alpha = 0.68f, int renderPriority = 1)
    {
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(tint.R, tint.G, tint.B, alpha),
            Roughness = 0.36f,
            RenderPriority = renderPriority,
        };
    }

    /// <summary>圣盾外环材质：正面完全通透，侧边倒角发出高饱和电光金亮环。</summary>
    public static (StandardMaterial3D Face, StandardMaterial3D Rim) CreateDivineShieldMaterials()
    {
        var face = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.98f, 0.85f, 0.015f),
            Roughness = 0.03f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.02f,
            RenderPriority = 2,
        };
        var rim = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.86f, 0.05f, 0.82f),
            Roughness = 0.06f,
            EmissionEnabled = true,
            Emission = new Color("FFD600"),
            EmissionEnergyMultiplier = 0.85f,
            RenderPriority = 2,
        };
        return (face, rim);
    }

    /// <summary>1:1 正方形卡图内层印刷材质（Unshaded 还原原画亮部细节不曝光过曝，3D 光影与高光由外层清漆亚克力壳承担）。</summary>
    public static StandardMaterial3D CreateSquareArtMaterial(Texture2D? art, Color fallbackColor)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = art != null ? new Color(0.95f, 0.95f, 0.96f) : fallbackColor,
            AlbedoTexture = art,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
        };
        if (art != null && art.GetHeight() > 0 && art.GetWidth() != art.GetHeight())
        {
            float texAspect = (float)art.GetWidth() / art.GetHeight();
            if (texAspect > 1f)
            {
                float sx = 1f / texAspect;
                mat.Uv1Scale = new Vector3(sx, 1f, 1f);
                mat.Uv1Offset = new Vector3((1f - sx) * 0.5f, 0f, 0f);
            }
            else
            {
                float sy = texAspect;
                mat.Uv1Scale = new Vector3(1f, sy, 1f);
                mat.Uv1Offset = new Vector3(0f, (1f - sy) * 0.5f, 0f);
            }
        }
        return mat;
    }

    /// <summary>程序化生成波普陷阱盖牌/牌库卡背纹理（深墨黑底 + 品红/亮黄/电青高饱和斜切条纹与网点）。</summary>
    public static StandardMaterial3D CreatePopCardBackMaterial(Color accentA, Color accentB)
    {
        const int sz = 256;
        var img = Image.CreateEmpty(sz, sz, false, Image.Format.Rgba8);
        var bg = InkBlack;
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                var c = bg;
                int diag = x + y;
                if (diag is > 135 and < 180) c = accentA;
                else if (diag is > 190 and < 218) c = accentB;
                else if (diag > 235)
                {
                    float dx = (x % 18) - 9f, dy = (y % 18) - 9f;
                    if (dx * dx + dy * dy < 18f) c = accentA;
                }

                bool border = x is >= 10 and <= 17 || x is >= sz - 18 and <= sz - 11
                    || y is >= 10 and <= 17 || y is >= sz - 18 and <= sz - 11;
                if (border) c = Colors.White;
                img.SetPixel(x, y, c);
            }
        }
        img.GenerateMipmaps();
        var backTex = ImageTexture.CreateFromImage(img);
        return new StandardMaterial3D
        {
            AlbedoTexture = backTex,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Roughness = 0.35f,
            EmissionEnabled = true,
            EmissionTexture = backTex,
            EmissionEnergyMultiplier = 0.12f,
        };
    }

    /// <summary>
    /// 程序化生成波普撞色网点桌垫材质：明快冷白底 + 鲜明 Ben-Day 波普圆点阵 + 高饱和品红/电青/亮黄斜切色块 + 墨黑漫画粗描边。
    /// </summary>
    public static StandardMaterial3D CreatePopPlaymatMaterial()
    {
        const int w = 1024, h = 680;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        var baseWhite = new Color("F3F6FC");
        var cyanDot = new Color("5CE1FF");
        var pinkDot = new Color("FF7AA8");
        var yellowStripe = PopYellow;
        var cyanStripe = TeamACyan;
        var pinkStripe = TeamBMagenta;
        var ink = InkBlack;

        for (int y = 0; y < h; y++)
        {
            float ny = (float)y / h;
            for (int x = 0; x < w; x++)
            {
                float nx = (float)x / w;
                var col = baseWhite;

                if (ny < 0.45f) col = col.Lerp(new Color("FFEAF1"), 0.36f);
                else if (ny > 0.55f) col = col.Lerp(new Color("E6F7FF"), 0.40f);

                // 波普 Ben-Day 半调圆点阵（左右两侧显著可见）
                const int cell = 22;
                float cx = (x % cell) - cell * 0.5f + 0.5f;
                float cy = (y % cell) - cell * 0.5f + 0.5f;
                float dist = Mathf.Sqrt(cx * cx + cy * cy);

                float topIntensity = Mathf.Clamp(1.15f - (nx * 1.35f + ny * 1.55f), 0f, 1f);
                float botIntensity = Mathf.Clamp(1.15f - ((1f - nx) * 1.35f + (1f - ny) * 1.55f), 0f, 1f);
                if (topIntensity > 0.05f && dist < topIntensity * 7.8f)
                    col = pinkDot;
                else if (botIntensity > 0.05f && dist < botIntensity * 7.8f)
                    col = cyanDot;

                // 左上高饱和波普斜切色块（品红 + 墨黑粗线 + 亮黄 + 墨黑粗线）
                int sumXY = x + y;
                if (sumXY < 155) col = pinkStripe;
                else if (sumXY is >= 155 and < 170) col = ink;
                else if (sumXY is >= 170 and < 218) col = yellowStripe;
                else if (sumXY is >= 218 and < 230) col = ink;

                // 右下高饱和波普斜切色块（电光青 + 墨黑粗线 + 亮黄 + 墨黑粗线）
                int revSum = (w - 1 - x) + (h - 1 - y);
                if (revSum < 155) col = cyanStripe;
                else if (revSum is >= 155 and < 170) col = ink;
                else if (revSum is >= 170 and < 218) col = yellowStripe;
                else if (revSum is >= 218 and < 230) col = ink;

                // 中央波普黑黄分段中线
                if (Mathf.Abs(y - h / 2) <= 3 && ((x / 24) % 2 == 0) && x is > 70 and < w - 70)
                    col = new Color("9AA8C7");

                // 内圈墨黑漫画粗框线
                bool frame = (x is >= 16 and <= 23 && y is >= 16 and <= h - 17)
                    || (x is >= w - 24 and <= w - 17 && y is >= 16 and <= h - 17)
                    || (y is >= 16 and <= 23 && x is >= 16 and <= w - 17)
                    || (y is >= h - 24 and <= h - 17 && x is >= 16 and <= w - 17);
                if (frame) col = ink;

                img.SetPixel(x, y, col);
            }
        }
        img.GenerateMipmaps();

        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Roughness = 0.22f,
            MetallicSpecular = 0.35f,
            ClearcoatEnabled = true,
            Clearcoat = 0.32f, // 适度清漆：既有桌面反射，又不被天空泛白冲淡波普色彩
            ClearcoatRoughness = 0.08f,
        };
    }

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
                a = a * a * 0.45f;
                img.SetPixel(x, y, new Color(0.04f, 0.05f, 0.08f, a));
            }
        }
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            RenderPriority = -1,
        };
    }

    /// <summary>摄影棚 HDR 环境 + ACES 色彩映射与波普饱和度/对比度增强。</summary>
    public static Godot.Environment CreateStudioEnvironment(QualityTier tier)
    {
        const int w = 256, h = 128;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgbaf);
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            float theta = v * Mathf.Pi;
            float sinT = Mathf.Sin(theta);
            float cosT = Mathf.Cos(theta);

            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float phi = (u - 0.5f) * Mathf.Tau;
                var dir = new Vector3(sinT * Mathf.Sin(phi), cosT, sinT * Mathf.Cos(phi));

                float hemi = Mathf.Clamp(dir.Y * 0.5f + 0.5f, 0f, 1f);
                var col = new Color(0.38f, 0.41f, 0.48f).Lerp(new Color(0.82f, 0.86f, 0.94f), hemi);

                if (dir.Y > 0.38f)
                {
                    float sx = dir.X / Mathf.Max(0.2f, dir.Y);
                    float sz = (dir.Z + 0.18f) / Mathf.Max(0.2f, dir.Y);
                    col += new Color(2.8f, 2.85f, 2.95f) * SoftBox(sx, sz, 0.85f, 0.40f, 0.10f);
                }

                float leftCyan = SoftBox(dir.X + 0.72f, dir.Y - 0.32f, 0.22f, 0.30f, 0.10f) * (dir.Z > -0.2f ? 1f : 0f);
                col += new Color(0.9f, 1.8f, 2.4f) * leftCyan;

                float rightPink = SoftBox(dir.X - 0.68f, dir.Y - 0.36f, 0.20f, 0.32f, 0.10f) * (dir.Z < 0.2f ? 1f : 0f);
                col += new Color(2.3f, 1.1f, 1.7f) * rightPink;

                col.A = 1f;
                img.SetPixel(x, y, col);
            }
        }

        var sky = new Sky
        {
            SkyMaterial = new PanoramaSkyMaterial { Panorama = ImageTexture.CreateFromImage(img) },
            RadianceSize = Sky.RadianceSizeEnum.Size256,
        };

        return new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = StudioBackdrop,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.82f,
            AmbientLightEnergy = 0.80f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 0.98f,
            AdjustmentEnabled = true,
            AdjustmentContrast = 1.07f,
            AdjustmentSaturation = 1.22f, // 强化波普明快色彩表现力
            SsaoEnabled = tier == QualityTier.High,
            SsaoRadius = 0.35f,
            SsaoIntensity = 1.20f,
            SsrEnabled = tier == QualityTier.High,
            SsrMaxSteps = 48,
            SsrFadeIn = 0.12f,
            SsrFadeOut = 2.0f,
            GlowEnabled = false,
        };
    }

    private static float SoftBox(float x, float y, float halfW, float halfH, float feather)
    {
        float dx = Mathf.Max(Mathf.Abs(x) - halfW, 0f);
        float dy = Mathf.Max(Mathf.Abs(y) - halfH, 0f);
        return 1f - Mathf.SmoothStep(0f, feather, Mathf.Sqrt(dx * dx + dy * dy));
    }
}
