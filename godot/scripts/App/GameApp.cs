using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Replay;
using CardGame.Core.Rogue;
using CardGame.Core.Rules;
using Godot;

namespace AnimeCardsGame.App;

public enum MsaaLevel { Off, Msaa2x, Msaa4x }
public enum AnisotropyLevel { Off, X4, X8, X16 }
public enum CardVisualMode { AnimeStudio, LegacyPbr }

public sealed class UserSaveData
{
    public QualityTier Quality { get; set; } = OS.HasFeature("mobile") ? QualityTier.Medium : QualityTier.High;
    public MsaaLevel Msaa { get; set; } = MsaaLevel.Msaa4x;
    public AnisotropyLevel Anisotropy { get; set; } = AnisotropyLevel.X16;
    public CardVisualMode VisualMode { get; set; } = CardVisualMode.AnimeStudio;
    public float AnimSpeed { get; set; } = 1.0f;
    public bool SfxMuted { get; set; } = false;
    public int SelectedDeckIndex { get; set; } = 0;
    public List<DeckDefinition> Decks { get; set; } = new();
}

/// <summary>
/// 全局服务与存档中心（无需复杂依赖注入，静态懒加载保证从任意场景直接启动调试都能工作）。
/// </summary>
public static class GameApp
{
    private const string SavePath = "user://save.json";
    private const string RogueRunPath = "user://run.json";
    private const string RogueMetaPath = "user://meta.json";

    private static readonly JsonSerializerOptions SaveJsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private static CardDatabase? _db;
    private static UserSaveData? _save;
    private static RogueCatalog? _rogueCatalog;
    private static RogueRunController? _rogueController;
    private static RunState? _activeRogueRun;
    private static RogueMetaProgress? _rogueMeta;

    public static CardDatabase Db => _db ??= LoadDatabase();
    public static UserSaveData Save => _save ??= LoadOrCreateSave();
    public static RogueCatalog RogueCatalog => _rogueCatalog ??= LoadRogueCatalog();
    public static RogueRunController Rogue => _rogueController ??= new RogueRunController(Db, RogueCatalog);
    public static RogueMetaProgress RogueMeta => _rogueMeta ??= LoadRogueMeta();

    /// <summary>当前进行中的肉鸽冒险；若为 null 会尝试从 user://run.json 恢复。</summary>
    public static RunState? ActiveRogueRun
    {
        get => _activeRogueRun ??= TryLoadSavedRogueRun();
        set => _activeRogueRun = value;
    }

    /// <summary>由肉鸽场景切入 3D 战斗时传递的已构建战局与敌方配置；常规 1v1 时为 null。</summary>
    public static (GameState State, EnemyDef Enemy)? PendingRogueBattle { get; set; }

    /// <summary>大厅切入战斗时移交已连接的会话和传输。</summary>
    public static OnlineBattleConnection? PendingOnlineBattle { get; set; }

    public static ReplayDocument? PendingReplay { get; set; }

    public static bool HasActiveRogueRun =>
        ActiveRogueRun is { Phase: not (RunPhase.Victory or RunPhase.Defeat) };

    public static void SaveRogueRun()
    {
        if (_activeRogueRun == null) return;
        using var file = FileAccess.Open(RogueRunPath, FileAccess.ModeFlags.Write);
        if (file != null)
            file.StoreString(RogueRunController.SerializeRun(_activeRogueRun));
    }

