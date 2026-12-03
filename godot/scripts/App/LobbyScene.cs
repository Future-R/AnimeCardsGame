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
        ShowStatus("选择出战卡组后，创建房间或加入同一局域网的房间。");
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
        AddChild(ToyUiKit.CreateScreenChassis());

        var topStripe = new ToyUiKit.HazardStripeBar(null, height: 14f);
        topStripe.AnchorRight = 1f;
        topStripe.OffsetBottom = 14f;
        AddChild(topStripe);

        var center = new CenterContainer();
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(center);

        var outerBox = new VBoxContainer { CustomMinimumSize = new Vector2(1180f, 640f) };
        outerBox.AddThemeConstantOverride("separation", 14);
        center.AddChild(outerBox);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 16);
        outerBox.AddChild(header);

        var heading = ToyUiKit.MakeTitleLabel("🌐 局域网对战大厅 · 1v1", 36, Colors.White, outline: true);
        heading.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(heading);

        var back = ToyUiKit.MakeKeycapButton("← 返回主菜单", ToyBtnVariant.DarkSlate, height: 46f, fontSize: 20);
        back.Pressed += Back;
        header.AddChild(back);

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 18);
        outerBox.AddChild(columns);

        // 左栏：出战对决席（潮玩斜纹青色机能侧舱）
        var (leftOuter, players) = ToyUiKit.CreateHazardDockPanel(ToyUiKit.DockCyan, "出战对决席", innerPadX: 18, innerPadY: 16);
        leftOuter.CustomMinimumSize = new Vector2(490f, 480f);
        leftOuter.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        columns.AddChild(leftOuter);

        players.AddChild(ToyUiKit.MakeTitleLabel("我方出战卡组", 20, ToyUiKit.PopYellow));

        _decks = new OptionButton { CustomMinimumSize = new Vector2(0, 52), FitToLongestItem = false, ClipText = true };
        _decks.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _decks.AddThemeFontSizeOverride("font_size", 21);
        _decks.AddThemeColorOverride("font_color", Colors.White);
        _decks.AddThemeColorOverride("font_hover_color", ToyUiKit.PopYellow);
        _decks.AddThemeColorOverride("font_pressed_color", ToyUiKit.PopYellow);
        _decks.AddThemeColorOverride("font_disabled_color", new Color("94A3B8"));
        var optNormal = ToyUiKit.MakeDarkBayStyle(new Color("242C40"), ToyUiKit.ElectricCyan, radius: 12, padX: 14, padY: 10, borderW: 2);
        _decks.AddThemeStyleboxOverride("normal", optNormal);
        _decks.AddThemeStyleboxOverride("hover", optNormal);
        _decks.AddThemeStyleboxOverride("pressed", optNormal);
        _decks.AddThemeStyleboxOverride("disabled", ToyUiKit.MakeDarkBayStyle(new Color("1B2130"), new Color("475569"), radius: 12, padX: 14, padY: 10, borderW: 2));
        _decks.GetPopup().AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        _decks.GetPopup().AddThemeFontSizeOverride("font_size", 20);
        foreach (var deck in GameApp.Save.Decks)
            _decks.AddItem(deck.Name);
        _decks.Select(_selectedDeck);
        _decks.ItemSelected += index => { _selectedDeck = (int)index; RefreshRoom(); };
        players.AddChild(_decks);

        var myPlaque = new PanelContainer();
        myPlaque.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("141926"), new Color("334155"), radius: 12, padX: 14, padY: 10, borderW: 2));
        _myDeck = ToyUiKit.MakeBodyLabel("", 18, new Color("E2E8F0"), wrap: true);
        myPlaque.AddChild(_myDeck);
        players.AddChild(myPlaque);

        players.AddChild(ToyUiKit.MakeTitleLabel("VS  对手席位", 20, ToyUiKit.DockCoral));

        var oppPlaque = new PanelContainer();
        oppPlaque.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("141926"), new Color("334155"), radius: 12, padX: 14, padY: 10, borderW: 2));
        _otherDeck = ToyUiKit.MakeBodyLabel("", 18, new Color("CBD5E1"), wrap: true);
        oppPlaque.AddChild(_otherDeck);
        players.AddChild(oppPlaque);

        players.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        _startButton = ToyUiKit.MakeKeycapButton("⚡ 开始对战", ToyBtnVariant.HazardLime, height: 56f, fontSize: 23);
        _startButton.Pressed += StartBattle;
        players.AddChild(_startButton);

        // 右栏：房间连接与局域网雷达（暖米白盲盒主展台）
        var (rightPanel, network) = ToyUiKit.CreateCreamStagePanel("房间连接与局域网雷达", padX: 22, padY: 16, showHalftone: true);
        rightPanel.CustomMinimumSize = new Vector2(620f, 480f);
        rightPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        columns.AddChild(rightPanel);

        _connectionForm = BuildConnectionForm(network);
        _roomPanel = BuildRoomPanel(network);

        var statusPanel = new PanelContainer();
        statusPanel.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(ToyUiKit.HeaderInk, ToyUiKit.ComicInk, radius: 12, padX: 16, padY: 10, borderW: 3));
        _status = ToyUiKit.MakeBodyLabel("", 18, ToyUiKit.PopYellow, wrap: true);
        statusPanel.AddChild(_status);
        outerBox.AddChild(statusPanel);
    }

    private Control BuildConnectionForm(VBoxContainer column)
    {
        var form = Stack(12);
        form.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(form);

        var inputRow = new HBoxContainer();
        inputRow.AddThemeConstantOverride("separation", 12);
        form.AddChild(inputRow);

        var addressField = Stack(4);
        addressField.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        inputRow.AddChild(addressField);
        addressField.AddChild(ToyUiKit.MakeTitleLabel("主机 IP 地址", 18, ToyUiKit.ComicInk));
        _address = CreateInput("例如 192.168.1.10", maxLength: 64);
        addressField.AddChild(_address);
        _address.TextSubmitted += _ => ConnectToAddress();

        var portField = Stack(4);
        portField.CustomMinimumSize = new Vector2(132, 0);
        inputRow.AddChild(portField);
        portField.AddChild(ToyUiKit.MakeTitleLabel("端口", 18, ToyUiKit.ComicInk));
        _port = CreateInput("端口", maxLength: 5);
        _port.VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number;
        _port.Text = EnetLanConnection.DefaultPort.ToString(CultureInfo.InvariantCulture);
        portField.AddChild(_port);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        form.AddChild(actions);

        var host = ToyUiKit.MakeKeycapButton("🏠 创建房间", ToyBtnVariant.PopYellow, height: 52f, fontSize: 21);
        host.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        host.Pressed += () => OpenConnection(asHost: true);
        actions.AddChild(host);

        var join = ToyUiKit.MakeKeycapButton("🔗 按 IP 加入", ToyBtnVariant.ElectricCyan, height: 52f, fontSize: 21);
        join.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        join.Pressed += ConnectToAddress;
        actions.AddChild(join);

        form.AddChild(ToyUiKit.MakeTitleLabel("📡 附近的局域网房间", 19, ToyUiKit.ComicInk));
        var roomsBox = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        roomsBox.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("192030"), ToyUiKit.ComicInk, radius: 12, padX: 12, padY: 10, borderW: 2));
        form.AddChild(roomsBox);

        var rooms = new ScrollContainer
        {
            CustomMinimumSize = new Vector2(0, 148),
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        };
        roomsBox.AddChild(rooms);
        _roomList = Stack(8);
        _roomList.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        rooms.AddChild(_roomList);
        BuildRoomList();
        return form;
    }

    private Control BuildRoomPanel(VBoxContainer column)
    {
        var panel = Stack(14);
        panel.SizeFlagsVertical = SizeFlags.ExpandFill;
        column.AddChild(panel);

        panel.AddChild(ToyUiKit.MakeTitleLabel("当前已连接房间", 22, ToyUiKit.ComicInk));

        var addrCard = new PanelContainer();
        addrCard.AddThemeStyleboxOverride("panel", ToyUiKit.MakeDarkBayStyle(new Color("192030"), ToyUiKit.ComicInk, radius: 12, padX: 16, padY: 14, borderW: 2));
        _roomAddress = ToyUiKit.MakeTitleLabel("", 22, ToyUiKit.ElectricCyan);
        _roomAddress.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        addrCard.AddChild(_roomAddress);
        panel.AddChild(addrCard);

        panel.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        var leave = ToyUiKit.MakeKeycapButton("退出房间", ToyBtnVariant.CoralDanger, height: 50f, fontSize: 20);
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
            _roomList.AddChild(ToyUiKit.MakeBodyLabel("暂未发现附近房间，可直接输入主机 IP 加入。", 16, ToyUiKit.TextMutedOnDark));
            return;
        }
        foreach (var room in _listedRooms)
        {
            var row = ToyUiKit.MakeKeycapButton($"▶ 加入房间  {room.Address} : {room.Port}", ToyBtnVariant.PopYellow, height: 44f, fontSize: 18);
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
        _myDeck.Text = FormatDeck(GameApp.Save.Decks[_selectedDeck]) + (ready ? "\n✓ 已就绪" : "");
        var remote = _room?.RemoteDeck;
        _otherDeck.Text = remote == null ? "等待对手加入…" : FormatDeck(remote) + (ready ? "\n✓ 已就绪" : "\n正在同步卡组…");

        if (_connection is { IsHost: true })
        {
            string[] localAddresses = IP.GetLocalAddresses()
                .Where(ip => IPAddress.TryParse(ip, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(parsed))
                .Take(3)
                .ToArray();
            string addressLine = localAddresses.Length == 0 ? "本机地址不可用" : string.Join(" / ", localAddresses);
            _roomAddress.Text = $"本机 IP：{addressLine}\n监听端口：{_roomPort}";
        }
        else if (connecting)
        {
            _roomAddress.Text = $"连接主机：{_roomPeerAddress}\n端口：{_roomPort}";
        }

        if (starting) ShowStatus("正在同步开局…");
        else if (ready) ShowStatus(_connection?.IsHost == true ? "✓ 双方已就绪，点击「开始对战」即可开局！" : "✓ 双方已就绪，等待房主开始对战。");
    }

    private static string FormatDeck(DeckDefinition deck) =>
        $"{GameApp.Db.GetHero(deck.HeroId).Name}  ·  主卡组 {deck.CardIds.Count}  ·  额外 {deck.ExtraCardIds.Count}";

    private void ShowStatus(string message, bool error = false)
    {
        _status.Text = message;
        _status.AddThemeColorOverride("font_color", error ? new Color("FF8FA3") : ToyUiKit.PopYellow);
    }

    private static VBoxContainer Stack(int gap)
    {
        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", gap);
        return stack;
    }

    private static LineEdit CreateInput(string placeholder, int maxLength)
    {
        var line = new LineEdit
        {
            PlaceholderText = placeholder,
            MaxLength = maxLength,
            CustomMinimumSize = new Vector2(0, 48),
            ClearButtonEnabled = true,
        };
        line.AddThemeFontOverride("font", AcrylicActors.HeavyFont);
        line.AddThemeFontSizeOverride("font_size", 20);
        line.AddThemeColorOverride("font_color", ToyUiKit.ComicInk);
        line.AddThemeColorOverride("font_placeholder_color", new Color("64748B"));
        line.AddThemeColorOverride("caret_color", ToyUiKit.ComicInk);
        var normal = new StyleBoxFlat
        {
            BgColor = Colors.White,
            BorderColor = ToyUiKit.ComicInk,
            BorderWidthLeft = 3, BorderWidthRight = 3, BorderWidthTop = 3, BorderWidthBottom = 4,
            CornerRadiusTopLeft = 12, CornerRadiusTopRight = 12, CornerRadiusBottomLeft = 12, CornerRadiusBottomRight = 12,
            ContentMarginLeft = 14, ContentMarginRight = 12, ContentMarginTop = 6, ContentMarginBottom = 6,
        };
        var focus = (StyleBoxFlat)normal.Duplicate();
        focus.BorderColor = ToyUiKit.DockCyan;
        line.AddThemeStyleboxOverride("normal", normal);
        line.AddThemeStyleboxOverride("focus", focus);
        return line;
    }
}
