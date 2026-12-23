using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Broadcast.Core;
using System.IO.Pipes;

namespace Broadcast.Classroom;

public sealed class App : Application
{
    private IClassicDesktopStyleApplicationLifetime _desktop = null!;
    private ServiceConfig _config = new();
    private BackendClient? _backend;
    private TencentSpeechSynthesizer? _speech;
    private ScheduleHost? _schedule;
    private SetupWindow? _settings;
    private StatusWindow? _statusWindow;
    private SendWindow? _sendWindow;
    private DateTimeOffset? _lastConnection;
    private ReceiptOutbox? _outbox;
    private StateDisplay? _screen;
    private DesktopItemsWindow? _items;
    private string _status = "正在连接学校服务器…";
    private TrayIcon? _tray;
    private NativeMenuItem? _previewMenu;
    private readonly List<(NativeMenuItem Item, string Text)> _menuLabels = [];
    private readonly List<(NativeMenuItem Item, string Code)> _languageItems = [];
    private PreviewUploader? _preview;
    private PreviewConsentWindow? _previewWindow;
    private PreviewPreferences? _previewPreferences;
    private CancellationTokenSource? _receiverLife;
    private Task? _receiverTask;
    private readonly CancellationTokenSource _appLife = new();
    private readonly SemaphoreSlim _transition = new(1, 1);
    public override void Initialize()
    {
        UseLanguage(LoadLanguage());
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop; desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string? configNotice = null;
            try { _config = LocalState.Config.Load(); }
            catch (Exception e) { configNotice = SetupWindow.ConfigError(e); }
            var menu = new NativeMenu();
            var status = LocalizedMenuItem("状态");
            status.Click += (_, _) => ShowStatus();
            menu.Add(status);
            var send = LocalizedMenuItem("发送");
            send.Click += (_, _) => ShowSend();
            menu.Add(send);
            menu.Add(new NativeMenuItemSeparator());
            var setup = LocalizedMenuItem("Campus Relay 设置"); setup.Click += (_, _) => ShowSettings();
            var exit = LocalizedMenuItem("退出 Campus Relay"); exit.Click += (_, _) => ShowSettings(true);
            if (ScheduleHost.Installed)
            {
                var preferences = LocalizedMenuItem("个性化设置与预览");
                preferences.Click += (_, _) => Personalize();
                menu.Add(preferences);
                var week = LocalizedMenuItem("本周课表与小组件");
                week.Click += (_, _) => { if (_schedule?.Open() != true) ShowSettings(); };
                menu.Add(week);
            }
            var items = LocalizedMenuItem("管理桌面内容");
            items.Click += (_, _) =>
            {
                if (_screen is null) { ShowSettings(); return; }
                if (_items is not null) { _items.Activate(); return; }
                _items = new DesktopItemsWindow(_screen, Personalize);
                _items.Closed += (_, _) => _items = null;
                _items.Show();
            };
            menu.Add(items);
            _previewMenu = new NativeMenuItem(L("屏幕预览与隐私")) { IsEnabled = false };
            _previewMenu.Click += (_, _) => ShowPreview();
            menu.Add(_previewMenu);
            var language = LocalizedMenuItem("应用语言");
            language.Menu = new NativeMenu();
            foreach (var (code, name) in Languages)
            {
                var item = new NativeMenuItem(name) { ToggleType = NativeMenuItemToggleType.Radio, IsChecked = code == Language };
                item.Click += (_, _) => ChangeLanguage(code);
                _languageItems.Add((item, code));
                language.Menu.Add(item);
            }
            menu.Add(language);
            menu.Add(setup); menu.Add(new NativeMenuItemSeparator()); menu.Add(exit);
            _tray = new TrayIcon { ToolTipText = L("Campus Relay — 尚未绑定"), Menu = menu,
                Icon = new WindowIcon(AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/relay.png"))) };
            _tray.Clicked += (_, _) => ShowSettings(); TrayIcon.SetIcons(this, [_tray]);
            desktop.Exit += (_, _) => { _appLife.Cancel(); _receiverLife?.Cancel(); GoOffline(); _tray.Dispose(); };
            _ = ListenForSecondInstance();
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    var device = LocalState.LoadDevice();
                    if (device is not null && _config.IsConfigured) { LocalState.EnableAutoStart(); await StartAsync(device); }
                    else ShowSettings(notice: configNotice);
                }
                catch (Exception e) { LocalState.Log(e); ShowSettings(notice: L("设备登录信息无法读取，请重新绑定。")); }
            });
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async void Personalize()
    {
        if (!ScheduleHost.Installed) return;
        try
        {
            if (_schedule?.Settings() == true) return;
            await ScheduleHost.PreviewAsync();
            ReloadLanguage();
        }
        catch (Exception e) { LocalState.Log(e); ShowSettings(notice: L("无法打开预览，请检查 Schedule 文件夹。")); }
    }

