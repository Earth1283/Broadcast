using static Broadcast.Core.RelayText;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Broadcast.Core;

namespace Broadcast.Classroom;

internal sealed class ReviewWindow : ClassroomWindow
{
    private readonly TaskCompletionSource<string?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Stopwatch _idle = new();
    private readonly Delivery _alert;
    private readonly int _seconds;
    private readonly Button _cancel;
    private readonly ServerClock _clock;
    private readonly TextBlock _status = new() { FontSize = 14, Foreground = Brush.Parse("#45546D") };
    private readonly ProgressBar _progress = new() { Height = 4, Maximum = 15, Value = 15, Foreground = Brush.Parse("#175CD3") };
    internal TextBox Message { get; }
    internal Task<string?> Answer => _answer.Task;

    public ReviewWindow(Delivery alert, ServerClock clock, RelayProfile? settings = null)
    {
        _alert = alert; _clock = clock;
        settings ??= new();
        _seconds = settings.ReviewSeconds(alert);
        _progress.Maximum = Math.Max(1, _seconds);
        var banner = alert.Style == "banner";
        Title = banner ? L("横幅预告") : L("广播预告");
        Width = 428; Height = 286;
        ShowInTaskbar = false; CanResize = false; Topmost = true;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Font;
        Background = Brushes.White;
        if (Screens.Primary is { } screen)
        {
            var area = screen.WorkingArea;
            var inset = (int)(20 * screen.Scaling);
            Position = new PixelPoint(banner ? area.X + inset : area.Right - (int)(Width * screen.Scaling) - inset,
                settings.ReviewTop ? area.Y + inset : area.Bottom - (int)(Height * screen.Scaling) - inset);
        }
        var author = new TextBlock
        {
            Text = alert.TeacherName, FontSize = 14, MaxWidth = 140, Margin = new Thickness(12, 0, 0, 0),
            Foreground = _status.Foreground, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        DockPanel.SetDock(author, Dock.Right);
        var title = new DockPanel
        {
            Children =
            {
                author, new TextBlock
                {
                    Text = Title, FontSize = 19, FontWeight = FontWeight.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        Message = new TextBox { Text = alert.Body, IsReadOnly = true, AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, FontSize = 17, Height = 100, CornerRadius = new CornerRadius(8) };
        _cancel = Action(L("取消显示"));
        var edit = Action(L("修改"));
        var show = Action(L("立即显示"));
        show.Background = Brush.Parse("#175CD3"); show.Foreground = Brushes.White;
        _cancel.Click += (_, _) => { if (_cancel.IsVisible) _answer.TrySetResult(null); };
        edit.Click += (_, _) =>
        {
            Message.IsReadOnly = !Message.IsReadOnly;
            Message.Text = alert.Body;
            edit.Content = Message.IsReadOnly ? L("修改") : L("还原");
            show.Content = Message.IsReadOnly ? L("立即显示") : L("确认修改");
            if (!Message.IsReadOnly) { Activate(); Message.Focus(); }
            Reset();
        };
        show.Click += (_, _) => _answer.TrySetResult(Message.Text);
        Message.TextChanged += (_, _) =>
        {
            if (Message.IsReadOnly) return;
            Reset();
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { _cancel, edit, show } };
        Content = new Border { BorderBrush = Brush.Parse("#D5DFED"), BorderThickness = new Thickness(1),
            Padding = new Thickness(20), Child = new StackPanel { Spacing = 11,
                Children = { title, _progress, Message, _status, actions } } };
        ApplyPrivacy(settings);
        _timer.Tick += (_, _) => Tick(_idle.Elapsed);
        Opened += (_, _) => { Reset(); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); _answer.TrySetCanceled(); };

        Button Action(string label) => new() { Content = label, Height = 40, FontSize = 15,
            Padding = new Thickness(16, 6), CornerRadius = new CornerRadius(8) };
        void Reset()
        {
            _idle.Restart();
            Tick(TimeSpan.Zero);
            show.IsEnabled = Message.IsReadOnly || (!string.IsNullOrWhiteSpace(Message.Text) &&
                Message.Text.EnumerateRunes().Count() <= (banner ? 80 : 200));
        }
    }

    internal void ApplyPrivacy(RelayProfile settings)
    {
        _cancel.IsVisible = settings.CancelInReview;
        if (settings.ReviewSeconds(_alert) == 0) _answer.TrySetResult(_alert.Body);
    }

    internal void Tick(TimeSpan elapsed)
    {
        var left = Math.Max(0, _seconds - elapsed.TotalSeconds);
        var valid = Math.Max(0, (_alert.ExpiresAt - _clock.Now).TotalSeconds);
        _progress.Value = Math.Min(left, valid);
        var limit = _alert.Style == "banner" ? 80 : 200;
        var hint = Message.IsReadOnly ? "" : L("本地修改 {0}/{1}。", Message.Text?.EnumerateRunes().Count(), limit);
        _status.Text = valid <= left ? L("{0}{1} 秒后过期", hint, Math.Ceiling(valid)) :
            L("{0}{1} 秒后自动显示原文", hint, Math.Ceiling(left));
        if (left <= 0) _answer.TrySetResult(_alert.Body);
    }
}

internal sealed class BroadcastReview(ServerClock clock, Func<RelayProfile>? preferences = null)
{
    private readonly HashSet<ReviewWindow> _open = [];

    public async Task<string?> AskAsync(Delivery alert, CancellationToken ct)
    {
        var window = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ct.ThrowIfCancellationRequested();
            var settings = preferences?.Invoke() ?? RelayProfile.Load();
            if (settings.ReviewSeconds(alert) == 0) return null;
            var prompt = new ReviewWindow(alert, clock, settings);
            WindowLayer.ShowPassive(prompt);
            _open.Add(prompt);
            return prompt;
        });
        if (window is null) return alert.Body;
        try { return await window.Answer.WaitAsync(ct); }
        finally
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _open.Remove(window);
                window.Dismiss();
            });
        }
    }

    public void ApplyPrivacy(RelayProfile settings)
    {
        foreach (var window in _open) window.ApplyPrivacy(settings);
    }
}
