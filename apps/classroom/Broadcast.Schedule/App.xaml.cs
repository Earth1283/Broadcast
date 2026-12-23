using static Broadcast.Core.RelayText;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Broadcast.Core;
using ClassSchedule.Core;
using ClassSchedule.Views;

namespace ClassSchedule;

public partial class App : Application
{
    private RelayProfile profile = RelayProfile.Load();
    private PreferencesWindow? editor;
    private StreamWriter? output;
    private PreviewMode? privacyMode;
    internal static Settings Defaults() => new() { WidgetEnabled = true, WidgetShowClock = true,
        Use24Hour = true, CardDetail = "Room", Weekends = "Always" };
    private readonly ScheduleData data = new();
    private Window? weekWindow;
    private ScheduleGridView grid = null!;
    private TextBlock info = null!;
    private WrapPanel toolbar = null!;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private TodayWidget? widget;
    private WidgetCard widgetCard = null!;
    private Border widgetNotice = null!;
    private Border body = null!;
    private ScheduleSnapshot? snapshot;
    private DaySchedule[] week => snapshot?.Days ?? [];
    private bool offline;
    private DateOnly widgetDate;
    private bool closing;
    private bool dayOnly;
    private Settings Options => data.Settings;

    protected override void OnStartup(StartupEventArgs e)
    {
        UseLanguage(LoadLanguage());
        base.OnStartup(e);
        try { data.Settings = profile.Schedule?.Deserialize<Settings>() ?? Defaults(); }
        catch (JsonException) { data.Settings = Defaults(); }
        ApplyAppearance();
        if (e.Args.Contains("--settings"))
        {
            OpenSettings(true);
            return;
        }
        output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        timer.Tick += (_, _) =>
        {
            var dateChanged = widgetDate != DateOnly.FromDateTime(DateTime.Today);
            if (dateChanged) ApplyWidget();
            if (weekWindow is { IsVisible: true } && (dateChanged || body.Child == grid)) Render();
        };
        timer.Start();
        _ = ReadAsync();
    }

