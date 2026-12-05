using System.Diagnostics;
using CardEditor;
using CardGame.Core.Data;
using CardGame.Core.Effects;
using CardGame.Core.Rogue;
using CardGame.Core.Util;

string repoRoot = CardRepository.FindRepoRoot();
var repo = new CardRepository(repoRoot);
var rogueRepo = new RogueRepository(repo);

// 支持自动化无头自检模式：dotnet run --project tools/CardEditor -- --verify
if (args.Contains("--verify", StringComparer.OrdinalIgnoreCase))
{
    var cards = repo.LoadAllCards();
    Console.WriteLine($"[CardEditor Verify] 已加载卡牌总数：{cards.Count}（含衍生物 {cards.Count(c => !c.Collectible)} 张）");
    string nextS1 = repo.NextCardId("S1");
    Console.WriteLine($"[CardEditor Verify] 下一个 S1 可分配 ID：{nextS1}");

    var db = repo.LoadDatabase();
    var errs = db.Validate();
    if (errs.Count > 0)
    {
        foreach (var e in errs) Console.Error.WriteLine($"[校验错误] {e}");
        return 1;
    }
    Console.WriteLine($"[CardEditor Verify] CardDatabase 语义校验通过（0 错误，英雄 {db.Heroes.Count} 名）。");

    var decks = repo.LoadDecks();
    Console.WriteLine($"[CardEditor Verify] 已加载预组卡组 {decks.Count} 套：{string.Join(" / ", decks.Select(d => d.Name))}");
    foreach (var d in decks)
    {
        var derr = DeckCodec.ValidateDeck(db, d);
        if (derr.Count > 0)
        {
            Console.Error.WriteLine($"[卡组校验失败] {d.Name}: {string.Join("；", derr)}");
            return 1;
        }
    }

    var smoke = BalanceRunner.Run(db, decks, new StressTestRequest(Mode: "round_robin", GamesPerPair: 4, Seed: 1001UL));
    Console.WriteLine($"[CardEditor Verify] 压测自检：{smoke.TotalGames} 局，错误={smoke.Errors}，确定性={(smoke.DeterminismPassed ? "通过" : "失败")}，耗时 {smoke.ElapsedMs}ms");
    if (smoke.Errors > 0 || !smoke.DeterminismPassed) return 1;

    var rcat = rogueRepo.LoadCatalog();
    var rErrs = rcat.Validate(db);
    if (rErrs.Count > 0)
    {
        foreach (var e in rErrs) Console.Error.WriteLine($"[肉鸽数据校验错误] {e}");
        return 1;
    }
    Console.WriteLine($"[CardEditor Verify] 肉鸽总库校验通过（神器 {rcat.Relics.Count} / 补充包 {rcat.Packs.Count} / 敌人关卡 {rcat.Enemies.Count}）。");
    return 0;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = Path.Combine(repoRoot, "tools", "CardEditor"),
    WebRootPath = Path.Combine(repoRoot, "tools", "CardEditor", "wwwroot"),
});
builder.Logging.ClearProviders();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = CardRepository.PrettyJson.PropertyNamingPolicy;
    o.SerializerOptions.DefaultIgnoreCondition = CardRepository.PrettyJson.DefaultIgnoreCondition;
    foreach (var conv in CardRepository.PrettyJson.Converters)
        o.SerializerOptions.Converters.Add(conv);
});

int port = 5189;
for (int i = 0; i < args.Length - 1; i++)
    if (args[i] == "--port" && int.TryParse(args[i + 1], out int p)) port = p;
string url = $"http://127.0.0.1:{port}";
builder.WebHost.UseUrls(url);

var app = builder.Build();
// 开发期页面/脚本禁用缓存：改了 index.html / *.js 后刷新即可看到，避免浏览器拿到旧版 DOM
app.Use(async (ctx, next) =>
{
    string path = ctx.Request.Path.Value ?? "";
    if (path == "/" || path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            ctx.Response.Headers.Pragma = "no-cache";
            ctx.Response.Headers.Expires = "0";
            return Task.CompletedTask;
        });
    }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/meta", () => Results.Ok(new
{
    repoRoot = repo.RepoRoot,
    rushDuelDir = repo.DefaultRushDuelDir,
    rushDuelExists = Directory.Exists(repo.DefaultRushDuelDir),
    tribes = CardDatabase.KnownTribes.Select(t => new { key = t, label = CardRepository.TribeToZh.GetValueOrDefault(t, t) }),
    keywords = Enum.GetValues<Keyword>().Select(k => new { key = k.ToString(), label = CardRepository.KeywordToZh.GetValueOrDefault(k, k.ToString()) }),
    rarities = Enum.GetValues<Rarity>().Select(r => r.ToString()),
    triggers = Enum.GetValues<Trigger>().Select(t => t.ToString()),
    actionOps = Enum.GetValues<ActionOp>().Select(a => a.ToString()),
}));

