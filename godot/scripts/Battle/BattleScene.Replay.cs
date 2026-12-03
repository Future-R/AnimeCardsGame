using System;
using System.IO;
using System.Text.Json;
using AnimeCardsGame.App;
using AnimeCardsGame.Visuals;
using CardGame.Core.Commands;
using CardGame.Core.Data;
using CardGame.Core.Model;
using CardGame.Core.Replay;
using CardGame.Core.Rogue;
using Godot;

namespace AnimeCardsGame.Battle;

public partial class BattleScene
{
    private const string ReplayBrowserPath = "res://scenes/ReplayBrowser.tscn";
    private const float ReplayStepSeconds = 0.8f;
    private ReplayRecorder? _replayRecorder;
    private ReplayPlaybackSession? _replay;
    private Button _saveReplayButton = null!;
    private Label _saveReplayStatus = null!;
    private Label _replayStatus = null!;
    private HSlider _replayTimeline = null!;
    private Button _replayPlayButton = null!;
    private Button _replayPrevious = null!;
    private Button _replayNext = null!;
    private bool _replayPlaying;
    private float _replayStepTimer;

    private void BeginReplayRecording()
    {
        _replayRecorder?.Dispose();
        _replayRecorder = new ReplayRecorder(_session, _isRogueBattle ? GameApp.RogueCatalog : null);
        _saveReplayButton.Disabled = false;
        _saveReplayButton.Text = "保存录像";
        _saveReplayStatus.Visible = false;
    }

