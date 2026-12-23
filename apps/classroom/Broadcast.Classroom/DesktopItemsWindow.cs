using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Broadcast.Classroom;

internal sealed class DesktopItemsWindow : Window
{
    public DesktopItemsWindow(StateDisplay screen, Action settings)
    {
        Title = L("Campus Relay — 管理桌面内容");
        Width = 640; Height = 700; MinWidth = 380; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = ClassroomWindow.Font;
        Background = Brush.Parse("#F5F8FD");
        var list = new StackPanel { Spacing = 16 };
        var restore = new Button { Content = L("恢复所有单项"), CornerRadius = new(10) };
        var layout = new Button { Content = L("布局与显示设置"), CornerRadius = new(10),
            Background = Brush.Parse("#175CED"), Foreground = Brushes.White };
        var header = new StackPanel { Spacing = 16, Margin = new Thickness(0,0,0,16), Children =
        {
            new TextBlock { Text = L("管理桌面内容"), FontSize = 24, FontWeight = FontWeight.Bold },
            new TextBlock { Text = L("拖动桌面卡片可移动位置，右键可恢复角落。取消勾选可临时隐藏，便签可临时置顶排序。"), TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#526078") },
            new WrapPanel { ItemSpacing = 12, LineSpacing = 10, Children = { restore, layout } },
        }};
        DockPanel.SetDock(header, Dock.Top);
        Content = new DockPanel { Margin = new Thickness(24), Children = { header, new ScrollViewer { Content = list } } };
        layout.Click += (_, _) => settings();
        restore.Click += (_, _) => { screen.RestoreItems(); Render(); };
        screen.ItemsChanged += Render;
        Closed += (_, _) => screen.ItemsChanged -= Render;
        Render();
        void Render()
        {
            list.Children.Clear();
            restore.IsEnabled = screen.FirstNote is not null || screen.Items.Any(i => screen.IsHidden(i.Id));
            foreach (var item in screen.Items.OrderByDescending(i => i.Id == screen.FirstNote))
            {
                var kind = item.Kind switch { "board" => L("公告"), "note" => item.Content.Duty ? L("值日") : L("便签"),
                    _ => item.Content.Date is null ? L("计时器") : L("倒数日") };
                var text = item.Content.Title ?? item.Content.Label ?? item.Content.Text ?? item.Content.Date ?? "";
                var enabled = new CheckBox { IsChecked = !screen.IsHidden(item.Id), Content = new TextBlock
                    { Text = L("{0}（{1}）\n{2}", kind, item.TeacherName, text), TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis } };
                enabled.Click += (_, _) =>
                {
                    screen.HideItem(item.Id, enabled.IsChecked != true);
                    restore.IsEnabled = screen.FirstNote is not null || screen.Items.Any(i => screen.IsHidden(i.Id));
                };
                var row = new DockPanel();
                if (item.Kind == "note")
                {
                    var pin = new Button { Content = screen.FirstNote == item.Id ? L("取消优先") : L("排在最前"),
                        Background = Brush.Parse("#E8F0FF"), Foreground = Brush.Parse("#154DA9"),
                        VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(8) };
                    pin.Click += (_, _) => screen.PinNote(item.Id);
                    DockPanel.SetDock(pin, Dock.Right);
                    row.Children.Add(pin);
                }
                row.Children.Add(enabled);
                list.Children.Add(new Border { Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(20), Child = row });
            }
            if (list.Children.Count == 0) list.Children.Add(new Border
            {
                Background = Brushes.White, CornerRadius = new CornerRadius(12), Padding = new Thickness(24),
                Child = new StackPanel { Spacing = 8, Children =
                {
                    new TextBlock { Text = L("暂无桌面内容"), FontSize = 19, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = L("收到公告、便签或计时器后，这里会自动更新。你可以先打开「布局与显示设置」预览桌面效果。"),
                        TextWrapping = TextWrapping.Wrap, Foreground = Brush.Parse("#526078") },
                }}
            });
        }
    }
}
