using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Broadcast.Classroom;

internal sealed class StatusWindow : Window
{
    public StatusWindow(Func<(string Connection, bool Online)> connection,
        Func<IEnumerable<(string Label, string Value)>> details, Action settings)
    {
        Title = "Campus Relay — " + L("状态");
        Width = 660; Height = 710; MinWidth = 420; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = ClassroomWindow.Font;
        Background = Brush.Parse("#F5F8FD");
        Foreground = Brush.Parse("#142034");
        var heading = Text("", 26);
        heading.FontWeight = FontWeight.Bold;
        var stamp = Text("", 14);
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(32, 24), Children = { heading, stamp } };
        var rows = new StackPanel();
        var fields = new List<(TextBlock Key, TextBlock Detail)>();
        var open = new Button { Content = L("打开设置"), Padding = new Thickness(20, 10),
            Background = Brush.Parse("#175CED"), Foreground = Brushes.White, CornerRadius = new(10),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(32, 18) };
        open.Click += (_, _) => settings();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(open, Dock.Bottom);
        Content = new DockPanel { Children = { header, open, new ScrollViewer { Content = rows } } };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) => Refresh();
        Opened += (_, _) => { Refresh(); timer.Start(); };
        Closed += (_, _) => timer.Stop();

        void Refresh()
        {
            Title = "Campus Relay — " + L("状态");
            open.Content = L("打开设置");
            var (summary, online) = connection();
            heading.Text = summary;
            heading.Foreground = Brush.Parse(online ? "#126B50" : "#96540B");
            stamp.Text = L("本机状态 · 每 3 秒更新 · {0:HH:mm:ss}", DateTime.Now);
            int index = 0;
            foreach (var (label, value) in details())
            {
                if (index == rows.Children.Count)
                {
                    var key = Text("", 15);
                    key.Foreground = Brush.Parse("#526078");
                    var detail = Text("", 15);
                    detail.FontWeight = FontWeight.SemiBold;
                    fields.Add((key, detail));
                    Grid.SetColumn(detail, 1);
                    var grid = new Grid { ColumnDefinitions = new("2*,3*"), ColumnSpacing = 16, Children = { key, detail } };
                    rows.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(32, 15),
                        BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brush.Parse("#DFE6F1"), Child = grid });
                }
                fields[index].Key.Text = label;
                fields[index].Detail.Text = value;
                index++;
            }
            while (fields.Count > index)
            {
                fields.RemoveAt(index);
                rows.Children.RemoveAt(index);
            }
        }

        static TextBlock Text(string text, int size) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
    }
}
