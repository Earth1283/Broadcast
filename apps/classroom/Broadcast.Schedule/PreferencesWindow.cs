using static Broadcast.Core.RelayText;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Broadcast.Core;
using ClassSchedule.Core;
using ClassSchedule.Views;

namespace ClassSchedule;

// Edits a private draft. Previews use synthetic data and cannot claim an alert or emit receipts.
internal sealed partial class PreferencesWindow : Window
{
    private RelayProfile draft;
    private readonly Settings options = App.Defaults();
    private readonly StackPanel fields = new();
    private readonly StackPanel navigation = new();
    private readonly Border stage = new() { CornerRadius = new CornerRadius(18), ClipToBounds = true };
    private readonly TextBlock caption = Ui.Heading("", 18);
    private readonly TextBlock hint = Ui.Text("", 13, "Brush.Ink2");
    private readonly TextBlock footerStatus = Ui.Text("", 13, "Brush.Ink3");
    private readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private const int AlertStylePage = 4;
    private const int VoicePage = 5;
    private const int PrivacyPage = 6;
    private const int LanguagePage = 7;
    private readonly string[] pages = ["桌面布局", "便签与计时", "课表小组件", "每周课表", "全屏与横幅", "语音与启动", "隐私", "应用语言"];
    private readonly Action? openPrivacy;
    private PreviewMode? privacyMode;
    private TextBlock? privacySummary;
    private int page;
    private string draftLanguage = RelayText.Language;
    private bool languageEdited;
    private static string[] Corners => [L("左上"), L("右上"), L("左下"), L("右下")];
    private static readonly string[] Codes = ["TL", "TR", "BL", "BR"];

