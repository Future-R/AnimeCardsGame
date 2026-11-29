using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CardGame.Core.Data;
using CardGame.Core.Rogue;

namespace CardEditor;

/// <summary>肉鸽补充包、8 关 24 敌人关卡、神器与经济配置读写仓库（带 RogueCatalog 全量语义校验）。</summary>
public sealed class RogueRepository
{
    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly object _sync = new();
    private readonly CardRepository _cards;

    public string RogueDataDir => Path.Combine(_cards.RepoRoot, "godot", "data", "rogue");
    public string PacksArtDir => Path.Combine(_cards.RepoRoot, "godot", "assets", "packs");
    public string RelicsPath => Path.Combine(RogueDataDir, "relics.json");
    public string PacksPath => Path.Combine(RogueDataDir, "packs.json");
    public string EnemiesPath => Path.Combine(RogueDataDir, "enemies.json");
    public string HeroesPath => Path.Combine(RogueDataDir, "heroes.json");
    public string EconomyPath => Path.Combine(RogueDataDir, "economy.json");

    public RogueRepository(CardRepository cards)
    {
        _cards = cards;
    }

    public RogueCatalog LoadCatalog()
    {
        lock (_sync)
        {
            return RogueCatalog.Load(
                File.ReadAllText(RelicsPath),
                File.ReadAllText(PacksPath),
                File.ReadAllText(EnemiesPath),
                File.ReadAllText(HeroesPath),
                File.Exists(EconomyPath) ? File.ReadAllText(EconomyPath) : null);
        }
    }

    public List<string> ListPackCoverFiles()
    {
        if (!Directory.Exists(PacksArtDir)) return new List<string>();
        return Directory.GetFiles(PacksArtDir)
            .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            .Select(f => $"res://assets/packs/{Path.GetFileName(f)}")
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();
    }

    public (bool Ok, List<string> Errors) SavePacks(List<BoosterPackDef> packs)
    {
        lock (_sync)
        {
            if (packs == null || packs.Count == 0)
                return (false, new List<string> { "至少保留 1 个补充包" });

            foreach (var p in packs)
            {
                p.Id = (p.Id ?? "").Trim();
                p.Name = (p.Name ?? "").Trim();
                p.CardsPerPack = Math.Clamp(p.CardsPerPack, 1, 10);
                p.CardIds = (p.CardIds ?? new List<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            }

            string json = JsonSerializer.Serialize(packs, PrettyJson) + "\n";
            try
            {
                var db = _cards.LoadDatabase();
                var testCat = RogueCatalog.Load(
                    File.ReadAllText(RelicsPath),
                    json,
                    File.ReadAllText(EnemiesPath),
                    File.ReadAllText(HeroesPath),
                    File.Exists(EconomyPath) ? File.ReadAllText(EconomyPath) : null);
                var errs = testCat.Validate(db);
                if (errs.Count > 0) return (false, errs);
            }
            catch (Exception ex)
            {
                return (false, new List<string> { $"补充包数据校验异常：{ex.Message}" });
            }

            File.WriteAllText(PacksPath, json, new UTF8Encoding(false));
            return (true, new List<string>());
        }
    }

    public (bool Ok, List<string> Errors) SaveEnemies(List<EnemyDef> enemies)
    {
        lock (_sync)
        {
            if (enemies == null || enemies.Count == 0)
                return (false, new List<string> { "至少保留 1 名敌人配置" });

            foreach (var e in enemies)
            {
                e.Id = (e.Id ?? "").Trim();
                e.Name = (e.Name ?? "").Trim();
                e.Floor = Math.Clamp(e.Floor, 1, 8);
                e.Deck ??= new List<string>();
                e.ExtraDeck ??= new List<string>();
                e.SpecialRules ??= new List<BattleSpecialRule>();
                e.RelicIds ??= new List<string>();
                e.AiProfile ??= new AiProfile();
            }

            string json = JsonSerializer.Serialize(enemies.OrderBy(e => e.Floor).ThenBy(e => e.Id, StringComparer.Ordinal).ToList(), PrettyJson) + "\n";
            try
            {
                var db = _cards.LoadDatabase();
                var testCat = RogueCatalog.Load(
                    File.ReadAllText(RelicsPath),
                    File.ReadAllText(PacksPath),
                    json,
                    File.ReadAllText(HeroesPath),
                    File.Exists(EconomyPath) ? File.ReadAllText(EconomyPath) : null);
                var errs = testCat.Validate(db);
                if (errs.Count > 0) return (false, errs);
            }
            catch (Exception ex)
            {
                return (false, new List<string> { $"关卡敌人数据校验异常：{ex.Message}" });
            }

            File.WriteAllText(EnemiesPath, json, new UTF8Encoding(false));
            return (true, new List<string>());
        }
    }

    public (bool Ok, List<string> Errors) SaveEconomy(RogueEconomyConfig eco)
    {
        lock (_sync)
        {
            string json = JsonSerializer.Serialize(eco, PrettyJson) + "\n";
            File.WriteAllText(EconomyPath, json, new UTF8Encoding(false));
            return (true, new List<string>());
        }
    }
}
