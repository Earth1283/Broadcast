using static Broadcast.Core.RelayText;
using System.Windows;
using System.Windows.Controls;
using Broadcast.Core;

namespace ClassSchedule.Views;

// Adapted from ClassSchedule's EmptyState. Relay receives its timetable from the school.
internal static class ScheduleEmptyState
{
    public static UIElement Build(ScheduleView view, DaySchedule[] week, DateOnly today, bool dayOnly,
        Action showWeek, Action preview)
    {
        var (icon, title, hint) = view switch
        {
            ScheduleView.Connecting => ("Clock", L("正在同步课表"), L("正在等待学校的课表数据。同步完成后，课程会自动显示在这里。")),
            ScheduleView.Offline => ("Alert", L("连接中断，正在重连"), L("尚未收到课表。请检查校园网络，恢复连接后会自动同步。")),
            ScheduleView.Unavailable => ("Calendar", L("暂无可显示的课表"), L("学校可能尚未发布课表，或已关闭课表显示。如需确认，请联系老师。")),
            ScheduleView.EmptyWeek => ("Calendar", L("本周没有课程"), L("本周课表已同步。学校添加课程后，这里会自动更新。")),
            ScheduleView.EmptyDay => ("Calendar", L("今天没有课程"), L("本周其他日期有课程，可以查看完整课表。")),
            ScheduleView.Untimed => ("Clock", L("课程时间待定"), L("已收到课程，暂时没有可用的上课时间。时间同步后将自动显示在课表中。")),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };
        var column = new StackPanel { MaxWidth = 560, Margin = new Thickness(32, 40, 32, 40), VerticalAlignment = VerticalAlignment.Center };
        var mark = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28),
            HorizontalAlignment = HorizontalAlignment.Left, Child = new Icon("Icon." + icon, 26, "Brush.OnContainer") };
        mark.SetResourceReference(Border.BackgroundProperty, "Brush.Container");
        column.Children.Add(mark);
        var heading = Ui.Heading(title, 30);
        heading.Margin = new Thickness(0, 20, 0, 6);
        column.Children.Add(heading);
        column.Children.Add(Description(hint));

        if (view == ScheduleView.Untimed)
        {
            var rows = new StackPanel();
            foreach (var day in week.Where(d => (!dayOnly || d.Date == today) && d.Lessons.Length > 0))
                rows.Children.Add(Description($"{day.Date:M/d}    " + string.Join(L("、"), day.Lessons.Select(l => l.Name)), "Brush.Ink2"));
            var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 20, 0, 0), Child = rows };
            card.SetResourceReference(Border.BackgroundProperty, "Brush.S2");
            column.Children.Add(card);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0) };
        if (dayOnly && view is ScheduleView.EmptyDay or ScheduleView.Untimed)
        {
            var full = Ui.Button(L("查看本周课表"), "Icon.Calendar");
            full.Margin = new Thickness(0, 0, 8, 0);
            full.Click += (_, _) => showWeek();
            actions.Children.Add(full);
        }
        var sample = Ui.Button(L("预览课表示例"), "Icon.Grid", actions.Children.Count == 0 ? "BtnPrimary" : "BtnSecondary");
        sample.Click += (_, _) => preview();
        actions.Children.Add(sample);
        column.Children.Add(actions);
        return new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private static TextBlock Description(string text, string brush = "Brush.Ink3")
    {
        var label = Ui.Text(text, 14, brush);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        return label;
    }
}