    private NativeMenuItem LocalizedMenuItem(string text)
    {
        var item = new NativeMenuItem(L(text));
        _menuLabels.Add((item, text));
        return item;
    }

    private void ChangeLanguage(string language)
    {
        try
        {
            SaveLanguage(language);
            ReloadLanguage();
            _schedule?.LanguageChanged();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ReloadLanguage();
            ShowSettings(notice: L("无法保存设置。请检查当前 Windows 账户的文件权限。"));
        }
    }

    private void ReloadLanguage()
    {
        UseLanguage(LoadLanguage());
        foreach (var (item, text) in _menuLabels) item.Header = L(text);
        foreach (var (item, code) in _languageItems) item.IsChecked = code == Language;
        _settings?.ConnectionStatus(_backend is null ? L("尚未绑定") : LocalizedStatus(), IsOnline);
        RefreshTray();
    }

    private void ShowStatus()
    {
        if (_statusWindow is not null) { _statusWindow.Activate(); return; }
        _statusWindow = new StatusWindow(() =>
        {
            if (!_config.IsConfigured) return (L("请先导入学校配置"), false);
            if (_backend is null) return (L("尚未绑定"), false);
            if (_receiverTask?.IsCompleted == true) return (L("接收服务已停止，请重启 Relay"), false);
            return (LocalizedStatus(), IsOnline);
        }, StatusRows, () => ShowSettings());
        _statusWindow.Closed += (_, _) => _statusWindow = null;
        _statusWindow.Show();
    }

    private void ShowSend()
    {
        if (_receiverLife?.IsCancellationRequested == true) return;
        if (_sendWindow is not null) { _sendWindow.Activate(); return; }
        if (!_config.IsConfigured) { ShowSettings(); return; }
        var window = _sendWindow = new SendWindow(_config, _backend);
        window.Closed += (_, _) => _sendWindow = null;
        window.Show();
    }

    private IEnumerable<(string, string)> StatusRows()
    {
        var profile = RelayProfile.Load();
        var preview = _preview?.Status;
        yield return (L("学校服务器"), _config.IsConfigured ? new Uri(_config.SupabaseUrl).Authority : "—");
        yield return (L("上次连接成功"), _lastConnection?.ToString("g") ?? "—");
        yield return (L("待发送回执"), _outbox?.PendingCount.ToString() ?? "—");
        yield return (L("预览来源"), PreviewSource.Label(preview?.Choice));
        yield return (L("当前屏幕预览"), PreviewSource.Activity(preview, IsOnline));
        yield return (L("上次预览上传"), preview?.LastUploadedAt?.ToLocalTime().ToString("G") ?? "—");
        yield return (L("预览默认选项"), _previewPreferences is null ? "—" : PreviewPreferences.Label(_previewPreferences.DefaultChoice?.Mode));
        yield return (L("广播朗读"), profile.Volume == 0 || profile.RepeatLimit == 0 ? L("仅显示文字") :
            profile.QuietUntil > DateTimeOffset.Now ? L("静音至 {0:HH:mm}", profile.QuietUntil.Value.ToLocalTime()) :
            L("音量 {0}%，最多 {1} 次", profile.Volume, profile.RepeatLimit));
        yield return (L("广播预告"), L("全屏 {0} 秒 · 横幅 {1} 秒", profile.ReviewSeconds(false), profile.ReviewSeconds(true)));
        yield return (L("每周课表"), _schedule switch
        {
            null => ScheduleHost.Installed ? "—" : L("未安装课表组件"),
            { Failed: true } => L("课表程序已停止"),
            { ScheduleAvailable: true } => L("已收到课表"),
            { ScheduleAvailable: false } => L("学校尚未发布课表"),
            _ => L("等待同步"),
        });
        yield return (L("桌面内容数量"), _screen?.Items.Count.ToString() ?? "—");
        yield return (L("此电脑"), Environment.MachineName);
        yield return ("Campus Relay", typeof(App).Assembly.GetName().Version?.ToString() ?? "—");
    }

