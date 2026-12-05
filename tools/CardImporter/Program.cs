// 卡牌导入器：设计稿 md + setN.effects.json → godot/data/cards/setN.json（生成物，勿手改）
// 用法：dotnet run --project tools/CardImporter -- --md "<设计稿.md>" [--set S1] [--download-art]
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

var opts = ParseArgs(args);
string mdPath = opts.GetValueOrDefault("--md") ?? @"C:\Users\Administrator\OneDrive\炉石游戏王.md";
string set = (opts.GetValueOrDefault("--set") ?? "S1").ToUpperInvariant();
bool downloadArt = opts.ContainsKey("--download-art");

string root = FindRepoRoot();
string cardsDir = Path.Combine(root, "godot", "data", "cards");
string artDir = Path.Combine(root, "godot", "assets", "cards");
Directory.CreateDirectory(cardsDir);
Directory.CreateDirectory(artDir);
string fileStem = Regex.Replace(set.ToLowerInvariant(), @"^s(\d+)$", "set$1");
string outPath = Path.Combine(cardsDir, $"{fileStem}.json");
string effectsPath = Path.Combine(cardsDir, $"{fileStem}.effects.json");
var warnings = new List<string>();
// 设计稿里合法的字段名；其余「xxx：」开头的行属于上一条字段的多行文本（如「亡语：…」）
var KnownFields = new HashSet<string>(StringComparer.Ordinal)
{
    "名称", "稀有", "类型", "费用", "攻击", "生命", "耐久", "标签", "效果", "卡图", "融合",
};

// 1. 沿用旧 ID，保证稳定
//    同名的情况：设计稿里的可收集牌与 $tokens 里的衍生物可能重名（如「机动要塞铁堡垒」S2-074 / S2-T01），
//    此时必须优先沿用可收集牌那条 ID，否则设计稿条目会被改成 token 的 ID 造成重复。
var idByName = new Dictionary<string, string>(StringComparer.Ordinal);
var collectibleNames = new HashSet<string>(StringComparer.Ordinal);
int maxNum = 0;
if (File.Exists(outPath))
{
    foreach (var n in JsonNode.Parse(File.ReadAllText(outPath))!.AsArray())
    {
        string id = n!["id"]!.GetValue<string>();
        string name = n["name"]!.GetValue<string>();
        bool collectible = n["collectible"]?.GetValue<bool>() ?? true;
        if (!idByName.TryGetValue(name, out _) || (collectible && !collectibleNames.Contains(name)))
        {
            idByName[name] = id;
            if (collectible) collectibleNames.Add(name);
        }
        if (int.TryParse(id[(id.LastIndexOf('-') + 1)..], out int num)) maxNum = Math.Max(maxNum, num);
    }
}

// 2. 效果覆盖文件
var overlay = File.Exists(effectsPath)
    ? JsonNode.Parse(File.ReadAllText(effectsPath))!.AsObject()
    : new JsonObject();
var usedOverlay = new HashSet<string>(StringComparer.Ordinal) { "$tokens" };

// 3. 解析 md
string md = File.ReadAllText(mdPath).Replace("\r\n", "\n");
md = Regex.Replace(md, "<!--.*?-->", "", RegexOptions.Singleline);
var cards = new JsonArray();
var seenNames = new HashSet<string>(StringComparer.Ordinal);

