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
        var background = new ColorRect { Color = StudioMaterials.StudioBackdrop, MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);
        AddChild(new ColorRect { Color = StudioMaterials.InkBlack, AnchorRight = 1f, OffsetBottom = 14f, MouseFilter = MouseFilterEnum.Ignore });
        AddChild(new ColorRect { Color = StudioMaterials.PopYellow, AnchorRight = 1f, OffsetTop = 14f, OffsetBottom = 22f, MouseFilter = MouseFilterEnum.Ignore });

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(1080, 640) };
        panel.AddThemeStyleboxOverride("panel", PanelStyle(Colors.White, 26f));
        center.AddChild(panel);

        var layout = new VBoxContainer();
        layout.AddThemeConstantOverride("separation", 16);
        panel.AddChild(layout);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 12);
        layout.AddChild(header);
        var heading = MakeLabel("回放录像", 42);
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(heading);
        var open = MainMenu.MakePopActionBtn("打开文件", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f);
        open.Pressed += () =>
        {
            SoundManager.Play(this, SfxId.UiClick);
            _status.Text = "";
            _openDialog.PopupFileDialog();
        };
        header.AddChild(open);
        var back = MainMenu.MakePopActionBtn("返回", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 48f);
        back.Pressed += Back;
        header.AddChild(back);

        var body = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        body.AddThemeStyleboxOverride("panel", PanelStyle(new Color("F3F6FC"), 14f));
        layout.AddChild(body);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        _recordings = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _recordings.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_recordings);
        _empty = MakeLabel("暂无保存的录像", 27);
        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        body.AddChild(_empty);

        _status = MakeLabel("", 24);
        _status.CustomMinimumSize = new Vector2(0, 36);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        layout.AddChild(_status);
    }

    private void ShowSavedReplays()
    {
        using var directory = DirAccess.Open(ReplayStorage.DirectoryPath);
        if (directory == null) return;

        var replays = directory.GetFiles()
            .Where(fileName => fileName.EndsWith(ReplayStorage.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(fileName => (FileName: fileName, Path: $"{ReplayStorage.DirectoryPath}/{fileName}"))
            .OrderByDescending(file => FileAccess.GetModifiedTime(file.Path))
            .ThenByDescending(file => file.FileName, StringComparer.Ordinal);
        foreach (var replay in replays)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 10);
            _recordings.AddChild(row);
            var play = MainMenu.MakePopActionBtn(Path.GetFileNameWithoutExtension(replay.FileName),
                Colors.White, StudioMaterials.InkBlack, StudioMaterials.TeamACyan, height: 58f);
            play.Alignment = HorizontalAlignment.Left;
            play.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            play.TooltipText = replay.FileName;
            play.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            play.Pressed += () => OpenReplay(replay.Path);
            row.AddChild(play);

            var export = MainMenu.MakePopActionBtn("导出", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 58f);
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
        // Android SAF providers may assign several MIME types to the same custom extension.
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
        ShowStatus(failed ? "录像导出失败。" : "录像已导出。", failed);
    }

    private void ShowStatus(string message, bool error = false)
    {
        _status.AddThemeColorOverride("font_color", error ? new Color("982447") : StudioMaterials.InkBlack);
        _status.Text = message;
    }

    private void Back()
    {
        SoundManager.Play(this, SfxId.UiClick);
        GetTree().ChangeSceneToFile("res://scenes/Main.tscn");
    }

    private static Label MakeLabel(string text, int fontSize)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        return label;
    }

    private static StyleBoxFlat PanelStyle(Color color, float padding) => new()
    {
        BgColor = color, BorderColor = StudioMaterials.InkBlack,
        BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
        CornerRadiusTopLeft = 18, CornerRadiusTopRight = 18, CornerRadiusBottomLeft = 18, CornerRadiusBottomRight = 18,
        ContentMarginLeft = padding, ContentMarginRight = padding, ContentMarginTop = padding, ContentMarginBottom = padding,
    };
}