    private Window CreateWeekWindow()
    {
        info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 6, 16, 10) };
        toolbar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16) };
        grid = new ScheduleGridView();
        body = new Border();
        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(info, Dock.Bottom);
        info.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Ink2");
        root.Children.Add(toolbar);
        root.Children.Add(info);
        grid.PreviewMouseLeftButtonDown += (_, args) => args.Handled = true;
        root.Children.Add(body);
        var window = new Window
        {
            Title = L("Campus Relay — 本周课表"), Content = root, Width = Math.Min(1200, SystemParameters.WorkArea.Width),
            Height = Math.Min(820, SystemParameters.WorkArea.Height), MinWidth = 780, MinHeight = 440,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        window.SetResourceReference(Window.BackgroundProperty, "Brush.Canvas");
        window.Closing += (_, args) => { if (!closing) { args.Cancel = true; window.Hide(); } };
        MainWindow = window;
        return window;
    }

    private TodayWidget CreateWidget()
    {
        var window = new TodayWidget(data);
        widgetCard = (WidgetCard)window.Content;
        window.Content = null;
        widgetNotice = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(16) };
        widgetNotice.SetResourceReference(Border.BackgroundProperty, "Brush.S2");
        window.Content = new Grid { Children = { widgetCard, widgetNotice } };
        window.OpenRequested += Open;
        window.PreferencesEdited += Commit;
        window.HideRequested += HideWidget;
        window.QuitRequested += HideWidget;
        window.Moved += () =>
        {
            Options.WidgetLeft = window.Left;
            Options.WidgetTop = window.Top;
            profile = profile with { WidgetCorner = "free" };
            Save();
        };
        return window;
    }

    private async Task ReadAsync()
    {
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            while (await Task.Run(() => input.ReadLine()) is { } line)
            {
                if (line == "open") Open();
                else if (line == "settings") _ = Dispatcher.InvokeAsync(() => OpenSettings());
                else if (line == "language-changed") ReloadLanguage();
                else if (line.StartsWith("privacy-default ", StringComparison.Ordinal))
                {
                    privacyMode = Enum.TryParse<PreviewMode>(line["privacy-default ".Length..], out var mode) ? mode : null;
                    editor?.UpdatePrivacy(privacyMode);
                }
                else if (line is "online" or "offline")
                {
                    if (offline == (line == "offline")) continue;
                    offline = line == "offline";
                    Render();
                }
                else
                {
                    snapshot = JsonSerializer.Deserialize<ScheduleSnapshot>(line);
                    LoadWeek();
                }
            }
        }
        finally { closing = true; Shutdown(); }
    }

    private void Open()
    {
        var window = weekWindow ??= CreateWeekWindow();
        window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        Controls();
        Render();
    }

    private void LoadWeek()
    {
        data.Courses.Clear();
        data.Sessions.Clear();
        var monday = ScheduleQueries.WeekStart(DateTime.Today);
        Options.TermStart = monday;
        Options.TermEnd = monday.AddDays(6);
        foreach (var day in week)
        foreach (var lesson in day.Lessons)
        {
            if (lesson is not { Start: { } start, End: { } end } || end <= start) continue;
            var course = data.FindCourseByCode(lesson.Name);
            if (course is null)
            {
                course = new Course { Name = lesson.Name, Code = lesson.Name,
                    Color = lesson.Rest ? "Slate" : CoursePalette.ForIndex(data.Courses.Count) };
                data.Courses.Add(course);
            }
            data.Sessions.Add(new ClassSession { CourseId = course.Id, Kind = "", Days = [day.Date.DayOfWeek],
                Start = start.ToTimeSpan(), End = end.ToTimeSpan(), Location = TimeText.Range(start.ToTimeSpan(), end.ToTimeSpan()) });
        }
        ApplyWidget();
        Render();
    }

    private void Render()
    {
        if (weekWindow is not { IsVisible: true }) return;
        var now = DateTime.Now;
        var today = DateOnly.FromDateTime(now);
        var view = ScheduleSnapshot.View(snapshot, today, dayOnly, offline);
        info.Text = offline && snapshot is not null
            ? L("连接中断，正在重连。当前显示上次同步结果。")
            : L("课表由学校同步。小组件设置仅保存在此电脑。");
        if (view != ScheduleView.Grid)
        {
            if (body.Child == grid) grid.Release();
            body.Child = ScheduleEmptyState.Build(view, week, today, dayOnly,
                () => { dayOnly = false; Controls(); Render(); }, () => OpenSettings(initialPage: 3));
            return;
        }
        body.Child = grid;
        var dates = dayOnly ? new[] { now.Date } : Enumerable.Range(0, 7).Select(i => Options.TermStart.AddDays(i))
            .Where(d => Options.Weekends == "Always" || d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
                || week.Any(day => day.Date == DateOnly.FromDateTime(d))).ToArray();
        grid.Render(data, dates, now, null, true);
        var untimed = week.Where(d => dates.Contains(d.Date.ToDateTime(TimeOnly.MinValue)))
            .SelectMany(d => d.Lessons.Where(l => !ScheduleSnapshot.Timed(l))
                .Select(l => $"{d.Date:M/d}  {l.Name}")).ToArray();
        if (untimed.Length > 0) info.Text += L("\n未安排时间   ") + string.Join(L("、"), untimed);
    }

    private void Controls()
    {
        if (weekWindow is not { IsVisible: true }) return;
        toolbar.Children.Clear();
        var title = Ui.Heading(dayOnly ? L("今日课表") : L("本周课表"), 22);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 24, 0);
        toolbar.Children.Add(title);
        void Add(string label, Action click, bool primary = false)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0) };
            button.SetResourceReference(FrameworkElement.StyleProperty, primary ? "BtnPrimary" : "BtnSecondary");
            button.Click += (_, _) => click();
            toolbar.Children.Add(button);
        }
        Add(dayOnly ? L("本周") : L("今天"), () => { dayOnly = !dayOnly; Controls(); Render(); });
        Add(Options.WidgetEnabled ? L("隐藏小组件") : L("显示小组件"), () => { Options.WidgetEnabled = !Options.WidgetEnabled; Commit(); }, true);
        Add(Options.Theme == "Dark" ? L("浅色") : L("深色"), () =>
        {
            Options.Theme = Options.Theme == "Dark" ? "Light" : "Dark";
            ThemeManager.Apply(Options);
            Commit();
        });
        Add("−", () => Resize(-10));
        var size = Ui.Heading($"{Options.WidgetScale}%", 14);
        size.VerticalAlignment = VerticalAlignment.Center;
        size.Margin = new Thickness(4, 0, 10, 0);
        toolbar.Children.Add(size);
        Add("+", () => Resize(10));
        Add(L("个性化设置"), () => OpenSettings());
    }

    private void Resize(int delta) { Options.WidgetScale = Math.Clamp(Options.WidgetScale + delta, 80, 150); Commit(); }
    private void HideWidget() { Options.WidgetEnabled = false; Commit(); }
    private void Commit() { ApplyWidget(); Controls(); Save(); }

    private void ApplyWidget()
    {
        var today = widgetDate = DateOnly.FromDateTime(DateTime.Today);
        if (!Options.WidgetEnabled || snapshot is not { Available: true })
        {
            widget?.Stop();
            return;
        }
        var window = widget ??= CreateWidget();
        var view = ScheduleSnapshot.View(snapshot, today, true, offline);
        var showNotice = view is ScheduleView.Untimed or ScheduleView.EmptyWeek
            || (view == ScheduleView.EmptyDay && !Options.WidgetShowTomorrow);
        widgetCard.Visibility = showNotice ? Visibility.Collapsed : Visibility.Visible;
        widgetNotice.Visibility = showNotice ? Visibility.Visible : Visibility.Collapsed;
        if (showNotice)
        {
            var title = view switch
            {
                ScheduleView.EmptyWeek => L("本周没有课程"),
                ScheduleView.EmptyDay => L("今天没有课程"),
                _ => L("今日课程时间待定")
            };
            var detail = view == ScheduleView.Untimed
                ? string.Join(L("、"), week.Where(d => d.Date == today).SelectMany(d => d.Lessons).Select(l => l.Name))
                : L("双击查看本周课表");
            var scale = Options.WidgetScale / 100.0;
            var label = Ui.Text(detail, 13 * scale, "Brush.Ink3");
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 6, 0, 0);
            widgetNotice.Margin = new Thickness(WidgetCard.GutterFor(Options));
            widgetNotice.Child = new StackPanel { Children = { Ui.Heading(title, 17 * scale), label } };
        }
        window.Apply(Options);
        if (window.AutoHidden) return;
        if (Options.WidgetLeft is null) { window.Left = SystemParameters.WorkArea.Left + 12; window.Top = SystemParameters.WorkArea.Top + 12; }
        else window.PlaceFromSettings(Options);
        window.Show();
        window.UpdateLayout();
        if (profile.WidgetCorner is "TL" or "TR" or "BL" or "BR")
        {
            var work = SystemParameters.WorkArea;
            var margin = Math.Clamp(profile.Margin, 8, 64) - WidgetCard.GutterFor(Options);
            window.Left = profile.WidgetCorner.EndsWith('L') ? work.Left + margin :
                Math.Max(work.Left, work.Right - window.ActualWidth - margin);
            window.Top = profile.WidgetCorner.StartsWith('T') ? work.Top + margin :
                Math.Max(work.Top, work.Bottom - window.ActualHeight - margin);
        }
    }

    private void ReloadLanguage()
    {
        UseLanguage(LoadLanguage());
        if (weekWindow is not null) weekWindow.Title = L("Campus Relay — 本周课表");
        if (widget is not null) widget.Title = L("今日课表");
        ApplyWidget();
        Controls();
        Render();
    }

    private void ApplyAppearance()
    {
        ThemeManager.Apply(Options);
        TimeText.Use24Hour = Options.Use24Hour;
        Motion.Enabled = Options.AnimationsEnabled;
        dayOnly = Options.DefaultView == "Day";
    }

    private void OpenSettings(bool standalone = false, int initialPage = 0)
    {
        if (editor is not null) { if (editor.WindowState == WindowState.Minimized) editor.WindowState = WindowState.Normal; editor.Activate(); return; }
        editor = new PreferencesWindow(profile, Options, (updated, schedule, language) =>
        {
            var next = updated with { Schedule = JsonSerializer.SerializeToElement(schedule) };
            next.Save();
            profile = next;
            Options.KeepPreferencesFrom(schedule);
            ApplyAppearance();
            if (!standalone)
            {
                LoadWeek();
                Controls();
                output?.WriteLine("saved");
            }
            if (language is not null && language != Language)
            {
                SaveLanguage(language);
                if (standalone) UseLanguage(language);
                else ReloadLanguage();
                output?.WriteLine("language-changed");
            }
        }, initialPage, standalone ? null : privacyMode, standalone ? null : () => output?.WriteLine("privacy-open"));
        if (!standalone && weekWindow is { IsVisible: true } owner) editor.Owner = owner;
        editor.Closed += (_, _) =>
        {
            editor = null;
            if (standalone) Shutdown();
            else { ThemeManager.Apply(Options); TimeText.Use24Hour = Options.Use24Hour; }
        };
        editor.ShowDialog();
    }

    private void Save()
    {
        try
        {
            profile = profile with { Schedule = JsonSerializer.SerializeToElement(Options) };
            profile.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (weekWindow is not null) info.Text = L("无法保存小组件设置");
        }
    }
}
