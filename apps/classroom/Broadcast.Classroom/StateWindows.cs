using static Broadcast.Core.RelayText;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Broadcast.Core;

namespace Broadcast.Classroom;

// Classroom windows close only when the app says so; classroom users cannot close them.
internal abstract class ClassroomWindow : Window
{
    public static readonly FontFamily Font = new($"avares://{typeof(ClassroomWindow).Assembly.GetName().Name}/Assets/Fonts#Noto Sans SC");
    public static readonly IBrush Night = new SolidColorBrush(Color.Parse("#181A1E")).ToImmutable();
    protected bool Dismissed { get; private set; }

    protected ClassroomWindow()
    {
        FontFamily = Font;
        Closing += (_, e) => WindowLayer.KeepOpen(e, Dismissed);
    }

    public void Dismiss() { Dismissed = true; Close(); }
}

// A window showing part of the server's display state.
internal abstract class StateWindow : ClassroomWindow
{
    protected double ScreenMargin { get; private set; } = 24;
    private bool _left, _bottom;
    private IPointer? _dragPointer;
    private PixelPoint _dragStart;
    private PixelPoint _dragOrigin;
    private bool _dragMoved;
    private Action<WidgetPosition?>? _savePosition;
    internal WidgetPosition? FreePosition { get; private set; }

    internal void EnableMove(WidgetPosition? position, Action<WidgetPosition?> savePosition)
    {
        FreePosition = position;
        _savePosition = savePosition;
        Cursor = new Cursor(StandardCursorType.SizeAll);
        PointerPressed += StartMove;
        PointerMoved += MoveWidget;
        PointerReleased += (_, e) =>
        {
            if (e.Pointer != _dragPointer) return;
            var moved = _dragMoved;
            FinishMove();
            e.Handled = moved;
        };
        PointerCaptureLost += (_, e) => { if (e.Pointer == _dragPointer) FinishMove(); };
        var reset = new MenuItem { Header = L("恢复角落位置") };
        reset.Click += (_, _) => SetFreePosition(null);
        ContextMenu = new ContextMenu { Items = { reset } };
        ContextMenu.Opened += (_, _) => reset.IsEnabled = FreePosition is not null;
    }

    private void StartMove(object? sender, PointerPressedEventArgs e)
    {
        if (_dragPointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || e.Source is Visual source && source.GetSelfAndVisualAncestors().Any(v => v is ScrollBar or Button))
            return;
        _dragPointer = e.Pointer;
        _dragStart = this.PointToScreen(e.GetPosition(this));
        _dragOrigin = Position;
        e.Pointer.Capture(this);
    }

    private void MoveWidget(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != _dragPointer) return;
        var point = this.PointToScreen(e.GetPosition(this));
        var dx = point.X - _dragStart.X;
        var dy = point.Y - _dragStart.Y;
        if (!_dragMoved && Math.Max(Math.Abs(dx), Math.Abs(dy)) < 4) return;
        _dragMoved = true;
        Position = new PixelPoint(_dragOrigin.X + dx, _dragOrigin.Y + dy);
        e.Handled = true;
    }

    private void FinishMove()
    {
        var pointer = _dragPointer;
        _dragPointer = null;
        if (pointer?.Captured == this) pointer.Capture(null);
        if (!_dragMoved) return;
        _dragMoved = false;
        var pointerPosition = new PixelPoint(Position.X + _dragStart.X - _dragOrigin.X, Position.Y + _dragStart.Y - _dragOrigin.Y);
        var position = KeepOnScreen(new WidgetPosition(Position.X, Position.Y), ContentSize(), Screens.ScreenFromPoint(pointerPosition));
        SetFreePosition(position);
    }

    internal void SetFreePosition(WidgetPosition? position)
    {
        FreePosition = position;
        _savePosition?.Invoke(position);
        Relayout();
    }

    protected Screen? PlacementScreen => FreePosition is { } position
        ? Screens.ScreenFromPoint(new PixelPoint(position.X, position.Y)) ?? Screens.Primary
        : Screens.Primary;

    private WidgetPosition KeepOnScreen(WidgetPosition position, Size size, Screen? target = null)
    {
        var point = new PixelPoint(position.X, position.Y);
        var screen = target ?? Screens.ScreenFromPoint(point) ?? Screens.Primary;
        if (screen is null) return position;
        var area = screen.WorkingArea;
        var right = Math.Max(area.X, area.Right - (int)Math.Ceiling(size.Width * screen.Scaling));
        var bottom = Math.Max(area.Y, area.Bottom - (int)Math.Ceiling(size.Height * screen.Scaling));
        return new(Math.Clamp(position.X, area.X, right), Math.Clamp(position.Y, area.Y, bottom));
    }

    internal void Dock(string corner, RelayProfile settings, bool onTop)
    {
        _left = corner is "TL" or "BL";
        _bottom = corner is "BL" or "BR";
        ScreenMargin = Math.Clamp(settings.Margin, 8, 64);
        Opacity = Math.Clamp(settings.Opacity, 55, 100) / 100d;
        Topmost = onTop;
    }

    // A projector or resolution change moves the working area, so edge windows must find their place again.
    protected StateWindow() { Screens.Changed += (_, _) => Dispatcher.UIThread.Post(() => { if (!Dismissed) Relayout(); }); }

    // Edge windows hang from the top right. Top leaves room for a topmost window above in the same column,
    // inner for the column between this one and the screen edge.
    protected double Top { get; private set; }
    protected double Inner { get; private set; }
    public void Place(double top = 0, double inner = 0) { Top = top; Inner = inner; Relayout(); }
    protected virtual void Relayout() { }

    // Usable height of the primary screen inside the margins.
    protected double ScreenHeight => PlacementScreen is { } screen ? screen.WorkingArea.Height / screen.Scaling - ScreenMargin * 2 : 1000;

    // The content's size right now: a window that was just created or changed is not laid out until the next pass,
    // and the measure cache would otherwise keep the previous size.
    internal Size ContentSize()
    {
        var root = (Layoutable)Content!;
        foreach (var control in root.GetSelfAndVisualDescendants().OfType<Layoutable>()) control.InvalidateMeasure();
        root.Measure(Size.Infinity);
        return root.DesiredSize;
    }

    protected void PlaceRight(double width)
    {
        if (_dragMoved) return;
        if (FreePosition is { } position)
        {
            var visible = KeepOnScreen(position, ContentSize());
            Position = new PixelPoint(visible.X, visible.Y);
            return;
        }
        if (Screens.Primary is not { } screen) return;
        var area = screen.WorkingArea;
        var margin = (int)(ScreenMargin * screen.Scaling);
        var x = _left ? area.X + margin + (int)(Inner * screen.Scaling)
            : area.Right - margin - (int)((width + Inner) * screen.Scaling);
        var y = _bottom ? area.Bottom - margin - (int)((Top + ContentSize().Height) * screen.Scaling)
            : area.Y + margin + (int)(Top * screen.Scaling);
        Position = new PixelPoint(x, Math.Max(area.Y + margin, y));
    }

    // A borderless window the size of its content; only the content's own rounded shapes show.
    protected void Chromeless(bool topmost)
    {
        SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; Topmost = topmost; CanResize = false;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent]; Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight; WindowStartupLocation = WindowStartupLocation.Manual;
    }

    protected static string Until(DateTimeOffset end)
    {
        var local = end.ToLocalTime();
        return L("至 ") + (local.Date == DateTime.Today ? local.ToString("HH:mm") : local.ToString(L("M月d日 HH:mm")));
    }

    protected static TextBlock Text(string text, double size, string color, FontWeight weight = FontWeight.Normal) => new()
    {
        Text = text, FontSize = size, FontWeight = weight, FontFamily = Font, Foreground = new SolidColorBrush(Color.Parse(color)),
        TextWrapping = TextWrapping.Wrap,
    };

    protected static TextBlock Centered(TextBlock block) { block.HorizontalAlignment = HorizontalAlignment.Center; return block; }

    protected static TextBlock DigitText(double size) => new()
    {
        FontFamily = new FontFamily("Consolas, Cascadia Mono, Microsoft YaHei"), FontSize = size, FontWeight = FontWeight.Bold,
        Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center,
    };
}