    public PreferencesWindow(RelayProfile profile, Settings current, Action<RelayProfile, Settings, string?> save,
        int initialPage = 0, PreviewMode? privacyMode = null, Action? openPrivacy = null)
    {
        page = initialPage;
        draft = profile;
        this.privacyMode = privacyMode;
        this.openPrivacy = openPrivacy;
        options.KeepPreferencesFrom(current);
        Title = L("Campus Relay — 个性化设置");
        Width = Math.Min(1360, SystemParameters.WorkArea.Width);
        Height = Math.Min(880, SystemParameters.WorkArea.Height);
        MinWidth = Math.Min(880, Width); MinHeight = Math.Min(530, Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Brush.Canvas");
        SetResourceReference(ForegroundProperty, "Brush.Ink");
        SetResourceReference(FontFamilyProperty, "Font.Body");
        var root = new DockPanel { Margin = new Thickness(28) };
        Content = root;
        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        footerStatus.TextWrapping = TextWrapping.Wrap;
        footerStatus.Margin = new Thickness(0, 0, 0, 8);
        AutomationProperties.SetLiveSetting(footerStatus, AutomationLiveSetting.Polite);
        DockPanel.SetDock(footerStatus, Dock.Top);
        footer.Children.Add(footerStatus);

        var actions = new DockPanel();
        var restore = Ui.Button(L("恢复默认"), kind: "BtnQuiet");
        restore.Click += (_, _) =>
        {
            draft = new();
            options.KeepPreferencesFrom(App.Defaults());
            SelectPage();
        };
        DockPanel.SetDock(restore, Dock.Left);
        actions.Children.Add(restore);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = Ui.Button(L("取消"), kind: "BtnQuiet");
        var apply = Ui.Button(L("应用设置"), kind: "BtnSecondary");
        var saveAndClose = Ui.Button(L("保存并关闭"), kind: "BtnPrimary");
        foreach (var button in new[] { cancel, apply, saveAndClose })
        {
            button.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(button);
        }
        actions.Children.Add(buttons);
        footer.Children.Add(actions);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var applying = false;
        Closing += (_, args) => { if (applying) args.Cancel = true; };
        cancel.Click += (_, _) => Close();
        apply.Click += (_, _) => Apply(closeAfter: false);
        saveAndClose.Click += (_, _) => Apply(closeAfter: true);
        void Apply(bool closeAfter)
        {
            applying = true;
            root.IsEnabled = false;
            var previousLanguage = RelayText.Language;
            var applied = false;
            try
            {
                save(draft, options, languageEdited ? draftLanguage : null);
                draftLanguage = RelayText.Language;
                languageEdited = false;
                if (previousLanguage != RelayText.Language)
                {
                    Title = L("Campus Relay — 个性化设置");
                    restore.Content = L("恢复默认");
                    cancel.Content = L("取消");
                    apply.Content = L("应用设置");
                    saveAndClose.Content = L("保存并关闭");
                    SelectPage();
                }
                footerStatus.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Primary");
                footerStatus.Text = L("设置已应用");
                applied = true;
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                footerStatus.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Warn");
                footerStatus.Text = L("无法保存设置。请检查本机用户文件夹的写入权限，或稍后重试。");
            }
            finally
            {
                applying = false;
                root.IsEnabled = true;
            }
            if (applied && closeAfter) Close();
        }
        var navigationScroll = new ScrollViewer
        {
            Width = 180, Content = navigation,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        DockPanel.SetDock(navigationScroll, Dock.Left);
        root.Children.Add(navigationScroll);
        void ResizeFields() => scroll.Width = Math.Clamp((ActualWidth - 280) * .43, 330, 520);
        SizeChanged += (_, _) => ResizeFields();
        ResizeFields();
        scroll.Margin = new Thickness(24, 0, 24, 0);
        fields.Margin = new Thickness(0, 0, 18, 0);
        scroll.Content = fields;
        DockPanel.SetDock(scroll, Dock.Left);
        root.Children.Add(scroll);
        var panel = new DockPanel();
        caption.Margin = new Thickness(0, 8, 0, 16);
        DockPanel.SetDock(caption, Dock.Top);
        panel.Children.Add(caption);
        hint.Margin = new Thickness(0, 12, 0, 0);
        hint.TextWrapping = TextWrapping.Wrap;
        DockPanel.SetDock(hint, Dock.Bottom);
        panel.Children.Add(hint);
        panel.Children.Add(stage);
        root.Children.Add(panel);
        SelectPage();
    }

    private void SelectPage()
    {
        navigation.Children.Clear();
        var brand = Ui.Heading("Campus Relay", 19);
        brand.Margin = new Thickness(6, 6, 0, 22);
        navigation.Children.Add(brand);
        for (var i = 0; i < pages.Length; i++)
        {
            var idx = i;
            var label = L(pages[i]);
            var tab = Ui.Button(label, kind: page == i ? "BtnPrimary" : "BtnQuiet", height: 50);
            tab.Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            AutomationProperties.SetName(tab, label);
            tab.Margin = new Thickness(0, 0, 0, 8);
            tab.Click += (_, _) => { page = idx; SelectPage(); };
            navigation.Children.Add(tab);
        }
        fields.Children.Clear();
        privacySummary = null;
        fields.Children.Add(Ui.Heading(L(pages[page]), 22));
        scroll.ScrollToHome();
        ThemeManager.Apply(options);
        switch (page)
        {
            case 0:
                Group(L("位置"));
                Describe(L("选择角落可设置默认位置。选择“自由”可沿用课表上次拖动的位置。"));
                Pick(L("课表小组件"), draft.WidgetCorner, ["free","TL","TR","BL","BR"], [L("自由"),L("左上"),L("右上"),L("左下"),L("右下")], v => draft = draft with { WidgetCorner = v });
                Pick(L("便签和计时器的默认角落"), draft.NotesCorner, Codes, Corners, v => draft = draft with { NotesCorner = v });
                Pick(L("倒数日的默认角落"), draft.DaysCorner, Codes, Corners, v => draft = draft with { DaysCorner = v });
                Range(L("屏幕边距"), draft.Margin, 8, 64, 4, " px", v => draft = draft with { Margin = v });
                Range(L("组件间距"), draft.Gap, 4, 40, 2, " px", v => draft = draft with { Gap = v });
                Range(L("桌面卡片不透明度"), draft.Opacity, 55, 100, 5, "%", v => draft = draft with { Opacity = v });
                Group(L("显示在其他窗口上方"));
                Toggle(L("便签、值日和生日"), draft.NotesOnTop, v => draft = draft with { NotesOnTop = v });
                Toggle(L("倒数日"), draft.DaysOnTop, v => draft = draft with { DaysOnTop = v });
                Toggle(L("角落计时器"), draft.TimerOnTop, v => draft = draft with { TimerOnTop = v });
                break;
            case 1:
                Group(L("显示内容"));
                Describe(L("关闭某类内容会在此电脑上隐藏它。重新开启后，仍有效的内容会再次显示。"));
                Toggle(L("便签"), draft.ShowNotes, v => draft = draft with { ShowNotes = v });
                Toggle(L("值日与名单"), draft.ShowRosters, v => draft = draft with { ShowRosters = v });
                Toggle(L("生日提醒"), draft.ShowBirthdays, v => draft = draft with { ShowBirthdays = v });
                Toggle(L("倒数日"), draft.ShowDays, v => draft = draft with { ShowDays = v });
                Toggle(L("计时器"), draft.ShowTimer, v => draft = draft with { ShowTimer = v });
                Toggle(L("公告窗口"), draft.ShowBoards, v => draft = draft with { ShowBoards = v });
                Group(L("阅读与排序"));
                Toggle(L("新便签排在最前"), draft.NewestFirst, v => draft = draft with { NewestFirst = v });
                Pick(L("便签字号"), draft.NoteSize, [0,18,22,26,28], [L("原始"),"18","22","26","28"], v => draft = draft with { NoteSize = v });
                Toggle(L("全屏计时器改为角落显示"), draft.CornerTimers, v => draft = draft with { CornerTimers = v });
                Range(L("公告窗口大小"), draft.BoardSize, 55, 100, 5, "%", v => draft = draft with { BoardSize = v });
                break;
            case 2:
                Group(L("桌面小组件"));
                Describe(L("锁定后无法拖动课表。重置位置会将课表移回屏幕左上角。"));
                Toggle(L("显示小组件"), options.WidgetEnabled, v => options.WidgetEnabled = v);
                Toggle(L("保持在其他窗口后方"), options.WidgetBehind, v => options.WidgetBehind = v);
                Toggle(L("锁定拖动"), options.WidgetLocked, v => options.WidgetLocked = v);
                var resetPosition = Ui.Button(L("重置到左上角"), kind: "BtnSecondary");
                resetPosition.Click += (_, _) =>
                {
                    options.WidgetLeft = options.WidgetTop = null;
                    draft = draft with { WidgetCorner = "TL" };
                    RefreshPreview();
                };
                fields.Children.Add(resetPosition);
                Toggle(L("紧凑布局"), options.WidgetCompact, v => options.WidgetCompact = v);
                Pick(L("外观"), options.WidgetStyle, ["Card","Glass","Minimal"], [L("卡片"),L("半透明"),L("纯文字")], v => options.WidgetStyle = v);
                Pick(L("主题"), options.WidgetTheme, ["Match","Light","Dark"], [L("跟随课表"),L("浅色"),L("深色")], v => options.WidgetTheme = v);
                Range(L("缩放"), options.WidgetScale, 80, 150, 5, "%", v => options.WidgetScale = v);
                Range(L("不透明度"), options.WidgetOpacity, 55, 100, 5, "%", v => options.WidgetOpacity = v);
                Range(L("圆角"), options.WidgetRadius, 0, 32, 2, " px", v => options.WidgetRadius = v);
                Toggle(L("阴影"), options.WidgetShadow, v => options.WidgetShadow = v);
                Group(L("显示细节"));
                Toggle(L("日期"), options.WidgetShowHeader, v => options.WidgetShowHeader = v);
                Toggle(L("时钟"), options.WidgetShowClock, v => options.WidgetShowClock = v);
                Toggle(L("显示已结束的课程"), options.WidgetShowDone, v => options.WidgetShowDone = v);
                Toggle(L("上下课时间"), options.WidgetShowLocation, v => options.WidgetShowLocation = v);
                Toggle(L("当前课程进度"), options.WidgetShowProgress, v => options.WidgetShowProgress = v);
                Toggle(L("放学后自动隐藏"), options.WidgetHideWhenDone, v => options.WidgetHideWhenDone = v);
                Pick(L("最多显示"), options.WidgetMaxRows, [0,3,5,8], [L("全部"),L("3 节"),L("5 节"),L("8 节")], v => options.WidgetMaxRows = v);
                break;
            case 3:
                Group(L("外观"));
                Describe(L("这些设置控制打开课表时的视图和课程显示方式。课程时间由学校安排。"));
                Pick(L("主题"), options.Theme, ["System","Light","Dark"], [L("系统"),L("浅色"),L("深色")], v => { options.Theme = v; ThemeManager.Apply(options); });
                Pick(L("课程配色"), options.Palette, ["Google","Pastel","Vivid"], [L("默认"),L("柔和"),L("鲜明")], v => { options.Palette = v; ThemeManager.Apply(options); });
                Pick(L("默认视图"), options.DefaultView, ["Week","Day"], [L("本周"),L("今天")], v => options.DefaultView = v);
                Pick(L("行高"), options.HourHeightMode, ["Compact","Comfortable","Spacious"], [L("紧凑"),L("标准"),L("宽松")], v => options.HourHeightMode = v);
                Pick(L("卡片内容"), options.CardDetail, ["Code","Room"], [L("仅科目"),L("科目和时间")], v => options.CardDetail = v);
                Toggle(L("显示没有课的周末"), options.Weekends == "Always", v => options.Weekends = v ? "Always" : "Auto");
                Toggle(L("24 小时制"), options.Use24Hour, v => options.Use24Hour = v);
                Toggle(L("当前时间线"), options.ShowNowLine, v => options.ShowNowLine = v);
                Toggle(L("淡化已结束的课程"), options.DimPast, v => options.DimPast = v);
                Toggle(L("界面动画"), options.AnimationsEnabled, v => options.AnimationsEnabled = v);
                break;
            case AlertStylePage:
                Group(L("文字与颜色"));
                Toggle(L("浅色背景"), draft.LightAlerts, v => draft = draft with { LightAlerts = v });
                Toggle(L("加粗文字"), draft.Bold, v => draft = draft with { Bold = v });
                Toggle(L("显示表情"), draft.Emoji, v => draft = draft with { Emoji = v });
                Toggle(L("按语气着色"), draft.EmotionColors, v => draft = draft with { EmotionColors = v });
                Range(L("全屏文字占比"), draft.TextScale, 60, 95, 5, "%", v => draft = draft with { TextScale = v });
                Describe(L("全屏文字按可容纳整条消息的最大字号缩放。比例越小，留白越多。"));
                Group(L("横幅布局"));
                Describe(L("选择顶部或底部会覆盖发布者指定的位置。不透明度越低，越容易看到横幅下方的内容。"));
                Toggle(L("横幅正文居中"), draft.CenterBanner, v => draft = draft with { CenterBanner = v });
                Range(L("横幅高度"), draft.BannerHeight, 100, 180, 10, " px", v => draft = draft with { BannerHeight = v });
                Range(L("横幅不透明度"), draft.BannerOpacity, 70, 100, 5, "%", v => draft = draft with { BannerOpacity = v });
                Range(L("横幅最大字号"), draft.BannerSize, 24, 52, 2, " px", v => draft = draft with { BannerSize = v });
                Pick(L("横幅位置"), draft.BannerPosition, ["sender","top","bottom"], [L("按发布设置"),L("顶部"),L("底部")], v => draft = draft with { BannerPosition = v });
                break;
            case VoicePage:
                Group(L("广播朗读"));
                Describe(L("朗读次数以发布者的设置为准，最多不超过所选次数。静音时仍会显示广播。"));
                Range(L("语音音量"), draft.Volume, 0, 100, 5, "%", v => draft = draft with { Volume = v });
                Pick(L("最多朗读次数"), draft.RepeatLimit, [0,1,2,3], [L("静音"),L("1 次"),L("2 次"),L("3 次")], v => draft = draft with { RepeatLimit = v });
                Group(L("临时静音"));
                Pick(L("从现在开始"), draft.QuietUntil > DateTimeOffset.Now ? -1 : 0, [0,15,30,60], [L("关闭"),L("15 分"),L("30 分"),L("1 小时")],
                    v => draft = draft with { QuietUntil = v == 0 ? null : DateTimeOffset.Now.AddMinutes(v) });
                Group(L("启动"));
                Describe(L("如果原客户端仍在运行，启动 Relay 时会提示你先退出原客户端。"));
                Toggle(L("切换客户端时询问"), draft.SwitchPrompt, v => draft = draft with { SwitchPrompt = v });
                break;
            case PrivacyPage:
                Group(L("屏幕预览"));
                if (openPrivacy is not null)
                {
                    privacySummary = Describe(L("默认选项：{0}", PreviewPreferences.Label(privacyMode)));
                    var manage = Ui.Button(L("管理屏幕预览"), kind: "BtnSecondary");
                    manage.Click += (_, _) => openPrivacy();
                    fields.Children.Add(manage);
                    Describe(L("可以提前设置默认选项。收到请求后，也可以单独决定是否共享。"));
                }
                else Describe(L("绑定教室后，可以设置默认屏幕预览选项。"));
                Group(L("广播预告"));
                var reviewSettings = new StackPanel { IsEnabled = draft.ReviewEnabled };
                Toggle(L("启用广播预告"), draft.ReviewEnabled, enabled =>
                {
                    draft = draft with { ReviewEnabled = enabled };
                    reviewSettings.IsEnabled = enabled;
                });
                Describe(L("关闭后，正在等待确认和之后收到的广播都会直接显示。"));
                Toggle(L("允许取消显示"), draft.CancelInReview, v => draft = draft with { CancelInReview = v }, reviewSettings);
                Range(L("全屏广播等待时间"), draft.FullscreenReview, 0, 20, 1, L(" 秒"), v => draft = draft with { FullscreenReview = v }, reviewSettings);
                Range(L("横幅等待时间"), draft.BannerReview, 0, 20, 1, L(" 秒"), v => draft = draft with { BannerReview = v }, reviewSettings);
                Toggle(L("在屏幕上方预告"), draft.ReviewTop, v => draft = draft with { ReviewTop = v }, reviewSettings);
                fields.Children.Add(reviewSettings);
                Describe(L("等待时间设为 0 秒时，该类广播直接显示。"));
                break;
            case LanguagePage:
                foreach (var (code, name) in Languages)
                {
                    var choice = new RadioButton { Content = name, GroupName = "RelayLanguages", IsChecked = code == draftLanguage };
                    choice.SetResourceReference(StyleProperty, "RelayLanguageOption");
                    choice.Checked += (_, _) =>
                    {
                        draftLanguage = code;
                        languageEdited = true;
                        RefreshPreview();
                    };
                    fields.Children.Add(choice);
                }
                Describe(L("保存后应用语言。已打开的窗口可重新打开以刷新文字。"));
                break;
        }
        RefreshPreview();
    }

    public void UpdatePrivacy(PreviewMode? mode)
    {
        privacyMode = mode;
        if (privacySummary is null) return;
        privacySummary.Text = L("默认选项：{0}", PreviewPreferences.Label(mode));
        RefreshPreview();
    }

    private TextBlock Describe(string text)
    {
        var label = Ui.Text(text, 14, "Brush.Ink2");
        label.TextWrapping = TextWrapping.Wrap;
        label.LineHeight = 22;
        label.Margin = new Thickness(0, 6, 0, 12);
        fields.Children.Add(label);
        return label;
    }

    private void Group(string title)
    {
        var label = Ui.Heading(title, 16, "Brush.Primary");
        label.Margin = new Thickness(0, 30, 0, 10);
        fields.Children.Add(label);
        fields.Children.Add(Ui.Rule(2, 6));
    }

    private void Row(string title, FrameworkElement control, Panel? group = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        AutomationProperties.SetName(control, title);
        DockPanel.SetDock(control, Dock.Right);
        row.Children.Add(control);
        var text = Ui.Text(title, 15);
        text.TextWrapping = TextWrapping.Wrap;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 14, 0);
        row.Children.Add(text);
        (group ?? fields).Children.Add(row);
    }

    private void Toggle(string title, bool value, Action<bool> change, Panel? group = null)
    {
        var toggle = new ToggleButton { IsChecked = value };
        toggle.SetResourceReference(StyleProperty, "Switch");
        toggle.Click += (_, _) => { change(toggle.IsChecked == true); RefreshPreview(); };
        Row(title, toggle, group);
    }

    private void Range(string title, int value, int min, int max, int step, string unit, Action<int> change, Panel? group = null)
    {
        var amount = Ui.Heading(value + unit, 14, "Brush.Primary");
        Row(title, amount, group);
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step, IsMoveToPointEnabled = true, Value = value, Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetName(slider, title);
        slider.SetResourceReference(StyleProperty, "RelaySettingsSlider");
        slider.ValueChanged += (_, _) =>
        {
            var next = (int)Math.Round(slider.Value);
            amount.Text = next + unit;
            change(next);
            RefreshPreview();
        };
        (group ?? fields).Children.Add(slider);
    }

    private void Pick<T>(string title, T selected, T[] values, string[] labels, Action<T> change)
    {
        var text = Ui.Text(title, 15);
        text.TextWrapping = TextWrapping.Wrap;
        text.Margin = new Thickness(0, 16, 0, 10);
        fields.Children.Add(text);
        var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 6) };
        for (int i = 0; i < values.Length; i++)
        {
            var choice = values[i];
            var button = new ToggleButton { Content = new TextBlock { Text = labels[i], TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center }, Height = double.NaN, MinHeight = 44, Padding = new Thickness(4, 6, 4, 6), Margin = new Thickness(2),
                IsChecked = EqualityComparer<T>.Default.Equals(choice, selected) };
            button.SetResourceReference(StyleProperty, "SegItem");
            AutomationProperties.SetName(button, title + " " + labels[i]);
            button.Click += (_, _) =>
            {
                foreach (ToggleButton peer in row.Children) peer.IsChecked = peer == button;
                change(choice);
                RefreshPreview();
            };
            row.Children.Add(button);
        }
        fields.Children.Add(row);
    }
}