    private void BuildReplaySaveAction(VBoxContainer panel)
    {
        _saveReplayButton = MainMenu.MakePopActionBtn("保存录像", new Color("EFF4FC"),
            StudioMaterials.InkBlack, StudioMaterials.TeamACyan, height: 54f, fontSize: 24);
        _saveReplayButton.Pressed += SaveBattleReplay;
        panel.AddChild(_saveReplayButton);
        _saveReplayStatus = new Label
        {
            Visible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _saveReplayStatus.AddThemeFontSizeOverride("font_size", 20);
        panel.AddChild(_saveReplayStatus);
    }

    private async void SaveBattleReplay()
    {
        if (_replayRecorder == null || _session.State.Phase != GamePhase.GameOver || _saveReplayButton.Disabled)
            return;
        _saveReplayButton.Disabled = _gameOverPrimaryBtn.Disabled = _gameOverHomeBtn.Disabled = true;
        _saveReplayButton.Text = "正在保存…";
        _saveReplayStatus.Visible = false;
        try
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (!IsInsideTree()) return;

            var replay = _replayRecorder.Build();
            int processed = 0;
            foreach (string path in replay.GetArtworkPaths())
            {
                CaptureReplayArtwork(replay, path, path);
                if (++processed % 4 == 0)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (!IsInsideTree()) return;
                }
            }
            foreach (var hero in replay.Heroes)
                if (string.IsNullOrEmpty(hero.Art) || !replay.Artwork.ContainsKey(hero.Art))
                    CaptureReplayArtwork(replay, GetHeroFallbackArt(hero.Id), ReplayDocument.HeroFallbackArtworkPath(hero.Id));

            ReplayStorage.Save(replay);
            _saveReplayButton.Text = "录像已保存";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            if (!IsInsideTree()) return;
            GD.PushWarning($"保存录像失败（{ex.Message}）");
            _saveReplayButton.Text = "保存录像";
            _saveReplayButton.Disabled = false;
            _saveReplayStatus.Text = "无法保存录像";
            _saveReplayStatus.Visible = true;
        }
        finally
        {
            if (IsInsideTree()) _gameOverPrimaryBtn.Disabled = _gameOverHomeBtn.Disabled = false;
        }
    }

    private static void CaptureReplayArtwork(ReplayDocument replay, string source, string key)
    {
        if (string.IsNullOrWhiteSpace(source) || replay.Artwork.ContainsKey(key)) return;
        if (ReplayArtwork.Capture(source) is { } bytes) replay.Artwork.Add(key, bytes);
    }

    private RelicDef? FindBattleRelic(string relicId) => _replay == null
        ? GameApp.RogueCatalog.TryGetRelic(relicId)
        : Array.Find(_replay.Document.Relics, relic => relic.Id == relicId);

    private void BuildReplayControls(CanvasLayer hud, float safeX)
    {
        var panel = new PanelContainer
        {
            AnchorRight = 1f,
            OffsetLeft = safeX + 24f, OffsetRight = -safeX - 24f,
            OffsetTop = 66f, OffsetBottom = 142f,
        };
        panel.AddThemeStyleboxOverride("panel", MakePopBox(StudioMaterials.InkBlack, StudioMaterials.TeamACyan, pad: 10));
        hud.AddChild(panel);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        panel.AddChild(row);

        _replayPlayButton = MainMenu.MakePopActionBtn("播放", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 22);
        _replayPlayButton.CustomMinimumSize = new Vector2(104f, _replayPlayButton.CustomMinimumSize.Y);
        _replayPlayButton.Disabled = _replay!.Document.Frames.Length < 2;
        _replayPlayButton.Pressed += () =>
        {
            if (_replayPlaying)
            {
                SetReplayPlaying(false);
                return;
            }
            if (_replay!.FrameIndex == _replay.Document.Frames.Length - 1) SeekReplay(0);
            SetReplayPlaying(true);
        };
        row.AddChild(_replayPlayButton);

        _replayPrevious = AddControl("上一步", () => StepReplay(-1));
        _replayNext = AddControl("下一步", () => StepReplay(1));

        _replayTimeline = new HSlider
        {
            MinValue = 0,
            MaxValue = _replay!.Document.Frames.Length - 1,
            Step = 1,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(220f, 34f),
        };
        _replayTimeline.ValueChanged += value =>
        {
            SetReplayPlaying(false);
            SeekReplay((int)value);
        };
        row.AddChild(_replayTimeline);

        _replayStatus = new Label { CustomMinimumSize = new Vector2(480f, 0f), ClipText = true };
        _replayStatus.AddThemeColorOverride("font_color", Colors.White);
        _replayStatus.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _replayStatus.AddThemeFontSizeOverride("font_size", 22);
        row.AddChild(_replayStatus);
        AddControl("返回", LeaveReplay);
        RefreshReplayControls();

        Button AddControl(string text, Action onPressed)
        {
            var button = MainMenu.MakePopActionBtn(text, new Color("EFF4FC"), StudioMaterials.InkBlack,
                StudioMaterials.InkBlack, height: 46f, fontSize: 22);
            button.Pressed += onPressed;
            row.AddChild(button);
            return button;
        }
    }

    private void SetReplayPlaying(bool playing)
    {
        _replayPlaying = playing;
        _replayStepTimer = ReplayStepSeconds;
        _replayPlayButton.Text = playing ? "暂停" : "播放";
    }

    private void StepReplay(int direction)
    {
        SetReplayPlaying(false);
        var replay = _replay!;
        SeekReplay(Math.Clamp(replay.FrameIndex + direction, 0, replay.Document.Frames.Length - 1));
    }

    private void SeekReplay(int index)
    {
        var replay = _replay!;
        if (replay.FrameIndex == index) return;
        if (_inspectOverlay.IsOpen) _inspectOverlay.HideOverlay();
        _graveyardOverlay.Visible = false;
        _hoveredRelicId = _pinnedRelicId = null;
        ResetPointerGesture();
        replay.Seek(index);
        RebuildAllVisuals();
        RefreshReplayControls();
    }

    private void UpdateReplay(float dt)
    {
        if (_replayPlaying && !_inspectOverlay.IsOpen && !_graveyardOverlay.Visible)
        {
            _replayStepTimer -= dt;
            if (_replayStepTimer <= 0)
            {
                int next = _replay!.FrameIndex + 1;
                SeekReplay(next);
                _replayStepTimer = ReplayStepSeconds;
                if (next == _replay.Document.Frames.Length - 1) SetReplayPlaying(false);
            }
        }
        UpdateHoverTooltip();
    }

    private void RefreshReplayControls()
    {
        var replay = _replay!;
        int index = replay.FrameIndex;
        var frame = replay.Document.Frames[index];
        _replayTimeline.SetValueNoSignal(index);
        _replayPrevious.Disabled = index == 0;
        _replayNext.Disabled = index == replay.Document.Frames.Length - 1;
        var state = replay.State;
        string status = state.Phase switch
        {
            GamePhase.GameOver => state.WinningTeam == LocalTeam ? "胜利"
                : state.WinningTeam == state.Players[OpponentSeat].Team ? "落败" : "平局",
            GamePhase.Mulligan when state.PendingChoice != null => "开局选择",
            GamePhase.Mulligan => "起手换牌",
            _ => $"第 {state.TurnNumber} 回合 · {(state.CurrentTeam == LocalTeam ? "我方" : "对手")}",
        };
        string action = frame.Command switch
        {
            MulliganCmd => "换牌",
            PlayCardCmd => "出牌",
            AttackCmd => "攻击",
            ChooseCmd => "确认选择",
            FusionSummonCmd => "融合召唤",
            EndTurnCmd => "结束回合",
            HeroPowerCmd => "英雄技能",
            AttachSupportCmd => "协同",
            DetachSupportCmd => "取消协同",
            TradeCmd => "重铸",
            ConcedeCmd => "投降",
            _ => "",
        };
        string actor = frame.Command?.Seat == LocalSeat ? "我方" : "对手";
        _replayStatus.Text = $"录像  {index + 1}/{replay.Document.Frames.Length}  ·  {status}"
            + (string.IsNullOrEmpty(action) ? "" : $"  ·  {actor}{action}");
    }

    private void LeaveReplay() => GetTree().ChangeSceneToFile(ReplayBrowserPath);
}