// Boards flow top to bottom, then into the next column, in whichever column count gives the largest text.
internal sealed class BoardWindow : StateWindow
{
    private const double ColumnGap = 56, MinColumn = 320, MinSize = 14, MaxSize = 40, ActionRow = 56;
    // The teacher app's morning meeting template gives boards this title; such a board offers the birthday greeting.
    public const string MorningTitle = "晨会通知";
    private sealed record Look(IBrush Background, string Title, string Body, string Muted);
    private static IBrush Gradient(string from, string to) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse(from), 0), new GradientStop(Color.Parse(to), 1) },
    }.ToImmutable();
    private static readonly Dictionary<string, Look> Looks = new()
    {
        ["plain"] = new(Brushes.White, "#1D4ED8", "#182236", "#5F6C80"),
        ["festive"] = new(Gradient("#C81E1E", "#7F1D1D"), "#FDE68A", "#FFF7ED", "#FECACA"),
        ["joyful"] = new(Gradient("#FFE0EF", "#FFF1C2"), "#BE185D", "#3B1D2A", "#8A4B66"),
        ["fresh"] = new(Gradient("#DCF5E7", "#D6ECFB"), "#047857", "#10302A", "#4B6B63"),
        ["tech"] = new(Gradient("#0B1220", "#15305A"), "#38BDF8", "#E2E8F0", "#94A3B8"),
        ["safety"] = new(Gradient("#FFF6D8", "#FFE2A8"), "#B45309", "#3B2A10", "#7C5A26"),
    };
    private readonly Grid _columns = new();
    private readonly Backdrop _backdrop = new();
    private readonly Border _page;
    // A block is one entry; the board's title rides on its first entry and the footer on its last, so neither is orphaned.
    private readonly List<(StackPanel Panel, bool Starts)> _blocks = [];
    private readonly List<(TextBlock Block, double Scale)> _texts = [];
    private readonly List<TextBlock> _numbers = [];
    internal Grid Boards => _columns;
    internal Button FlagButton { get; }
    internal Button BirthdayButton { get; }
    internal string LookName => _backdrop.Look;
    internal int Columns { get; private set; }
    internal double BaseSize { get; private set; }

    public BoardWindow(Action? raiseFlag = null, Action? celebrate = null)
    {
        Title = L("公告"); FontFamily = Font;
        _page = new Border { Padding = new Thickness(56, 40), Child = _columns };
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = _page,
        };
        BirthdayButton = ActionButton(new TextBlock { Text = "🎂", FontSize = 22, VerticalAlignment = VerticalAlignment.Center }, L("生日祝贺"), BirthdayArt.Pink, "#FDF2F8", "#FCE7F3");
        BirthdayButton.Click += (_, _) => celebrate?.Invoke();
        FlagButton = ActionButton(new FlagIcon { Width = 33, Height = 22, VerticalAlignment = VerticalAlignment.Center }, L("升国旗"), FlagArt.Red, "#FFF1EE", "#FFE0DA");
        FlagButton.Click += (_, _) => raiseFlag?.Invoke();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 14, Children = { BirthdayButton, FlagButton },
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 32, 20),
        };
        Content = new Panel { Children = { _backdrop, scroller, actions } };
        SizeChanged += (_, _) => Fit();
        Opened += (_, _) => WindowLayer.DisableClose(this);
    }

    // White with colored text and outline, so a colored icon stands out on every background; it keeps these colors when hovered or pressed.
    private Button ActionButton(Control icon, string text, Color color, string hover, string pressed)
    {
        var name = "action-" + Styles.Count;
        var button = new Button
        {
            IsVisible = false, Padding = new Thickness(18, 10), CornerRadius = new CornerRadius(12),
            Background = Brushes.White, Foreground = new SolidColorBrush(color), BorderBrush = new SolidColorBrush(color), BorderThickness = new Thickness(2),
            Cursor = new Cursor(StandardCursorType.Hand),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children = { icon, new TextBlock { Text = text, FontFamily = Font, FontSize = 22, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center } },
            },
        };
        button.Classes.Add(name);
        foreach (var (state, fill) in new[] { (":pointerover", hover), (":pressed", pressed) })
            Styles.Add(new Style(x => x.OfType<Button>().Class(name).Class(state).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new SolidColorBrush(Color.Parse(fill))),
                    new Setter(Avalonia.Controls.Presenters.ContentPresenter.BorderBrushProperty, new SolidColorBrush(color)),
                    new Setter(Avalonia.Controls.Presenters.ContentPresenter.ForegroundProperty, new SolidColorBrush(color)),
                },
            });
        return button;
    }

    // Boards share one window, so it takes the background of the newest one (boards arrive newest first).
    public void Present(IReadOnlyList<DisplayItem> boards, IReadOnlyList<Celebration> birthdays)
    {
        _blocks.Clear(); _texts.Clear(); _numbers.Clear();
        var name = boards.FirstOrDefault()?.Content.Theme is { } id && Looks.ContainsKey(id) ? id : "plain";
        var look = Looks[name];
        Background = look.Background; _backdrop.Look = name;
        FlagButton.IsVisible = boards.Any(b => b.Content.Flag);
        BirthdayButton.IsVisible = birthdays.Count > 0 && boards.Any(b => b.Content.Title == MorningTitle);
        _page.Padding = new Thickness(56, 40, 56, 40 + (HasActions ? ActionRow : 0));
        foreach (var board in boards)
        {
            var entries = board.Content.Entries ?? [];
            for (var i = 0; i < Math.Max(1, entries.Length); i++)
            {
                var block = new StackPanel();
                if (i == 0) Add(block, Text(board.Content.Title ?? L("公告"), 22, look.Title, FontWeight.Bold), 1.3);
                if (i < entries.Length)
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                    var number = Text($"{i + 1}.", 22, look.Muted, FontWeight.SemiBold); _numbers.Add(number);
                    var body = Text(entries[i], 22, look.Body, FontWeight.Medium);
                    Grid.SetColumn(body, 1); row.Children.Add(number); row.Children.Add(body);
                    _texts.Add((number, 1)); _texts.Add((body, 1)); block.Children.Add(row);
                }
                if (i >= entries.Length - 1) Add(block, Text(L("{0}，{1}", board.TeacherName, Until(board.EndsAt)), 22, look.Muted), .7);
                _blocks.Add((block, i == 0));
            }
        }
        Fit();

        void Add(StackPanel parent, TextBlock block, double scale) { _texts.Add((block, scale)); parent.Children.Add(block); }
    }

    private void Fit()
    {
        var width = Math.Max(100, ClientSize.Width - 112 - 20);
        var height = Math.Max(100, ClientSize.Height - 80 - (HasActions ? ActionRow : 0));
        var most = Math.Clamp((int)((width + ColumnGap) / (MinColumn + ColumnGap)), 1, 4);
        (int Columns, double Size) best = (1, 0);
        for (var count = 1; count <= Math.Min(most, _blocks.Count); count++)
        {
            var column = ColumnWidth(width, count);
            if (!Fits(count, column, MinSize, height)) continue;
            double lo = MinSize, hi = MaxSize;
            while (hi - lo > .5)
            {
                var size = (lo + hi) / 2;
                if (Fits(count, column, size, height)) lo = size; else hi = size;
            }
            // More columns only when they buy clearly larger text.
            if (lo > best.Size * 1.05) best = (count, lo);
        }
        // Content too long for any layout falls back to one scrolling column.
        var capacity = best.Size > 0 ? height : double.PositiveInfinity;
        if (best.Size == 0) best = (1, MinSize);
        Arrange(best.Columns, ColumnWidth(width, best.Columns), best.Size, capacity);
    }

    private bool HasActions => FlagButton.IsVisible || BirthdayButton.IsVisible;

    private static double ColumnWidth(double width, int count) => (width - ColumnGap * (count - 1)) / count;

    private bool Fits(int count, double column, double size, double height)
    {
        var heights = Measure(size, column);
        return heights.All(h => h <= height) && Fill(heights, size, height).Max() < count;
    }

    private double[] Measure(double size, double column)
    {
        foreach (var (block, scale) in _texts) { block.FontSize = size * scale; block.LineHeight = block.FontSize * 1.4; }
        foreach (var number in _numbers) number.Width = size * 1.45; // room for "12." so the text column lines up
        return _blocks.Select(b =>
        {
            b.Panel.Spacing = size * .45; b.Panel.Margin = default;
            // Measure caches per control, so the nested rows must be invalidated or they report the previous size.
            foreach (var control in b.Panel.GetSelfAndVisualDescendants().OfType<Layoutable>()) control.InvalidateMeasure();
            b.Panel.Measure(new Size(column, double.PositiveInfinity));
            return b.Panel.DesiredSize.Height;
        }).ToArray();
    }

    private double Gap(int block, double size) => _blocks[block].Starts ? size * 1.5 : size * .45;

    // Column index of each block when columns are filled in order up to the given height.
    private int[] Fill(double[] heights, double size, double capacity)
    {
        var columns = new int[heights.Length];
        double used = 0; var current = 0;
        for (var i = 0; i < heights.Length; i++)
        {
            var gap = used > 0 ? Gap(i, size) : 0;
            if (used > 0 && used + gap + heights[i] > capacity) { current++; used = 0; gap = 0; }
            used += gap + heights[i]; columns[i] = current;
        }
        return columns;
    }

    private void Arrange(int count, double column, double size, double capacity)
    {
        var heights = Measure(size, column);
        // Shortest column height that still fits, so the columns come out balanced instead of one full and one sparse.
        if (count > 1)
        {
            double lo = heights.Max(), hi = capacity;
            while (hi - lo > 1)
            {
                var mid = (lo + hi) / 2;
                if (Fill(heights, size, mid).Max() < count) hi = mid; else lo = mid;
            }
            capacity = hi;
        }
        var placement = Fill(heights, size, capacity);
        foreach (var panel in _columns.Children.OfType<StackPanel>()) panel.Children.Clear();
        _columns.Children.Clear(); _columns.ColumnDefinitions.Clear();
        for (var c = 0; c < count; c++)
        {
            if (c > 0) _columns.ColumnDefinitions.Add(new ColumnDefinition(ColumnGap, GridUnitType.Pixel));
            _columns.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var panel = new StackPanel(); Grid.SetColumn(panel, c * 2); _columns.Children.Add(panel);
        }
        var columns = _columns.Children.OfType<StackPanel>().ToArray();
        for (var i = 0; i < _blocks.Count; i++)
        {
            var target = columns[placement[i]];
            _blocks[i].Panel.Margin = new Thickness(0, target.Children.Count == 0 ? 0 : Gap(i, size), 0, 0);
            target.Children.Add(_blocks[i].Panel);
        }
        Columns = count; BaseSize = size;
    }
}

