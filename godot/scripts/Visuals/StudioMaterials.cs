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

    // 五阶高辨识度稀有度主题色（银灰普通 / 电光蓝稀有 / 霓虹紫史诗 / 璀璨金传说 / 炽虹玫瑰神话）
    public static readonly Color RarityCommon = new("94A3B8");
    public static readonly Color RarityRare = new("00A8FF");
    public static readonly Color RarityEpic = new("D946EF");
    public static readonly Color RarityLegendary = new("FFB800");
    public static readonly Color RarityMythic = new("FF3377");

    /// <summary>全局二次元保色光感方案开关（默认开启；可在系统设置实时切回原版 PBR 对比）。</summary>
    public static bool UseAnimeShader { get; set; } = true;
    /// <summary>全局各向异性过滤开关（默认开启 16x；关闭时退回普通 Trilinear Mipmap 便于设置内肉眼对比）。</summary>
    public static bool AnisotropyEnabled { get; set; } = true;

    public static BaseMaterial3D.TextureFilterEnum CurrentTextureFilter =>
        AnisotropyEnabled
            ? BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic
            : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps;

    public static Color GetRarityColor(Rarity rarity) => rarity switch
    {
        Rarity.Rare => RarityRare,
        Rarity.Epic => RarityEpic,
        Rarity.Legendary => RarityLegendary,
        Rarity.Mythic => RarityMythic,
        _ => RarityCommon,
    };

    public static string GetRarityShortTag(Rarity rarity) => rarity switch
    {
        Rarity.Rare => "稀",
        Rarity.Epic => "史",
        Rarity.Legendary => "传",
        Rarity.Mythic => "神",
        _ => "普",
    };

    private static readonly Dictionary<uint, StandardMaterial3D> BadgeFillCache = new();
    private static readonly Dictionary<uint, StandardMaterial3D> AnodizedMetalCache = new();
    private static readonly Dictionary<Rarity, StandardMaterial3D> EdgeCache = new();
    private static readonly Dictionary<Rarity, StandardMaterial3D> CrystalGemMatCache = new();
    private static StandardMaterial3D? _crystalBezelMat;
    private static StandardMaterial3D? _clearFaceNoRefract;
    private static StandardMaterial3D? _clearFaceRefract;
    private static ShaderMaterial? _animeClearFaceMat;
    private static Shader? _animePrintShaderAniso;
    private static Shader? _animePrintShaderLinear;
    private static Shader? _animePrintAlphaShaderAniso;
    private static Shader? _animePrintAlphaShaderLinear;
    private static Shader? _foilPackShaderAniso;
    private static Shader? _foilPackShaderLinear;
    private static Shader? _acrylicGlazeShader;
    private static StandardMaterial3D? _echoBlueFaceNoRefract;
    private static StandardMaterial3D? _echoBlueFaceRefract;
    private static StandardMaterial3D? _echoBlueEdge;
    private static StandardMaterial3D? _windSwirlPrimary;
    private static StandardMaterial3D? _windSwirlSecondary;
    private static StandardMaterial3D? _playmatMaterial;
    private static StandardMaterial3D? _shieldFaceMat;
    private static StandardMaterial3D? _shieldRimMat;
    private static StandardMaterial3D? _frostOverlayMat;
    private static StandardMaterial3D? _iceCrystalMat;
    private static readonly Dictionary<ulong, StandardMaterial3D> CardBackCache = new();
    private static Sky? _cachedStudioSky;
    private static ImageTexture? _mythicPlaceholderTex;

    /// <summary>生成肉鸽神话牌无卡图占位时的精致 256×256 炽虹星钻神徽纹理。</summary>
    public static Texture2D GetMythicPlaceholderTexture()
    {
        if (_mythicPlaceholderTex != null) return _mythicPlaceholderTex;
        const int S = 256;
        var img = Image.CreateEmpty(S, S, false, Image.Format.Rgba8);
        float c = S * 0.5f;
        Color deep = new("1A091A");
        Color mid = new("5B1139");
        Color rose = new("FF2E78");
        Color gold = new("FFD600");

        for (int y = 0; y < S; y++)
        {
            for (int x = 0; x < S; x++)
            {
                float dx = (x - c) / c;
                float dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx);
                float rays = 0.5f + 0.5f * Mathf.Cos(ang * 8f);

                Color col = deep.Lerp(mid, Mathf.Clamp(1.0f - r * 0.85f, 0f, 1f));
                col = col.Lerp(rose, rays * Mathf.Clamp(0.55f - r * 0.45f, 0f, 0.55f));

                // 中心八芒星钻几何徽记
                float dDiamond = Mathf.Abs(dx) + Mathf.Abs(dy);
                float dSquare = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                float star = Mathf.Min(dDiamond, dSquare * 1.38f);
                if (star < 0.42f)
                    col = rose.Lerp(gold, Mathf.Clamp(1f - star / 0.42f, 0f, 1f));
                else if (star < 0.46f)
                    col = gold;

                // 精致内外双金边
                if (x < 8 || x >= S - 8 || y < 8 || y >= S - 8)
                    col = gold;
                else if (x < 14 || x >= S - 14 || y < 14 || y >= S - 14)
                    col = deep;

                img.SetPixel(x, y, col);
            }
        }
        _mythicPlaceholderTex = ImageTexture.CreateFromImage(img);
        return _mythicPlaceholderTex;
    }

    /// <summary>切换卡牌光影材质方案或各向异性过滤时清理材质缓存，确保实时生效。</summary>
    public static void InvalidateRenderModeCaches()
    {
        _clearFaceNoRefract = null;
        _clearFaceRefract = null;
        _animeClearFaceMat = null;
        _playmatMaterial = null;
        CardBackCache.Clear();
    }

    public static Material CreateClearAcrylicFace(bool enableRefraction, int renderPriority = 1)
    {
        if (UseAnimeShader)
        {
            if (renderPriority == 1 && _animeClearFaceMat != null)
                return _animeClearFaceMat;

            // 二次元保色透明亚克力壳：正视中心完全透明（绝不在暗部罩灰白反光膜），仅在极斜视角边缘呈现通透晶莹折光
            _acrylicGlazeShader ??= new Shader
            {
                Code = @"
shader_type spatial;
render_mode blend_mix, depth_draw_never, cull_back, unshaded;

void fragment() {
    float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float fresnel = pow(1.0 - ndv, 4.6);
    ALBEDO = vec3(0.94, 0.98, 1.0);
    ALPHA = fresnel * 0.12;
}
",
            };
            var sm = new ShaderMaterial { Shader = _acrylicGlazeShader, RenderPriority = renderPriority };
            if (renderPriority == 1) _animeClearFaceMat = sm;
            return sm;
        }

        if (renderPriority == 1)
        {
            if (enableRefraction && _clearFaceRefract != null) return _clearFaceRefract;
            if (!enableRefraction && _clearFaceNoRefract != null) return _clearFaceNoRefract;
        }

        // 原版 PBR 亚克力表层（保留供系统设置实时对比）
        var mat = new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(1.0f, 1.0f, 1.0f, 0.016f),
            Metallic = 0.0f,
            Roughness = 0.14f,
            SpecularMode = BaseMaterial3D.SpecularModeEnum.SchlickGgx,
            ClearcoatEnabled = true,
            Clearcoat = 0.28f,
            ClearcoatRoughness = 0.18f,
            RimEnabled = true,
            Rim = 0.05f,
            RimTint = 0.08f,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            RenderPriority = renderPriority,
        };
        if (enableRefraction)
        {
            mat.RefractionEnabled = true;
            mat.RefractionScale = 0.0025f;
        }

        if (renderPriority == 1)
        {
            if (enableRefraction) _clearFaceRefract = mat;
            else _clearFaceNoRefract = mat;
        }
        return mat;
    }

    /// <summary>回响复制牌专属通透幽蓝亚克力表层（无光照通透蓝膜，确保暖色卡图也能明显整体变蓝）。</summary>
    public static StandardMaterial3D CreateEchoBlueFace(bool enableRefraction)
    {
        if (enableRefraction && _echoBlueFaceRefract != null) return _echoBlueFaceRefract;
        if (!enableRefraction && _echoBlueFaceNoRefract != null) return _echoBlueFaceNoRefract;

        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.10f, 0.54f, 1.0f, 0.34f),
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            RenderPriority = 3,
        };
        if (enableRefraction) _echoBlueFaceRefract = mat;
        else _echoBlueFaceNoRefract = mat;
        return mat;
    }

    /// <summary>回响复制牌专属电光蓝亚克力切边。</summary>
    public static StandardMaterial3D CreateEchoBlueEdge() =>
        _echoBlueEdge ??= new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.14f, 0.64f, 1.0f, 0.94f),
            Roughness = 0.08f,
            ClearcoatEnabled = true,
            Clearcoat = 0.8f,
            EmissionEnabled = true,
            Emission = new Color("38BDF8"),
            EmissionEnergyMultiplier = 0.58f,
            RenderPriority = 2,
        };

    /// <summary>潜行半透明亚克力切边。</summary>
    public static StandardMaterial3D CreateTranslucentAcrylicEdge(Rarity rarity, float alpha = 0.42f)
    {
        Color col = GetRarityColor(rarity);
        return new StandardMaterial3D
        {
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(col.R, col.G, col.B, alpha),
            Roughness = 0.14f,
            EmissionEnabled = true,
            Emission = col,
            EmissionEnergyMultiplier = 0.14f,
            RenderPriority = 2,
        };
    }

    /// <summary>半透明纯色填充材质（用于潜行随从背板/边框与透明装饰）。</summary>
    public static StandardMaterial3D CreateTranslucentPopFill(Color color, float alpha, int renderPriority = 0) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(color.R, color.G, color.B, alpha),
        RenderPriority = renderPriority,
    };

    /// <summary>连击X 环绕风带材质（双面通透疾风青白流光）。</summary>
    public static (StandardMaterial3D Primary, StandardMaterial3D Secondary) CreateWindSwirlMaterials()
    {
        _windSwirlPrimary ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.80f, 0.96f, 1.0f, 0.82f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 5,
        };
        _windSwirlSecondary ??= new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            AlbedoColor = new Color(0.22f, 0.78f, 1.0f, 0.62f),
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            RenderPriority = 5,
        };
        return (_windSwirlPrimary, _windSwirlSecondary);
    }

    public static StandardMaterial3D CreateAcrylicEdge(Rarity rarity, int renderPriority = 1)
    {
        if (renderPriority == 1 && EdgeCache.TryGetValue(rarity, out var cached))
            return cached;

        var (edgeCol, emitCol, emitEnergy) = rarity switch
        {
            Rarity.Rare => (new Color(0.00f, 0.66f, 1.00f, 0.88f), RarityRare, 0.44f),
            Rarity.Epic => (new Color(0.85f, 0.27f, 0.94f, 0.90f), RarityEpic, 0.48f),
            Rarity.Legendary => (new Color(1.00f, 0.74f, 0.00f, 0.94f), RarityLegendary, 0.56f),
            Rarity.Mythic => (new Color(1.00f, 0.22f, 0.52f, 0.96f), RarityMythic, 0.68f),
            _ => (new Color(0.76f, 0.80f, 0.86f, 0.55f), new Color("CBD5E1"), 0.06f),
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
            Metallic = 0.06f,
            Roughness = roughness,
        };
    }

    /// <summary>阳极氧化拉丝金属材质（用于高精致度 3D 卡框内衬、徽章包边与底座金属环，带真实受光高光）。</summary>
    public static StandardMaterial3D CreateAnodizedMetal(Color color, float emissionEnergy = 0.10f)
    {
        uint key = color.ToRgba32() ^ (uint)Mathf.RoundToInt(emissionEnergy * 1000f);
        if (AnodizedMetalCache.TryGetValue(key, out var cached)) return cached;

        var mat = new StandardMaterial3D
        {
            AlbedoColor = color,
            Metallic = 0.52f,
            MetallicSpecular = 0.65f,
            Roughness = 0.24f,
            EmissionEnabled = emissionEnergy > 0.001f,
            Emission = color,
            EmissionEnergyMultiplier = emissionEnergy,
        };
        AnodizedMetalCache[key] = mat;
        return mat;
    }

    /// <summary>3D 多面体切割稀有度水晶专用折光材质（融合切面明暗顶点色 + 高光清漆层 + 宝石内发光）。</summary>
    public static StandardMaterial3D CreateCrystalGemMaterial(Rarity rarity)
    {
        if (CrystalGemMatCache.TryGetValue(rarity, out var cached)) return cached;

        Color emitCol = rarity == Rarity.Common ? new Color("E2E8F0") : GetRarityColor(rarity);
        float emitEnergy = rarity switch
        {
            Rarity.Mythic => 0.18f,
            Rarity.Legendary => 0.12f,
            Rarity.Epic => 0.09f,
            Rarity.Rare => 0.08f,
            _ => 0.03f,
        };

        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Metallic = 0.22f,
            MetallicSpecular = 0.92f,
            Roughness = 0.12f,
            ClearcoatEnabled = true,
            Clearcoat = 1.0f,
            ClearcoatRoughness = 0.04f,
            EmissionEnabled = true,
            Emission = emitCol,
            EmissionEnergyMultiplier = emitEnergy,
            RimEnabled = true,
            Rim = 0.25f,
            RimTint = 0.35f,
        };
        CrystalGemMatCache[rarity] = mat;
        return mat;
    }

    public static StandardMaterial3D CreateCrystalBezelMaterial() =>
        _crystalBezelMat ??= new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = Colors.White,
            Metallic = 0.62f,
            MetallicSpecular = 0.80f,
            Roughness = 0.22f,
        };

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

    private static Shader GetAnimePrintShader(bool translucent, bool aniso)
    {
        string filterHint = aniso ? "filter_linear_mipmap_anisotropic" : "filter_linear_mipmap";
        string depthMode = translucent ? "depth_draw_never" : "depth_draw_opaque";
        string code = $@"
shader_type spatial;
render_mode blend_mix, {depthMode}, cull_back, ambient_light_disabled;

uniform sampler2D art_tex : source_color, {filterHint}, repeat_disable;
uniform vec4 tint_color : source_color = vec4(1.0);
uniform vec2 uv_scale = vec2(1.0, 1.0);
uniform vec2 uv_offset = vec2(0.0, 0.0);
uniform float alpha_val = 1.0;

void fragment() {{
    vec2 uv = UV * uv_scale + uv_offset;
    vec4 tex = texture(art_tex, uv);
    // 二次元保色：纯黑暗部绝不发灰，微幅饱和度保持让线稿与二次元色彩在 3D 场景里通透明艳
    vec3 col = tex.rgb * tint_color.rgb;
    float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
    col = clamp(mix(vec3(luma), col, 1.08), vec3(0.0), vec3(1.0));
    float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float edge_sheen = pow(1.0 - ndv, 5.0) * 0.04;
    ALBEDO = col;
    EMISSION = col * 0.78 + vec3(edge_sheen) * (0.20 + 0.80 * max(max(col.r, col.g), col.b));
    ALPHA = tex.a * alpha_val;
}}

void light() {{
    // 柔顺定向 3D 受光（乘算 ALBEDO 锁定纯黑永不泛灰，总量控在 ~1.0 绝不过曝）+ 克制亚克力镜面丝光
    float ndl = dot(NORMAL, LIGHT);
    float wrap = smoothstep(-0.30, 0.90, ndl);
    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * (0.28 * wrap * ATTENUATION);

    vec3 H = normalize(LIGHT + VIEW);
    float ndh = max(dot(NORMAL, H), 0.0);
    float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float spec_mask = 0.28 + 0.72 * pow(1.0 - ndv, 2.0);
    float spec = pow(ndh, 128.0) * 0.11 * spec_mask * ATTENUATION;
    vec3 spec_tint = mix(vec3(0.45), ALBEDO * 0.75 + vec3(0.35), 0.70);
    SPECULAR_LIGHT += LIGHT_COLOR * spec_tint * spec;
}}
";
        if (translucent)
            return aniso
                ? (_animePrintAlphaShaderAniso ??= new Shader { Code = code })
                : (_animePrintAlphaShaderLinear ??= new Shader { Code = code });
        return aniso
            ? (_animePrintShaderAniso ??= new Shader { Code = code })
            : (_animePrintShaderLinear ??= new Shader { Code = code });
    }

    private static Shader GetFoilPackShader(bool aniso)
    {
        string filterHint = aniso ? "filter_linear_mipmap_anisotropic" : "filter_linear_mipmap";
        string code = $@"
shader_type spatial;
render_mode blend_mix, depth_draw_opaque, cull_back, ambient_light_disabled;

uniform sampler2D cover_tex : source_color, {filterHint}, repeat_disable;
uniform vec4 accent_color : source_color = vec4(0.0, 0.85, 1.0, 1.0);

void fragment() {{
    vec4 tex = texture(cover_tex, UV);
    vec3 col = tex.rgb;
    float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
    col = clamp(mix(vec3(luma), col, 1.08), vec3(0.0), vec3(1.0));
    // 保持二次元补充包封面浓郁发色与深邃黑线，同时在鼓胀边缘引入细腻的金属铝箔边光
    float ndv = clamp(dot(normalize(NORMAL), normalize(VIEW)), 0.0, 1.0);
    float rim = pow(1.0 - ndv, 3.6);
    ALBEDO = col;
    EMISSION = col * 0.62 + accent_color.rgb * rim * 0.13;
}}

void light() {{
    // 鼓胀铝箔袋 3D 立体曲面受光梯度 + 纤细精致的铝箔光泽扫光带（不发灰、不过曝）
    float ndl = dot(NORMAL, LIGHT);
    float wrap = smoothstep(-0.30, 0.88, ndl);
    DIFFUSE_LIGHT += ALBEDO * LIGHT_COLOR * (0.34 * wrap * ATTENUATION);

    vec3 H = normalize(LIGHT + VIEW);
    float ndh = max(dot(NORMAL, H), 0.0);
    float broad_foil = pow(ndh, 36.0) * 0.13 * ATTENUATION;
    float sharp_glint = pow(ndh, 112.0) * 0.22 * ATTENUATION;
    vec3 foil_col = mix(vec3(0.92), ALBEDO * 0.65 + accent_color.rgb * 0.45, 0.48);
    SPECULAR_LIGHT += LIGHT_COLOR * (foil_col * broad_foil + vec3(0.95) * sharp_glint);
}}
";
        return aniso
            ? (_foilPackShaderAniso ??= new Shader { Code = code })
            : (_foilPackShaderLinear ??= new Shader { Code = code });
    }

    /// <summary>3D 补充包封面材质（默认使用二次元保色金属铝箔着色器，可在设置中切回原版 PBR 对比）。</summary>
    public static Material CreateBoosterPackFrontMaterial(Texture2D? coverTex, Color accentColor)
    {
        if (UseAnimeShader && coverTex != null)
        {
            var sm = new ShaderMaterial { Shader = GetFoilPackShader(AnisotropyEnabled) };
            sm.SetShaderParameter("cover_tex", coverTex);
            sm.SetShaderParameter("accent_color", accentColor);
            return sm;
        }

        return new StandardMaterial3D
        {
            AlbedoTexture = coverTex,
            AlbedoColor = coverTex != null ? Colors.White : accentColor.Darkened(0.2f),
            TextureFilter = CurrentTextureFilter,
            Metallic = 0.24f,
            MetallicSpecular = 0.85f,
            Roughness = 0.16f,
            ClearcoatEnabled = true,
            Clearcoat = 0.92f,
            ClearcoatRoughness = 0.08f,
        };
    }

    private static Shader? _circularIconShader;

    /// <summary>圆形裁切的图标材质：方形贴图四个角被裁掉，只保留内切圆（英雄技能徽章用）。</summary>
    public static Material CreateCircularIconMaterial(Texture2D? art, Color background)
    {
        if (art == null) return CreateMatteResin(background, 0.4f);

        _circularIconShader ??= new Shader
        {
            Code = @"
shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_opaque;

uniform sampler2D art_tex : source_color, filter_linear_mipmap, repeat_disable;
uniform vec2 uv_scale = vec2(1.0, 1.0);
uniform vec4 bg_color : source_color = vec4(0.04, 0.07, 0.12, 1.0);

void fragment() {
    vec2 c = UV - vec2(0.5);
    if (length(c) > 0.5) discard;
    ALBEDO = texture(art_tex, vec2(0.5) + c * uv_scale).rgb * 0.94;
}
",
        };

        float sx = 1f, sy = 1f;
        if (art.GetHeight() > 0 && art.GetWidth() != art.GetHeight())
        {
            float aspect = (float)art.GetWidth() / art.GetHeight();
            if (aspect > 1f) sx = 1f / aspect;
            else sy = aspect;
        }

        var mat = new ShaderMaterial { Shader = _circularIconShader };
        mat.SetShaderParameter("art_tex", art);
        mat.SetShaderParameter("uv_scale", new Vector2(sx, sy));
        mat.SetShaderParameter("bg_color", background);
        return mat;
    }

    public static Material CreateSquareArtMaterial(
        Texture2D? art,
        Color fallbackColor,
        Color? tint = null,
        float alpha = 1.0f,
        int renderPriority = 0)
    {
        Vector2 uvScale = Vector2.One;
        Vector2 uvOffset = Vector2.Zero;
        if (art != null && art.GetHeight() > 0 && art.GetWidth() != art.GetHeight())
        {
            float texAspect = (float)art.GetWidth() / art.GetHeight();
            if (texAspect > 1f)
            {
                float sx = 1f / texAspect;
                uvScale = new Vector2(sx, 1f);
                uvOffset = new Vector2((1f - sx) * 0.5f, 0f);
            }
            else
            {
                float sy = texAspect;
                uvScale = new Vector2(1f, sy);
                uvOffset = new Vector2(0f, (1f - sy) * 0.5f);
            }
        }

        if (UseAnimeShader && art != null)
        {
            var sm = new ShaderMaterial
            {
                Shader = GetAnimePrintShader(translucent: alpha < 0.999f, aniso: AnisotropyEnabled),
                RenderPriority = renderPriority,
            };
            sm.SetShaderParameter("art_tex", art);
            sm.SetShaderParameter("tint_color", tint ?? Colors.White);
            sm.SetShaderParameter("uv_scale", uvScale);
            sm.SetShaderParameter("uv_offset", uvOffset);
            sm.SetShaderParameter("alpha_val", alpha);
            return sm;
        }

        Color baseTint = art != null ? (tint ?? new Color(0.95f, 0.95f, 0.96f)) : fallbackColor;
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new Color(baseTint.R, baseTint.G, baseTint.B, alpha),
            AlbedoTexture = art,
            TextureFilter = CurrentTextureFilter,
            CullMode = BaseMaterial3D.CullModeEnum.Back,
            RenderPriority = renderPriority,
        };
        if (alpha < 0.999f)
            mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        mat.Uv1Scale = new Vector3(uvScale.X, uvScale.Y, 1f);
        mat.Uv1Offset = new Vector3(uvOffset.X, uvOffset.Y, 0f);
        return mat;
    }

    public static StandardMaterial3D CreatePopCardBackMaterial(Color accentA, Color accentB)
    {
        ulong key = ((ulong)accentA.ToRgba32() << 32) | accentB.ToRgba32();
        if (CardBackCache.TryGetValue(key, out var cached)) return cached;

        // 512x512 抗锯齿矢量级收藏卡背（深邃午夜蓝底 + 双层流金几何线框 + 中央星芒罗盘徽记，彻底消除斜纹像素锯齿）
        const int sz = 512;
        var img = Image.CreateEmpty(sz, sz, false, Image.Format.Rgba8);
        var bgCenter = new Color("162038");
        var bgEdge = new Color("0A0F1C");
        var goldTrim = new Color("E2C074");

        for (int y = 0; y < sz; y++)
        {
            float ny = (y + 0.5f) / sz * 2f - 1f;
            for (int x = 0; x < sz; x++)
            {
                float nx = (x + 0.5f) / sz * 2f - 1f;
                float radial = Mathf.Clamp(Mathf.Sqrt(nx * nx + ny * ny) * 0.85f, 0f, 1f);
                var c = bgCenter.Lerp(bgEdge, radial);

                // 细腻暗纹斜格
                float grid = Mathf.Abs(Mathf.Sin((nx + ny) * 18f)) * Mathf.Abs(Mathf.Sin((nx - ny) * 18f));
                c = c.Lerp(accentA.Darkened(0.55f), grid * 0.14f);

                // 中央抗锯齿双层星芒菱形纹章
                float diamond = Mathf.Abs(nx) + Mathf.Abs(ny);
                float outerRing = 1f - Mathf.SmoothStep(0.012f, 0.024f, Mathf.Abs(diamond - 0.56f));
                float innerRing = 1f - Mathf.SmoothStep(0.010f, 0.022f, Mathf.Abs(diamond - 0.36f));
                float coreFill = 1f - Mathf.SmoothStep(0.18f, 0.20f, diamond);
                float starCross = (1f - Mathf.SmoothStep(0.015f, 0.032f, Mathf.Abs(nx))) * (1f - Mathf.SmoothStep(0.42f, 0.52f, Mathf.Abs(ny)))
                                + (1f - Mathf.SmoothStep(0.015f, 0.032f, Mathf.Abs(ny))) * (1f - Mathf.SmoothStep(0.42f, 0.52f, Mathf.Abs(nx)));

                c = c.Lerp(accentB, outerRing * 0.82f);
                c = c.Lerp(accentA, innerRing * 0.90f);
                c = c.Lerp(goldTrim, Mathf.Clamp(starCross, 0f, 1f) * 0.78f);
                c = c.Lerp(accentA.Lightened(0.28f), coreFill * 0.92f);

                // 外圈双层精密边框
                float boxDist = Mathf.Max(Mathf.Abs(nx), Mathf.Abs(ny));
                float outerBorder = 1f - Mathf.SmoothStep(0.010f, 0.020f, Mathf.Abs(boxDist - 0.90f));
                float innerBorder = 1f - Mathf.SmoothStep(0.007f, 0.016f, Mathf.Abs(boxDist - 0.83f));
                c = c.Lerp(goldTrim, outerBorder * 0.92f);
                c = c.Lerp(accentA, innerBorder * 0.65f);

                img.SetPixel(x, y, c);
            }
        }
        img.GenerateMipmaps();
        var backTex = ImageTexture.CreateFromImage(img);
        var mat = new StandardMaterial3D
        {
            AlbedoTexture = backTex,
            TextureFilter = CurrentTextureFilter,
            Metallic = 0.18f,
            Roughness = 0.30f,
            EmissionEnabled = true,
            EmissionTexture = backTex,
            EmissionEnergyMultiplier = 0.08f,
        };
        CardBackCache[key] = mat;
        return mat;
    }

    public static StandardMaterial3D CreatePopPlaymatMaterial()
    {
        if (_playmatMaterial != null) return _playmatMaterial;

        // 2048x1024 高清抗锯齿竞技桌垫（温润珍珠白微暗角 + 平滑几何阵营饰带 + 精密线框 + 中场星环中线）
        const int w = 2048, h = 1024;
        var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
        var centerPearl = new Color("EAEFF7");
        var edgeSlate = new Color("D5DFEE");
        var enemyTint = new Color("F4DCE6");
        var allyTint = new Color("D7EEFA");
        var lineSlate = new Color("8FA1BE");
        var frameDark = new Color("1E293B");
        var goldAccent = new Color("EAB308");

        for (int y = 0; y < h; y++)
        {
            float ny = (y + 0.5f) / h;
            float sy = ny * 2f - 1f;
            for (int x = 0; x < w; x++)
            {
                float nx = (x + 0.5f) / w;
                float sx = nx * 2f - 1f;

                float vig = Mathf.Clamp((sx * sx * 0.55f + sy * sy * 0.75f), 0f, 1f);
                var col = centerPearl.Lerp(edgeSlate, vig);

                // 南北半场柔和冷暖分区氛围色
                float topBlend = 1f - Mathf.SmoothStep(0.18f, 0.48f, ny);
                float botBlend = Mathf.SmoothStep(0.52f, 0.82f, ny);
                col = col.Lerp(enemyTint, topBlend * 0.24f);
                col = col.Lerp(allyTint, botBlend * 0.26f);

                // 极细腻微网点肌理（克制低对比，不喧宾夺主）
                const float cell = 32f;
                float gx = (x % cell) - cell * 0.5f;
                float gy = (y % cell) - cell * 0.5f;
                float gDist = Mathf.Sqrt(gx * gx + gy * gy);
                float cornerFade = Mathf.Clamp(vig * 1.1f - 0.15f, 0f, 1f);
                float dotMask = (1f - Mathf.SmoothStep(2.2f, 3.8f, gDist)) * cornerFade;
                col = col.Lerp(ny < 0.5f ? new Color("E08BB0") : new Color("6CC5E8"), dotMask * 0.25f);

                // 左上与右下平滑抗锯齿几何斜切饰带（彻底告别锯齿色块）
                float tlDiag = nx * 2.0f + ny;
                float tlPink = 1f - Mathf.SmoothStep(0.24f, 0.245f, tlDiag);
                float tlGold = (1f - Mathf.SmoothStep(0.258f, 0.263f, tlDiag)) * Mathf.SmoothStep(0.245f, 0.250f, tlDiag);
                col = col.Lerp(new Color("E11D48"), tlPink * 0.82f);
                col = col.Lerp(goldAccent, tlGold * 0.90f);

                float brDiag = (1f - nx) * 2.0f + (1f - ny);
                float brCyan = 1f - Mathf.SmoothStep(0.24f, 0.245f, brDiag);
                float brGold = (1f - Mathf.SmoothStep(0.258f, 0.263f, brDiag)) * Mathf.SmoothStep(0.245f, 0.250f, brDiag);
                col = col.Lerp(new Color("0284C7"), brCyan * 0.82f);
                col = col.Lerp(goldAccent, brGold * 0.90f);

                // 中场精细分界线与中央菱环徽标
                float centerDistY = Mathf.Abs(y - h * 0.5f);
                if (nx is > 0.05f and < 0.95f)
                {
                    float midLine = 1f - Mathf.SmoothStep(1.2f, 2.8f, centerDistY);
                    float dash = Mathf.SmoothStep(-0.2f, 0.2f, Mathf.Sin(nx * 90f));
                    col = col.Lerp(lineSlate, midLine * (0.35f + 0.55f * dash));
                }

                float cdx = Mathf.Abs(nx - 0.5f) * 2.0f;
                float cdy = Mathf.Abs(ny - 0.5f);
                float cDiamond = cdx + cdy;
                float emblemRing = 1f - Mathf.SmoothStep(0.003f, 0.006f, Mathf.Abs(cDiamond - 0.065f));
                col = col.Lerp(lineSlate, emblemRing * 0.70f);

                // 双层精密内嵌金属感外框线
                float edgePx = Mathf.Min(Mathf.Min(x, w - 1 - x), Mathf.Min(y, h - 1 - y));
                float outerLine = 1f - Mathf.SmoothStep(2.5f, 4.5f, Mathf.Abs(edgePx - 26f));
                float innerLine = 1f - Mathf.SmoothStep(1.2f, 2.6f, Mathf.Abs(edgePx - 38f));
                col = col.Lerp(frameDark, outerLine * 0.88f);
                col = col.Lerp(lineSlate, innerLine * 0.55f);

                img.SetPixel(x, y, col);
            }
        }
        img.GenerateMipmaps();

        _playmatMaterial = new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            TextureFilter = CurrentTextureFilter,
            Roughness = 0.50f,
            MetallicSpecular = 0.20f,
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

        if (UseAnimeShader)
        {
            // 二次元保色模式：Linear 色调映射 + 关闭拉灰暗部的 Contrast 压制，让卡图纯黑深邃、二次元发色鲜活，
            // 同时保持柔和摄影棚环境光与真实 3D 金属/亚克力质感。
            return new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = StudioBackdrop,
                Sky = _cachedStudioSky,
                AmbientLightSource = Godot.Environment.AmbientSource.Sky,
                AmbientLightSkyContribution = 0.74f,
                AmbientLightEnergy = 0.62f,
                ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
                TonemapMode = Godot.Environment.ToneMapper.Linear,
                TonemapExposure = 1.00f,
                AdjustmentEnabled = false,
                SsaoEnabled = tier == QualityTier.High && !OS.HasFeature("mobile"),
                SsaoRadius = 0.32f,
                SsaoIntensity = 0.85f,
                SsrEnabled = false,
                GlowEnabled = false,
            };
        }

        return new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = StudioBackdrop,
            Sky = _cachedStudioSky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 0.78f,
            AmbientLightEnergy = 0.68f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            // 原版 Filmic + 低对比度方案（供系统设置实时对比）
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            TonemapExposure = 1.08f,
            TonemapWhite = 2.2f,
            AdjustmentEnabled = true,
            AdjustmentBrightness = 1.02f,
            AdjustmentContrast = 0.89f,
            AdjustmentSaturation = 1.03f,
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
