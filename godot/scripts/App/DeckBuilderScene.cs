using System;
using System.Collections.Generic;
using System.Linq;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using Godot;

namespace AnimeCardsGame.App;

/// <summary>
/// 常规收藏与卡组工作台场景（直接复用 ToyDeckWorkbench：暖米白 4 列展台 + 1:1 正方形卡图 + 3 行效果直读 + 珊瑚斜纹机能侧柜）。
/// </summary>
public partial class DeckBuilderScene : Control
{
    private DeckDefinition _working = null!;
    private readonly RulesConfig _rules = new();
    private CardInspectOverlay _inspectOverlay = null!;
    private ToyDeckWorkbench _workbench = null!;

    private string? _capturePath;
    private int _captureFrames = -1;

    public override void _Ready()
    {
        LoadWorkingDeck(GameApp.EditingDeckIndex);
        string? capMode = System.Environment.GetEnvironmentVariable("DECK_CAPTURE_MODE");

        _inspectOverlay = new CardInspectOverlay();
        AddChild(_inspectOverlay);

        _workbench = new ToyDeckWorkbench(_inspectOverlay, showMythicFilter: false, showOwnedDockTag: false);
        AddChild(_workbench);

        if (capMode == "extra")
        {
            _working.ExtraCardIds = GameApp.Db.All
                .Where(c => c.IsFusion || c.IsLandmark)
                .SelectMany(c => Enumerable.Repeat(c.Id, 2))
                .Take(_rules.ExtraDeckSize)
                .ToList();
            _workbench.SetInitialState(extraTab: true, typeFilter: "Fusion");
        }

        ConfigureWorkbench();
        _workbench.BuildLayout(GameApp.GetHorizontalSafeInset(GetViewport()));
        _workbench.RefreshAll();

        if (capMode == "inspect")
        {
            _inspectOverlay.ShowCard(GameApp.Db.FindByName("青眼白龙") ?? GameApp.Db.All[0]);
            _inspectOverlay.HideOverlay();
            string targetName = System.Environment.GetEnvironmentVariable("DECK_INSPECT_CARD") ?? "哥布林暴发户";
            var sample = GameApp.Db.FindByName(targetName) ?? GameApp.Db.All[0];
            _inspectOverlay.ShowCard(sample);
        }

        string? envCap = System.Environment.GetEnvironmentVariable("DECK_CAPTURE");
        if (!string.IsNullOrEmpty(envCap))
        {
            _capturePath = envCap;
            _captureFrames = 10;
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest)
        {
            if (_inspectOverlay.IsOpen) { _inspectOverlay.HideOverlay(); return; }
            GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
        }
    }