// Lays children top to bottom and starts a new column to the left when the next one would pass the height limit.
internal sealed class ColumnFlow : Panel
{
    public double Gap { get; set; } = 12;
    private Rect[] _places = [];
    private double _width;

    protected override Size MeasureOverride(Size available)
    {
        _places = new Rect[Children.Count];
        double x = 0, y = 0, width = 0, right = 0, bottom = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(Size.Infinity);
            var size = Children[i].DesiredSize;
            if (y > 0 && y + size.Height > available.Height) { x += width + Gap; y = 0; width = 0; }
            _places[i] = new Rect(new Point(x, y), size);
            right = Math.Max(right, x + size.Width); bottom = Math.Max(bottom, y + size.Height);
            y += size.Height + Gap; width = Math.Max(width, size.Width);
        }
        _width = right;
        return new Size(right, bottom);
    }

    protected override Size ArrangeOverride(Size final)
    {
        for (var i = 0; i < _places.Length; i++) Children[i].Arrange(_places[i].WithX(_width - _places[i].Right));
        return final;
    }
}

// Notes stack down the column beside the timetable, in an ordinary desktop window that other windows can cover.
internal sealed class NotesWindow : StateWindow
{
    public const double ColumnWidth = 256, Gap = 12;
    private static readonly Dictionary<string, string> Colors = new()
    { ["yellow"] = "#FFF1A8", ["blue"] = "#D3E5FF", ["green"] = "#D2F0DC", ["pink"] = "#FFD9E6" };
    private readonly ColumnFlow _cards = new() { Gap = Gap };
    private readonly ScrollViewer _scroller;
    internal ColumnFlow Cards => _cards;

