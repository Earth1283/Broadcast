using static Broadcast.Core.RelayText;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Broadcast.Core;
using ClassSchedule.Core;
using ClassSchedule.Views;

namespace ClassSchedule;

internal sealed partial class PreferencesWindow
{
    private WidgetCard? sampleWidget;
    private readonly WidgetCard desktopWidget = new();
    private readonly ScheduleGridView sampleGrid = new();
    private static readonly DateTime Moment = new(2026, 10, 20, 10, 45, 0);

    private ScheduleData Examples()
    {
        var data = new ScheduleData { Settings = new Settings { TermStart = Moment.AddDays(-2), TermEnd = Moment.AddDays(6) } };
        data.Settings.KeepPreferencesFrom(options);
        foreach (var (title, minutes) in new[] { (L("语文"), 510), (L("英语"), 570), (L("数学"), 630), (L("物理"), 685), (L("美术"), 780), (L("体育"), 845) })
        {
            var course = new Course { Code = title, Name = title, Color = CoursePalette.ForIndex(data.Courses.Count) };
            data.Courses.Add(course);
            var start = TimeSpan.FromMinutes(minutes);
            data.Sessions.Add(new ClassSession { CourseId = course.Id, Kind = "", Start = start, End = start.Add(TimeSpan.FromMinutes(40)),
                Days = [DayOfWeek.Tuesday, minutes % 3 == 0 ? DayOfWeek.Monday : DayOfWeek.Wednesday, minutes % 2 == 0 ? DayOfWeek.Friday : DayOfWeek.Thursday],
                Location = TimeText.Range(start, start.Add(TimeSpan.FromMinutes(40))) });
        }
        return data;
    }