    private const string OnlineSuffix = " · 在线";
    private bool IsOnline => _status.EndsWith(OnlineSuffix, StringComparison.Ordinal);
    private string LocalizedStatus() => IsOnline ? L("{0} 在线", _status[..^OnlineSuffix.Length]) : L(_status);

    private void ShowSettings(bool exitOnly = false, string? notice = null)
    {
        if (_settings is not null) { _settings.Activate(); return; }
        _settings = new SetupWindow(_config, _backend?.Device, exitOnly, notice, personalize: ScheduleHost.Installed ? Personalize : null,
            previewPrivacy: _preview is null ? null : () => ShowPreview(), showStatus: ShowStatus);
        _settings.ConnectionStatus(_backend is null ? L("尚未绑定") : LocalizedStatus(), IsOnline);
        _settings.Closed += (_, _) => { _settings = null; if (!_config.IsConfigured && _backend is null) _desktop.Shutdown(); };
        _settings.ConfigSelected += config =>
        {
            _config = config;
            Dispatcher.UIThread.Post(async () => await TransitionAsync(async () =>
            {
                var device = LocalState.LoadDevice();
                if (device is null) { ShowSettings(); return; }
                LocalState.EnableAutoStart();
                await StartAsync(device);
                ShowConnection();
            }));
        };
        _settings.Bound += result => Dispatcher.UIThread.Post(async () => await TransitionAsync(async () => { await StartAsync(result.Credential); ShowConnection(); }));
        _settings.ExitAuthorized += () => Dispatcher.UIThread.Post(async () => await TransitionAsync(async () => { await StopAsync(); _desktop.Shutdown(); }));
        _settings.Show(); _settings.Activate();
    }

    private void ShowConnection()
    {
        ShowSettings();
        _settings?.ShowConnection();
    }

    private async Task TransitionAsync(Func<Task> action)
    {
        await _transition.WaitAsync();
        try { await action(); }
        catch (Exception e) { LocalState.Log(e); ShowSettings(notice: e.Message); }
        finally { _transition.Release(); }
    }

    private void ShowPreview(bool prompt = false)
    {
        if (_preview is null) return;
        if (_previewWindow is not null)
        {
            if (!prompt)
            {
                _previewWindow.ShowDefaults();
                _previewWindow.Activate();
            }
            return;
        }

        var window = _previewWindow = new PreviewConsentWindow(_preview, _previewPreferences, prompt, SetPreviewDefault, () => IsOnline);
        window.Closed += (_, _) => _previewWindow = null;
        if (prompt) WindowLayer.ShowPassive(window);
        else window.Show();
    }

    private void SetPreviewDefault(PreviewChoice? choice)
    {
        var preferences = _previewPreferences ?? throw new IOException(L("屏幕预览设置不可用"));
        if (_preview is { } preview) preview.ChangeDefault(preferences, choice);
        else preferences.SetDefault(choice);
        _schedule?.PublishPrivacy(choice?.Mode);
    }

    private void RefreshTray()
    {
        var share = _preview?.Status.Choice?.Mode switch
        {
            PreviewMode.Live => L("已允许实时屏幕预览"),
            PreviewMode.File or PreviewMode.Folder => L("已允许媒体预览"),
            _ => "",
        };
        var detail = share.Length == 0 ? "" : $" ({share})";
        if (_tray is not null) _tray.ToolTipText = "Campus Relay — " + LocalizedStatus() + detail;
        if (_previewMenu is not null)
        {
            _previewMenu.IsEnabled = _preview is not null;
            _previewMenu.Header = L("屏幕预览与隐私") + detail;
        }
    }

