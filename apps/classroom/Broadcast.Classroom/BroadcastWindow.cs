using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Broadcast.Core;

namespace Broadcast.Classroom;

internal sealed class BroadcastWindow : ClassroomWindow
{
    private readonly TaskCompletionSource _closeRequested = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TextBlock Body { get; }
    internal TextBlock Emoji { get; }
    internal TextBlock Teacher { get; }
    internal Button CloseButton { get; }

    private readonly RelayProfile _style;
    public BroadcastWindow(Delivery delivery, RelayProfile? preferences = null)
    {
        SystemDecorations = SystemDecorations.None; WindowState = WindowState.FullScreen;
        Topmost = true; ShowInTaskbar = false; CanResize = false;
        _style = preferences ?? new();
        Background = _style.LightAlerts ? Brush.Parse("#F8FAFD") : Night;
        Cursor = new Cursor(StandardCursorType.None);
        var (emoji, foreground) = Style(delivery.Emotion, _style);
        Teacher = new TextBlock
        {
            Text = delivery.TeacherName + L(" 发布"), Foreground = _style.LightAlerts ? Night : Brush.Parse("#D6DEE9"),
            FontFamily = Font, FontSize = 24, FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
        };
        Emoji = new TextBlock
        {
            Text = emoji, IsVisible = emoji.Length > 0, FontSize = 52, TextAlignment = TextAlignment.Center,
            Foreground = foreground, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14),
        };
        Body = new TextBlock
        {
            Text = delivery.Body, Foreground = foreground, FontFamily = Font, FontWeight = _style.Bold ? FontWeight.Bold : FontWeight.Medium,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };
        CloseButton = new Button
        {
            Content = L("关闭"), IsVisible = false, CornerRadius = new CornerRadius(12), Width = 150, Height = 54, FontSize = 20, Padding = new Thickness(0),
            Background = Brushes.White, Foreground = Night, BorderBrush = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand), Margin = new Thickness(0, 20, 0, 0),
        };
        // The button keeps its colors when hovered, pressed or disabled instead of taking the theme's.
        CloseButton.Classes.Add("broadcast-close");
        foreach (var state in new[] { ":pointerover", ":pressed", ":disabled" })
            Styles.Add(new Style(x => x.OfType<Button>().Class("broadcast-close").Class(state).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, Brushes.White),
                    new Setter(ContentPresenter.BorderBrushProperty, Brushes.White),
                    new Setter(ContentPresenter.ForegroundProperty, Night),
                },
            });
        CloseButton.Click += (_, _) => { CloseButton.IsEnabled = false; _closeRequested.TrySetResult(); };
        var sender = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 16, HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                new Border
                {
                    Background = Brush.Parse("#30343B"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4),
                    Child = new TextBlock { Text = "Campus Relay", FontFamily = Font, FontSize = 18,
                        FontWeight = FontWeight.SemiBold, Foreground = Brush.Parse("#A8C7FA") },
                },
                Teacher,
            },
        };
        Teacher.VerticalAlignment = VerticalAlignment.Center;
        var message = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Emoji, Body } };
        Grid.SetRow(message, 1); Grid.SetRow(CloseButton, 2);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { sender, message, CloseButton } };
        Content = new Border { Padding = new Thickness(64, 48), Child = layout };
        SizeChanged += (_, _) => Fit();
        Opened += (_, _) => Fit();
        Closed += (_, _) => _closeRequested.TrySetResult();
    }

    internal static (string Emoji, IBrush Foreground) Style(string emotion, RelayProfile options)
    {
        var (icon, dark, light) = emotion switch
        {
            "happy" => ("😀", "#A8C7FA", "#1754A4"),
            "sad" => ("☹️", "#CDC5FA", "#594598"),
            "angry" => ("😡", "#FF9790", "#AE2828"),
            "warning" => ("⚠️", "#FFC078", "#964400"),
            _ => ("", "#FFFFFF", "#142034"),
        };
        if (!options.EmotionColors) (dark, light) = ("#FFFFFF", "#142034");
        return (options.Emoji ? icon : "", Brush.Parse(options.LightAlerts ? light : dark));
    }

    private void Fit()
    {
        var width = Math.Max(100, ClientSize.Width - 128);
        var reserved = 96 + 44 + (Emoji.IsVisible ? 92 : 0) + (CloseButton.IsVisible ? 74 : 0);
        var height = Math.Max(100, ClientSize.Height - reserved);
        double lo = 12, hi = Math.Min(150, height);
        while (hi - lo > .5)
        {
            var size = (lo + hi) / 2;
            Body.FontSize = size;
            Body.Measure(new Size(width, double.PositiveInfinity));
            if (Body.DesiredSize.Height <= height && Body.DesiredSize.Width <= width + 1) lo = size; else hi = size;
        }
        // A notch below the largest fit, so the text has room to breathe.
        Body.FontSize = lo * Math.Clamp(_style.TextScale, 60, 95) / 100d;
    }

    public void ShowCloseButton() { CloseButton.IsVisible = true; Cursor = new Cursor(StandardCursorType.Arrow); Fit(); }

    public Task WaitForCloseAsync(CancellationToken ct) => _closeRequested.Task.WaitAsync(ct);
}

internal sealed class BroadcastDisplay : IDisplay
{
    private BroadcastWindow? _window;
    internal BroadcastWindow? Current => _window;
    public async Task ShowAsync(Delivery delivery, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await Dispatcher.UIThread.InvokeAsync(() => { _window = new BroadcastWindow(delivery, RelayProfile.Load()); _window.Show(); _window.Activate(); });
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
    }

    public async Task ShowCloseButtonAsync() => await Dispatcher.UIThread.InvokeAsync(() => _window?.ShowCloseButton());
    public async Task WaitForCloseAsync(CancellationToken ct)
    {
        var window = _window ?? throw new InvalidOperationException(L("广播界面未打开"));
        await window.WaitForCloseAsync(ct);
    }

    public async Task HideAsync() => await Dispatcher.UIThread.InvokeAsync(() => { _window?.Dismiss(); _window = null; });
}
