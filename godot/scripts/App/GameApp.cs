using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

public sealed class UserSaveData
{
    public QualityTier Quality { get; set; } = OS.HasFeature("mobile") ? QualityTier.Medium : QualityTier.High;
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

    private static readonly JsonSerializerOptions SaveJsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private static CardDatabase? _db;
    private static UserSaveData? _save;

    public static CardDatabase Db => _db ??= LoadDatabase();
    public static UserSaveData Save => _save ??= LoadOrCreateSave();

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
        using var file = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write);
        if (file != null)
            file.StoreString(JsonSerializer.Serialize(_save, SaveJsonOpts));
    }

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
        // 安卓 APK 封包兜底：目录枚举不可用时读取连续编号卡池。
        if (texts.Count == 0)
        {
            for (int set = 1; FileAccess.FileExists($"res://data/cards/set{set}.json"); set++)
                texts.Add(FileAccess.GetFileAsString($"res://data/cards/set{set}.json"));
        }

        return CardDatabase.Load(texts, FileAccess.GetFileAsString("res://data/heroes.json"));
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
