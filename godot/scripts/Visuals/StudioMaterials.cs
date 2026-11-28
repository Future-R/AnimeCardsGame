using System.Collections.Generic;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.Visuals;

public enum QualityTier { High, Medium, Low }

/// <summary>
/// 3D 波普亚克力模玩材质与摄影棚环境生成器（内置材质/纹理缓存池，彻底消除每帧重复分配、纹理泄漏与 SSR 闪烁）。
/// </summary>
public static class StudioMaterials
{
    public static readonly Color InkBlack = new("121521");
    public static readonly Color TeamACyan = new("00D8FF");
    public static readonly Color TeamBMagenta = new("FF2A6D");
    public static readonly Color PopYellow = new("FFD600");
    public static readonly Color PopRed = new("FF1E46");
    public static readonly Color PopBlue = new("0077FF");
    public static readonly Color PopGreen = new("00E070");
    public static readonly Color IceCyan = new("38ECFF");
    public static readonly Color StudioBackdrop = new("DCE4F2");

    private static readonly Dictionary<uint, StandardMaterial3D> BadgeFillCache = new();
    private static readonly Dictionary<Rarity, StandardMaterial3D> EdgeCache = new();
    private static StandardMaterial3D? _clearFaceNoRefract;
    private static StandardMaterial3D? _clearFaceRefract;
    private static StandardMaterial3D? _playmatMaterial;
    private static StandardMaterial3D? _shieldFaceMat;
    private static StandardMaterial3D? _shieldRimMat;
    private static StandardMaterial3D? _frostOverlayMat;
    private static StandardMaterial3D? _iceCrystalMat;
    private static readonly Dictionary<ulong, StandardMaterial3D> CardBackCache = new();
    private static Sky? _cachedStudioSky;

    public static StandardMaterial3D CreateClearAcrylicFace(bool enableRefraction, int renderPriority = 1)
    {
        if (renderPriority == 1)
        {
            if (enableRefraction && _clearFaceRefract != null) return _clearFaceRefract;
            if (!enableRefraction && _clearFaceNoRefract != null) return _clearFaceNoRefract;
        }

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
            mat.RefractionScale = 0.004f;
        }