    public NotesWindow()
    {
        Chromeless(topmost: false);
        _scroller = new ScrollViewer { Content = _cards, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Content = _scroller;
    }

    // Extra columns grow leftwards, so the window's width is measured to keep its right edge put.
    protected override void Relayout()
    {
        var height = Math.Max(100, ScreenHeight - Top - 24);
        _cards.MaxHeight = height;
        foreach (var card in _cards.Children.OfType<Border>())
        {
            card.MaxHeight = height;
            foreach (var scroll in card.GetLogicalDescendants().OfType<ScrollViewer>()) scroll.MaxHeight = Math.Max(24, height - (card.Tag as string == "roster-card" ? 72 : 64));
        }
        _scroller.MaxWidth = PlacementScreen is { } screen ? Math.Max(ColumnWidth, screen.WorkingArea.Width / screen.Scaling - ScreenMargin * 2 - Inner) : 1800;
        PlaceRight(ContentSize().Width);
    }

    // Oldest first, so a new note joins the end instead of pushing the others around; the day's birthdays lead the column.
    public void Present(IReadOnlyList<DisplayItem> notes, IReadOnlyList<Celebration> birthdays, DateOnly today, double gap = Gap)
    {
        _cards.Gap = Math.Clamp(gap, 4, 40);
        _cards.Children.Clear();
        if (birthdays.Count > 0) _cards.Children.Add(BirthdayArt.Card(birthdays, today));
        foreach (var note in notes)
        {
            if (note.Content.Duty || note.Content.Title is { Length: > 0 })
            {
                _cards.Children.Add(RosterCard(note));
                continue;
            }
            var author = Text("— " + note.TeacherName, 14, "#4B5563");
            author.HorizontalAlignment = HorizontalAlignment.Right; author.Margin = new Thickness(0, 4, 0, 0);
            _cards.Children.Add(new Border
            {
                Width = ColumnWidth, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.Parse(Colors.GetValueOrDefault(note.Content.Color ?? "", Colors["yellow"]))),
                BorderBrush = new SolidColorBrush(Color.Parse("#1A000000")), BorderThickness = new Thickness(1),
                Child = new StackPanel { Children = { new ScrollViewer { Content = Text(note.Content.Text ?? "", note.Content.NoteFontSize, "#1F2937", FontWeight.Medium),
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }, author } },
            });
        }
        Relayout();
    }


