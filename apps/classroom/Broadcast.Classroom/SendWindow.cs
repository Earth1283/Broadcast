using System.Text.Encodings.Web;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Broadcast.Core;
using static Broadcast.Core.RelayText;

namespace Broadcast.Classroom;

internal sealed class SendWindow : Window
{
    private static readonly JsonSerializerOptions DisplayJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ServiceConfig _config;
    private readonly BackendClient? _device;
    private readonly CancellationTokenSource _life = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<RpcRequest, string> _drafts = [];
    private readonly ComboBox _identity = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _operation = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _email = new() { Watermark = L("教师邮箱") };
    private readonly TextBox _password = new() { Watermark = L("教师密码"), PasswordChar = '●' };
    private readonly Button _signIn = new() { Content = L("登录") };
    private readonly Button _example = new() { Content = L("加载示例") };
    private readonly Button _send = new()
    {
        Content = L("发送请求"), Padding = new Thickness(18, 8), Background = Brush.Parse("#222222"), Foreground = Brushes.White
    };
    private readonly TextBox _request = Editor("请求 JSON");
    private readonly ScrollViewer _fields = new();
    private bool _writingJson;
    private readonly CheckBox _capture = new() { Content = L("捕获流量") };
    private readonly TextBox _traffic = Editor("流量记录", readOnly: true);
    private readonly Queue<string> _entries = new();
    private int _generation;
    private readonly TextBox _schema = Editor("JSON 架构", readOnly: true);
    private readonly TextBox _response = Editor("服务器响应", readOnly: true);
    private readonly TextBlock _endpoint = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _description = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#575652") };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _credentials;
    private readonly TabControl _details;
    private BackendClient? _teacher;
    private RpcRequest? _selected;
    private bool _busy;
    private bool TeacherMode => _identity.SelectedIndex == 1;