foreach (var block in Regex.Split(md, @"\n\s*\n"))
{
    var kv = new Dictionary<string, string>(StringComparer.Ordinal);
    string? lastKey = null;
    foreach (var raw in block.Split('\n'))
    {
        string line = raw.Trim();
        if (line.Length == 0) continue;
        var m = Regex.Match(line, @"^([^：:]{1,8})[：:](.*)$");
        bool isKnownKey = m.Success && KnownFields.Contains(m.Groups[1].Value.Trim());
        if (isKnownKey)
        {
            lastKey = m.Groups[1].Value.Trim();
            kv[lastKey] = m.Groups[2].Value.Trim();
        }
        else if (lastKey != null)
        {
            // 效果文本可跨多行：不认识的「xxx：」行也视为上一字段的续行（如「亡语：…」）
            kv[lastKey] = kv[lastKey].Length == 0 ? line : kv[lastKey] + "\n" + line;
        }
    }
    if (!kv.TryGetValue("名称", out var name) || name.Length == 0) continue;
    if (!seenNames.Add(name)) { warnings.Add($"重复卡名：{name}（已跳过）"); continue; }

    if (!idByName.TryGetValue(name, out var cardId))
        cardId = $"{set}-{++maxNum:D3}";

    string type = kv.GetValueOrDefault("类型") switch
    {
        "随从" => "Minion",
        "法术" => "Spell",
        "装备" => "Spell",
        "地标" => "Spell",
        var t => Warn($"{name}: 未知类型 '{t}'，按随从处理", "Minion"),
    };
    bool isEquipment = kv.GetValueOrDefault("类型") == "装备";
    bool isLandmark = kv.GetValueOrDefault("类型") == "地标";
    string rarity = kv.GetValueOrDefault("稀有") switch
    {
        "普通" => "Common",
        "稀有" => "Rare",
        "史诗" => "Epic",
        "传说" => "Legendary",
        var r => Warn($"{name}: 未知稀有度 '{r}'", "Common"),
    };
    string text = (kv.GetValueOrDefault("效果") ?? "")
        .Replace("圣盾", "屏障", StringComparison.Ordinal)
        .Replace("嘲讽", "守护", StringComparison.Ordinal);
    if (text == "无") text = "";
    var fusionMaterials = new JsonArray();
    foreach (Match material in Regex.Matches(kv.GetValueOrDefault("融合") ?? "", @"\[([^\]]+)\]"))
        fusionMaterials.Add(material.Groups[1].Value.Trim());

    var card = new JsonObject
    {
        ["id"] = cardId,
        ["name"] = name,
        ["set"] = set,
        ["type"] = type,
        ["rarity"] = rarity,
        ["cost"] = ParseInt(kv, "费用", name),
    };
    if (type == "Minion")
    {
        bool hasOverlayFusion = overlay[name] is JsonObject ovCheck
            && (ovCheck.ContainsKey("fusionRules") || ovCheck.ContainsKey("fusionMaterials"));
        if (fusionMaterials.Count > 0) card["fusionMaterials"] = fusionMaterials;
        if (kv.ContainsKey("攻击")) card["attack"] = ParseInt(kv, "攻击", name);
        if (kv.ContainsKey("生命")) card["health"] = ParseInt(kv, "生命", name);
        if (fusionMaterials.Count == 0 && !hasOverlayFusion && (!kv.ContainsKey("攻击") || !kv.ContainsKey("生命")))
            warnings.Add($"{name}: 随从缺少攻击/生命");
    }
    else if (isEquipment)
    {
        card["spellKind"] = "Equipment";
        card["attack"] = ParseInt(kv, "攻击", name);
        card["durability"] = ParseInt(kv, "耐久", name);
    }
    else if (isLandmark)
    {
        card["spellKind"] = "Landmark";
    }
    else
    {
        var amulet = Regex.Match(text, @"护符(\d+)");
        if (text.StartsWith("陷阱")) card["spellKind"] = "Trap";
        else if (amulet.Success) { card["spellKind"] = "Amulet"; card["durability"] = int.Parse(amulet.Groups[1].Value); }
        else card["spellKind"] = "Normal";
    }

    // 标签
    var tribes = new JsonArray();
    foreach (var t in Regex.Split(kv.GetValueOrDefault("标签") ?? "", @"[、,，/\s]+"))
    {
        if (t.Length == 0 || t == "无") continue;
        tribes.Add(TribeMap.TryGetValue(t, out var en) ? en : Warn($"{name}: 未知标签 '{t}'", t));
    }
    card["tribes"] = tribes;

    // 静态关键词（只识别单独成句的关键词，避免把"获得突袭"之类误判为静态）
    var keywords = new JsonArray();
    int? multiStrike = null;
    foreach (var seg in Regex.Split(text, "[。；;，,]"))
    {
        var trimmed = seg.Trim();
        if (KeywordMap.TryGetValue(trimmed, out var kw) && !keywords.Any(k => k!.GetValue<string>() == kw))
            keywords.Add(kw);
        else if (trimmed.StartsWith("协同", StringComparison.Ordinal) && !keywords.Any(k => k!.GetValue<string>() == "Synergy"))
            keywords.Add("Synergy");
        else if (Regex.Match(trimmed, @"^(\d+)连击$") is { Success: true } ms)
            multiStrike = Math.Max(multiStrike ?? 1, int.Parse(ms.Groups[1].Value));
    }
    card["keywords"] = keywords;
    if (multiStrike is > 1) card["multiStrike"] = multiStrike.Value;
    if (Regex.Match(text, @"爆裂(\d+)") is { Success: true } b) card["burst"] = int.Parse(b.Groups[1].Value);
    if (Regex.Match(text, @"过载(\d+)") is { Success: true } o) card["overload"] = int.Parse(o.Groups[1].Value);
    if (Regex.Match(text, @"法术伤害\+(\d+)") is { Success: true } sd) card["spellDamage"] = int.Parse(sd.Groups[1].Value);

    card["text"] = text;
    string artSource = kv.GetValueOrDefault("卡图") ?? "";
    string artExt = "webp";
    // 本地绝对路径（C:/D:/ 开头）按真实扩展名落盘，png/jpg 都要认，否则 art 与文件扩展名对不上
    bool absoluteLocalImage = (artSource.StartsWith("C:", StringComparison.OrdinalIgnoreCase)
            || artSource.StartsWith("D:", StringComparison.OrdinalIgnoreCase)
            || artSource.StartsWith("/", StringComparison.Ordinal))
        && Regex.IsMatch(artSource, @"\.(png|jpe?g|webp)$", RegexOptions.IgnoreCase);
    if (absoluteLocalImage)
    {
        artExt = Path.GetExtension(artSource).TrimStart('.').ToLowerInvariant();
        if (artExt == "jpeg") artExt = "jpg";
    }
    card["art"] = $"res://assets/cards/{cardId}.{artExt}";
    card["artSource"] = artSource;
    card["collectible"] = true;
    card["effects"] = new JsonArray();

    if (overlay[name] is JsonObject ov)
    {
        usedOverlay.Add(name);
        foreach (var (key, value) in ov) card[key] = value?.DeepClone();
    }
    cards.Add(card);
}