    public static void ClearRogueRun()
    {
        _activeRogueRun = null;
        PendingRogueBattle = null;
        if (FileAccess.FileExists(RogueRunPath))
            DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(RogueRunPath));
    }

    public static void SaveRogueMeta()
    {
        if (_rogueMeta == null) return;
        using var file = FileAccess.Open(RogueMetaPath, FileAccess.ModeFlags.Write);
        if (file != null)
            file.StoreString(RogueRunController.SerializeMeta(_rogueMeta));
    }

    public static void CompleteRogueBattle(GameEngine engine, GameState finishedState)
    {
        var run = ActiveRogueRun;
        PendingRogueBattle = null;
        if (run == null) return;
        Rogue.CompleteBattle(run, engine, finishedState, RogueMeta);
        SaveRogueMeta();
        if (run.Phase is RunPhase.Victory or RunPhase.Defeat)
        {
            if (FileAccess.FileExists(RogueRunPath))
                DirAccess.RemoveAbsolute(ProjectSettings.GlobalizePath(RogueRunPath));
        }
        else
        {
            SaveRogueRun();
        }
    }

    private static RogueCatalog LoadRogueCatalog()
    {
        const string dir = "res://data/rogue";
        return RogueCatalog.Load(
            FileAccess.GetFileAsString($"{dir}/relics.json"),
            FileAccess.GetFileAsString($"{dir}/packs.json"),
            FileAccess.GetFileAsString($"{dir}/enemies.json"),
            FileAccess.GetFileAsString($"{dir}/heroes.json"),
            FileAccess.FileExists($"{dir}/economy.json") ? FileAccess.GetFileAsString($"{dir}/economy.json") : null);
    }

    private static RunState? TryLoadSavedRogueRun()
    {
        if (!FileAccess.FileExists(RogueRunPath)) return null;
        try
        {
            var run = RogueRunController.DeserializeRun(FileAccess.GetFileAsString(RogueRunPath));
            if (run == null) return null;
            // 若上次在战斗中意外退出，退回选敌页面续关
            if (run.Phase == RunPhase.InBattle) run.Phase = RunPhase.ChooseEnemy;
            return run;
        }
        catch (Exception ex)
        {
            GD.PushWarning($"读取肉鸽存档失败：{ex.Message}");
            return null;
        }
    }

    private static RogueMetaProgress LoadRogueMeta()
    {
        if (!FileAccess.FileExists(RogueMetaPath)) return new RogueMetaProgress();
        try { return RogueRunController.DeserializeMeta(FileAccess.GetFileAsString(RogueMetaPath)); }
        catch { return new RogueMetaProgress(); }
    }

    /// <summary>从卡组编辑器打开指定下标卡组；-1 表示新建。</summary>
    public static int EditingDeckIndex { get; set; } = 0;

    public static DeckDefinition ActiveDeck
    {
        get
        {
            EnsureStarterDecks();
            int idx = Math.Clamp(Save.SelectedDeckIndex, 0, Save.Decks.Count - 1);
            Save.SelectedDeckIndex = idx;
            return Save.Decks[idx];
        }
    }

    public static void PersistSave()
    {
        if (_save == null) return;
        SyncRenderGlobals();
        using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        if (file != null)
            file.StoreString(JsonSerializer.Serialize(_save, SaveJsonOpts));
    }

    /// <summary>同步全局材质风格/各向异性过滤状态，并将 MSAA 与过滤级别实时应用到指定视口。</summary>
    public static void SyncRenderGlobals()
    {
        var s = Save;
        string? envMode = System.Environment.GetEnvironmentVariable("CAPTURE_VISUAL_MODE");
        CardVisualMode effectiveMode = !string.IsNullOrEmpty(envMode) && Enum.TryParse<CardVisualMode>(envMode, true, out var parsed)
            ? parsed
            : s.VisualMode;
        StudioMaterials.UseAnimeShader = effectiveMode == CardVisualMode.AnimeStudio;
        StudioMaterials.AnisotropyEnabled = s.Anisotropy != AnisotropyLevel.Off;
    }

    public static void ApplyRenderSettingsToViewport(Viewport? vp)
    {
        SyncRenderGlobals();
        if (vp == null) return;
        var s = Save;
        vp.Msaa3D = s.Msaa switch
        {
            MsaaLevel.Msaa4x => Viewport.Msaa.Msaa4X,
            MsaaLevel.Msaa2x => Viewport.Msaa.Msaa2X,
            _ => Viewport.Msaa.Disabled,
        };
        // 纯 3D SubViewport（如卡包开包视口）不开启 2D MSAA，消除引擎性能警告
        vp.Msaa2D = vp is SubViewport ? Viewport.Msaa.Disabled : vp.Msaa3D;
        // 开启 MSAA 时关闭会糊化二次元线条的 FXAA，仅在关闭 MSAA 且非低画质时才退回 FXAA
        vp.ScreenSpaceAA = s.Msaa == MsaaLevel.Off && s.Quality != QualityTier.Low
            ? Viewport.ScreenSpaceAAEnum.Fxaa
            : Viewport.ScreenSpaceAAEnum.Disabled;
        vp.AnisotropicFilteringLevel = s.Anisotropy switch
        {
            AnisotropyLevel.X16 => Viewport.AnisotropicFiltering.Anisotropy16X,
            AnisotropyLevel.X8 => Viewport.AnisotropicFiltering.Anisotropy8X,
            AnisotropyLevel.X4 => Viewport.AnisotropicFiltering.Anisotropy4X,
            _ => Viewport.AnisotropicFiltering.Disabled,
        };
    }

    public static string FormatMsaaLabel(MsaaLevel m) => m switch
    {
        MsaaLevel.Msaa4x => "MSAA 4x",
        MsaaLevel.Msaa2x => "MSAA 2x",
        _ => "关闭",
    };

    public static string FormatAnisotropyLabel(AnisotropyLevel a) => a switch
    {
        AnisotropyLevel.X16 => "16x",
        AnisotropyLevel.X8 => "8x",
        AnisotropyLevel.X4 => "4x",
        _ => "关闭",
    };

    public static string FormatVisualModeLabel(CardVisualMode v) => v switch
    {
        CardVisualMode.AnimeStudio => "二次元保色",
        _ => "原版 PBR",
    };

    public static CardDatabase LoadDatabase()
    {
        const string cardsDir = "res://data/cards";
        var texts = new List<string>();
        var files = DirAccess.GetFilesAt(cardsDir) ?? Array.Empty<string>();
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var f in files)
        {
            if (!f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                continue;
            texts.Add(FileAccess.GetFileAsString($"{cardsDir}/{f}"));
        }
        // 安卓 APK 封包兜底：目录枚举不可用时读取连续编号卡池与神话牌库。
        if (texts.Count == 0)
        {
            for (int set = 1; FileAccess.FileExists($"res://data/cards/set{set}.json"); set++)
                texts.Add(FileAccess.GetFileAsString($"res://data/cards/set{set}.json"));
            if (FileAccess.FileExists("res://data/cards/mythic.json"))
                texts.Add(FileAccess.GetFileAsString("res://data/cards/mythic.json"));
        }

        return NormalizeCardArt(CardDatabase.Load(texts, FileAccess.GetFileAsString("res://data/heroes.json")));
    }

    /// <summary>旧数据或编辑器漏写 art 字段时，按“卡 ID.webp/png”约定补全，避免神话牌等显示占位图。</summary>
    private static CardDatabase NormalizeCardArt(CardDatabase db)
    {
        foreach (var card in db.All)
        {
            if (!string.IsNullOrEmpty(card.Art)) continue;
            string webp = $"res://assets/cards/{card.Id}.webp";
            if (ResourceLoader.Exists(webp) || FileAccess.FileExists(webp)) { card.Art = webp; continue; }
            string png = $"res://assets/cards/{card.Id}.png";
            if (ResourceLoader.Exists(png) || FileAccess.FileExists(png)) card.Art = png;
        }
        return db;
    }

    /// <summary>计算异形全面屏（刘海/挖孔）在 1920x1080 画布坐标系下的左右安全边距。</summary>
    public static float GetHorizontalSafeInset(Viewport? viewport)
    {
        if (!OS.HasFeature("mobile") || viewport == null) return 0f;
        var winSize = DisplayServer.WindowGetSize();
        if (winSize.X <= 0) return 0f;
        var safe = DisplayServer.GetDisplaySafeArea();
        int leftInsetPx = Math.Max(0, safe.Position.X);
        int rightInsetPx = Math.Max(0, winSize.X - (safe.Position.X + safe.Size.X));
        int maxPx = Math.Max(leftInsetPx, rightInsetPx);
        float canvasW = viewport.GetVisibleRect().Size.X;
        return Math.Clamp(maxPx * (canvasW / winSize.X), 0f, 96f);
    }

    private static UserSaveData LoadOrCreateSave()
    {
        UserSaveData? loaded = null;
        if (FileAccess.FileExists(SavePath))
        {
            try
            {
                string json = FileAccess.GetFileAsString(SavePath);
                loaded = JsonSerializer.Deserialize<UserSaveData>(json, SaveJsonOpts);
            }
            catch (Exception e)
            {
                GD.PushWarning($"读取存档失败，使用默认配置：{e.Message}");
            }
        }

        _save = loaded ?? new UserSaveData();
        EnsureStarterDecks();
        PersistSave();
        return _save;
    }

    public static List<DeckDefinition> LoadStarterDecks()
    {
        string? json = FileAccess.FileExists("res://data/starter_decks.json")
            ? FileAccess.GetFileAsString("res://data/starter_decks.json")
            : null;
        return DeckCodec.LoadStarterDecks(Db, json);
    }

    private static void EnsureStarterDecks()
    {
        if (_save == null) return;
        var starters = LoadStarterDecks();
        // 自动过滤包含已合并旧 S2 ID 或校验失败的老存档卡组，用最新官方预组替换
        bool anyInvalid = _save.Decks.Count == 0 || _save.Decks.Exists(d => DeckCodec.ValidateDeck(Db, d).Count > 0);
        if (anyInvalid)
        {
            _save.Decks = starters;
            return;
        }
        // 为老存档自动补齐新增英雄的默认预组
        foreach (var s in starters)
        {
            if (!_save.Decks.Exists(d => d.HeroId == s.HeroId))
                _save.Decks.Add(s);
        }
    }
}
