using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using AnimeCardsGame.Net;
using AnimeCardsGame.Visuals;
using CardGame.Core.Data;
using CardGame.Core.Net;
using Godot;
using RandomNumberGenerator = System.Security.Cryptography.RandomNumberGenerator;

namespace AnimeCardsGame.App;

public sealed partial class LobbyScene : Control
{
    private const string BattleScenePath = "res://scenes/battle/Battle3D.tscn";
    private const string MainMenuScenePath = "res://scenes/Main.tscn";

    private OptionButton _decks = null!;
    private Label _myDeck = null!;
    private Label _otherDeck = null!;
    private Label _status = null!;
    private Label _roomAddress = null!;
    private Control _connectionForm = null!;
    private Control _roomPanel = null!;
    private LineEdit _address = null!;
    private LineEdit _port = null!;
    private Button _startButton = null!;
    private VBoxContainer _roomList = null!;
    private int _selectedDeck;
    private int _roomPort;
    private string _roomPeerAddress = "";
    private string? _pendingFailure;
    private bool _changingScene;

    private EnetLanConnection? _connection;
    private LockstepRoom? _room;
    private LanDiscovery? _discovery;
    private IReadOnlyList<LanRoom> _listedRooms = Array.Empty<LanRoom>();

    public override void _Ready()
    {
        _ = GameApp.ActiveDeck;
        _selectedDeck = GameApp.Save.SelectedDeckIndex;
        BuildUi();
        StartDiscovery();
        RefreshRoom();
        ShowStatus("选择卡组后，创建房间或加入同一局域网的房间。");
    }