    private static Border RosterCard(DisplayItem item)
    {
        var duty = item.Content.Duty;
        var body = item.Content.Text ?? "";
        // Keep Chinese names together when the card wraps at a list separator.
        if (!duty)
            body = string.Join("\n", body.Split('\n').Select(line => line.Contains('、')
                ? string.Join("\u3000", line.Split('、').Select(name => string.Join("\u2060", name.EnumerateRunes())))
                : System.Text.RegularExpressions.Regex.Replace(line, @"（(\d+)\.(\d+)\s*班(?:教室)?）", "（$1-$2班）")));
        return new()
        {
            Tag = "roster-card", Width = ColumnWidth, Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.Parse(duty ? "#F0F6FF" : "#FFF5E9")),
            BorderBrush = new SolidColorBrush(Color.Parse(duty ? "#93B4DE" : "#D9AC7F")), BorderThickness = new Thickness(1),
            Child = new StackPanel { Spacing = 5, Children = {
                Text(duty ? L("今日值日") : item.Content.Title!, 21, duty ? "#1E4D81" : "#864116", FontWeight.Bold),
                new Border { Height = 1, Background = new SolidColorBrush(Color.Parse(duty ? "#BCD0EA" : "#E6C7A9")) },
                new ScrollViewer { Content = Text(body, 20, "#243B53", FontWeight.Medium),
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
            } },
        };
    }
}

// Long-term day counts stack at the top right, soonest first, above the timetable; like it, other windows can cover them.
internal sealed class DayCountWindow : StateWindow
{
    private readonly ServerClock _clock;
    private readonly DispatcherTimer _timer;
    private readonly StackPanel _cards = new();
    private readonly List<(TextBlock Digits, DateOnly Date)> _days = [];
    internal StackPanel Cards => _cards;

    public DayCountWindow(ServerClock clock)
    {
        _clock = clock;
        Chromeless(topmost: false);
        Content = new Border { Background = Night, CornerRadius = new CornerRadius(16), ClipToBounds = true, Child = _cards };
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick());
        Closed += (_, _) => _timer.Stop();
    }

    protected override void Relayout() => PlaceRight(ScheduleWindow.ColumnWidth);

    public void Present(IReadOnlyList<DisplayItem> days)
    {
        _cards.Children.Clear(); _days.Clear();
        foreach (var day in days)
        {
            var name = Centered(Text(day.Content.Label ?? "", 20, "#D6DEE9", FontWeight.SemiBold));
            name.IsVisible = name.Text!.Length > 0;
            var digits = Centered(Text("", 46, "#FFFFFF", FontWeight.Bold));
            _cards.Children.Add(new Border
            {
                Width = ScheduleWindow.ColumnWidth, Padding = new Thickness(16, 10),
                BorderBrush = new SolidColorBrush(Color.Parse("#374151")), BorderThickness = new Thickness(0, _cards.Children.Count == 0 ? 0 : 1, 0, 0),
                Child = new StackPanel { Children = { name, digits } },
            });
            _days.Add((digits, DateOnly.Parse(day.Content.Date!)));
        }
        Tick(); _timer.Start();
    }

    internal void Tick()
    {
        foreach (var (digits, date) in _days) ShowDays(digits, Days(date, _clock.Now));
    }

    // Number and unit share one font, so they sit on one baseline; the unit is smaller so the number leads.
    private static void ShowDays(TextBlock block, string text)
    {
        if (block.Tag as string == text) return;
        block.Tag = text; block.Inlines!.Clear();
        if (text.EndsWith(L(" 天"))) { block.Inlines.Add(new Run(text[..^2])); block.Inlines.Add(new Run(L(" 天")) { FontSize = block.FontSize * .5 }); }
        else block.Inlines.Add(new Run(text));
    }

    // Calendar days on the PC's local date, so it flips at midnight rather than 24 hours after the last change.
    public static string Days(DateOnly target, DateTimeOffset now) =>
        target.DayNumber - DateOnly.FromDateTime(now.LocalDateTime).DayNumber is var days and > 0 ? L("{0} 天", days) : L("今天");
}

// Today's timetable down the right edge, an ordinary desktop window like the notes.
internal sealed class ScheduleWindow : StateWindow
{
    public const double ColumnWidth = 216, MaxRow = 96;
    private static readonly IBrush Line = Brush.Parse("#E1E5EB");
    private static readonly IBrush Lunch = Brush.Parse("#F1F4F9");
    private static readonly IBrush Active = Brush.Parse("#D9EBFF");
    private readonly TextBlock _status = Text("", 15, "#0B57D0", FontWeight.SemiBold);
    private readonly ServerClock _clock;
    private readonly DispatcherTimer _timer;
    private readonly StackPanel _rows = new();
    private readonly SchedulePointer _pointer = new() { IsHitTestVisible = false };
    private DaySchedule? _today;
    internal StackPanel Rows => _rows;
    internal double RowHeight { get; private set; }
    internal double? PointerPosition => _pointer.Position;