        if (renderPriority == 1)
        {
            if (enableRefraction) _clearFaceRefract = mat;
            else _clearFaceNoRefract = mat;
        }
        return mat;
    }

    public static StandardMaterial3D CreateAcrylicEdge(Rarity rarity, int renderPriority = 1)
    {
        if (renderPriority == 1 && EdgeCache.TryGetValue(rarity, out var cached))
            return cached;

        var (edgeCol, emitCol, emitEnergy) = rarity switch
        {
            Rarity.Rare => (new Color(0.00f, 0.85f, 1.00f, 0.82f), new Color("00D8FF"), 0.36f),
            Rarity.Epic => (new Color(1.00f, 0.16f, 0.78f, 0.82f), new Color("FF2AE0"), 0.36f),
            Rarity.Legendary => (new Color(1.00f, 0.82f, 0.00f, 0.86f), new Color("FFC800"), 0.42f),
            _ => (new Color(0.70f, 0.94f, 1.00f, 0.68f), new Color("8CEBFF"), 0.18f),
        };
        var mat = new StandardMaterial3D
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
        if (renderPriority == 1) EdgeCache[rarity] = mat;
        return mat;
    }

    /// <summary>波普高饱和纯色锁色材质（按 RGBA32 缓存复用，杜绝每帧新建材质引起的管线频闪）。</summary>
    public static StandardMaterial3D CreatePopBadgeFill(Color color, float emissionBoost = 0f)
    {
        uint key = color.ToRgba32();
        if (BadgeFillCache.TryGetValue(key, out var cached)) return cached;

        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color,
        };
        BadgeFillCache[key] = mat;
        return mat;
    }

    public static StandardMaterial3D CreateMatteResin(Color color, float roughness = 0.56f)
    {
        return new StandardMaterial3D
        {
            AlbedoColor = color,
            Metallic = 0.04f,
            Roughness = roughness,
        };
    }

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

    /// <summary>高辨识度屏障力场材质：正面带通透暖金能量光膜，外框发出鲜明电光亮黄双层护盾光环。</summary>
    public static (StandardMaterial3D Face, StandardMaterial3D Rim) CreateDivineShieldMaterials()
    {
        _shieldFaceMat ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.90f, 0.18f, 0.22f),
            Roughness = 0.04f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.02f,
            EmissionEnabled = true,
            Emission = new Color("FFE640"),
            EmissionEnergyMultiplier = 0.28f,
            RenderPriority = 3,
        };
        _shieldRimMat ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 0.92f, 0.10f, 0.95f),
            RenderPriority = 4,
        };
        return (_shieldFaceMat, _shieldRimMat);
    }

    /// <summary>高辨识度冰冻材质（冰面寒霜覆层 + 立体冰棱晶块）。</summary>
    public static (StandardMaterial3D FrostGlaze, StandardMaterial3D IceShard) CreateFreezeMaterials()
    {
        _frostOverlayMat ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.22f, 0.90f, 1.0f, 0.42f),
            Roughness = 0.28f,
            EmissionEnabled = true,
            Emission = new Color("38ECFF"),
            EmissionEnergyMultiplier = 0.35f,
            RenderPriority = 3,
        };
        _iceCrystalMat ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.55f, 0.96f, 1.0f, 0.88f),
            Roughness = 0.08f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            EmissionEnabled = true,
            Emission = new Color("66F4FF"),
            EmissionEnergyMultiplier = 0.45f,
            RenderPriority = 4,
        };
        return (_frostOverlayMat, _iceCrystalMat);
    }

    public static StandardMaterial3D CreateSquareArtMaterial(Texture2D? art, Color fallbackColor)
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = art != null ? new Color(0.92f, 0.92f, 0.93f) : fallbackColor,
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

    public static StandardMaterial3D CreatePopCardBackMaterial(Color accentA, Color accentB)
    {
        ulong key = ((ulong)accentA.ToRgba32() << 32) | accentB.ToRgba32();
        if (CardBackCache.TryGetValue(key, out var cached)) return cached;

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
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = backTex,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Roughness = 0.35f,
            EmissionEnabled = true,
            EmissionTexture = backTex,
            EmissionEnergyMultiplier = 0.12f,
        };
        CardBackCache[key] = mat;
        return mat;
    }

    public static StandardMaterial3D CreatePopPlaymatMaterial()
    {
        if (_playmatMaterial != null) return _playmatMaterial;

        const int w = 1024, h = 512;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        var baseWhite = new Color("DCE4F2");
        var cyanDot = new Color("4AD4F5");
        var pinkDot = new Color("F56B9A");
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

                if (ny < 0.45f) col = col.Lerp(new Color("F5D8E4"), 0.34f);
                else if (ny > 0.55f) col = col.Lerp(new Color("D2ECFA"), 0.38f);

                const int cell = 20;
                float cx = (x % cell) - cell * 0.5f + 0.5f;
                float cy = (y % cell) - cell * 0.5f + 0.5f;
                float dist = Mathf.Sqrt(cx * cx + cy * cy);

                float topIntensity = Mathf.Clamp(1.15f - (nx * 1.35f + ny * 1.55f), 0f, 1f);
                float botIntensity = Mathf.Clamp(1.15f - ((1f - nx) * 1.35f + (1f - ny) * 1.55f), 0f, 1f);
                if (topIntensity > 0.05f && dist < topIntensity * 7.2f)
                    col = pinkDot;
                else if (botIntensity > 0.05f && dist < botIntensity * 7.2f)
                    col = cyanDot;

                int sumXY = x + y;
                if (sumXY < 135) col = pinkStripe;
                else if (sumXY is >= 135 and < 148) col = ink;
                else if (sumXY is >= 148 and < 190) col = yellowStripe;
                else if (sumXY is >= 190 and < 200) col = ink;

                int revSum = (w - 1 - x) + (h - 1 - y);
                if (revSum < 135) col = cyanStripe;
                else if (revSum is >= 135 and < 148) col = ink;
                else if (revSum is >= 148 and < 190) col = yellowStripe;
                else if (revSum is >= 190 and < 200) col = ink;

                if (Mathf.Abs(y - h / 2) <= 2 && ((x / 24) % 2 == 0) && x is > 70 and < w - 70)
                    col = new Color("7D8EB0");

                bool frame = (x is >= 14 and <= 21 && y is >= 12 and <= h - 13)
                    || (x is >= w - 22 and <= w - 15 && y is >= 12 and <= h - 13)
                    || (y is >= 12 and <= 19 && x is >= 14 and <= w - 15)
                    || (y is >= h - 20 and <= h - 13 && x is >= 14 and <= w - 15);
                if (frame) col = ink;

                img.SetPixel(x, y, col);
            }
        }
        img.GenerateMipmaps();

        // 哑光缎面桌垫：关闭 Clearcoat（消除高光过曝与移动端 Vulkan FP16 反射 NaN 巨型黑块）
        _playmatMaterial = new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            Roughness = 0.56f,
            MetallicSpecular = 0.16f,
            ClearcoatEnabled = false,
        };
        return _playmatMaterial;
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

    /// <summary>摄影棚 HDR 环境（复用单例 Sky，关闭会引起微视差采样闪烁的 SSR，改由稳定的 ReflectionProbe + HDR 反射提供零闪烁质感）。</summary>
    public static Godot.Environment CreateStudioEnvironment(QualityTier tier)
    {
        if (_cachedStudioSky == null)
        {
            const int w = 256, h = 128;
            // 使用安全钳位的 Rgba8/Rgbah 柔和摄影棚柔光箱，避免移动端 FP16 HDR 溢出导致黑块与桌面过曝
            var img = Image.CreateEmpty(w, h, false, Image.Format.Rgbah);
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
                    var col = new Color(0.32f, 0.35f, 0.42f).Lerp(new Color(0.68f, 0.72f, 0.80f), hemi);

                    if (dir.Y > 0.38f)
                    {
                        float sx = dir.X / Mathf.Max(0.25f, dir.Y);
                        float sz = (dir.Z + 0.18f) / Mathf.Max(0.25f, dir.Y);
                        col += new Color(1.15f, 1.18f, 1.22f) * SoftBox(sx, sz, 0.85f, 0.40f, 0.14f);
                    }

                    float leftCyan = SoftBox(dir.X + 0.72f, dir.Y - 0.32f, 0.22f, 0.30f, 0.12f) * (dir.Z > -0.2f ? 1f : 0f);
                    col += new Color(0.45f, 0.85f, 1.10f) * leftCyan;

                    float rightPink = SoftBox(dir.X - 0.68f, dir.Y - 0.36f, 0.20f, 0.32f, 0.12f) * (dir.Z < 0.2f ? 1f : 0f);
                    col += new Color(1.05f, 0.52f, 0.78f) * rightPink;

                    col = new Color(
                        Mathf.Clamp(col.R, 0f, 1.55f),
                        Mathf.Clamp(col.G, 0f, 1.55f),
                        Mathf.Clamp(col.B, 0f, 1.55f),
                        1f);
                    img.SetPixel(x, y, col);
                }
            }

            _cachedStudioSky = new Sky
            {
                SkyMaterial = new PanoramaSkyMaterial { Panorama = ImageTexture.CreateFromImage(img) },
                RadianceSize = Sky.RadianceSizeEnum.Size128,
            };
        }

        return new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = StudioBackdrop,
            Sky = _cachedStudioSky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.72f,
            AmbientLightEnergy = 0.48f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Aces,
            TonemapExposure = 0.82f,
            AdjustmentEnabled = true,
            AdjustmentContrast = 1.04f,
            AdjustmentSaturation = 1.12f,
            SsaoEnabled = tier == QualityTier.High && !OS.HasFeature("mobile"),
            SsaoRadius = 0.35f,
            SsaoIntensity = 1.05f,
            SsrEnabled = false,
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