    public override void _Process(double delta)
    {
        if (_changingScene) return;

        _discovery?.Poll();
        RefreshDiscoveredRooms();
        _connection?.Poll();
        if (_pendingFailure is { } reason && !_changingScene)
            ResetConnection(reason, error: true);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMGoBackRequest && IsNodeReady()) Back();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Escape })
        {
            Back();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _ExitTree()
    {
        ReleaseConnection();
        StopDiscovery();
    }

    private void BuildUi()
    {
        var background = new ColorRect { Color = StudioMaterials.StudioBackdrop, MouseFilter = MouseFilterEnum.Ignore };
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(background);

        var topBar = new ColorRect { Color = StudioMaterials.InkBlack, AnchorRight = 1, OffsetBottom = 14, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(topBar);
        var accent = new ColorRect { Color = StudioMaterials.PopYellow, AnchorRight = 1, OffsetTop = 14, OffsetBottom = 22, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(accent);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(1180, 0) };
        card.AddThemeStyleboxOverride("panel", MakePanel(Colors.White, StudioMaterials.InkBlack, 32));
        center.AddChild(card);

        var layout = Stack(14);
        card.AddChild(layout);
        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 18);
        layout.AddChild(header);
        var heading = CreateLabel("局域网对战  ·  1v1", 42, StudioMaterials.InkBlack);
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(heading);
        var back = MainMenu.MakePopActionBtn("返回", new Color("EFF4FC"), StudioMaterials.InkBlack, StudioMaterials.InkBlack, height: 46f, fontSize: 24);
        back.Pressed += Back;
        header.AddChild(back);

        var columns = new HBoxContainer();
        columns.AddThemeConstantOverride("separation", 16);
        layout.AddChild(columns);
        var players = AddColumn(columns, new Color("EFF4FC"), StudioMaterials.TeamACyan);
        players.AddChild(CreateLabel("出战卡组", 24, StudioMaterials.InkBlack));

        _decks = new OptionButton { CustomMinimumSize = new Vector2(0, 58), FitToLongestItem = false, ClipText = true };
        _decks.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _decks.AddThemeFontSizeOverride("font_size", 26);
        _decks.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        _decks.AddThemeColorOverride("font_hover_color", StudioMaterials.InkBlack);
        _decks.AddThemeColorOverride("font_pressed_color", StudioMaterials.InkBlack);
        _decks.AddThemeColorOverride("font_disabled_color", StudioMaterials.InkBlack);
        _decks.AddThemeStyleboxOverride("normal", MakePanel(Colors.White, StudioMaterials.InkBlack, 14));
        _decks.AddThemeStyleboxOverride("hover", MakePanel(new Color("E5F7FF"), StudioMaterials.TeamACyan, 14));
        _decks.AddThemeStyleboxOverride("pressed", MakePanel(new Color("E5F7FF"), StudioMaterials.TeamACyan, 14));
        _decks.AddThemeStyleboxOverride("disabled", MakePanel(new Color("E3EAF4"), StudioMaterials.InkBlack, 14));
        _decks.GetPopup().AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _decks.GetPopup().AddThemeFontSizeOverride("font_size", 24);
        foreach (var deck in GameApp.Save.Decks)
            _decks.AddItem(deck.Name);
        _decks.Select(_selectedDeck);
        _decks.ItemSelected += index => { _selectedDeck = (int)index; RefreshRoom(); };
        players.AddChild(_decks);

        _myDeck = CreateLabel("", 24, StudioMaterials.InkBlack);
        _myDeck.ClipText = true;
        players.AddChild(_myDeck);
        players.AddChild(new HSeparator());
        players.AddChild(CreateLabel("对手", 24, StudioMaterials.InkBlack));
        _otherDeck = CreateLabel("", 24, StudioMaterials.InkBlack);
        _otherDeck.ClipText = true;
        players.AddChild(_otherDeck);

        _startButton = MainMenu.MakePopActionBtn("开始对战", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack);
        _startButton.Pressed += StartBattle;
        players.AddChild(_startButton);

        var network = AddColumn(columns, new Color("F7F8FC"), StudioMaterials.InkBlack);
        _connectionForm = BuildConnectionForm(network);
        _roomPanel = BuildRoomPanel(network);

        _status = CreateLabel("", 24, StudioMaterials.InkBlack);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.CustomMinimumSize = new Vector2(0, 56);
        layout.AddChild(_status);
    }

    private Control BuildConnectionForm(VBoxContainer column)
    {
        var form = Stack(12);
        column.AddChild(form);
        var inputRow = new HBoxContainer();
        inputRow.AddThemeConstantOverride("separation", 12);
        form.AddChild(inputRow);

        var addressField = Stack(6);
        addressField.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        inputRow.AddChild(addressField);
        addressField.AddChild(CreateLabel("主机 IP 地址", 24, StudioMaterials.InkBlack));
        _address = CreateInput("例如 192.168.1.10", maxLength: 64);
        addressField.AddChild(_address);
        _address.TextSubmitted += _ => ConnectToAddress();

        var portField = Stack(6);
        portField.CustomMinimumSize = new Vector2(125, 0);
        inputRow.AddChild(portField);
        portField.AddChild(CreateLabel("端口", 24, StudioMaterials.InkBlack));
        _port = CreateInput("端口", maxLength: 5);
        _port.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number;
        _port.Text = EnetLanConnection.DefaultPort.ToString(CultureInfo.InvariantCulture);
        portField.AddChild(_port);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        form.AddChild(actions);
        var host = MainMenu.MakePopActionBtn("创建房间", StudioMaterials.PopYellow, StudioMaterials.InkBlack, StudioMaterials.InkBlack);
        host.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        host.Pressed += () => OpenConnection(asHost: true);
        actions.AddChild(host);
        var join = MainMenu.MakePopActionBtn("按 IP 加入", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan);
        join.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        join.Pressed += ConnectToAddress;
        actions.AddChild(join);

        form.AddChild(CreateLabel("附近的房间", 24, StudioMaterials.InkBlack));
        var rooms = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 142),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        form.AddChild(rooms);
        _roomList = Stack(8);
        _roomList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rooms.AddChild(_roomList);
        BuildRoomList();
        return form;
    }

    private Control BuildRoomPanel(VBoxContainer column)
    {
        var panel = Stack(14);
        column.AddChild(panel);
        panel.AddChild(CreateLabel("当前房间", 24, StudioMaterials.InkBlack));
        _roomAddress = CreateLabel("", 26, StudioMaterials.InkBlack);
        _roomAddress.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        panel.AddChild(_roomAddress);
        var leave = MainMenu.MakePopActionBtn("退出房间", StudioMaterials.InkBlack, Colors.White, StudioMaterials.TeamACyan);
        leave.Pressed += () => ResetConnection("已退出房间。", error: false);
        panel.AddChild(leave);
        return panel;
    }

    private void Back()
    {
        if (_changingScene) return;
        SoundManager.Play(this, SfxId.UiClick);
        _address.ReleaseFocus();
        _port.ReleaseFocus();
        GetTree().ChangeSceneToFile(MainMenuScenePath);
    }

    private void ConnectToAddress() => OpenConnection(asHost: false);

    private void OpenConnection(bool asHost)
    {
        if (_changingScene || _connection != null) return;

        var deck = GameApp.Save.Decks[_selectedDeck];
        var errors = DeckCodec.ValidateDeck(GameApp.Db, deck);
        if (errors.Count > 0)
        {
            ShowStatus(errors[0], error: true);
            return;
        }
        if (!int.TryParse(_port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
        {
            ShowStatus("请输入 1 到 65535 之间的端口。", error: true);
            return;
        }
        string address = _address.Text.Trim();
        if (!asHost && !IPAddress.TryParse(address, out _))
        {
            ShowStatus("请输入主机的 IP 地址。", error: true);
            return;
        }

        try
        {
            _connection = asHost ? EnetLanConnection.Host(port) : EnetLanConnection.Join(address, port);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            ShowStatus(e.Message, error: true);
            return;
        }

        SoundManager.Play(this, SfxId.UiClick);
        _address.ReleaseFocus();
        _port.ReleaseFocus();
        _roomPort = port;
        _roomPeerAddress = address;
        _connection.Connected += OnTransportConnected;
        _connection.Disconnected += OnTransportDisconnected;
        StartDiscovery();
        RefreshRoom();
        ShowStatus(asHost ? "房间已创建，等待对手加入。" : "正在连接主机…");
        if (_connection.IsConnected) OnTransportConnected();
    }

    private void OnTransportConnected()
    {
        if (_connection == null || _room != null) return;
        StopDiscovery();
        _room = new LockstepRoom(GameApp.Db, _connection, GameApp.Save.Decks[_selectedDeck]);
        _room.Changed += RefreshRoom;
        _room.Started += OnBattleStarted;
        _room.Failed += OnRoomFailed;
        ShowStatus("已连接，正在确认双方卡组…");
        _room.Connect();
    }

    private void OnTransportDisconnected(string reason)
    {
        if (_room == null) OnRoomFailed(reason);
    }

    private void OnRoomFailed(string reason) => _pendingFailure ??= reason;

    private void StartBattle()
    {
        if (_room is not { CanStart: true }) return;
        SoundManager.Play(this, SfxId.UiClick);
        ulong seed = BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(sizeof(ulong)));
        string? error = _room.Start(seed);
        RefreshRoom();
        if (error != null) ShowStatus(error, error: true);
    }

    private void OnBattleStarted(LockstepSession session)
    {
        if (_connection == null || _changingScene) return;

        var connection = _connection;
        UnsubscribeTransport(connection);
        _connection = null;
        ReleaseRoom();
        StopDiscovery();
        _changingScene = true;
        GameApp.PendingRogueBattle = null;
        GameApp.PendingOnlineBattle = new OnlineBattleConnection(session, connection);

        Callable.From(() =>
        {
            Error error = GetTree().ChangeSceneToFile(BattleScenePath);
            if (error == Error.Ok) return;

            GameApp.PendingOnlineBattle?.Dispose();
            GameApp.PendingOnlineBattle = null;
            _changingScene = false;
            ResetConnection("无法打开战斗场景。", error: true);
        }).CallDeferred();
    }

    private void ResetConnection(string reason, bool error)
    {
        ReleaseConnection();
        StartDiscovery();
        RefreshRoom();
        ShowStatus(reason, error);
    }

    private void ReleaseRoom()
    {
        if (_room is not { } room) return;
        _room = null;
        room.Changed -= RefreshRoom;
        room.Started -= OnBattleStarted;
        room.Failed -= OnRoomFailed;
        room.Dispose();
    }

    private void ReleaseConnection()
    {
        var connection = _connection;
        _connection = null;
        _pendingFailure = null;
        if (connection != null) UnsubscribeTransport(connection);
        bool roomOwnsConnection = _room != null;
        ReleaseRoom();
        if (!roomOwnsConnection) connection?.Dispose();
    }

    private void UnsubscribeTransport(EnetLanConnection connection)
    {
        connection.Connected -= OnTransportConnected;
        connection.Disconnected -= OnTransportDisconnected;
    }

    private void StartDiscovery()
    {
        StopDiscovery();
        try
        {
            if (_connection == null) _discovery = LanDiscovery.Listen();
            else if (_connection.IsHost && !_connection.IsConnected) _discovery = LanDiscovery.Advertise(_roomPort);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            GD.Print($"局域网发现未启用：{ex.Message}");
        }
        RefreshDiscoveredRooms();
    }

    private void StopDiscovery()
    {
        _discovery?.Dispose();
        _discovery = null;
    }

    private void RefreshDiscoveredRooms()
    {
        if (_connection != null) return;
        var rooms = _discovery?.Rooms ?? Array.Empty<LanRoom>();
        if (ReferenceEquals(rooms, _listedRooms)) return;
        _listedRooms = rooms;
        BuildRoomList();
    }

    private void BuildRoomList()
    {
        foreach (Node child in _roomList.GetChildren())
        {
            _roomList.RemoveChild(child);
            child.QueueFree();
        }
        if (_listedRooms.Count == 0)
        {
            _roomList.AddChild(CreateLabel("未发现房间，可按 IP 加入。", 24, new Color("485870")));
            return;
        }
        foreach (var room in _listedRooms)
        {
            var row = MainMenu.MakePopActionBtn($"{room.Address}  ·  {room.Port}", Colors.White, StudioMaterials.InkBlack, StudioMaterials.TeamACyan, height: 48);
            row.Pressed += () =>
            {
                _address.Text = room.Address;
                _port.Text = room.Port.ToString(CultureInfo.InvariantCulture);
                OpenConnection(asHost: false);
            };
            _roomList.AddChild(row);
        }
    }

    private void RefreshRoom()
    {
        if (_changingScene) return;
        bool connecting = _connection != null;
        bool ready = _room?.IsReady == true;
        bool starting = _room?.IsStarting == true;
        _decks.Disabled = connecting;
        _connectionForm.Visible = !connecting;
        _roomPanel.Visible = connecting;
        _startButton.Visible = _connection?.IsHost == true;
        _startButton.Disabled = _room?.CanStart != true;
        _myDeck.Text = FormatDeck(GameApp.Save.Decks[_selectedDeck]) + (ready ? "\n已就绪" : "");
        var remote = _room?.RemoteDeck;
        _otherDeck.Text = remote == null ? "等待对手" : FormatDeck(remote) + (ready ? "\n已就绪" : "\n正在确认…");

        if (_connection is { IsHost: true })
        {
            string[] localAddresses = IP.GetLocalAddresses()
                .Where(ip => IPAddress.TryParse(ip, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(parsed))
                .Take(3)
                .ToArray();
            string addressLine = localAddresses.Length == 0 ? "本机地址不可用" : string.Join("\n", localAddresses);
            _roomAddress.Text = $"本机 IP\n{addressLine}\n端口 {_roomPort}";
        }
        else if (connecting) _roomAddress.Text = $"主机 IP\n{_roomPeerAddress}\n端口 {_roomPort}";

        if (starting) ShowStatus("正在同步开局…");
        else if (ready) ShowStatus(_connection?.IsHost == true ? "双方已就绪，可以开始对战。" : "双方已就绪，等待房主开始。");
    }

    private static string FormatDeck(DeckDefinition deck) =>
        $"{GameApp.Db.GetHero(deck.HeroId).Name}  ·  主卡组 {deck.CardIds.Count}  ·  额外 {deck.ExtraCardIds.Count}";

    private void ShowStatus(string message, bool error = false)
    {
        _status.Text = message;
        _status.AddThemeColorOverride("font_color", error ? new Color("982447") : StudioMaterials.InkBlack);
    }

    private static VBoxContainer Stack(int gap)
    {
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", gap);
        return stack;
    }

    private static VBoxContainer AddColumn(HBoxContainer row, Color background, Color border)
    {
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(510, 450), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        panel.AddThemeStyleboxOverride("panel", MakePanel(background, border, 22));
        row.AddChild(panel);
        var stack = Stack(12);
        panel.AddChild(stack);
        return stack;
    }

    private static Label CreateLabel(string text, int fontSize, Color color)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private static LineEdit CreateInput(string placeholder, int maxLength)
    {
        var line = new LineEdit
        {
            PlaceholderText = placeholder,
            MaxLength = maxLength,
            CustomMinimumSize = new Vector2(0, 58),
            ClearButtonEnabled = true,
        };
        line.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        line.AddThemeFontSizeOverride("font_size", 25);
        line.AddThemeColorOverride("font_color", StudioMaterials.InkBlack);
        line.AddThemeColorOverride("font_placeholder_color", new Color("536176"));
        line.AddThemeColorOverride("caret_color", StudioMaterials.InkBlack);
        line.AddThemeStyleboxOverride("normal", MakePanel(Colors.White, StudioMaterials.InkBlack, 10));
        var focus = MakePanel(Colors.Transparent, StudioMaterials.TeamACyan, 10);
        line.AddThemeStyleboxOverride("focus", focus);
        return line;
    }

    private static StyleBoxFlat MakePanel(Color background, Color border, int padding) => new()
    {
        BgColor = background,
        BorderColor = border,
        BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
        CornerRadiusTopLeft = 16, CornerRadiusTopRight = 16, CornerRadiusBottomLeft = 16, CornerRadiusBottomRight = 16,
        ContentMarginLeft = padding, ContentMarginRight = padding,
        ContentMarginTop = padding, ContentMarginBottom = padding,
    };
}