    private void RefreshPreview()
    {
        TimeText.Use24Hour = options.Use24Hour;
        caption.Text = L("实时预览");
        footerStatus.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Ink3");
        footerStatus.Text = L("仅影响此 Windows 账户，不会更改学校发布的内容。");
        if (stage.Child is Viewbox previous)
        {
            if (sampleWidget is not null && previous.Child is Grid parent && parent.Children.Contains(sampleWidget))
                parent.Children.Remove(sampleWidget);
            previous.Child = null;
        }
        if (desktopWidget.Parent is Grid desktop) desktop.Children.Remove(desktopWidget);
        stage.Child = null;
        stage.SetResourceReference(Border.BackgroundProperty, "Brush.S3");
        var preview = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(14), IsHitTestVisible = false };
        stage.Child = preview;
        switch (page)
        {
            case 0:
            case 1:
                preview.IsHitTestVisible = true;
                preview.Child = Desktop();
                hint.Text = L("可自由拖动课表预览。便签、倒数日和计时器可在真实桌面上自由拖动。");
                break;
            case 2:
                sampleWidget ??= new();
                sampleWidget.Apply(options);
                sampleWidget.Refresh(Examples(), Moment);
                // Keep a constant reference frame so scale changes remain visible.
                preview.Child = new Grid { Width = 510, Height = 680, Children = { sampleWidget } };
                hint.Text = options.WidgetEnabled ? L("示例课表。拖动真实小组件即可移动，右键可吸附到屏幕四角。") : L("小组件已关闭。此处仍可预览外观。");
                break;
            case 3:
                var days = options.DefaultView == "Day" ? new[] { Moment.Date } :
                    Enumerable.Range(0, options.Weekends == "Always" ? 7 : 5).Select(i => Moment.Date.AddDays(i - 1)).ToArray();
                sampleGrid.Width = days.Length == 1 ? 540 : 1050;
                sampleGrid.Height = 840;
                sampleGrid.Render(Examples(), days, Moment, null, false);
                preview.Child = sampleGrid;
                stage.SetResourceReference(Border.BackgroundProperty, "Brush.S1");
                hint.Text = L("示例课程，不会改动学校课表。有调课的周末始终显示。");
                break;
            case AlertStylePage:
                preview.Child = AlertSample();
                hint.Text = L("示例为提醒语气。全屏与横幅分别展示，长消息会缩小字号。");
                break;
            case PrivacyPage:
                var review = ReviewSample();
                var sharing = Tile(L("默认选项：{0}", PreviewPreferences.Label(privacyMode)),
                    "#FFFFFF", "#142034", 25, 460);
                sharing.HorizontalAlignment = HorizontalAlignment.Center;
                sharing.VerticalAlignment = VerticalAlignment.Center;
                review.Children.Add(sharing);
                preview.Child = review;
                hint.Text = L("广播示例仅供预览。停止屏幕共享后，教师端可能仍显示上一次上传的画面。");
                break;
            case LanguagePage:
                preview.Child = Tile(In(draftLanguage, "暂无桌面内容") + "\n\n" + In(draftLanguage, "今天没有课程"),
                    "#FFFFFF", "#142034", 30, 520);
                hint.Text = L("示例文字");
                break;
            default:
                var quiet = draft.QuietUntil > DateTimeOffset.Now;
                var muted = quiet || draft.Volume == 0 || draft.RepeatLimit == 0;
                preview.Child = Tile(quiet ? L("静音至 {0:HH:mm}", draft.QuietUntil!.Value.ToLocalTime()) :
                    muted ? L("仅显示文字") : L("音量 {0}%，最多 {1} 次", draft.Volume, draft.RepeatLimit), "#FFFFFF", "#142034", 22, 420);
                hint.Text = L("仅影响新广播的朗读。临时静音期间仍显示文字，不会发送已播放回执。");
                break;
        }
    }

    private static Border Tile(string text, string fill, string ink, double size, double width)
    {
        var body = new TextBlock { Text = text, FontSize = size, Foreground = Paint(ink),
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        return new Border { Background = Paint(fill), CornerRadius = new CornerRadius(14),
            Width = width, Padding = new Thickness(14), Child = body };
    }
    private static SolidColorBrush Paint(string value) => new((Color)ColorConverter.ConvertFromString(value));

    private FrameworkElement Desktop()
    {
        var canvas = new Grid { Width = 1120, Height = 760, ClipToBounds = true };
        var gap = draft.Gap;
        var same = draft.ShowDays && draft.DaysCorner.EndsWith('L') == draft.NotesCorner.EndsWith('L');
        void Dock(FrameworkElement tile, string corner, int inset, bool days = false, bool widget = false)
        {
            tile.HorizontalAlignment = corner.EndsWith('L') ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            tile.VerticalAlignment = corner.StartsWith('T') ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            var margin = widget ? draft.Margin - WidgetCard.GutterFor(options) : draft.Margin;
            tile.Margin = new Thickness(margin + inset, margin, margin + inset, margin);
            if (!widget) tile.Opacity = Math.Clamp(draft.Opacity / 100d, .55, 1);
            tile.Cursor = System.Windows.Input.Cursors.SizeAll;
            Point origin = default;
            var offset = new TranslateTransform();
            tile.RenderTransform = offset;
            tile.LostMouseCapture += (_, _) =>
            {
                offset.X = offset.Y = 0;
                Panel.SetZIndex(tile, 0);
            };
            tile.MouseLeftButtonDown += (_, e) =>
            {
                origin = e.GetPosition(canvas);
                tile.CaptureMouse();
            };
            tile.MouseMove += (_, e) =>
            {
                if (!tile.IsMouseCaptured) return;
                var delta = e.GetPosition(canvas) - origin;
                offset.X = delta.X;
                offset.Y = delta.Y;
                Panel.SetZIndex(tile, 1);
            };
            tile.MouseLeftButtonUp += (_, e) =>
            {
                if (!tile.IsMouseCaptured) return;
                var end = e.GetPosition(canvas);
                var dropped = tile.TranslatePoint(new Point(), canvas);
                tile.ReleaseMouseCapture();
                if ((end - origin).Length < 4) return;
                if (widget)
                {
                    var work = SystemParameters.WorkArea;
                    var x = Math.Clamp(dropped.X, 0, Math.Max(0, canvas.Width - tile.ActualWidth));
                    var y = Math.Clamp(dropped.Y, 0, Math.Max(0, canvas.Height - tile.ActualHeight));
                    options.WidgetLeft = work.Left + x / canvas.Width * work.Width;
                    options.WidgetTop = work.Top + y / canvas.Height * work.Height;
                    draft = draft with { WidgetCorner = "free" };
                }
                else
                {
                    var target = (end.Y < canvas.Height / 2 ? "T" : "B") + (end.X < canvas.Width / 2 ? "L" : "R");
                    draft = days ? draft with { DaysCorner = target } : draft with { NotesCorner = target };
                }
                SelectPage();
            };
            canvas.Children.Add(tile);
        }
        if (draft.ShowBoards && page == 1)
        {
            var board = Tile(L("今日公告\n\n周五下午举行校园运动会"), "#FFFFFF", "#1F2937", 28, 11.2 * draft.BoardSize);
            board.Height = draft.BoardSize * 7.6;
            canvas.Children.Add(board);
        }
        if (options.WidgetEnabled)
        {
            desktopWidget.Apply(options);
            desktopWidget.Refresh(Examples(), Moment);
            var holder = new Grid { Children = { desktopWidget } };
            Dock(holder, draft.WidgetCorner == "free" ? "TL" : draft.WidgetCorner, 0, widget: true);
            if (draft.WidgetCorner == "free")
            {
                var work = SystemParameters.WorkArea;
                holder.Margin = new Thickness(
                    Math.Clamp(((options.WidgetLeft ?? work.Left + 12) - work.Left) / work.Width * canvas.Width, 0, canvas.Width - WidgetCard.WidthFor(options)),
                    Math.Clamp(((options.WidgetTop ?? work.Top + 12) - work.Top) / work.Height * canvas.Height, 0, canvas.Height - 100), 0, 0);
            }
        }
        if (draft.ShowDays) Dock(Tile(L("距离运动会\n12 天"), "#181A1E", "#FFFFFF", 32, 216), draft.DaysCorner, 0, true);
        var column = new StackPanel();
        var cards = new List<Border>();
        if (draft.ShowBirthdays) cards.Add(Tile(L("小林，生日快乐"), "#FFE5EE", "#78274A", 21, 256));
        if (draft.ShowRosters) cards.Add(Tile(L("今日值日\n小陈、小李"), "#E0EDFF", "#1C416F", 21, 256));
        if (draft.ShowNotes)
        {
            var size = draft.NoteSize == 0 ? 20 : draft.NoteSize;
            var notes = new[] { Tile(L("带好水杯和运动鞋"), "#FFF1A8", "#1F2937", size, 256),
                Tile(L("放学前交作业"), "#D2F0DC", "#1F2937", size, 256) };
            cards.AddRange(draft.NewestFirst ? notes.Reverse() : notes);
        }
        if (draft.ShowTimer)
        {
            var timer = Tile(L("距离下课\n12:30"), "#181A1E", "#FFFFFF", 36, 256);
            if (draft.NotesCorner.StartsWith('T')) cards.Insert(0, timer); else cards.Add(timer);
        }
        foreach (var card in cards)
        {
            if (column.Children.Count > 0) card.Margin = new Thickness(0, gap, 0, 0);
            column.Children.Add(card);
        }
        Dock(column, draft.NotesCorner, same ? 216 + gap : 0);
        return canvas;
    }

    private Grid ReviewSample()
    {
        var grid = new Grid { Width = 960, Height = 540 };
        foreach (var (name, banner, side) in new[] { (L("横幅"), true, HorizontalAlignment.Left),
            (L("全屏广播"), false, HorizontalAlignment.Right) })
        {
            var seconds = draft.ReviewSeconds(banner);
            var text = seconds == 0 ? L("直接显示") : L("{0} 秒后显示原文", seconds);
            if (seconds > 0 && draft.CancelInReview) text += L("，可取消显示");
            var tile = Tile(L("{0}（王老师）\n\n请带好课本到报告厅集合\n\n{1}", name, text), "#FFFFFF", "#142034", 24, 430);
            tile.VerticalAlignment = draft.ReviewTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            tile.HorizontalAlignment = side;
            grid.Children.Add(tile);
        }
        return grid;
    }

    private FrameworkElement AlertSample()
    {
        var stack = new StackPanel { Width = 900 };
        var fill = draft.LightAlerts ? "#F8FAFD" : "#181A1E";
        var ink = draft.LightAlerts ? draft.EmotionColors ? "#964400" : "#142034" : draft.EmotionColors ? "#FFC078" : "#FFFFFF";
        var prefix = draft.Emoji ? "⚠  " : "";
        var full = Tile(L("王老师 发布\n\n{0}下午三点集合", prefix), fill, ink, draft.TextScale * .82, 900);
        full.Height = 460;
        var banner = Tile(prefix + L("请各班班长到大厅领取材料"), fill, ink, draft.BannerSize, 900);
        banner.MinHeight = Math.Clamp(draft.BannerHeight, 100, 180);
        banner.Opacity = Math.Clamp(draft.BannerOpacity, 70, 100) / 100d;
        ((TextBlock)banner.Child).TextAlignment = draft.CenterBanner ? TextAlignment.Center : TextAlignment.Left;
        foreach (var tile in new[] { full, banner })
        {
            var label = (TextBlock)tile.Child;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.FontWeight = draft.Bold ? FontWeights.Bold : FontWeights.Medium;
            tile.Margin = new Thickness(0, 8, 0, 8);
        }
        stack.Children.Add(draft.BannerPosition == "bottom" ? full : banner);
        stack.Children.Add(draft.BannerPosition == "bottom" ? banner : full);
        return stack;
    }
}