    public ScheduleWindow(ServerClock clock)
    {
        _clock = clock;
        Chromeless(topmost: false);
        Content = new Border
        {
            Width = ColumnWidth, Background = Brushes.White, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), ClipToBounds = true,
            Child = new Panel { Children = { _rows, _pointer } },
        };
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(10), DispatcherPriority.Normal, (_, _) => Tick());
        Closed += (_, _) => _timer.Stop();
    }

    public void Present(DaySchedule today) { _today = today; Relayout(); _timer.Start(); }

    internal void Tick()
    {
        if (_today is not { } today) return;
        var now = TimeOnly.FromDateTime(_clock.Now.LocalDateTime);
        _pointer.Update(RowHeight, Progress(today.Lessons, now));
        var status = L("今日课程");
        bool found = false;
        for (int i = 0; i < today.Lessons.Length; i++)
        {
            var lesson = today.Lessons[i];
            var row = (Border)_rows.Children[i + 1];
            row.Background = lesson.Rest ? Lunch : null;
            if (found || lesson is not { Start: { } start, End: { } end } || end <= start) continue;
            if (now >= end) { status = L("今日课程已结束"); continue; }
            found = true;
            if (now < start) status = L("下一节  {0:H:mm}", start);
            else
            {
                row.Background = Active;
                var label = lesson.Rest ? L("休息中") : L("上课中");
                status = L("{0}，剩余 {1} 分钟", label, Math.Ceiling((end - now).TotalMinutes));
            }
        }
        _status.Text = status;
    }

    // Vertical progress in row units: 0 at the top of lesson 0, 0.5 halfway through it, 1 at its bottom (and during the break before lesson 1).
    // Null before the first timed lesson starts or after the last timed lesson ends.
    public static double? Progress(IReadOnlyList<Lesson> lessons, TimeOnly time)
    {
        int? prev = null;
        for (var i = 0; i < lessons.Count; i++)
        {
            if (lessons[i] is not { Start: { } start, End: { } end } || end <= start) continue;
            if (time < start) return prev is { } p ? p + 1 : null;
            if (time <= end) return i + (time - start).TotalSeconds / (end - start).TotalSeconds;
            prev = i;
        }
        return null;
    }

    // Rows share the height left below the day counts, up to a comfortable maximum; text shrinks only when a name is too wide.
    protected override void Relayout()
    {
        if (_today is not { } today) return;
        _rows.Children.Clear();
        RowHeight = Math.Floor(Math.Clamp((ScreenHeight - Top - 2) / (today.Lessons.Length + 1), 18, MaxRow));
        var compact = RowHeight < 48;
        var date = today.Date;
        var heading = Text(L("{0:M月d日  ddd}", date), 21, "#1F1F1F", FontWeight.Bold);
        // Detach the live status before moving it to the rebuilt header.
        if (_status.Parent is StackPanel previous) previous.Children.Remove(_status);
        var header = new StackPanel { Spacing = 3, Children = { heading, _status } };
        _status.IsVisible = !compact;
        Add(header, true);
        foreach (var lesson in today.Lessons)
        {
            var row = new StackPanel { Spacing = compact ? 8 : 1,
                Orientation = compact ? Orientation.Horizontal : Orientation.Vertical };
            row.Children.Add(Text(lesson.Name, compact ? 18 : 23, "#1F1F1F", FontWeight.SemiBold));
            if (lesson is { Start: { } start, End: { } end })
                row.Children.Add(Text($"{start:H:mm}–{end:H:mm}", compact ? 14 : 16, "#535961", FontWeight.Medium));
            Add(row, false);
        }
        Tick();
        PlaceRight(ColumnWidth);

        // Fit each row independently so a long custom subject never shrinks the rest.
        void Add(StackPanel content, bool headerRow) => _rows.Children.Add(new Border
        {
            Height = RowHeight, Padding = new Thickness(20, compact ? 1 : 3, 10, compact ? 1 : 3),
            BorderBrush = Line, BorderThickness = new Thickness(0, headerRow ? 0 : 1, 0, 0),
            Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = content,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center },
        });
    }

    // Draws the elapsed left-edge bar and a crisp pointer triangle at the current time's vertical position.
    private sealed class SchedulePointer : Control
    {
        private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#0B57D0")).ToImmutable();
        private static readonly IPen Outline = new Pen(Brushes.White, 1.5, lineJoin: PenLineJoin.Round).ToImmutable();
        private double _rowHeight;
        public double? Position { get; private set; }

        public void Update(double rowHeight, double? position)
        {
            if (_rowHeight == rowHeight && Position == position) return;
            _rowHeight = rowHeight; Position = position;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (Position is not { } pos || _rowHeight <= 0 || Bounds.Height <= _rowHeight) return;
            var top = _rowHeight;
            var y = Math.Clamp((1 + pos) * _rowHeight, top, Bounds.Height);
            var half = Math.Min(8, _rowHeight * 0.3);
            var tip = half * 1.45;
            var cy = Math.Clamp(y, top, Bounds.Height - half);
            var barTop = top + 3;
            if (y > barTop) context.FillRectangle(Accent, new Rect(0, barTop, 4, y - barTop));
            var marker = new StreamGeometry();
            using (var g = marker.Open())
            {
                g.BeginFigure(new Point(0, cy - half), true);
                g.LineTo(new Point(tip, cy));
                g.LineTo(new Point(0, cy + half));
                g.EndFigure(true);
            }
            context.DrawGeometry(Accent, Outline, marker);
        }
    }
}

// The corner timer, or a fullscreen one the class can shrink back to the corner.
internal sealed class CountdownWindow : StateWindow
{
    private static readonly IBrush Running = Brushes.White;
    private static readonly IBrush Done = new SolidColorBrush(Color.Parse("#F87171"));
    private readonly ServerClock _clock;
    private readonly DispatcherTimer _timer;
    private DateTimeOffset _end;
    internal TextBlock Label { get; } = Centered(Text("", 20, "#D6DEE9", FontWeight.SemiBold));
    internal TextBlock Digits { get; } = DigitText(64);
    internal Button? ShrinkButton { get; }
    public bool IsFullscreen => ShrinkButton is not null;

