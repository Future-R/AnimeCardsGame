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
        var files = DirAccess.GetFilesAt(cardsDir);
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var f in files)
        {
            if (!f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                continue;
            texts.Add(FileAccess.GetFileAsString($"{cardsDir}/{f}"));
        }
        return CardDatabase.Load(texts, FileAccess.GetFileAsString("res://data/heroes.json"));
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

    private static void EnsureStarterDecks()
    {
        if (_save == null) return;
        if (_save.Decks.Count == 0)
            _save.Decks = DeckCodec.CreateStarterDecks(Db);
    }
}
