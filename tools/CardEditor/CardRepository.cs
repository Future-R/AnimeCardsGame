using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CardGame.Core.Data;
using CardGame.Core.Effects;

namespace CardEditor;

public sealed class EditableCardDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Set { get; set; } = "S1";
    public CardType Type { get; set; } = CardType.Minion;
    public SpellKind? SpellKind { get; set; }
    public int? Durability { get; set; }
    public Rarity Rarity { get; set; } = Rarity.Common;
    public int Cost { get; set; } = 1;
    public int? Attack { get; set; }
    public int? Health { get; set; }
    public List<string> Tribes { get; set; } = new();
    public List<Keyword> Keywords { get; set; } = new();
    public int? Burst { get; set; }
    public int? Overload { get; set; }
    public int? SpellDamage { get; set; }
    public int? MultiStrike { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CostPerHandCard { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CostPerEnemyMinionLead { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CostPerEnemyMinion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TrapProof { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FreezeOnDamage { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OnlyDiedByDamage { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BloodPayment { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CannotAttackWhileDamaged { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HealsBecomeDamage { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShuffleBonus { get; set; }
    public List<string> FusionMaterials { get; set; } = new();
    public List<FusionMaterialRule> FusionRules { get; set; } = new();
    public string? EquipRequireTribe { get; set; }
    public bool? CanEquipHero { get; set; }
    public SynergyDef? Synergy { get; set; }
    public string Text { get; set; } = "";
    public string Art { get; set; } = "";
    public string ArtSource { get; set; } = "";
    public bool Collectible { get; set; } = true;
    public List<EffectDef> Effects { get; set; } = new();
    public string? Script { get; set; }
}

/// <summary>
/// 卡牌读写与同步仓库：保证 docs/cards/setN.md、godot/data/cards/setN.effects.json 与 godot/data/cards/setN.json 三处严格一致，
/// 并在落盘前通过 CardDatabase.Load + Validate 全量校验。
/// </summary>
public sealed class CardRepository
{
    public static readonly Dictionary<string, string> TribeToZh = new(StringComparer.Ordinal)
    {
        ["Dragon"] = "龙", ["Undead"] = "亡灵", ["Spellcaster"] = "魔法使", ["Demon"] = "恶魔",
        ["Warrior"] = "战士", ["Mech"] = "机械", ["Rock"] = "岩石", ["Aquatic"] = "水生",
        ["Plant"] = "植物", ["Artifact"] = "造物", ["Dinosaur"] = "恐龙",
        ["Elemental"] = "元素", ["Beast"] = "野兽", ["Reptile"] = "爬虫", ["Divine"] = "神",
        ["Psychic"] = "超能",
    };

    public static readonly Dictionary<Keyword, string> KeywordToZh = new()
    {
        [Keyword.Taunt] = "守护", [Keyword.DivineShield] = "屏障", [Keyword.Rush] = "突袭",
        [Keyword.Charge] = "冲锋", [Keyword.Windfury] = "风怒", [Keyword.Tradeable] = "重铸",
        [Keyword.Echo] = "回响", [Keyword.Immune] = "免疫", [Keyword.Stealth] = "潜行",
        [Keyword.Deathtouch] = "死触", [Keyword.Lifesteal] = "汲取", [Keyword.Spellproof] = "魔免",
        [Keyword.CannotAttack] = "无法攻击",
    };

    public static readonly JsonSerializerOptions PrettyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private readonly object _sync = new();
    public string RepoRoot { get; }
    public string DocsCardsDir => Path.Combine(RepoRoot, "docs", "cards");
    public string DataCardsDir => Path.Combine(RepoRoot, "godot", "data", "cards");
    public string HeroesPath => Path.Combine(RepoRoot, "godot", "data", "heroes.json");
    public string StarterDecksPath => Path.Combine(RepoRoot, "godot", "data", "starter_decks.json");
    public string ArtDir => Path.Combine(RepoRoot, "godot", "assets", "cards");
    public string HeroesArtDir => Path.Combine(RepoRoot, "godot", "assets", "heroes");
    public string DefaultRushDuelDir { get; }

    public CardRepository(string repoRoot)
    {
        RepoRoot = repoRoot;
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        DefaultRushDuelDir = Path.Combine(userProfile, "OneDrive", "Rush Duel 最强混战");
    }

    public static string FindRepoRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
        }
        throw new InvalidOperationException("找不到仓库根目录（AnimeCardsGame.sln）");
    }

    public CardDatabase LoadDatabase()
    {
        lock (_sync)
        {
            string? heroesJson = File.Exists(HeroesPath) ? File.ReadAllText(HeroesPath) : null;
            return CardDatabase.Load(GetSetJsonFiles().Select(File.ReadAllText), heroesJson);
        }
    }

    /// <summary>保存基础英雄数据（godot/data/heroes.json）：名称、生命、头像与决斗技能。</summary>
    public (bool Ok, List<string> Errors) SaveHeroes(List<HeroDef> heroes)
    {
        lock (_sync)
        {
            if (heroes == null || heroes.Count == 0)
                return (false, new List<string> { "至少保留 1 名英雄" });
            foreach (var h in heroes)
            {
                if (string.IsNullOrWhiteSpace(h.Id)) return (false, new List<string> { "英雄 ID 不能为空" });
                if (string.IsNullOrWhiteSpace(h.Name)) return (false, new List<string> { $"{h.Id}：英雄名称不能为空" });
            }

            string json = JsonSerializer.Serialize(heroes.OrderBy(h => h.Id, StringComparer.Ordinal).ToList(), PrettyJson) + "\n";
            try
            {
                var db = CardDatabase.Load(GetSetJsonFiles().Select(File.ReadAllText), json);
                var errs = db.Validate();
                if (errs.Count > 0) return (false, errs);
            }
            catch (Exception ex)
            {
                return (false, new List<string> { $"英雄数据格式或技能 DSL 非法：{ex.Message}" });
            }

            File.WriteAllText(HeroesPath, json, new UTF8Encoding(false));
            return (true, new List<string>());
        }
    }

    public List<DeckDefinition> LoadDecks()
    {
        lock (_sync)
        {
            var db = LoadDatabase();
            if (File.Exists(StarterDecksPath))
            {
                string json = File.ReadAllText(StarterDecksPath);
                var loaded = DeckCodec.LoadStarterDecks(db, json);
                if (loaded.Count > 0) return loaded;
            }
            var defaults = DeckCodec.CreateStarterDecks(db);
            File.WriteAllText(StarterDecksPath, JsonSerializer.Serialize(defaults, PrettyJson) + "\n", new UTF8Encoding(false));
            return defaults;
        }
    }

    public (bool Ok, List<string> Errors) SaveDecks(List<DeckDefinition> decks)
    {
        lock (_sync)
        {
            if (decks == null || decks.Count == 0)
                return (false, new List<string> { "至少保留 1 套卡组" });

            var db = LoadDatabase();
            var errors = new List<string>();
            for (int i = 0; i < decks.Count; i++)
            {
                var d = decks[i];
                d.Name = string.IsNullOrWhiteSpace(d.Name) ? $"卡组 {i + 1}" : d.Name.Trim();
                var dErrs = DeckCodec.ValidateDeck(db, d);
                foreach (var e in dErrs) errors.Add($"[{d.Name}] {e}");
            }
            if (errors.Count > 0) return (false, errors);

            File.WriteAllText(StarterDecksPath, JsonSerializer.Serialize(decks, PrettyJson) + "\n", new UTF8Encoding(false));
            return (true, errors);
        }
    }

    public List<DeckDefinition> ResetStarterDecks()
    {
        lock (_sync)
        {
            var db = LoadDatabase();
            var defaults = DeckCodec.CreateStarterDecks(db);
            File.WriteAllText(StarterDecksPath, JsonSerializer.Serialize(defaults, PrettyJson) + "\n", new UTF8Encoding(false));
            return defaults;
        }
    }

    public List<EditableCardDto> LoadAllCards()
    {
        lock (_sync)
        {
            var list = new List<EditableCardDto>();
            foreach (var file in GetSetJsonFiles())
            {
                var arr = JsonSerializer.Deserialize<List<EditableCardDto>>(File.ReadAllText(file), PrettyJson) ?? new();
                list.AddRange(arr);
            }
            return list.OrderBy(c => c.Set, StringComparer.Ordinal).ThenBy(c => ParseTrailingNum(c.Id)).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        }
    }

    public string NextCardId(string setCode)
    {
        string normSet = NormalizeSet(setCode);
        // 神话牌沿用 MY-xxx 编号（卡图/既有数据均为 MY 前缀），其余系列用 Sx-xxx
        string prefix = string.Equals(normSet, "MYTHIC", StringComparison.OrdinalIgnoreCase) ? "MY" : normSet;
        int max = 0;
        // 统计该前缀下所有数字编号（含 collectible=false 的衍生物，如 MY-010 湖中剑），避免新 ID 撞号
        foreach (var c in LoadAllCards())
        {
            if (!c.Id.StartsWith(prefix + "-", StringComparison.Ordinal)) continue;
            if (int.TryParse(c.Id[(prefix.Length + 1)..], out int n)) max = Math.Max(max, n);
        }
        return $"{prefix}-{max + 1:D3}";
    }

    public (bool Ok, List<string> Errors, EditableCardDto? Saved) UpsertCard(EditableCardDto incoming)
    {
        lock (_sync)
        {
            NormalizeCardDto(incoming);
            if (string.IsNullOrWhiteSpace(incoming.Name))
                return (false, new List<string> { "卡牌名称不能为空" }, null);

            var all = LoadAllCards();
            if (string.IsNullOrWhiteSpace(incoming.Id))
                incoming.Id = NextCardId(incoming.Set);
            if (string.IsNullOrWhiteSpace(incoming.Art))
                incoming.Art = $"res://assets/cards/{incoming.Id}.webp";

            // 仅正式卡之间要求唯一卡名；衍生物允许与本体同名（如「机动要塞铁堡垒」衍生物）。
            var dupName = incoming.Collectible
                ? all.FirstOrDefault(c => c.Collectible && c.Name == incoming.Name && c.Id != incoming.Id)
                : null;
            if (dupName != null)
                return (false, new List<string> { $"已存在同名卡牌：{dupName.Name}（{dupName.Id}）" }, null);

            int existingIdx = all.FindIndex(c => c.Id == incoming.Id);
            if (existingIdx >= 0) all[existingIdx] = incoming;
            else all.Add(incoming);

            var errs = ValidateAndPersistAll(all);
            return errs.Count == 0 ? (true, errs, incoming) : (false, errs, null);
        }
    }

    public (bool Ok, List<string> Errors) DeleteCard(string id)
    {
        lock (_sync)
        {
            var all = LoadAllCards();
            var target = all.FirstOrDefault(c => c.Id == id);
            if (target == null)
                return (false, new List<string> { $"未找到卡牌：{id}" });

            all.RemoveAll(c => c.Id == id);
            var errs = ValidateAndPersistAll(all);
            return (errs.Count == 0, errs);
        }
    }

    private List<string> ValidateAndPersistAll(List<EditableCardDto> allCards)
    {
        var grouped = allCards
            .GroupBy(c => NormalizeSet(c.Set), StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();

        var jsonPerSet = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var grp in grouped)
        {
            var ordered = grp
                .OrderBy(c => c.Collectible ? 0 : 1)
                .ThenBy(c => ParseTrailingNum(c.Id))
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .ToList();
            jsonPerSet[grp.Key] = JsonSerializer.Serialize(ordered, PrettyJson) + "\n";
        }

        // 先在内存中执行 CardDatabase 全量强类型反序列化与语义校验
        try
        {
            string? heroesJson = File.Exists(HeroesPath) ? File.ReadAllText(HeroesPath) : null;
            var db = CardDatabase.Load(jsonPerSet.Values, heroesJson);
            var dbErrors = db.Validate();
            if (dbErrors.Count > 0) return dbErrors;
        }
        catch (Exception ex)
        {
            return new List<string> { $"数据格式或效果 DSL 非法：{ex.Message}" };
        }

        // 校验全部通过后同步写入 setN.json、setN.effects.json、docs/cards/setN.md
        Directory.CreateDirectory(DocsCardsDir);
        Directory.CreateDirectory(DataCardsDir);

        foreach (var grp in grouped)
        {
            string setCode = grp.Key;
            string stem = SetCodeToStem(setCode);
            var ordered = grp
                .OrderBy(c => c.Collectible ? 0 : 1)
                .ThenBy(c => ParseTrailingNum(c.Id))
                .ThenBy(c => c.Id, StringComparer.Ordinal)
                .ToList();

            File.WriteAllText(Path.Combine(DataCardsDir, $"{stem}.json"), jsonPerSet[setCode], new UTF8Encoding(false));
            if (!string.Equals(setCode, "MYTHIC", StringComparison.OrdinalIgnoreCase))
            {
                WriteEffectsOverlayFile(Path.Combine(DataCardsDir, $"{stem}.effects.json"), ordered);
                WriteDesignMarkdownFile(Path.Combine(DocsCardsDir, $"{stem}.md"), setCode, ordered.Where(c => c.Collectible).ToList());
            }
        }

        return new List<string>();
    }

    private static void WriteEffectsOverlayFile(string path, List<EditableCardDto> cards)
    {
        var root = new JsonObject();
        var tokens = cards.Where(c => !c.Collectible).ToList();
        if (tokens.Count > 0)
        {
            var tokArr = new JsonArray();
            foreach (var t in tokens)
                tokArr.Add(JsonSerializer.SerializeToNode(t, PrettyJson));
            root["$tokens"] = tokArr;
        }

        foreach (var c in cards.Where(c => c.Collectible))
        {
            bool hasEffects = c.Effects is { Count: > 0 };
            bool hasFusionRules = c.FusionRules is { Count: > 0 };
            bool hasFusionMaterials = c.FusionMaterials is { Count: > 0 };
            bool hasExtra = c.CostPerHandCard != 0 || c.CostPerEnemyMinionLead != 0 || c.CostPerEnemyMinion != 0 || c.TrapProof || c.FreezeOnDamage || c.OnlyDiedByDamage
                || c.BloodPayment || c.CannotAttackWhileDamaged || c.HealsBecomeDamage || c.ShuffleBonus || hasFusionRules || hasFusionMaterials
                || !string.IsNullOrEmpty(c.Script) || c.Synergy != null || c.EquipRequireTribe != null || c.CanEquipHero == false;

            // 检查静态关键词与导入器从文本自动提取的结果是否一致；若手动附加了额外关键词，也写入覆盖层
            var autoKw = ExtractStaticKeywordsFromText(c.Text);
            bool kwDiffers = !autoKw.SequenceEqual(c.Keywords);

            if (!hasEffects && !hasExtra && !kwDiffers) continue;

            var entry = new JsonObject();
            if (c.CostPerHandCard != 0) entry["costPerHandCard"] = c.CostPerHandCard;
            if (c.CostPerEnemyMinionLead != 0) entry["costPerEnemyMinionLead"] = c.CostPerEnemyMinionLead;
            if (c.CostPerEnemyMinion != 0) entry["costPerEnemyMinion"] = c.CostPerEnemyMinion;
            if (c.TrapProof) entry["trapProof"] = true;
            if (c.FreezeOnDamage) entry["freezeOnDamage"] = true;
            if (c.OnlyDiedByDamage) entry["onlyDiedByDamage"] = true;
            if (c.BloodPayment) entry["bloodPayment"] = true;
            if (c.CannotAttackWhileDamaged) entry["cannotAttackWhileDamaged"] = true;
            if (c.HealsBecomeDamage) entry["healsBecomeDamage"] = true;
            if (c.ShuffleBonus) entry["shuffleBonus"] = true;
            if (hasFusionRules) entry["fusionRules"] = JsonSerializer.SerializeToNode(c.FusionRules, PrettyJson);
            if (hasFusionMaterials) entry["fusionMaterials"] = JsonSerializer.SerializeToNode(c.FusionMaterials, PrettyJson);
            if (!string.IsNullOrEmpty(c.EquipRequireTribe)) entry["equipRequireTribe"] = c.EquipRequireTribe;
            if (c.CanEquipHero == false) entry["canEquipHero"] = false;
            if (c.Synergy != null) entry["synergy"] = JsonSerializer.SerializeToNode(c.Synergy, PrettyJson);
            if (!string.IsNullOrEmpty(c.Script)) entry["script"] = c.Script;
            if (kwDiffers) entry["keywords"] = JsonSerializer.SerializeToNode(c.Keywords, PrettyJson);
            if (hasEffects) entry["effects"] = JsonSerializer.SerializeToNode(c.Effects, PrettyJson);
            root[c.Name] = entry;
        }

        File.WriteAllText(path, root.ToJsonString(PrettyJson) + "\n", new UTF8Encoding(false));
    }

    private static void WriteDesignMarkdownFile(string path, string setCode, List<EditableCardDto> cards)
    {
        var sb = new StringBuilder();
        string title = setCode switch
        {
            "S1" => "# 第一批卡牌设计稿",
            "S2" => "# 第二批卡牌设计稿",
            _ => $"# {setCode} 卡牌设计稿",
        };
        sb.AppendLine(title);
        sb.AppendLine();
        sb.AppendLine("<!-- 由 CardEditor / CardImporter 维护；效果保存在对应的 .effects.json 中。 -->");

        foreach (var c in cards)
        {
            sb.AppendLine();
            sb.AppendLine($"名称：{c.Name}");
            sb.AppendLine($"稀有：{RarityToZh(c.Rarity)}");
            sb.AppendLine($"类型：{(c.Type == CardType.Spell ? (c.SpellKind == SpellKind.Equipment ? "装备" : c.SpellKind == SpellKind.Landmark ? "地标" : "法术") : "随从")}");
            sb.AppendLine($"费用：{c.Cost}");
            if (c.Type == CardType.Minion)
            {
                if (c.FusionMaterials.Count > 0)
                {
                    sb.AppendLine($"融合：{string.Join("+", c.FusionMaterials.Select(m => $"[{m}]"))}");
                }
                else if (c.FusionRules.Count > 0)
                {
                    sb.AppendLine($"融合：{string.Join("+", c.FusionRules.Select(r => r.Describe()))}");
                }
                else
                {
                    sb.AppendLine($"攻击：{c.Attack ?? 0}");
                    sb.AppendLine($"生命：{c.Health ?? 1}");
                }
            }
            else if (c.SpellKind == SpellKind.Equipment)
            {
                sb.AppendLine($"攻击：{c.Attack ?? 0}");
                sb.AppendLine($"耐久：{c.Durability ?? 1}");
            }
            if (c.Tribes.Count > 0)
                sb.AppendLine($"标签：{string.Join("、", c.Tribes.Select(t => TribeToZh.GetValueOrDefault(t, t)))}");
            else if ((c.Type == CardType.Minion && c.FusionMaterials.Count == 0) || c.SpellKind == SpellKind.Equipment)
                sb.AppendLine("标签：无");

            sb.AppendLine($"效果：{(string.IsNullOrWhiteSpace(c.Text) ? "无" : c.Text)}");
            if (!string.IsNullOrWhiteSpace(c.ArtSource))
                sb.AppendLine($"卡图：{c.ArtSource}");
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static List<Keyword> ExtractStaticKeywordsFromText(string text)
    {
        var list = new List<Keyword>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        var map = KeywordToZh.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);
        map["圣盾"] = Keyword.DivineShield;
        map["嘲讽"] = Keyword.Taunt;
        map["系命"] = Keyword.Lifesteal;
        foreach (var seg in Regex.Split(text, "[。；;，,]"))
        {
            string trimmed = seg.Trim();
            if (map.TryGetValue(trimmed, out var kw) && !list.Contains(kw))
                list.Add(kw);
        }
        return list;
    }

    private static void NormalizeCardDto(EditableCardDto c)
    {
        c.Set = NormalizeSet(c.Set);
        c.Id = c.Id.Trim();
        c.Name = c.Name.Trim();
        c.Text = (c.Text ?? "").Trim()
            .Replace("圣盾", "屏障", StringComparison.Ordinal)
            .Replace("嘲讽", "守护", StringComparison.Ordinal)
            .Replace("系命", "吸血", StringComparison.Ordinal)
            .Replace("汲取", "吸血", StringComparison.Ordinal);
        c.ArtSource = (c.ArtSource ?? "").Trim();
        c.FusionMaterials = (c.FusionMaterials ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList();
        c.FusionRules = (c.FusionRules ?? new()).Where(r => r != null && r.Count > 0).ToList();
        c.Tribes = (c.Tribes ?? new()).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToList();
        c.Keywords = (c.Keywords ?? new()).Distinct().ToList();

        if (c.Type == CardType.Spell)
        {
            c.FusionMaterials.Clear();
            c.FusionRules.Clear();
            c.SpellKind ??= SpellKind.Normal;
            if (c.SpellKind == SpellKind.Equipment)
            {
                c.Health = null;
                c.Attack ??= 0;
                if ((c.Durability ?? 0) <= 0) c.Durability = 1;
            }
            else
            {
                c.Attack = null;
                c.Health = null;
                if (c.SpellKind != SpellKind.Amulet) c.Durability = null;
                else if ((c.Durability ?? 0) <= 0) c.Durability = 1;
            }
        }
        else
        {
            c.SpellKind = null;
            c.Durability = null;
            if (c.FusionMaterials.Count > 0 || c.FusionRules.Count > 0)
            {
                c.Attack = null;
                c.Health = null;
            }
            else
            {
                c.Attack ??= 1;
                c.Health ??= 1;
            }
        }

        if (c.MultiStrike is <= 1) c.MultiStrike = null;
        if (c.Burst is <= 0) c.Burst = null;
        if (c.Overload is <= 0) c.Overload = null;
        if (c.SpellDamage is <= 0) c.SpellDamage = null;
    }

    private IEnumerable<string> GetSetJsonFiles() =>
        Directory.Exists(DataCardsDir)
            ? Directory.GetFiles(DataCardsDir, "*.json")
                .Where(f => !f.EndsWith(".effects.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal)
            : Array.Empty<string>();

    private static string NormalizeSet(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "S1";
        string u = s.Trim().ToUpperInvariant();
        if (Regex.IsMatch(u, @"^SET(\d+)$")) u = "S" + u[3..];
        return u;
    }

    private static string SetCodeToStem(string setCode) =>
        Regex.Replace(setCode.ToLowerInvariant(), @"^s(\d+)$", "set$1");

    private static int ParseTrailingNum(string id)
    {
        int dash = id.LastIndexOf('-');
        return dash >= 0 && int.TryParse(id[(dash + 1)..], out int n) ? n : 9999;
    }

    private static string RarityToZh(Rarity r) => r switch
    {
        Rarity.Common => "普通",
        Rarity.Rare => "稀有",
        Rarity.Epic => "史诗",
        Rarity.Legendary => "传说",
        Rarity.Mythic => "神话",
        _ => "普通",
    };
}
