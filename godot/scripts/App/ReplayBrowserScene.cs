using System;
using System.IO;
using System.Linq;
using AnimeCardsGame.Visuals;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AnimeCardsGame.App;

public partial class ReplayBrowserScene : Control
{
    private VBoxContainer _recordings = null!;
    private Label _empty = null!;
    private Label _status = null!;
    private FileDialog _openDialog = null!;
    private FileDialog _exportDialog = null!;
    private string? _exportSource;

    public override void _Ready()
    {
        BuildUi();
        _openDialog = CreateFileDialog(FileDialog.FileModeEnum.OpenFile, "打开录像");
        _openDialog.FileSelected += OpenReplay;
        _exportDialog = CreateFileDialog(FileDialog.FileModeEnum.SaveFile, "导出录像");
        _exportDialog.FileSelected += ExportReplay;
        _exportDialog.Canceled += () => _exportSource = null;
        ShowSavedReplays();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest && IsNodeReady()) Back();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            GetViewport().SetInputAsHandled();
            Back();
        }
    }

    private void BuildUi()
    {
        AddChild(ToyUiKit.CreateScreenChassis());

        var topStripe = new ToyUiKit.HazardStripeBar(null, height: 14f);
        topStripe.AnchorRight = 1f;
        topStripe.OffsetBottom = 14f;
        AddChild(topStripe);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var (outer, body) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCoral, "对局录像磁带库", innerPadX: 22, innerPadY: 18);
        outer.CustomMinimumSize = new Vector2(1100f, 650f);
        center.AddChild(outer);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        body.AddChild(header);

        var heading = ToyUiKit.MakeTitleLabel("🎬 本地对局回放录像", 30, Colors.White);
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(heading);

        var open = ToyUiKit.MakeKeycapButton("📂 打开外部录像", ToyBtnVariant.PopYellow, height: 46f, fontSize: 19);
        open.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _status.Text = "";
            _openDialog.PopupFileDialog();
        };
        header.AddChild(open);

        var back = ToyUiKit.MakeKeycapButton("← 返回主菜单", ToyBtnVariant.DarkSlate, height: 46f, fontSize: 19);
        back.Pressed += Back;
        header.AddChild(back);

        var (stagePanel, stageBody) = ToyUiKit.CreateCreamStagePanel(null, padX: 18, padY: 14, showHalftone: true);
        stagePanel.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(stagePanel);

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        stageBody.AddChild(scroll);

        _recordings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _recordings.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(_recordings);

        _empty = ToyUiKit.MakeTitleLabel("暂无已保存的对局录像", 22, ToyUiKit.TextMutedOnCream, HorizontalAlignment.Center);
        _empty.SizeFlagsVertical = SizeFlags.ExpandFill;
        stageBody.AddChild(_empty);

        _status = ToyUiKit.MakeBodyLabel("", 18, ToyUiKit.PopYellow);
        _status.CustomMinimumSize = new Vector2(0, 28);
        body.AddChild(_status);
    }

    private void ShowSavedReplays()
    {
        using var directory = DirAccess.Open(ReplayStorage.DirectoryPath);
        if (directory == null)
        {
            _empty.Visible = true;
            return;
        }

        var replays = directory.GetFiles()
            .Where(fileName => fileName.EndsWith(ReplayStorage.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(fileName => (FileName: fileName, Path: $"{ReplayStorage.DirectoryPath}/{fileName}"))
            .OrderByDescending(file => FileAccess.GetModifiedTime(file.Path))
            .ThenByDescending(file => file.FileName, StringComparer.Ordinal);

        foreach (var replay in replays)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("1C2334"), ToyUiKit.ComicInk, radius: 12, padX: 14, padY: 8, borderW: 3));
            _recordings.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            card.AddChild(row);

            var nameLbl = ToyUiKit.MakeTitleLabel($"📼  {Path.GetFileNameWithoutExtension(replay.FileName)}", 19, Colors.White);
            nameLbl.ClipText = true;
            nameLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            nameLbl.TooltipText = replay.FileName;
            row.AddChild(nameLbl);

            var play = ToyUiKit.MakeKeycapButton("▶ 播放回放", ToyBtnVariant.HazardLime, height: 42f, fontSize: 18);
            play.Pressed += () => OpenReplay(replay.Path);
            row.AddChild(play);

            var export = ToyUiKit.MakeKeycapButton("导出文件", ToyBtnVariant.ElectricCyan, height: 42f, fontSize: 18);
            export.Pressed += () =>
            {
                SoundManager.Play(this, SfxId.UiClick);
                _status.Text = "";
                _exportSource = replay.Path;
                _exportDialog.CurrentFile = replay.FileName;
                _exportDialog.PopupFileDialog();
            };
            row.AddChild(export);
        }
        _empty.Visible = _recordings.GetChildCount() == 0;
    }

    private FileDialog CreateFileDialog(FileDialog.FileModeEnum mode, string title)
    {
        var dialog = new FileDialog
        {
            Access = FileDialog.AccessEnum.Filesystem,
            UseNativeDialog = true,
            FileMode = mode,
            ModeOverridesTitle = false,
            DeletingEnabled = false,
            Title = title,
        };
        string mime = mode == FileDialog.FileModeEnum.OpenFile ? "*/*" : "application/octet-stream";
        dialog.AddFilter($"*{ReplayStorage.Extension}", "对局录像", mime);
        AddChild(dialog);
        return dialog;
    }

    private void OpenReplay(string path)
    {
        try
        {
            GameApp.PendingReplay = ReplayStorage.Load(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ShowStatus(error.Message, error: true);
            return;
        }

        SoundManager.Play(this, SfxId.UiClick);
        if (GetTree().ChangeSceneToFile("res://scenes/battle/Battle3D.tscn") == Error.Ok) return;
        GameApp.PendingReplay = null;
        ShowStatus("无法进入回放场景。", error: true);
    }

    private void ExportReplay(string destination)
    {
        if (_exportSource is not { } source) return;
        _exportSource = null;

        var comparison = OS.HasFeature("windows") ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(ProjectSettings.GlobalizePath(source).Replace('\\', '/'), destination.Replace('\\', '/'), comparison))
        {
            ShowStatus("录像已在该位置。");
            return;
        }

        using var input = FileAccess.Open(source, FileAccess.ModeFlags.Read);
        if (input == null)
        {
            ShowStatus("无法读取原录像。", error: true);
            return;
        }
        using var output = FileAccess.Open(destination, FileAccess.ModeFlags.Write);
        if (output == null)
        {
            ShowStatus("无法写入所选位置。", error: true);
            return;
        }
        long remaining = (long)input.GetLength();
        while (remaining > 0)
        {
            long count = Math.Min(remaining, 128 * 1024);
            byte[] bytes = input.GetBuffer(count);
            if (bytes.Length != count || !output.StoreBuffer(bytes))
            {
                ShowStatus("录像导出失败。", error: true);
                return;
            }
            remaining -= count;
        }
        output.Flush();
        bool failed = output.GetError() != Error.Ok;
        ShowStatus(failed ? "录像导出失败。" : "✓ 录像已成功导出。", failed);
    }

    private void ShowStatus(string message, bool error = false)
    {
        _status.AddThemeColorOverride("font_color", error ? new Color("FF8FA3") : ToyUiKit.HazardLime);
        _status.Text = message;
    }

    private void Back()
    {
        SoundManager.Play(this, SfxId.UiClick);
        GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
    }
}