    public override void _Process(double delta)
    {
        if (_captureFrames > 0 && --_captureFrames == 0 && !string.IsNullOrEmpty(_capturePath))
        {
            var img = GetViewport().GetTexture().GetImage();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_capturePath)!);
            img.SavePng(_capturePath);
            GetTree().Quit(0);
        }
    }

    private void LoadWorkingDeck(int idx)
    {
        var decks = GameApp.Save.Decks;
        idx = Math.Clamp(idx, 0, decks.Count - 1);
        GameApp.EditingDeckIndex = idx;
        var src = decks[idx];
        _working = new DeckDefinition
        {
            Name = src.Name,
            HeroId = src.HeroId,
            CardIds = new List<string>(src.CardIds),
            ExtraCardIds = new List<string>(src.ExtraCardIds),
        };
    }

    private void ConfigureWorkbench()
    {
        _workbench.Configure(
            getDeckTabs: () =>
            {
                var decks = GameApp.Save.Decks;
                var list = new List<WorkbenchDeckTab>(decks.Count);
                for (int i = 0; i < decks.Count; i++)
                {
                    int idx = i;
                    bool active = idx == GameApp.EditingDeckIndex;
                    var shown = active ? _working : decks[idx];
                    bool valid = DeckCodec.ValidateDeck(GameApp.Db, shown).Count == 0;
                    list.Add(new WorkbenchDeckTab(
                        $"{shown.Name} ({shown.CardIds.Count}/{_rules.DeckSize})",
                        active,
                        valid,
                        () =>
                        {
                            if (idx == GameApp.EditingDeckIndex) return;
                            GameApp.Save.Decks[GameApp.EditingDeckIndex] = _working;
                            LoadWorkingDeck(idx);
                            _workbench.ShowToast($"已切换：{_working.Name}");
                            _workbench.RefreshAll();
                        }));
                }
                return list;
            },
            getHeroSwitcher: () =>
            {
                var hero = GameApp.Db.GetHero(_working.HeroId);
                return ($"★ 英雄：{hero.Name}（{hero.HeroPower.Name}） ▸", CycleHero);
            },
            getPoolEntries: () =>
            {
                return GameApp.Db.All
                    .Where(c => c.Collectible && c.Rarity != Rarity.Mythic)
                    .OrderBy(c => c.Cost)
                    .ThenBy(c => c.Id, StringComparer.Ordinal)
                    .Select(c => new WorkbenchPoolEntry(
                        c,
                        OwnedCount: null,
                        MaxAllowed: c.Rarity == Rarity.Legendary ? _rules.MaxCopiesLegendary : _rules.MaxCopiesPerCard))
                    .ToList();
            },
            getCurrentDeck: () =>
            {
                var errs = DeckCodec.ValidateDeck(GameApp.Db, _working);
                return (_working.CardIds, _rules.DeckSize, _working.ExtraCardIds, _rules.ExtraDeckSize, null, errs.Count == 0);
            },
            onTryAddCard: TryAddCard,
            onRemoveCard: RemoveOneCard,
            topRightActions: new[]
            {
                new WorkbenchActionBtn("✓ 保存出战", ToyBtnVariant.HazardLime, SaveAndExit),
                new WorkbenchActionBtn("← 返回", ToyBtnVariant.DarkSlate, () => GetTree().ChangeSceneToFile("res://scenes/Main.tscn")),
            },
            bottomDockActions: new[]
            {
                new WorkbenchActionBtn("复制码", ToyBtnVariant.CreamNeutral, ExportDeckCode),
                new WorkbenchActionBtn("导入码", ToyBtnVariant.CreamNeutral, ImportDeckCode),
                new WorkbenchActionBtn("重置预组", ToyBtnVariant.DarkSlate, ResetToStarter),
            });
    }

    private void TryAddCard(CardDef card)
    {
        bool extraOnly = card.IsFusion || card.IsLandmark;
        var target = extraOnly ? _working.ExtraCardIds : _working.CardIds;
        int capacity = extraOnly ? _rules.ExtraDeckSize : _rules.DeckSize;
        if (target.Count >= capacity)
        {
            _workbench.ShowToast(extraOnly ? "额外卡组已满" : "主卡组已满", isError: true);
            return;
        }
        int max = card.Rarity == Rarity.Legendary ? _rules.MaxCopiesLegendary : _rules.MaxCopiesPerCard;
        int cur = target.Count(id => GameApp.Db.Get(id).Name == card.Name);
        if (cur >= max)
        {
            _workbench.ShowToast($"「{card.Name}」已达携带上限 ({max} 张)", isError: true);
            return;
        }
        target.Add(card.Id);
        _workbench.SetExtraTab(extraOnly);
        SoundManager.Play(this, SfxId.CardSelect);
        _workbench.RefreshHeaderTabs();
        _workbench.RefreshDeckPanel();
        _workbench.RefreshPoolGrid();
    }

    private void RemoveOneCard(CardDef card)
    {
        var target = (card.IsFusion || card.IsLandmark) ? _working.ExtraCardIds : _working.CardIds;
        int idx = target.LastIndexOf(card.Id);
        if (idx >= 0) target.RemoveAt(idx);
        _workbench.RefreshHeaderTabs();
        _workbench.RefreshDeckPanel();
        _workbench.RefreshPoolGrid();
    }

    private void CycleHero()
    {
        var heroes = GameApp.Db.SelectableHeroes;
        if (heroes.Count == 0) return;
        int cur = 0;
        for (int i = 0; i < heroes.Count; i++)
            if (heroes[i].Id == _working.HeroId) cur = i;
        _working.HeroId = heroes[(cur + 1) % heroes.Count].Id;
        _workbench.RefreshHeaderTabs();
    }

    private void ExportDeckCode()
    {
        var errs = DeckCodec.ValidateDeck(GameApp.Db, _working);
        if (errs.Count > 0)
        {
            _workbench.ShowToast(errs[0], isError: true);
            return;
        }
        DisplayServer.ClipboardSet(DeckCodec.Encode(_working));
        _workbench.ShowToast("✓ 卡组码已复制到剪贴板！");
    }

    private void ImportDeckCode()
    {
        string clip = DisplayServer.ClipboardGet();
        if (!DeckCodec.TryDecode(GameApp.Db, clip, out var imported, out var err) || imported == null)
        {
            _workbench.ShowToast(err ?? "导入失败", isError: true);
            return;
        }
        _working = imported;
        _workbench.ShowToast($"✓ 已成功导入：{imported.Name}");
        _workbench.RefreshAll();
    }

    private void ResetToStarter()
    {
        var starters = GameApp.LoadStarterDecks();
        var matched = starters.FirstOrDefault(s => s.HeroId == _working.HeroId) ?? starters[0];
        _working = new DeckDefinition
        {
            Name = matched.Name,
            HeroId = matched.HeroId,
            CardIds = new List<string>(matched.CardIds),
            ExtraCardIds = new List<string>(matched.ExtraCardIds),
        };
        _workbench.ShowToast($"已载入预组：{_working.Name}");
        _workbench.RefreshAll();
    }

    private void SaveAndExit()
    {
        var errs = DeckCodec.ValidateDeck(GameApp.Db, _working);
        if (errs.Count > 0)
        {
            _workbench.ShowToast(errs[0], isError: true);
            return;
        }
        GameApp.Save.Decks[GameApp.EditingDeckIndex] = _working;
        GameApp.Save.SelectedDeckIndex = GameApp.EditingDeckIndex;
        GameApp.PersistSave();
        GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
    }
}