    public CountdownWindow(ServerClock clock, Action? shrink = null)
    {
        _clock = clock;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Tick());
        Closed += (_, _) => _timer.Stop();
        if (shrink is null)
        {
            Chromeless(topmost: true);
            // The outline tells the timer apart from the day counts.
            Content = new Border
            {
                Width = NotesWindow.ColumnWidth, Padding = new Thickness(28, 14, 28, 10), Background = Night, CornerRadius = new CornerRadius(18),
                BorderBrush = new SolidColorBrush(Color.Parse("#38BDF8")), BorderThickness = new Thickness(3),
                // Hours make the digits wider than the column, so they shrink to fit instead of being cut off.
                Child = new StackPanel { Children = { Label, new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = Digits } } },
            };
            return;
        }
        SystemDecorations = SystemDecorations.None; ShowInTaskbar = false; Topmost = true; CanResize = false;
        WindowState = WindowState.FullScreen; Background = Night; RequestedThemeVariant = ThemeVariant.Dark;
        Label.FontSize = 44;
        // The digits scale to whatever room the screen leaves, however many places they need.
        var digits = new Viewbox { Child = Digits, Margin = new Thickness(0, 24, 0, 0) };
        Grid.SetRow(digits, 1);
        ShrinkButton = new Button
        {
            Content = L("缩小"), FontFamily = Font, FontSize = 20, Padding = new Thickness(24, 10), CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 24, 24, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        ShrinkButton.Click += (_, _) => shrink();
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { Label, digits } };
        Content = new Grid { Children = { new Border { Padding = new Thickness(64, 48), Child = layout }, ShrinkButton } };
    }

    protected override void Relayout() { if (!IsFullscreen) PlaceRight(NotesWindow.ColumnWidth); }

    public void Present(DisplayItem countdown)
    {
        _end = countdown.EndsAt;
        Label.Text = countdown.Content.Label ?? ""; Label.IsVisible = Label.Text.Length > 0;
        Tick(); _timer.Start();
    }

    internal void Tick()
    {
        var left = _end - _clock.Now;
        Digits.Text = Format(left); Digits.Foreground = left > TimeSpan.Zero ? Running : Done;
        var next = left.TotalMilliseconds % 1000;
        _timer.Interval = TimeSpan.FromMilliseconds(left > TimeSpan.Zero ? Math.Clamp(next == 0 ? 1000 : next, 20, 1000) : 1000);
    }

    public static string Format(TimeSpan left)
    {
        var total = (long)Math.Max(0, Math.Ceiling(left.TotalSeconds));
        return total >= 3600 ? $"{total / 3600}:{total % 3600 / 60:00}:{total % 60:00}" : $"{total / 60:00}:{total % 60:00}";
    }
}

// Two columns at the right: the day counts over the timetable at the edge, and the timer over the notes beside them.
internal sealed class StateDisplay(ServerClock clock, BroadcastDisplay alerts, IAudioPlayer audio, string? positionFolder = null) : IStateDisplay
{
    public const double Gap = 12;
    private BoardWindow? _board;
    private NotesWindow? _notes;
    private DayCountWindow? _days;
    private ScheduleWindow? _schedule;
    private CountdownWindow? _countdown;
    private PlaybackWindow? _show;
    private IReadOnlyList<Celebration> _birthdays = [];
    private DisplayItem? _timer;
    private Guid _shrunk;
    private RelayProfile _layout = new();
    private IReadOnlyList<DisplayItem> _items = [];
    private IReadOnlyList<Celebration> _allBirthdays = [];
    private DaySchedule? _today;
    private readonly HashSet<Guid> _hidden = [];
    internal Guid? FirstNote { get; private set; }
    internal void PinNote(Guid id)
    {
        FirstNote = FirstNote == id ? null : id;
        _hidden.Remove(id);
        RenderItems();
        ItemsChanged?.Invoke();
    }
    internal event Action? ItemsChanged;
    internal IReadOnlyList<DisplayItem> Items => _items;
    internal bool IsHidden(Guid id) => _hidden.Contains(id);
    internal void HideItem(Guid id, bool hide)
    {
        if (hide) _hidden.Add(id); else _hidden.Remove(id);
        RenderItems();
    }
    internal void RestoreItems() { _hidden.Clear(); FirstNote = null; RenderItems(); }

    internal void Configure(RelayProfile layout)
    {
        _layout = layout;
        RenderItems();
        if (_board is not null) SizeBoard(_board);
    }
    public event Action<Exception>? Error;
    internal IEnumerable<Window> Open => new Window?[] { _board, _notes, _schedule, _days, _countdown }.OfType<Window>();

    // Topmost windows go first, so each column below can be placed under them before it shows.
    public async Task ApplyAsync(IReadOnlyList<DisplayItem> visible, DaySchedule? today, IReadOnlyList<Celebration> birthdays) => await Dispatcher.UIThread.InvokeAsync(() =>
    {
        _items = visible; _today = today; _allBirthdays = birthdays;
        _hidden.RemoveWhere(id => !visible.Any(item => item.Id == id));
        if (FirstNote is { } pinned && !visible.Any(item => item.Id == pinned)) FirstNote = null;
        RenderItems();
        ItemsChanged?.Invoke();
    });

