using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Broadcast.Core;

namespace Broadcast.Classroom;

internal sealed partial class SetupWindow
{
    private void ClearPage()
    {
        if (_connection.Parent is Panel parent) parent.Children.Remove(_connection);
        _content.Children.Clear();
        _scroll.Offset = default;
        _error.Text = "";
    }

    private static Button Link(string text, Action action)
    {
        var button = ActionButton(text);
        button.Foreground = Brush.Parse("#1554BB");
        button.Background = Brushes.Transparent;
        button.BorderThickness = new Thickness(0);
        button.Click += (_, _) => action();
        return button;
    }

    private static Border Card(params Control[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (var child in children) stack.Children.Add(child);
        return new Border
        {
            Child = stack, Padding = new Thickness(24, 20), CornerRadius = new CornerRadius(16),
            Background = Brushes.White, BorderBrush = Brush.Parse("#DFE6F1"), BorderThickness = new Thickness(1),
        };
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
    };

    private void ShowPreferences(string? notice = null)
    {
        ClearPage();
        _content.Children.Add(Heading(L("教室设置")));
        if (notice is not null) _content.Children.Add(Note(notice));
        _content.Children.Add(Card(Label(L("广播服务")), _connection, Note(ConfigLocation.Server(_config)),
            Note(_location.CurrentPath ?? ""), Link(L("更换配置文件"), () => Browse())));
        if (_personalize is not null)
        {
            var preferences = PrimaryButton(L("个性化设置与预览"));
            preferences.Click += (_, _) => _personalize();
            _content.Children.Add(preferences);
        }
        if (_previewPrivacy is not null) _content.Children.Add(Link(L("屏幕预览与隐私"), _previewPrivacy));
        _content.Children.Add(_error);
        var bind = ActionButton(_existing is null ? L("绑定教室") : L("管理班级绑定"));
        bind.Click += (_, _) => ShowLogin(null);
        _content.Children.Add(bind);
    }

    private readonly TextBlock _connection = Label(L("正在连接学校服务器…"));

    internal void ConnectionStatus(string status, bool online)
    {
        _connection.Text = status;
        _connection.Foreground = Brush.Parse(online ? "#126B50" : "#1657BE");
    }

    internal void ShowConnection()
    {
        ClearPage();
        _content.Children.Add(Heading(L("配置已保存")));
        _content.Children.Add(Card(Label(L("当前班级与连接状态")), _connection, Note(ConfigLocation.Server(_config))));
        _content.Children.Add(Note(L("看到“在线”后就能接收广播。关闭此窗口后，Relay 会继续在后台运行。")));
        _content.Children.Add(Card(Label(L("以后从哪里打开？")),
            Note(L("点击 Windows 右下角的 ∧，右键蓝色声波图标，即可查看课表或打开设置。"))));
        var done = PrimaryButton(L("关闭窗口，保持后台运行"));
        done.Click += (_, _) => Close();
        _content.Children.Add(done);
        _content.Children.Add(Link(L("打开设置"), () => ShowPreferences()));
    }

    private void ShowImport(string? notice)
    {
        try
        {
            if (_suggest() is { } path)
            {
                Inspect(path, detected: true);
                return;
            }
        }
        catch (Exception e) { notice ??= ConfigError(e); }
        Browse(notice);
    }

    private void Browse(string? notice = null)
    {
        ClearPage();
        _content.Children.Add(Heading(L("找到原来的校园广播")));
        _content.Children.Add(Note(L("选择以前用来打开校园广播的程序。Relay 会自动读取同一文件夹里的设置。")));
        var choose = PrimaryButton(L("选择原广播程序"));
        choose.Click += async (_, _) => await PickAsync(false);
        _content.Children.Add(choose);
        _content.Children.Add(_error);
        _error.Text = notice ?? "";
        _content.Children.Add(Card(Label(L("找不到程序？")),
            Note(L("1.  右键点击桌面上的原广播快捷方式。")),
            Note(L("2.  选择“打开文件所在的位置”。")),
            Note(L("3.  在 Relay 中选择该文件夹里的 Broadcast.Classroom.exe。"))));
        if (_personalize is not null) _content.Children.Add(Link(L("先预览桌面布局"), _personalize));
        _content.Children.Add(Link(L("直接选择安装文件夹"), async () => await PickAsync(true)));
        _content.Children.Add(Link(L("选择学校提供的 JSON 配置文件"), async () => await PickAsync(false, true)));
        _content.Children.Add(_config.IsConfigured ? Link(L("返回设置"), () => ShowPreferences()) : Link(L("稍后设置"), Close));
    }

    private async Task PickAsync(bool folder, bool json = false)
    {
        try
        {
            IStorageItem? item = folder
                ? (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = L("选择原广播客户端安装文件夹") })).FirstOrDefault()
                : (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                    { Title = json ? L("选择广播配置文件") : L("选择 Broadcast.Classroom.exe"),
                      FileTypeFilter = [new FilePickerFileType(json ? "JSON" : L("校园广播")) { Patterns = [json ? "*.json" : "*.exe"] }] })).FirstOrDefault();
            if (item is null) return;
            using (item)
            {
                if (item.TryGetLocalPath() is not { } path) { _error.Text = L("请选择本机文件。"); return; }
                Inspect(ConfigLocation.ResolveSource(path, folder));
            }
        }
        catch (Exception e) { _error.Text = ConfigError(e); }
    }

    private void Inspect(string path, bool detected = false)
    {
        ServiceConfig candidate;
        try { candidate = ConfigLocation.Read(path); }
        catch (FileNotFoundException) { Browse(L("这里没有广播设置。请选择原客户端的安装文件夹。")); return; }
        catch (Exception e) { Browse(ConfigError(e)); return; }
        if (detected && !_trusted.IsConfigured) _trusted = candidate;
        var server = ConfigLocation.Server(candidate);
        var matches = !_trusted.IsConfigured || ConfigLocation.Server(_trusted) == server;
        ClearPage();
        _content.Children.Add(Heading(detected ? L("已找到原来的校园广播") : L("确认学校服务器")));
        _content.Children.Add(Note(L("核对下方地址。确认是本校服务器后，点击“连接校园广播”。")));
        _content.Children.Add(Card(Label(L("学校服务器")), Note(server), Label(L("设置文件")), Note(path)));
        _content.Children.Add(Note(L("无需复制文件。已绑定的电脑会沿用原班级。首次绑定需要广播管理员密码。")));
        if (!matches) _error.Text = L("服务器与原设置不符。请重新选择学校的广播程序。");
        _content.Children.Add(_error);
        var connect = PrimaryButton(L("连接校园广播"));
        connect.IsEnabled = matches;
        connect.Click += (_, _) =>
        {
            try { _location.Save(path, candidate, _trusted); }
            catch (Exception e) { _error.Text = ConfigError(e); return; }
            ConfigSelected?.Invoke(candidate);
            Close();
        };
        _content.Children.Add(connect);
        _content.Children.Add(Link(L("选择其他位置"), () => Browse()));
        if (_personalize is not null) _content.Children.Add(Link(L("先预览桌面布局"), _personalize));
    }
}