app.MapGet("/api/cards", () => Results.Ok(repo.LoadAllCards()));

app.MapGet("/api/next-id/{setCode}", (string setCode) => Results.Ok(new { id = repo.NextCardId(setCode) }));

app.MapGet("/api/art/{cardId}", (string cardId) =>
{
    string safe = Path.GetFileName(cardId);
    string p = Path.Combine(repo.ArtDir, $"{safe}.webp");
    if (!File.Exists(p)) return Results.NotFound();
    return Results.File(File.ReadAllBytes(p), "image/webp");
});

app.MapGet("/api/rush-art/{num}", (string num) =>
{
    string safe = Path.GetFileNameWithoutExtension(num);
    string p = Path.Combine(repo.DefaultRushDuelDir, $"{safe}.png");
    if (!File.Exists(p)) return Results.NotFound(new { error = $"未找到素材：{p}" });
    return Results.File(File.ReadAllBytes(p), "image/png");
});

app.MapPost("/api/art/{cardId}/upload-webp", async (string cardId, HttpRequest req) =>
{
    string safe = Path.GetFileName(cardId);
    if (string.IsNullOrWhiteSpace(safe)) return Results.BadRequest(new { error = "无效卡牌 ID" });
    Directory.CreateDirectory(repo.ArtDir);
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    if (ms.Length < 16) return Results.BadRequest(new { error = "图片内容为空" });
    string outPath = Path.Combine(repo.ArtDir, $"{safe}.webp");
    await File.WriteAllBytesAsync(outPath, ms.ToArray());
    return Results.Ok(new { art = $"res://assets/cards/{safe}.webp", bytes = ms.Length });
});

app.MapPost("/api/art/{cardId}/download-url", async (string cardId, UrlArtRequest body) =>
{
    string safe = Path.GetFileName(cardId);
    if (string.IsNullOrWhiteSpace(body.Url) || !body.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = "请输入以 http:// 或 https:// 开头的卡图链接" });
    try
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (AnimeCardsGame CardEditor)");
        byte[] bytes = await http.GetByteArrayAsync(body.Url);
        return Results.File(bytes, "application/octet-stream");
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = $"下载失败：{ex.Message}" });
    }
});

app.MapPost("/api/cards", (EditableCardDto dto) =>
{
    var (ok, errors, saved) = repo.UpsertCard(dto);
    return ok ? Results.Ok(new { ok = true, card = saved }) : Results.BadRequest(new { ok = false, errors });
});

app.MapDelete("/api/cards/{id}", (string id) =>
{
    var (ok, errors) = repo.DeleteCard(id);
    return ok ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false, errors });
});

app.MapGet("/api/heroes", () =>
{
    var db = repo.LoadDatabase();
    return Results.Ok(db.Heroes);
});

app.MapGet("/api/decks", () =>
{
    var db = repo.LoadDatabase();
    var decks = repo.LoadDecks();
    var items = decks.Select((d, idx) => new
    {
        index = idx,
        deck = d,
        code = DeckCodec.Encode(d),
        errors = DeckCodec.ValidateDeck(db, d),
    });
    return Results.Ok(items);
});

