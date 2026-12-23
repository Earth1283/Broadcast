using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Broadcast.Core;

namespace Broadcast.Classroom;

internal sealed partial class SetupWindow : Window
{
    private readonly ServiceConfig _config;
    private readonly DeviceCredential? _existing;
    private readonly bool _exitOnly;
    private readonly CancellationTokenSource _life = new();
    private readonly StackPanel _content = new() { Spacing = 18 };
    private readonly TextBlock _error = new() { Foreground = new SolidColorBrush(Color.Parse("#b42318")), FontSize = 15, TextWrapping = TextWrapping.Wrap };
    private BackendClient? _admin;
    private string? _selected;
    private string? _currentClass;
    private bool _busy;
    private readonly ScrollViewer _scroll = new();
    private readonly Func<string?> _suggest;
    private readonly ConfigLocation _location;
    private ServiceConfig _trusted;
    public event Action<RegisteredDevice>? Bound;
    public event Action? ExitAuthorized;
    private readonly Action? _personalize;
    private readonly Action? _previewPrivacy;
    public event Action<ServiceConfig>? ConfigSelected;

    public SetupWindow(ServiceConfig config, DeviceCredential? existing, bool exitOnly = false, string? notice = null,
        ConfigLocation? location = null, Func<string?>? suggest = null, Action? personalize = null, Action? previewPrivacy = null, Action? showStatus = null)
    {
        _config = config; _existing = existing; _exitOnly = exitOnly;
        _personalize = personalize;
        _previewPrivacy = previewPrivacy;
        _error.IsVisible = false;
        _error.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) _error.IsVisible = !string.IsNullOrWhiteSpace(_error.Text);
        };
        _trusted = config;
        _location = location ?? LocalState.Config;
        _suggest = suggest ?? LocalState.SuggestedConfig;
        Title = exitOnly ? L("Campus Relay — 退出") : L("Campus Relay — 教室设置");
        Width = 680; Height = exitOnly ? 540 : 720; MinWidth = 430; MinHeight = 410;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush.Parse("#F5F8FD");
        Foreground = Brush.Parse("#142034");
        FontFamily = ClassroomWindow.Font;
        var logo = new Uri($"avares://{typeof(SetupWindow).Assembly.GetName().Name}/Assets/relay.png");
        using var stream = AssetLoader.Open(logo);
        Icon = new WindowIcon(stream);
        using var image = AssetLoader.Open(logo);
        var brand = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12, Children =
            {
                new Image { Source = new Avalonia.Media.Imaging.Bitmap(image), Width = 36, Height = 36 },
                new TextBlock { Text = "Campus Relay", FontFamily = new FontFamily("Segoe UI, Arial"),
                    FontSize = 21, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        var toolbar = new DockPanel();
        if (showStatus is not null && !exitOnly)
        {
            var status = ActionButton(L("状态"));
            status.Click += (_, _) => showStatus();
            DockPanel.SetDock(status, Dock.Right);
            toolbar.Children.Add(status);
        }
        toolbar.Children.Add(brand);
        var header = new Border { Background = Brushes.White, BorderBrush = Brush.Parse("#DFE6F1"),
            BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(36, 21), Child = toolbar };
        DockPanel.SetDock(header, Dock.Top);
        _scroll.Content = new Border { Padding = new Thickness(36, 30), Child = _content };
        Content = new DockPanel { Children = { header, _scroll } };
        Closed += (_, _) => { _life.Cancel(); _admin?.Dispose(); };
        if (!_config.IsConfigured) ShowImport(notice);
        else if (_exitOnly || _existing is null) ShowLogin(notice);
        else ShowPreferences(notice);
    }

    private static TextBlock Heading(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 28, FontWeight = FontWeight.SemiBold };
    private static TextBlock Note(string text) => new() { Text = text, FontSize = 15, Foreground = new SolidColorBrush(Color.Parse("#526078")), TextWrapping = TextWrapping.Wrap, LineHeight = 25 };
    private static Button ActionButton(string label) => new() { Content = label, FontSize = 16, MinHeight = 50, Padding = new Thickness(18, 10), HorizontalAlignment = HorizontalAlignment.Stretch,
        Background = Brushes.White, BorderBrush = Brush.Parse("#CFDAED"), BorderThickness = new Thickness(1),
        Foreground = Brush.Parse("#174885"), FontWeight = FontWeight.SemiBold,
        HorizontalContentAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(12) };
    private static Button PrimaryButton(string label)
    {
        var button = ActionButton(label);
        button.Background = Brush.Parse("#175CED"); button.Foreground = Brushes.White; button.BorderThickness = new Thickness(0);
        return button;
    }

    private void ShowLogin(string? notice)
    {
        ClearPage();
        _content.Children.Add(Heading(_exitOnly ? L("退出软件") : _existing is null ? L("设置这间教室") : L("管理教室设备")));
        if (notice is not null) _content.Children.Add(Note(notice));
        else if (!_exitOnly) _content.Children.Add(Note(_existing is null
            ? L("此 Windows 账户没有可用的教室绑定。请学校管理员输入广播系统密码，再选择班级。")
            : L("更改绑定需要广播管理员密码。只想接收广播时，直接关闭此窗口即可。")));
        if (_exitOnly) _content.Children.Add(Note(L("退出后将停止接收校园广播。请输入广播系统管理员密码确认退出。")));
        _content.Children.Add(new TextBlock { Text = L("广播管理员密码"), FontSize = 15, Margin = new Thickness(0, 8, 0, -8) });
        var password = new TextBox { CornerRadius = new CornerRadius(10), PasswordChar = '●', FontSize = 18, MinHeight = 46 };
        _content.Children.Add(password);
        var login = PrimaryButton(_exitOnly ? L("确认退出") : L("验证并选择班级"));
        login.Click += async (_, _) => await RunAsync(login, async () =>
        {
            _admin?.Dispose(); _admin = new BackendClient(_config);
            await _admin.LoginAdminAsync(password.Text ?? "", _life.Token); password.Text = "";
            if (_exitOnly) { ExitAuthorized?.Invoke(); Close(); return; }
            await ShowClassesAsync();
        });
        password.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) login.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); };
        _content.Children.Add(login); _content.Children.Add(_error);
        if (!_exitOnly) _content.Children.Add(Link(L("返回设置"), () => ShowPreferences()));
        Dispatcher.UIThread.Post(() => password.Focus());
    }

    internal static string ConfigError(Exception error) => error switch
    {
        UnauthorizedAccessException => L("没有读取权限。请联系管理员为当前 Windows 账户授予该文件的读取权限。"),
        InvalidDataException => error.Message,
        System.Text.Json.JsonException => L("无法解析 JSON，请检查配置文件格式。"),
        _ => L("无法读取或保存配置，请检查文件路径和权限。"),
    };

    private async Task ShowClassesAsync()
    {
        var state = await _admin!.RpcAsync<ClassroomStatus>("classroom_status", new { }, _life.Token);
        _currentClass = state.Classrooms.FirstOrDefault(r => r.DeviceId == _existing?.Id && r.DeviceId is not null)?.Id;
        _selected = _currentClass;
        ClearPage(); _content.Children.Add(Heading(L("选择所属班级")));
        _content.Children.Add(Note(L("换班前，请原班班主任、年级主任或管理员在网页端解绑。")));
        var grid = new UniformGrid { Columns = 3 };
        var buttons = new List<Button>();
        var bind = PrimaryButton(_existing is null ? L("绑定并开始接收") : L("保存设置"));
        foreach (var room in state.Classrooms)
        {
            var available = _currentClass is null ? room.DeviceId is null : room.Id == _currentClass;
            var button = ActionButton(room.Id + (room.DeviceId is null || available ? "" : L("  已绑定")));
            button.Margin = new Thickness(4); button.Padding = new Thickness(4); button.Height = 46; button.IsEnabled = available;
            button.Click += (_, _) => { _selected = room.Id; Paint(); };
            button.Tag = room.Id; buttons.Add(button); grid.Children.Add(button);
        }
        _content.Children.Add(grid);
        bind.Click += async (_, _) => await RunAsync(bind, async () =>
        {
            if (_selected is null) throw new InvalidOperationException(L("请先选择班级"));
            RegisteredDevice result;
            if (_existing is null)
                result = await _admin.ApiAsync<RegisteredDevice>(new { action = "register-device", classroom_id = _selected, name = Environment.MachineName }, _life.Token);
            else
            {
                await _admin.RpcAsync("bind_device", new { p_device = _existing.Id, p_classroom = _selected, p_name = Environment.MachineName }, _life.Token);
                result = new RegisteredDevice(_existing, _selected);
            }
            LocalState.SaveDevice(result.Credential); LocalState.EnableAutoStart(); Bound?.Invoke(result); Close();
        });
        _content.Children.Add(bind);
        _content.Children.Add(_error);
        _content.Children.Add(Link(L("返回设置"), () => ShowPreferences())); Paint();
        void Paint()
        {
            bind.IsEnabled = _selected is not null;
            foreach (var button in buttons)
            {
                var selected = Equals(button.Tag, _selected);
                button.Background = new SolidColorBrush(Color.Parse(selected ? "#D9EBFF" : "#ffffff"));
                button.BorderBrush = new SolidColorBrush(Color.Parse(selected ? "#0B57D0" : "#dce2eb"));
                button.BorderThickness = new Thickness(selected ? 2 : 1);
                button.Foreground = new SolidColorBrush(Color.Parse("#182236"));
            }
        }
    }

    private async Task RunAsync(Button button, Func<Task> action)
    {
        if (_busy) return;
        var label = button.Content;
        _busy = true; _content.IsEnabled = false; _error.Text = "";
        button.Content = L("请稍候…");
        try { await action(); }
        catch (OperationCanceledException) when (_life.IsCancellationRequested) { }
        catch (Exception e) { _error.Text = e.Message; LocalState.Log(e); }
        finally { _busy = false; _content.IsEnabled = true; button.Content = label; }
    }
}