    private void RenderItems()
    {
        var visible = _items.Where(i => !_hidden.Contains(i.Id));
        var today = _today;
        var birthdays = _birthdays = _layout.ShowBirthdays ? _allBirthdays : [];
        var date = DateOnly.FromDateTime(clock.Now.LocalDateTime);
        var boards = visible.Where(i => _layout.ShowBoards && i.Kind == "board").OrderByDescending(i => i.StartsAt).ToArray();
        var notes = visible.Where(i => i.Kind == "note")
            .Where(i => i.Content.Duty || !string.IsNullOrEmpty(i.Content.Title) ? _layout.ShowRosters : _layout.ShowNotes)
            .OrderByDescending(i => i.Id == FirstNote)
            .ThenBy(i => _layout.NewestFirst ? -i.StartsAt.UtcTicks : i.StartsAt.UtcTicks)
            .Select(i => _layout.NoteSize > 0 ? i with { Content = i.Content with { FontSize = _layout.NoteSize } } : i).ToArray();
        var countdowns = visible.Where(i => i.Kind == "countdown").ToArray();
        var days = countdowns.Where(i => _layout.ShowDays && i.Content.Date is not null).OrderBy(i => i.EndsAt).ToArray();
        _timer = countdowns.Where(i => _layout.ShowTimer && i.Content.Date is null).MaxBy(i => i.StartsAt);
        Sync(ref _board, boards.Length > 0, NewBoard, w => w.Present(boards, birthdays), WindowLayer.ShowBehindLesson);
        Sync(ref _days, days.Length > 0, () => Movable(new DayCountWindow(clock), DesktopWidget.DayCounts), w => w.Present(days), WindowLayer.ShowBehindLesson);
        Sync(ref _schedule, today is not null, () => Movable(new ScheduleWindow(clock), DesktopWidget.Timetable), w => w.Present(today!), WindowLayer.ShowBehindLesson);
        ShowCountdown();
        Sync(ref _notes, notes.Length > 0 || birthdays.Count > 0, () => Movable(new NotesWindow(), DesktopWidget.Notes), w => w.Present(notes, birthdays, date, _layout.Gap), WindowLayer.ShowBehindLesson);
        Stack();
    }

    // A shrunk countdown stays in the corner until a new timed one replaces it.
    private void ShowCountdown()
    {
        var fullscreen = !_layout.CornerTimers && _timer is { Content.Fullscreen: true } && _timer.Id != _shrunk;
        if (_countdown is not null && _countdown.IsFullscreen != fullscreen) { _countdown.Dismiss(); _countdown = null; }
        Sync(ref _countdown, _timer is not null, () => fullscreen ? new CountdownWindow(clock, Shrink) : Movable(new CountdownWindow(clock), DesktopWidget.Timer), w => w.Present(_timer!), ShowTimer);
    }

    private void Shrink() { _shrunk = _timer!.Id; ShowCountdown(); Stack(); }

    // A fullscreen broadcast already on screen stays above the timer.
    private void ShowTimer(Window window)
    {
        WindowLayer.ShowPassive(window);
        if (alerts.Current is { } alert) WindowLayer.PlaceBelow(window, alert);
    }

    private T Movable<T>(T window, DesktopWidget widget) where T : StateWindow
    {
        var position = positionFolder is null ? null : WidgetPosition.Load(positionFolder, widget);
        window.EnableMove(position, next =>
        {
            try
            {
                if (positionFolder is not null) WidgetPosition.Save(positionFolder, widget, next);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error?.Invoke(e); }
            Stack();
        });
        return window;
    }

    private void Stack()
    {
        var gap = Math.Clamp(_layout.Gap, 4, 40);
        var daysDocked = _days is { FreePosition: null };
        var scheduleDocked = _schedule is { FreePosition: null };
        var sameSide = (_layout.DaysCorner is "TL" or "BL") == (_layout.NotesCorner is "TL" or "BL");
        var inner = (daysDocked && sameSide || scheduleDocked) ? ScheduleWindow.ColumnWidth + gap : 0;
        var corner = _countdown is { IsFullscreen: false } ? _countdown : null;
        _days?.Dock(_layout.DaysCorner, _layout, _layout.DaysOnTop);
        _days?.Place();
        _schedule?.Place(top: daysDocked ? _days!.ContentSize().Height + gap : 0);
        corner?.Dock(_layout.NotesCorner, _layout, _layout.TimerOnTop);
        corner?.Place(inner: corner.FreePosition is null ? inner : 0);
        _notes?.Dock(_layout.NotesCorner, _layout, _layout.NotesOnTop);
        if (_notes is not null)
        {
            var docked = _notes.FreePosition is null;
            _notes.Place(docked && corner is { FreePosition: null } ? corner.ContentSize().Height + gap : 0, docked ? inner : 0);
        }
    }

    private void RaiseFlag() => Play("anthem.wav", new FlagScene());
    private void Celebrate() => Play("birthday.wav", new BirthdayScene(_birthdays, DateOnly.FromDateTime(clock.Now.LocalDateTime)));

    // A show outlives the board that started it, and a press while one runs only brings it forward.
    private void Play(string sound, Scene scene)
    {
        if (_show is not null) { _show.Activate(); return; }
        _show = new PlaybackWindow(audio, sound, scene);
        _show.Error += e => Error?.Invoke(e);
        _show.Closed += (_, _) => _show = null;
        _show.Show(); _show.Activate();
    }

    private BoardWindow NewBoard()
    {
        var window = new BoardWindow(RaiseFlag, Celebrate) { WindowStartupLocation = WindowStartupLocation.CenterScreen };
        SizeBoard(window);
        return window;
    }

    private void SizeBoard(BoardWindow window)
    {
        if (window.Screens.Primary is not { } screen) return;
        var fraction = Math.Clamp(_layout.BoardSize, 55, 100) / 100d;
        window.Width = screen.WorkingArea.Width * fraction / screen.Scaling;
        window.Height = screen.WorkingArea.Height * fraction / screen.Scaling;
    }

    // Content changes update the open window in place, so it never jumps above the lesson again.
    // A new window is placed before it first shows instead of jumping there afterwards; the callers restack the rest.
    private void Sync<T>(ref T? window, bool wanted, Func<T> create, Action<T> present, Action<Window> show) where T : StateWindow
    {
        if (!wanted) { window?.Dismiss(); window = null; return; }
        if (window is not null) { present(window); return; }
        window = create(); present(window); Stack(); show(window);
    }
}