app.MapPost("/api/decks", (List<DeckDefinition> decks) =>
{
    var (ok, errors) = repo.SaveDecks(decks);
    return ok ? Results.Ok(new { ok = true, count = decks.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.MapPost("/api/decks/reset", () =>
{
    var decks = repo.ResetStarterDecks();
    return Results.Ok(new { ok = true, count = decks.Count });
});

app.MapPost("/api/decks/decode", (DeckCodeRequest body) =>
{
    var db = repo.LoadDatabase();
    bool ok = DeckCodec.TryDecode(db, body.Code ?? "", out var deck, out var err);
    return ok && deck != null
        ? Results.Ok(new { ok = true, deck })
        : Results.BadRequest(new { ok = false, error = err ?? "卡组码解析失败" });
});

app.MapPost("/api/stress-test", (StressTestRequest body) =>
{
    var db = repo.LoadDatabase();
    var decks = repo.LoadDecks();
    if (decks.Count == 0)
        return Results.BadRequest(new { ok = false, error = "没有可用于压测的卡组" });
    var report = BalanceRunner.Run(db, decks, body);
    return Results.Ok(report);
});

// ======================== 肉鸽补充包 & 关卡编辑器 API ========================

app.MapGet("/api/rogue/all", () =>
{
    var cat = rogueRepo.LoadCatalog();
    return Results.Ok(new
    {
        relics = cat.Relics,
        packs = cat.Packs,
        enemies = cat.Enemies,
        heroes = cat.HeroConfigs,
        economy = cat.Economy,
        packCovers = rogueRepo.ListPackCoverFiles(),
        relicIcons = rogueRepo.ListRelicIconFiles(),
        enemyAvatars = rogueRepo.ListEnemyAvatarFiles(),
        heroArts = rogueRepo.ListHeroArtFiles(),
        relicEffectKinds = Enum.GetNames<RelicEffectKind>(),
        artOptions = BuildArtOptions(),
    });

    List<object> BuildArtOptions()
    {
        var db = repo.LoadDatabase();
        var list = new List<object>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string path, string label)
        {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path)) return;
            list.Add(new { path, label });
        }
        foreach (var c in db.All)
            Add(c.Art, $"卡图 · {c.Name} ({c.Id})");
        foreach (var h in db.Heroes)
            Add(h.Art, $"英雄 · {h.Name} ({h.Id})");
        foreach (var p in rogueRepo.ListPackCoverFiles())
            Add(p, $"卡包封面 · {Path.GetFileName(p)}");
        foreach (var p in rogueRepo.ListRelicIconFiles())
            Add(p, $"神器图标 · {Path.GetFileName(p)}");
        foreach (var p in rogueRepo.ListEnemyAvatarFiles())
            Add(p, $"敌人头像 · {Path.GetFileName(p)}");
        return list;
    }
});

app.MapPost("/api/rogue/relics", (List<RelicDef> relics) =>
{
    var (ok, errors) = rogueRepo.SaveRelics(relics);
    return ok ? Results.Ok(new { ok = true, count = relics.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.MapPost("/api/rogue/economy", (RogueEconomyConfig economy) =>
{
    var (ok, errors) = rogueRepo.SaveEconomy(economy);
    return ok ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false, errors });
});

app.MapPost("/api/rogue/heroes", (List<AdventureHeroConfig> configs) =>
{
    var (ok, errors) = rogueRepo.SaveHeroConfigs(configs);
    return ok ? Results.Ok(new { ok = true, count = configs.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.MapPost("/api/heroes", (List<HeroDef> heroes) =>
{
    var (ok, errors) = repo.SaveHeroes(heroes);
    return ok ? Results.Ok(new { ok = true, count = heroes.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.MapGet("/api/rogue/art/{kind}/{fileName}", (string kind, string fileName) =>
{
    string? dir = kind switch
    {
        "relics" => rogueRepo.RelicArtDir,
        "enemies" => rogueRepo.EnemyArtDir,
        "heroes" => repo.HeroesArtDir,
        "packs" => rogueRepo.PacksArtDir,
        _ => null,
    };
    if (dir == null) return Results.NotFound();
    string safe = Path.GetFileName(fileName);
    string p = Path.Combine(dir, safe);
    if (!File.Exists(p)) return Results.NotFound();
    string ct = safe.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
        : safe.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg" : "image/png";
    return Results.File(File.ReadAllBytes(p), ct);
});

app.MapPost("/api/rogue/art/{kind}/{id}/upload", async (string kind, string id, HttpRequest req) =>
{
    string? dir = kind switch
    {
        "relics" => rogueRepo.RelicArtDir,
        "enemies" => rogueRepo.EnemyArtDir,
        "heroes" => repo.HeroesArtDir,
        _ => null,
    };
    if (dir == null) return Results.BadRequest(new { error = "无效图片类型" });
    string safe = Path.GetFileName(id).Replace(" ", "_");
    if (string.IsNullOrWhiteSpace(safe)) return Results.BadRequest(new { error = "无效 ID" });
    Directory.CreateDirectory(dir);
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    if (ms.Length < 16) return Results.BadRequest(new { error = "图片为空" });
    string ext = req.ContentType?.Contains("webp", StringComparison.OrdinalIgnoreCase) == true ? ".webp" : ".png";
    string fileName = $"{safe}{ext}";
    await File.WriteAllBytesAsync(Path.Combine(dir, fileName), ms.ToArray());
    return Results.Ok(new { art = $"res://assets/{kind}/{fileName}", fileName });
});

app.MapGet("/api/pack-cover/{fileName}", (string fileName) =>
{
    string safe = Path.GetFileName(fileName);
    string p = Path.Combine(rogueRepo.PacksArtDir, safe);
    if (!File.Exists(p)) return Results.NotFound();
    string ct = safe.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
        : safe.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg" : "image/png";
    return Results.File(File.ReadAllBytes(p), ct);
});

app.MapPost("/api/pack-cover/{packId}/upload", async (string packId, HttpRequest req) =>
{
    string safe = Path.GetFileName(packId).Replace(" ", "_");
    if (string.IsNullOrWhiteSpace(safe)) return Results.BadRequest(new { error = "无效卡包 ID" });
    Directory.CreateDirectory(rogueRepo.PacksArtDir);
    using var ms = new MemoryStream();
    await req.Body.CopyToAsync(ms);
    if (ms.Length < 16) return Results.BadRequest(new { error = "封面图片为空" });
    string ext = req.ContentType?.Contains("webp", StringComparison.OrdinalIgnoreCase) == true ? ".webp" : ".png";
    string fileName = $"{safe}{ext}";
    await File.WriteAllBytesAsync(Path.Combine(rogueRepo.PacksArtDir, fileName), ms.ToArray());
    return Results.Ok(new { coverArt = $"res://assets/packs/{fileName}", fileName });
});

app.MapPost("/api/rogue/packs", (List<BoosterPackDef> packs) =>
{
    var (ok, errors) = rogueRepo.SavePacks(packs);
    return ok ? Results.Ok(new { ok = true, count = packs.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.MapPost("/api/rogue/packs/simulate", (BoosterPackDef pack) =>
{
    var db = repo.LoadDatabase();
    var cat = rogueRepo.LoadCatalog();
    var ctrl = new RogueRunController(db, cat);
    var rng = new DeterministicRng((ulong)DateTime.UtcNow.Ticks);
    var pulls = ctrl.RollPackCards(pack, rng);
    return Results.Ok(new
    {
        ok = true,
        pulls = pulls.Select(p =>
        {
            var c = db.Get(p.CardId);
            return new { cardId = c.Id, name = c.Name, rarity = c.Rarity.ToString(), cost = c.Cost, wasGuaranteedRare = p.WasGuaranteedRare };
        }),
    });
});

app.MapPost("/api/rogue/enemies", (List<EnemyDef> enemies) =>
{
    var (ok, errors) = rogueRepo.SaveEnemies(enemies);
    return ok ? Results.Ok(new { ok = true, count = enemies.Count }) : Results.BadRequest(new { ok = false, errors });
});

app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"====================================================");
    Console.WriteLine($"  AnimeCardsGame 独立卡牌编辑器已启动：{url}");
    Console.WriteLine($"  数据目录：{repo.DataCardsDir}");
    Console.WriteLine($"  关闭此控制台窗口即可退出编辑器服务。");
    Console.WriteLine($"====================================================");
    if (!args.Contains("--no-open", StringComparer.OrdinalIgnoreCase))
        OpenStandaloneWindow(url);
});

app.Run();
return 0;

static void OpenStandaloneWindow(string url)
{
    try
    {
        string[] edgeCandidates =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
        };
        string? edge = edgeCandidates.FirstOrDefault(File.Exists);
        if (edge != null)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = edge,
                Arguments = $"--app={url} --window-size=1480,940 --proxy-bypass-list=<-loopback>",
                UseShellExecute = true,
            });
            return;
        }
        Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    }
    catch
    {
        // 忽略无桌面环境下的窗口拉起异常
    }
}

public sealed record UrlArtRequest(string Url);
public sealed record DeckCodeRequest(string Code);