    public SendWindow(ServiceConfig config, BackendClient? device)
    {
        _config = config;
        _device = device;
        Title = "Campus Relay — " + L("发送");
        Width = 1020; Height = 710; MinWidth = 690; MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = ClassroomWindow.Font;
        Background = Brush.Parse("#FBFAF8");
        Foreground = Brush.Parse("#222222");

        AutomationProperties.SetName(_identity, L("发送身份"));
        AutomationProperties.SetName(_operation, L("请求操作"));
        AutomationProperties.SetName(_email, L("教师邮箱"));
        AutomationProperties.SetName(_password, L("教师密码"));
        _identity.ItemsSource = new[] { L("本机设备"), L("教师账号") };
        _email.Text = config.AdminEmail;
        var selectors = Row("1*,2*", Labelled("发送身份", _identity), Labelled("请求操作", _operation));
        _credentials = Row("1*,1*,Auto", _email, _password, _signIn);
        var topology = new Button { Content = L("网络拓扑") };
        topology.Click += async (_, _) => await new TopologyWindow(config, _teacher, device?.Device?.Id).ShowDialog(this);
        var header = new StackPanel
        {
            Spacing = 9,
            Children =
            {
                Row("*,Auto", new TextBlock { Text = L("发送到学校服务器"), FontSize = 26, FontWeight = FontWeight.Bold }, topology),
                new TextBlock { Text = new Uri(config.SupabaseUrl).Authority, Foreground = Brush.Parse("#575652") },
                selectors, _credentials, _endpoint, _description
            }
        };
        var clear = new Button { Content = L("清空记录") };
        clear.Click += (_, _) => { _generation++; _entries.Clear(); _traffic.Text = ""; };
        _traffic.Watermark = L("仅记录后端 HTTP 方法、路径类别、状态和耗时。关闭窗口后清除。");
        var trafficPane = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8 };
        trafficPane.Children.Add(Row("*,Auto", _capture, clear));
        Grid.SetRow(_traffic, 1);
        trafficPane.Children.Add(_traffic);
        _details = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { FontSize = 14, Padding = new Thickness(6, 8), Header = L("请求 JSON"), Content = _request },
                new TabItem { FontSize = 14, Padding = new Thickness(6, 8), Header = L("JSON 架构"), Content = _schema },
                new TabItem { FontSize = 14, Padding = new Thickness(6, 8), Header = L("服务器响应"), Content = _response },
                new TabItem { FontSize = 14, Padding = new Thickness(6, 8), Header = L("流量"), Content = trafficPane }
            },
            SelectedIndex = 0
        };
        var requestPane = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 8 };
        requestPane.Children.Add(Row("*,Auto", new TextBlock
        {
            Text = L("请求参数"), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center
        }, _example));
        Grid.SetRow(_fields, 1);
        requestPane.Children.Add(_fields);
        _capture.IsCheckedChanged += (_, _) => SetCapture(_capture.IsChecked == true);
        _request.TextChanging += (_, _) => { if (!_writingJson) RefreshForm(); };
        var editors = Row("*,*", requestPane, _details);
        var layout = new Grid { Margin = new Thickness(24), RowDefinitions = new("Auto,*,Auto"), RowSpacing = 16 };
        var footer = Row("*,Auto", _status, _send);
        Grid.SetRow(editors, 1);
        Grid.SetRow(footer, 2);
        layout.Children.Add(header);
        layout.Children.Add(editors);
        layout.Children.Add(footer);
        Content = layout;

        _identity.SelectionChanged += (_, _) => SelectIdentity();
        _operation.SelectionChanged += (_, _) => SelectOperation();
        _example.Click += (_, _) => { if (_selected is not null) _request.Text = _selected.Example(); };
        _send.Click += async (_, _) => await RunAsync(SendAsync);
        _signIn.Click += async (_, _) =>
        {
            if (_teacher is null) await RunAsync(SignInAsync);
            else ClearTeacher();
        };
        Closing += (_, e) =>
        {
            if (!_busy) return;
            e.Cancel = true;
            _life.Cancel();
        };
        Closed += (_, _) =>
        {
            _password.Text = "";
            SetCapture(false);
            _teacher?.Dispose();
            _life.Dispose();
            _closed.TrySetResult();
        };
        _identity.SelectedIndex = device is null ? 1 : 0;
    }

    private void SetCapture(bool enabled)
    {
        _generation++;
        foreach (var client in new[] { _device, _teacher })
        {
            if (client is null) continue;
            client.Traffic -= Record;
            if (enabled) client.Traffic += Record;
        }
    }

    private void Record(string entry)
    {
        int generation = Volatile.Read(ref _generation);
        Dispatcher.UIThread.Post(() =>
        {
            if (generation != _generation || _capture.IsChecked != true) return;
            if (_entries.Count == 200) _entries.Dequeue();
            _entries.Enqueue(entry);
            _traffic.Text = string.Join("\n", _entries.Reverse());
        });
    }

    private void RefreshForm()
    {
        if (_selected is null) { _fields.Content = null; return; }
        try
        {
            _fields.Content = new RequestForm(data =>
            {
                _writingJson = true;
                try { _request.Text = data.ToJsonString(DisplayJson); }
                finally { _writingJson = false; }
            }).Build(_selected, _request.Text ?? "");
            _fields.Padding = new Thickness(0, 0, 12, 0);
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            _fields.Content = new TextBlock { TextWrapping = TextWrapping.Wrap,
                Text = e is JsonException ? L("请修正请求 JSON 或加载示例。") : e.Message };
        }
    }

    public Task CloseAsync()
    {
        Close();
        return _closed.Task;
    }

    private void SelectIdentity()
    {
        if (!TeacherMode) ClearTeacher();
        _credentials.IsVisible = TeacherMode;
        _operation.ItemsSource = TeacherMode ? RpcRequests.TeacherAccount : RpcRequests.Device;
        _operation.SelectedIndex = 0;
        UpdateControls();
    }

    private void SelectOperation()
    {
        if (_selected is not null) _drafts[_selected] = _request.Text ?? "";
        _selected = _operation.SelectedItem as RpcRequest;
        _writingJson = true;
        try { _request.Text = _selected is null ? "" : _drafts.GetValueOrDefault(_selected) ?? _selected.Example(); }
        finally { _writingJson = false; }
        RefreshForm();
        _fields.Offset = default;
        _schema.Text = _selected?.Schema();
        _endpoint.Text = _selected is null ? "" : "POST /rest/v1/rpc/" + _selected.Name;
        _description.Text = _selected is null ? "" : L(_selected.Description);
        _response.Text = "";
        if (_details.SelectedIndex != 3) _details.SelectedIndex = 0;
        UpdateControls();
    }

    private void ClearTeacher()
    {
        _teacher?.Dispose();
        _teacher = null;
        _password.Text = "";
        _response.Text = "";
        UpdateControls();
    }

    private void UpdateControls()
    {
        _identity.IsEnabled = _operation.IsEnabled = _example.IsEnabled = !_busy;
        _fields.IsEnabled = !_busy;
        _request.IsReadOnly = _busy;
        _signIn.IsEnabled = !_busy;
        _email.IsEnabled = _password.IsEnabled = !_busy && _teacher is null;
        _signIn.Content = _teacher is null ? L("登录") : L("退出登录");
        _send.IsEnabled = !_busy && _selected is not null && (TeacherMode ? _teacher : _device) is not null;
        if (!_busy)
            _status.Text = TeacherMode
                ? _teacher is null ? L("请登录教师账号后发送。") : L("已登录教师账号。")
                : _device is null ? L("请先绑定此设备。") : "";
    }

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_busy) return;
        _busy = true;
        UpdateControls();
        _status.Text = L("正在请求服务器…");
        string? error = null;
        try { await action(_life.Token); }
        catch (JsonException e) { error = L("JSON 格式无效，行 {0}，字节 {1}。", e.LineNumber + 1, e.BytePositionInLine + 1); }
        catch (OperationCanceledException) when (_life.IsCancellationRequested) { }
        catch (OperationCanceledException) { error = L("请求超时。重试时请保留原请求编号。"); }
        catch (SessionExpiredException) when (TeacherMode) { ClearTeacher(); error = L("教师登录已失效，请重新登录。"); }
        catch (Exception e) when (e is FormatException or HttpRequestException or InvalidOperationException or BackendException)
        { error = e.Message; }
        finally
        {
            _busy = false;
            if (_life.IsCancellationRequested) Close();
            else
            {
                UpdateControls();
                if (error is not null) _status.Text = error;
            }
        }
    }

    private async Task SignInAsync(CancellationToken ct)
    {
        var email = _email.Text?.Trim();
        var password = _password.Text ?? "";
        _password.Text = "";
        if (string.IsNullOrEmpty(email) || password.Length == 0)
            throw new FormatException(L("请输入教师邮箱和密码。"));
        var backend = new BackendClient(_config with { AdminEmail = email });
        try
        {
            if (_capture.IsChecked == true) backend.Traffic += Record;
            await backend.LoginAdminAsync(password, ct);
            _teacher = backend;
        }
        finally
        {
            if (_teacher != backend) backend.Dispose();
        }
    }

    private async Task SendAsync(CancellationToken ct)
    {
        var backend = TeacherMode ? _teacher : _device;
        if (backend is null || _selected is null) return;
        _response.Text = "";
        var response = await backend.SendRpcAsync(_selected, _request.Text ?? "", ct);
        var body = response.Body;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var json = JsonDocument.Parse(body);
                body = JsonSerializer.Serialize(json.RootElement, DisplayJson);
            }
            catch (JsonException) { }
        }
        _response.Text = $"HTTP {(int)response.Status} {response.Status}\n\n" +
            (string.IsNullOrWhiteSpace(body) ? L("服务器返回了空响应。") : body);
        _details.SelectedIndex = 2;
    }

    private static TextBox Editor(string label, bool readOnly = false)
    {
        var editor = new TextBox
        {
            AcceptsReturn = true,
            IsReadOnly = readOnly,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Background = Brushes.White,
            BorderBrush = Brush.Parse("#D9D7D2"),
            Padding = new Thickness(12)
        };
        AutomationProperties.SetName(editor, L(label));
        return editor;
    }

    private static StackPanel Labelled(string label, Control input) => new()
    {
        Spacing = 4,
        Children = { new TextBlock { Text = L(label), FontWeight = FontWeight.SemiBold }, input }
    };

    private static Grid Row(string columns, params Control[] controls)
    {
        var grid = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = 12 };
        for (int i = 0; i < controls.Length; i++)
        {
            Grid.SetColumn(controls[i], i);
            grid.Children.Add(controls[i]);
        }
        return grid;
    }
}