// 4. 衍生物
if (overlay["$tokens"] is JsonArray tokens)
{
    foreach (var t in tokens)
    {
        var token = t!.DeepClone().AsObject();
        token["set"] ??= set;
        token["collectible"] = false;
        token["tribes"] ??= new JsonArray();
        token["keywords"] ??= new JsonArray();
        token["effects"] ??= new JsonArray();
        token["text"] ??= "";
        cards.Add(token);
    }
}

foreach (var (key, _) in overlay)
    if (!usedOverlay.Contains(key)) warnings.Add($"effects 文件中的 '{key}' 在设计稿中找不到");

// 5. 下载卡图
if (downloadArt)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (AnimeCardsGame CardImporter)");
    foreach (var c in cards)
    {
        string url = c!["artSource"]?.GetValue<string>() ?? "";
        string id = c["id"]!.GetValue<string>();
        string path = Path.Combine(artDir, $"{id}.webp");
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(url))
            {
                string localPath = Path.Combine(artDir, id + Path.GetExtension(url));
                try
                {
                    File.Copy(url, localPath, overwrite: true);
                    Console.WriteLine($"  复制 {id} -> {Path.GetFileName(localPath)}");
                }
                catch (Exception e) { warnings.Add($"{id} 本地卡图复制失败：{e.Message}"); }
            }
            continue;
        }
        if (File.Exists(path)) continue;
        try
        {
            var bytes = await http.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(path, bytes);
            Console.WriteLine($"  下载 {id} ({bytes.Length / 1024} KB)");
        }
        catch (Exception e) { warnings.Add($"{id} 卡图下载失败：{e.Message}"); }
    }
}

var jsonOpts = new JsonSerializerOptions
{
    WriteIndented = true,
    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
};
File.WriteAllText(outPath, cards.ToJsonString(jsonOpts) + "\n");
Console.WriteLine($"已生成 {outPath}：{cards.Count} 张卡");
foreach (var w in warnings) Console.WriteLine($"[警告] {w}");
return warnings.Count == 0 ? 0 : 2;

// ---------- 辅助 ----------
T Warn<T>(string msg, T fallback) { warnings.Add(msg); return fallback; }

int ParseInt(Dictionary<string, string> kv, string key, string name) =>
    kv.TryGetValue(key, out var v) && int.TryParse(v, out var n) ? n : Warn($"{name}: 缺少或无效的 {key}", 0);

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (int i = 0; i < a.Length; i++)
    {
        if (!a[i].StartsWith("--")) continue;
        d[a[i]] = i + 1 < a.Length && !a[i + 1].StartsWith("--") ? a[++i] : "true";
    }
    return d;
}

static string FindRepoRoot()
{
    foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AnimeCardsGame.sln"))) return dir.FullName;
    }
    throw new InvalidOperationException("找不到仓库根目录（AnimeCardsGame.sln）");
}

partial class Program
{
    static readonly Dictionary<string, string> TribeMap = new()
    {
        ["龙"] = "Dragon", ["亡灵"] = "Undead", ["魔法使"] = "Spellcaster", ["恶魔"] = "Demon",
        ["战士"] = "Warrior", ["机械"] = "Mech", ["岩石"] = "Rock",
        ["水生"] = "Aquatic", ["元素"] = "Elemental", ["野兽"] = "Beast",
        ["爬虫"] = "Reptile", ["神"] = "Divine", ["超能"] = "Psychic",
        ["造物"] = "Artifact", ["植物"] = "Plant",
    };

    static readonly Dictionary<string, string> KeywordMap = new()
    {
        ["守护"] = "Taunt", ["嘲讽"] = "Taunt", ["圣盾"] = "DivineShield", ["屏障"] = "DivineShield", ["突袭"] = "Rush", ["冲锋"] = "Charge",
        ["风怒"] = "Windfury", ["重铸"] = "Tradeable", ["可交易"] = "Tradeable", ["回响"] = "Echo", ["免疫"] = "Immune",
        ["潜行"] = "Stealth", ["死触"] = "Deathtouch", ["汲取"] = "Lifesteal", ["系命"] = "Lifesteal", ["吸血"] = "Lifesteal", ["魔免"] = "Spellproof",
        ["协同"] = "Synergy", ["无法攻击"] = "CannotAttack",
    };
}
