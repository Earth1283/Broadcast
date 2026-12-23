using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Broadcast.Core;
using static Broadcast.Core.RelayText;

namespace Broadcast.Classroom;

internal sealed class TopologyWindow : Window
{
    private readonly StackPanel _branches = new() { Spacing = 4 };
    private readonly TextBlock _status = Label("");
    private readonly CancellationTokenSource _life = new();

    public TopologyWindow(ServiceConfig config, BackendClient? teacher, string? localId)
    {
        Title = L("网络拓扑");
        Width = 760; Height = 600; MinWidth = 560; MinHeight = 390;
        FontFamily = ClassroomWindow.Font;
        Background = Brush.Parse("#FBFAF8");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var refresh = new Button { Content = L("刷新"), HorizontalAlignment = HorizontalAlignment.Right };
        var header = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                Row("*,Auto", Label(Title!, 24), refresh),
                Row("1.5*,Auto,*", Node(new Uri(config.SupabaseUrl).Authority, "Supabase · Auth / RPC / Storage / Realtime"),
                    Label("↔  HTTP / WebSocket  ↔"), Node(L("本机设备"), localId is null ? L("未绑定") : "Campus Relay")),
                _status
            }
        };
        var body = new DockPanel { Margin = new Thickness(22) };
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);
        body.Children.Add(new ScrollViewer { Content = _branches, Margin = new Thickness(0, 12, 0, 0) });
        Content = body;
        Closed += (_, _) => { _life.Cancel(); _life.Dispose(); };
        if (teacher is null)
        {
            refresh.IsVisible = false;
            _status.Text = L("请在发送窗口登录教师账号后重新打开，以查看教室设备。");
            return;
        }
        async Task Load()
        {
            refresh.IsEnabled = false;
            _status.Text = L("正在请求服务器…");
            _branches.Children.Clear();
            try
            {
                var snapshot = await teacher.RpcAsync<ClassroomStatus>("classroom_status", new { }, _life.Token);
                if (snapshot is null) throw new JsonException();
                Display(snapshot, localId);
            }
            catch (OperationCanceledException) { _status.Text = L("请求超时。"); }
            catch (Exception e) when (e is JsonException or HttpRequestException or BackendException or SessionExpiredException)
            { _status.Text = e.Message; }
            finally { refresh.IsEnabled = true; }
        }
        refresh.Click += async (_, _) => await Load();
        Opened += async (_, _) => await Load();
    }

    internal void Display(ClassroomStatus snapshot, string? localId)
    {
        _branches.Children.Clear();
        var rooms = snapshot.Classrooms ?? [];
        _status.Text = L("服务器快照 {0} · 在线 {1} · 已绑定 {2} · 教室 {3}",
            snapshot.ServerNow.ToLocalTime().ToString("g"), rooms.Count(r => r.Connected),
            rooms.Count(r => r.DeviceId != null), rooms.Length);
        var ordered = rooms.OrderByDescending(r => r.Connected).ThenByDescending(r => r.DeviceId != null).ToArray();
        foreach (var room in ordered)
        {
            var state = Label(room.DeviceId is null ? L("未绑定") : room.Connected ? L("在线") : L("离线"));
            state.Foreground = Brush.Parse(room.Connected ? "#126945" : "#66645F");
            var seen = DateTimeOffset.TryParse(room.LastSeenAt, out var time)
                ? L("最后在线 {0}", time.ToLocalTime().ToString("g")) : "—";
            var device = room.DeviceName ?? room.DeviceId ?? "—";
            if (localId != null && room.DeviceId == localId) device += " · " + L("本机设备");
            var branch = new Grid { ColumnDefinitions = new("32,*") };
            var stroke = Brush.Parse("#9CACA8");
            branch.Children.Add(new Border { Width = 1, Background = stroke, Margin = new Thickness(0, -3),
                Height = ReferenceEquals(room, ordered[^1]) ? 24 : double.NaN,
                VerticalAlignment = ReferenceEquals(room, ordered[^1]) ? VerticalAlignment.Top : VerticalAlignment.Stretch });
            branch.Children.Add(new Border { Height = 1, Background = stroke, Margin = new Thickness(16, 0, 0, 0) });
            var node = new Border
            {
                Background = Brushes.White, Padding = new Thickness(10, 3), MinHeight = 42,
                BorderBrush = stroke, BorderThickness = new Thickness(1, 0, 0, 0),
                Child = Row("80,80,*,1.2*", Label(room.Id), state, Label(device), Label(seen))
            };
            Grid.SetColumn(node, 1);
            branch.Children.Add(node);
            _branches.Children.Add(branch);
        }
    }

    private static TextBlock Label(string text, int size = 14) => new()
    {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 5)
    };

    private static Border Node(string title, string detail) => new()
    {
        Background = Brushes.White, BorderBrush = Brush.Parse("#D9D7D2"), BorderThickness = new Thickness(1),
        Padding = new Thickness(12), CornerRadius = new CornerRadius(6),
        Child = new StackPanel { Children = { Label(title, 17), Label(detail, 12) } }
    };

    private static Grid Row(string columns, params Control[] cells)
    {
        var grid = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = 10 };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }
}