    private async Task StartAsync(DeviceCredential device)
    {
        await StopAsync();
        _status = "正在连接学校服务器…";
        var backend = _backend = new BackendClient(_config, device: device);
        var clock = new ServerClock();
        var review = new BroadcastReview(clock);
        _speech = new TencentSpeechSynthesizer(_config.Tts, clock);
        var outbox = _outbox = new ReceiptOutbox(Path.Combine(LocalState.Folder, "receipts-" + device.Id + ".json"));
        var audio = new AudioPlayer();
        var alerts = new BroadcastDisplay();
        var banners = new BannerLane(backend, new BannerDisplay(alerts), outbox, clock, review: review.AskAsync);
        banners.Error += LocalState.Log;
        var queue = new DeliveryQueue(backend, alerts, _speech, new AudioPlayer(speech: true), outbox, clock, banners,
            review: review.AskAsync, preferences: () => RelayProfile.Load());
        var screen = _screen = new StateDisplay(clock, alerts, audio, LocalState.Folder);
        var profile = RelayProfile.Load();
        screen.Configure(profile);
        screen.Error += LocalState.Log;
        var preferences = _previewPreferences = Guid.TryParse(device.Id, out var deviceId)
            ? new PreviewPreferences(LocalState.Folder, deviceId)
            : null;
        var preview = _preview = new PreviewUploader(PreviewMedia.CaptureAsync, backend.UploadPreviewAsync, request => preferences?.ChoiceFor(request));
        preview.Changed += _ => Dispatcher.UIThread.Post(() =>
        {
            if (_preview != preview) return;
            var current = preview.Status;
            RefreshTray();
            _previewWindow?.Update(current);
            if (current is { Request: not null, Choice: null }) ShowPreview(prompt: true);
        });
        RefreshTray();
        _schedule = ScheduleHost.Create(screen, profile.ShowScheduleWidget, () => ShowPreview());
        if (_schedule is not null)
        {
            _schedule.ProfileSaved += review.ApplyPrivacy;
            _schedule.LocaleSaved += ReloadLanguage;
            _schedule.PublishPrivacy(preferences?.DefaultChoice?.Mode);
        }
        var display = new DisplayState((IStateDisplay?)_schedule ?? screen, clock);
        if (_schedule is not null) display.WeekChanged += _schedule.Publish;
        display.Error += LocalState.Log;
        var files = new FileTransferReceiver(backend, outbox, clock, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(LocalState.Folder, "files-" + device.Id));
        _receiverLife = CancellationTokenSource.CreateLinkedTokenSource(_appLife.Token);
        var receiver = new ReceiverService(backend, queue, outbox, clock, display, files, preview);
        if (_schedule is not null) receiver.ConnectivityChanged += _schedule.Connectivity;
        receiver.StatusChanged += state => Dispatcher.UIThread.Post(() =>
        {
            if (_backend != backend) return;
            _status = state;
            if (IsOnline) _lastConnection = DateTimeOffset.Now;
            _settings?.ConnectionStatus(_backend is null ? L("尚未绑定") : LocalizedStatus(), IsOnline);
            RefreshTray();
            _previewWindow?.Update(preview.Status);
        });
        receiver.Error += LocalState.Log;
        receiver.BindingRevoked += () => Dispatcher.UIThread.Post(async () => await TransitionAsync(async () =>
        {
            if (_backend != backend) return;
            await StopAsync();
            LocalState.ForgetDevice();
            _settings?.Close();
            ShowSettings(notice: L("设备已解绑或登录失效，请重新绑定。"));
        }));
        var token = _receiverLife.Token;
        _receiverTask = Task.Run(() => receiver.RunAsync(token));
    }

    private async Task StopAsync()
    {
        if (_receiverLife is not null) await _receiverLife.CancelAsync();
        if (_sendWindow is not null) await _sendWindow.CloseAsync();
        if (_receiverTask is not null)
        {
            try { await _receiverTask; } catch (OperationCanceledException) { } catch (Exception e) { LocalState.Log(e); }
        }
        _preview = null;
        _lastConnection = null; _outbox = null;
        _previewPreferences = null;
        _previewWindow?.CloseForReceiverStop();
        _items?.Close(); _screen = null;
        _schedule?.Dispose(); _schedule = null;
        _receiverLife?.Dispose(); _receiverLife = null; _receiverTask = null;
        _speech?.Dispose(); _speech = null;
        _backend?.Dispose(); _backend = null;
        _status = "尚未绑定";
        RefreshTray();
    }

    // Exiting without going through StopAsync (Windows shutdown or logoff) must still tell the server this PC is leaving.
    private void GoOffline()
    {
        if (_backend is not { } backend) return;
        try { Task.Run(() => backend.RpcAsync<Heartbeat>("device_heartbeat", new { p_connected = false }, new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token)).Wait(TimeSpan.FromSeconds(3)); }
        catch (Exception) { }
    }

    private async Task ListenForSecondInstance()
    {
        while (!_appLife.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Program.InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_appLife.Token);
                var buffer = new byte[1]; await pipe.ReadExactlyAsync(buffer, _appLife.Token);
                Dispatcher.UIThread.Post(() => ShowSettings(exitOnly: buffer[0] == 2));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { LocalState.Log(e); return; }
        }
    }
}
