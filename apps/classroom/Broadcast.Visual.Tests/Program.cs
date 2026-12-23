using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Broadcast.Classroom;
using Broadcast.Core;

AppBuilder.Configure<Application>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
// Use the production theme so ScrollViewer templates, viewports and interaction are exercised, not just raw measurement.
Application.Current!.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
foreach (var weight in new[] { FontWeight.Normal, FontWeight.Bold })
{
    if (!FontManager.Current.TryGetGlyphTypeface(new Typeface(ClassroomWindow.Font, weight: weight), out var face)
        || face.FamilyName != "Noto Sans SC" || face.Weight != weight
        || "教室课表、隐私和值日".Any(character => !face.TryGetGlyph(character, out _)))
        throw new Exception($"Missing bundled Simplified Chinese glyphs at weight {weight}");
}
Console.WriteLine("PASS bundled Noto Sans SC regular and bold glyphs");
var output = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "broadcast-visual-tests");
Directory.CreateDirectory(output);
var openedSettings = false;
var statusWindow = new StatusWindow(() => ("8-1 在线", true), () => [("学校服务器", "school.example"), ("待发送回执", "0")], () => openedSettings = true);
statusWindow.Show(); Dispatcher.UIThread.RunJobs();
if (!statusWindow.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == "school.example")) throw new Exception("Missing status details");
statusWindow.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "打开设置")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
if (!openedSettings) throw new Exception("Status settings link failed");
statusWindow.Close();
var previewFolder = Directory.CreateTempSubdirectory("relay-previews-");
try
{
    var path = Path.Combine(previewFolder.FullName, "校园.mp4");
    File.WriteAllBytes(path, [1]);
    var preferences = new PreviewPreferences(previewFolder.FullName, Guid.NewGuid());
    var uploader = new PreviewUploader((_, _, _) => Task.FromResult<byte[]>([1]), (_, _, _) => Task.CompletedTask, preferences.ChoiceFor);
    var now = DateTimeOffset.UtcNow;
    var plan = new PreviewPlan("8-1", now, [new(now, now.AddMinutes(10))]);
    bool online = true;
    string? picked = path;
    TaskCompletionSource<string?>? deferredPicker = null;
    var window = new PreviewConsentWindow(uploader, preferences, prompt: false, choice => uploader.ChangeDefault(preferences, choice),
        () => online, _ => deferredPicker?.Task ?? Task.FromResult<string?>(picked));
    window.Show();
    Dispatcher.UIThread.RunJobs();

    Button FindPreviewButton(string label) => window.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, label) && button.IsEffectivelyVisible);
    void PressPreview(string label)
    {
        FindPreviewButton(label).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    bool PreviewText(string text) => window.GetVisualDescendants().OfType<TextBlock>()
        .Any(block => block.IsEffectivelyVisible && block.Text?.Contains(text, StringComparison.Ordinal) == true);
    void CheckPreview(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    using (var screenshot = window.CaptureRenderedFrame()) screenshot?.Save(Path.Combine(output, "relay-preview-default.png"));
    var option = window.GetVisualDescendants().OfType<ComboBox>().Single();
    CheckPreview(option.SelectedIndex == 0 && PreviewText("当前没有屏幕预览请求"), "Missing idle preview state");
    option.SelectedIndex = 2;
    CheckPreview(!FindPreviewButton("保存默认选项").IsEnabled, "Media default could be saved before picking a file");
    PressPreview("选择默认媒体文件");
    CheckPreview(PreviewText(path) && FindPreviewButton("保存默认选项").IsEnabled, "File picker did not update the default draft");
    option.SelectedIndex = 3;
    picked = previewFolder.FullName;
    PressPreview("选择默认媒体文件夹");
    option.SelectedIndex = 2;
    Dispatcher.UIThread.RunJobs();
    CheckPreview(PreviewText(path), "Changing default modes discarded the uncommitted file path");
    picked = null;
    PressPreview("选择默认媒体文件");
    CheckPreview(PreviewText(path) && preferences.DefaultChoice is null, "Canceling the picker changed the draft or wrote settings");

    uploader.UpdateRequest(plan, now);
    window.Update(uploader.Status);
    Dispatcher.UIThread.RunJobs();
    var allow = FindPreviewButton("允许实时屏幕");
    window.Update(uploader.Status with { Error = "test error" });
    Dispatcher.UIThread.RunJobs();
    CheckPreview(ReferenceEquals(allow, FindPreviewButton("允许实时屏幕")), "A preview refresh replaced the selection controls");

    deferredPicker = new();
    PressPreview("选择图片或视频");
    CheckPreview(!FindPreviewButton("允许实时屏幕").IsEffectivelyEnabled, "Request controls stayed active while the native picker was open");
    var next = plan with { Since = now.AddSeconds(1) };
    uploader.UpdateRequest(next, now);
    window.Update(uploader.Status);
    deferredPicker.SetResult(path);
    Dispatcher.UIThread.RunJobs();
    CheckPreview(uploader.Status.Choice is null, "A file picked for an earlier request affected a new request");
    deferredPicker = null;
    picked = path;
    PressPreview("选择图片或视频");
    CheckPreview(window.IsVisible && PreviewText("本地视频帧（校园.mp4）") && PreviewText("等待首次上传"),
        "The management window did not show the selected video and pending upload");
    CheckPreview(PreviewSource.Label(new(PreviewMode.File, "校园.PNG")) == "本地图片" &&
        PreviewSource.Label(new(PreviewMode.Folder, previewFolder.FullName)) == "本地媒体文件夹",
        "Preview labels did not distinguish local images and folders");

    uploader.TickAsync(now, default).GetAwaiter().GetResult();
    var stop = FindPreviewButton("停止共享");
    window.Update(uploader.Status);
    CheckPreview(PreviewText("正在共享预览") && ReferenceEquals(stop, FindPreviewButton("停止共享")),
        "Successful upload did not update the activity while preserving the controls");
    online = false;
    window.Update(uploader.Status);
    CheckPreview(PreviewText("离线，预览已暂停"), "The preview still showed active upload while offline");
    online = true;
    window.Update(uploader.Status);
    Dispatcher.UIThread.RunJobs();
    using (var screenshot = window.CaptureRenderedFrame()) screenshot?.Save(Path.Combine(output, "relay-preview-active.png"));

    PressPreview("保存默认选项");
    CheckPreview(preferences.DefaultChoice == new PreviewChoice(PreviewMode.File, path) &&
        !FindPreviewButton("保存默认选项").IsEnabled, "Saving the default did not persist the selected file or clear the draft");
    PressPreview("停止共享");
    CheckPreview(uploader.Status.Choice?.Mode == PreviewMode.Decline && PreviewText("已拒绝本次请求"),
        "Stop sharing did not update the current request");
    PressPreview("允许实时屏幕");
    CheckPreview(PreviewText("实时主屏幕截图") && PreviewText("等待首次上传") && !PreviewText("本地视频帧"),
        "Changing the source left stale video or upload status in the window");
    window.CloseForReceiverStop();

    File.Delete(path);
    var future = next with { Since = now.AddSeconds(2) };
    uploader.UpdateRequest(future, now);
    CheckPreview(uploader.Status.Choice is null, "Missing saved media did not fall back to asking");
    var prompt = new PreviewConsentWindow(uploader, preferences, prompt: true, _ => { });
    prompt.Show();
    Dispatcher.UIThread.RunJobs();
    uploader.UpdateRequest(null, now);
    prompt.Update(uploader.Status);
    CheckPreview(!prompt.IsVisible, "Expired automatic consent prompt stayed on screen");

    uploader.UpdateRequest(future, now);
    var stopping = new PreviewConsentWindow(uploader, preferences, prompt: true, _ => { });
    stopping.Show();
    stopping.CloseForReceiverStop();
    CheckPreview(uploader.Status.Choice is null, "Stopping the receiver recorded an operator decision");
    var dismissed = new PreviewConsentWindow(uploader, preferences, prompt: true, _ => { });
    dismissed.Show();
    dismissed.Close();
    CheckPreview(uploader.Status.Choice?.Mode == PreviewMode.Ignore, "Closing an unanswered prompt did not record Ignore");
    Console.WriteLine("PASS preview source, persistent draft, picker rollover, upload state, and prompt dismissal");
}
finally { previewFolder.Delete(recursive: true); }
var sendConfig = new ServiceConfig("https://school.example", "fixture");
using (var deviceBackend = new BackendClient(sendConfig, device: new DeviceCredential("device-id", "device@test.local", "fixture")))
{
    RelayText.UseLanguage("en-US");
    var sendWindow = new SendWindow(sendConfig, deviceBackend);
    sendWindow.Show();
    Dispatcher.UIThread.RunJobs();
    var selectors = sendWindow.GetVisualDescendants().OfType<ComboBox>().ToArray();
    var send = sendWindow.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "Send request"));
    var request = sendWindow.GetVisualDescendants().OfType<TextBox>()
        .Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Request JSON");
    if (!send.IsEnabled || (selectors[1].SelectedItem as RpcRequest)?.Name != "display_state")
        throw new Exception("Send window did not default to the device read operation");
    request.Text = "{  }";
    selectors[0].SelectedIndex = 1;
    Dispatcher.UIThread.RunJobs();
    if (send.IsEnabled || (selectors[1].SelectedItem as RpcRequest)?.Name != "classroom_status")
        throw new Exception("Teacher requests were not gated by sign-in");
    selectors[1].SelectedItem = RpcRequests.TeacherAccount.Single(operation => operation.Label == "create_broadcast · banner");
    Dispatcher.UIThread.RunJobs();
    foreach (var operation in RpcRequests.Device.Concat(RpcRequests.TeacherAccount))
        new RequestForm(_ => { }).Build(operation, operation.Example());
    TextBox Field(string key) => sendWindow.GetVisualDescendants().OfType<TextBox>()
        .Single(box => Avalonia.Automation.AutomationProperties.GetName(box) == key);
    Field("p_body").Text = "Hello";
    if (!request.Text!.Contains("Hello")) throw new Exception("Form did not update JSON");
    request.Text = request.Text.Replace("Hello", "Welcome");
    Dispatcher.UIThread.RunJobs();
    if (Field("p_body").Text != "Welcome") throw new Exception("JSON did not update form");
    var addRoom = sendWindow.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "+ Add item"));
    addRoom.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
    Field("p_classrooms[1]").Text = "8-2";
    if (!request.Text!.Contains("8-2")) throw new Exception("Array editing failed");
    var tabs = sendWindow.GetVisualDescendants().OfType<TabControl>().Single();
    tabs.SelectedIndex = 1;
    Dispatcher.UIThread.RunJobs();
    if (request.Text?.Contains("p_banner_position") != true ||
        !sendWindow.GetVisualDescendants().OfType<TextBox>().Any(box => box.Text?.Contains("additionalProperties") == true))
        throw new Exception("Send window is missing its example or schema");
    tabs.SelectedIndex = 0;
    Dispatcher.UIThread.RunJobs();
    using (var frame = sendWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "relay-send.png"));
    selectors[0].SelectedIndex = 0;
    if (request.Text != "{  }") throw new Exception("Switching identity discarded an edited device request");
    var map = new TopologyWindow(sendConfig, null, "device-id");
    map.Show();
    map.Display(new ClassroomStatus(DateTimeOffset.Now, [new("8-1", "device-id", "Demo", null, true),
        new("8-2", null, null, null, false)]), "device-id");
    Dispatcher.UIThread.RunJobs();
    if (!map.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Demo") == true))
        throw new Exception("Missing topology device");
    using (var frame = map.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "relay-topology.png"));
    map.Close();
    sendWindow.Close();
    RelayText.UseLanguage("zh-CN");
    Console.WriteLine("PASS Send operation selection, request draft, schema, and teacher sign-in gate");
}
var importFolder = Directory.CreateTempSubdirectory("relay-import-");
try
{
    var path = Path.Combine(importFolder.FullName, "appsettings.json");
    var config = new ServiceConfig("https://school.example", "anon", "admin@example.org",
        new TencentTtsConfig("demo", "secret-value"));
    void SaveConfig(ServiceConfig value) => File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(value, Json.Options));
    SaveConfig(config);
    var location = new ConfigLocation(importFolder.FullName, importFolder.FullName);
    var setup = new SetupWindow(new(), null, location: location, suggest: () => path);
    ServiceConfig? selected = null;
    setup.ConfigSelected += value => selected = value;
    setup.Show(); Dispatcher.UIThread.RunJobs();
    Button Find(string label) => setup.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, label));
    void Press(string label)
    {
        Find(label).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    void Capture(string name)
    {
        if (setup.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text?.Contains("secret-value") == true))
            throw new Exception("Import disclosed a secret");
        using var frame = setup.CaptureRenderedFrame();
        frame?.Save(Path.Combine(output, name + ".png"));
    }
    Capture("relay-import");
    SaveConfig(config with { SupabaseUrl = "https://changed.example" });
    Press("连接校园广播");
    if (selected != null) throw new Exception("Accepted changed config");
    Press("选择其他位置");
    Press("稍后设置");
    SaveConfig(config);
    setup = new SetupWindow(new(), null, location: location, suggest: () => path);
    setup.ConfigSelected += value => selected = value;
    setup.Show(); Dispatcher.UIThread.RunJobs();
    Press("连接校园广播");
    if (selected != config || location.Load() != config) throw new Exception("Failed to save selection");
    setup = new SetupWindow(config, new DeviceCredential("test", "demo", "dummy"), location: location);
    setup.Show();
    setup.ShowConnection();
    setup.ConnectionStatus("8-1 在线", online: true);
    Dispatcher.UIThread.RunJobs();
    Capture("relay-online");
    Press("关闭窗口，保持后台运行");
    setup = new SetupWindow(new(), null, location: location, suggest: () => null);
    setup.Show(); Dispatcher.UIThread.RunJobs();
    Capture("relay-browse");
    Press("稍后设置");
    Console.WriteLine("PASS one-click import, file change rejection, online status and fallback");
}
finally { importFolder.Delete(true); }
var languageExample = new Delivery(Guid.NewGuid(), Guid.NewGuid(), "请班长领取材料", DateTimeOffset.UtcNow,
    DateTimeOffset.UtcNow.AddSeconds(30), "王老师");
foreach (var (locale, _) in RelayText.Languages)
{
    RelayText.UseLanguage(locale);
    var localizedReview = new ReviewWindow(languageExample, new ServerClock());
    localizedReview.Show();
    Dispatcher.UIThread.RunJobs();
    var cancelText = locale.StartsWith("en", StringComparison.Ordinal) ? "Cancel display" : "取消显示";
    if (localizedReview.Message.Text != languageExample.Body ||
        !localizedReview.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, cancelText)))
        throw new Exception($"Review labels or original school message were incorrect for {locale}");
    if (locale == "en-US")
    {
        using var preview = localizedReview.CaptureRenderedFrame();
        preview?.Save(Path.Combine(output, "review-en.png"));
    }
    localizedReview.Dismiss();
}
RelayText.UseLanguage("zh-CN");
Console.WriteLine("PASS localized review in all four languages with original school text");

foreach (var action in new[] { "timeout", "cancel", "edit", "draft" })
{
    var alert = new Delivery(Guid.NewGuid(), Guid.NewGuid(), "请各班班长到大厅领取材料", DateTimeOffset.UtcNow,
        DateTimeOffset.UtcNow.AddSeconds(30), "王老师");
    var prompt = new ReviewWindow(alert, new ServerClock());
    prompt.Show(); Dispatcher.UIThread.RunJobs();
    void Click(string text)
    {
        prompt.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
    prompt.Tick(TimeSpan.FromSeconds(14.9));
    if (prompt.Answer.IsCompleted) throw new Exception("Review elapsed early");
    if (action == "cancel") Click("取消显示");
    if (action is "edit" or "draft")
    {
        Click("修改");
        prompt.Message.Text = "修改后的内容";
        Dispatcher.UIThread.RunJobs();
        if (action == "edit") Click("确认修改");
    }
    if (action == "timeout")
    {
        prompt.Tick(TimeSpan.Zero);
        using var preview = prompt.CaptureRenderedFrame();
        preview?.Save(Path.Combine(output, "review.png"));
    }
    prompt.Tick(TimeSpan.FromSeconds(15));
    if (!prompt.Answer.IsCompletedSuccessfully || prompt.Answer.Result != (action switch
        { "cancel" => null, "edit" => "修改后的内容", _ => alert.Body }))
        throw new Exception("Unexpected review result: " + action);
    prompt.Dismiss();
}
Console.WriteLine("PASS review: timeout, draft, cancel and confirm");
var privacyAlert = new Delivery(Guid.NewGuid(), Guid.NewGuid(), "请查看课表", DateTimeOffset.UtcNow,
    DateTimeOffset.UtcNow.AddSeconds(30), "王老师");
var cancellationOff = new RelayProfile { CancelInReview = false };
var privatePrompt = new ReviewWindow(privacyAlert, new ServerClock(), cancellationOff);
privatePrompt.Show();
Dispatcher.UIThread.RunJobs();
var cancelAction = privatePrompt.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, "取消显示"));
if (cancelAction.IsVisible) throw new Exception("Disabled cancellation was visible in review");
cancelAction.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
if (privatePrompt.Answer.IsCompleted) throw new Exception("Disabled cancellation was still actionable");
privatePrompt.Dismiss();

var reviewPolicy = new RelayProfile();
var reviewPrivacy = new BroadcastReview(new ServerClock(), () => reviewPolicy);
var pendingReview = reviewPrivacy.AskAsync(privacyAlert, default);
Dispatcher.UIThread.RunJobs();
if (pendingReview.IsCompleted) throw new Exception("Enabled review bypassed its prompt");
reviewPolicy = reviewPolicy with { ReviewEnabled = false };
reviewPrivacy.ApplyPrivacy(reviewPolicy);
var reviewDeadline = DateTime.UtcNow.AddSeconds(3);
while (!pendingReview.IsCompleted && DateTime.UtcNow < reviewDeadline)
{
    Dispatcher.UIThread.RunJobs();
    Thread.Sleep(1);
}
if (!pendingReview.IsCompletedSuccessfully || pendingReview.Result != privacyAlert.Body)
    throw new Exception("Review bypass did not show the waiting original");
var bannerBypass = reviewPrivacy.AskAsync(privacyAlert with { Style = "banner" }, default);
Dispatcher.UIThread.RunJobs();
if (!bannerBypass.IsCompletedSuccessfully || bannerBypass.Result != privacyAlert.Body)
    throw new Exception("Review bypass did not apply to a new banner");
Console.WriteLine("PASS broadcast privacy: disable cancellation and bypass waiting or incoming review");

foreach (var (name, body, emotion, width, height) in new[]
{
    ("long", string.Concat(Enumerable.Repeat("请同学们整理好课本，保持教室安静。", 16)), "sad", 1366, 768),
    ("mixed", "各位老师、同学：\n今天的英语活动在 15:30 开始。\nPlease return to classroom 8-1. Thank you!", "warning", 1280, 720),
})
{
    var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), body, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(30),
        "王老师", 1, true, emotion, 101001);
    var window = new BroadcastWindow(delivery) { WindowState = WindowState.Normal, Width = width, Height = height };
    window.Show(); Dispatcher.UIThread.RunJobs();
    var text = window.Body;
    if (text.Text != body || text.TextAlignment != TextAlignment.Center || text.FontSize < 28 || window.Teacher.Text != "王老师 发布" || !window.Emoji.IsVisible)
        throw new Exception(name + ": content, alignment or readable size failed");
    text.Measure(new Size(width - 128, double.PositiveInfinity));
    if (text.DesiredSize.Height > height - 256 + 1 || text.DesiredSize.Width > width - 128 + 1)
        throw new Exception(name + ": text overflows the screen");
    if (!window.Topmost || window.SystemDecorations != SystemDecorations.None || window.ShowInTaskbar)
        throw new Exception(name + ": broadcast window chrome is visible");
    using var frame = window.CaptureRenderedFrame();
    frame?.Save(Path.Combine(output, name + ".png"));
    Console.WriteLine($"PASS {name}: {width}x{height}, font {text.FontSize:F1}px, height {text.DesiredSize.Height:F1}px");
    window.Dismiss();
}

var colors = new HashSet<string?>();
foreach (var emotion in new[] { "normal", "happy", "sad", "angry", "warning" })
{
    var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), "颜色测试", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(30),
        "李老师", 0, false, emotion, 101004);
    var window = new BroadcastWindow(delivery) { WindowState = WindowState.Normal, Width = 1280, Height = 720 };
    window.Show(); Dispatcher.UIThread.RunJobs(); colors.Add(window.Body.Foreground?.ToString());
    if ((emotion == "normal") == window.Emoji.IsVisible) throw new Exception(emotion + ": emoji visibility failed");
    window.ShowCloseButton(); Dispatcher.UIThread.RunJobs();
    if (!window.CloseButton.IsVisible) throw new Exception(emotion + ": manual close button is hidden");
    window.Dismiss();
}
if (colors.Count != 5) throw new Exception("Emotion text colors are not distinct");
Console.WriteLine("PASS emotion colors, emoji and manual close button");

foreach (var (name, body, width) in new[] { ("banner-short", "请各班班长到大厅领取材料", 1920), ("banner-long", string.Concat(Enumerable.Repeat("请同学们下课后到操场集合，", 7))[..80], 1366) })
{
    var delivery = new Delivery(Guid.NewGuid(), Guid.NewGuid(), body, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(30),
        "王老师", 0, true, "warning", 101001, "banner", "top");
    var window = new BannerWindow { Width = width };
    window.Present(delivery); window.Show(); Dispatcher.UIThread.RunJobs();
    var text = window.Body;
    if (text.Text != body || text.FontSize < 20 || window.Teacher.Text != "王老师" || !window.Emoji.IsVisible)
        throw new Exception(name + ": content or readable size failed");
    if (!window.Topmost || window.ShowInTaskbar || window.SystemDecorations != SystemDecorations.None || window.Height != BannerWindow.StripHeight)
        throw new Exception(name + ": banner must be a topmost strip without chrome");
    if (text.Bounds.Height > BannerWindow.StripHeight - 24 + 1) throw new Exception(name + ": banner text overflows the strip");
    using var frame = window.CaptureRenderedFrame();
    frame?.Save(Path.Combine(output, name + ".png"));
    Console.WriteLine($"PASS {name}: {width}px, font {text.FontSize:F1}px");
    window.Dismiss();
}

static DisplayItem Item(string kind, DisplayContent content, string teacher = "李老师") =>
    new(Guid.NewGuid(), kind, content, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(2), teacher);

foreach (var (name, count, entries, width, height) in new[]
{
    ("board-five", 5, new[] { "公告内容1", "公告内容2" }, 1536, 864),
    ("board-medium", 1, Enumerable.Range(1, 8).Select(i => $"第{i}条：请同学们按时完成作业并带齐学习用品，周五前交回执").ToArray(), 1093, 614),
    ("board-long", 1, Enumerable.Range(1, 12).Select(i => $"第{i}条：" + string.Concat(Enumerable.Repeat("请同学们按时完成作业并带齐学习用品，", 6))[..95]).ToArray(), 1093, 614),
})
{
    var board = new BoardWindow { Width = width, Height = height };
    board.Present(Enumerable.Range(1, count).Select(i => Item("board", new DisplayContent($"今日公告{i}", entries))).ToArray(), []); board.Show(); Dispatcher.UIThread.RunJobs();
    if (board.Topmost || !board.ShowInTaskbar || board.Title != "公告") throw new Exception(name + ": board must be a normal window");
    // Only content too long for the window at the smallest size may scroll.
    if (board.Boards.Bounds.Height > board.ClientSize.Height - 80 + 1 && board.BaseSize > 14.5) throw new Exception(name + ": board overflows its window");
    if (name != "board-long" && board.BaseSize < 22) throw new Exception(name + ": board text below readable size");
    if (name == "board-five" && board.Columns < 2) throw new Exception(name + ": short boards should spread into columns");
    if (board.BaseSize > 40) throw new Exception(name + ": board text above the size cap");
    using var frame = board.CaptureRenderedFrame(); frame?.Save(Path.Combine(output, name + ".png"));
    Console.WriteLine($"PASS {name}: {width}x{height}, {board.Columns} column(s), font {board.BaseSize:F1}px");
    board.Dismiss();
}

foreach (var theme in new[] { "plain", "festive", "joyful", "fresh", "tech", "safety" })
{
    var board = new BoardWindow { Width = 1280, Height = 720 };
    board.Present([Item("board", new DisplayContent("国庆放假通知", ["10月1日至7日放假，8日正常上课", "假期外出注意安全，不到河边玩水"], Theme: theme)),
        Item("board", new DisplayContent("旧公告", ["较早的公告沿用最新公告的背景"], Theme: "plain"))], []);
    board.Show(); Dispatcher.UIThread.RunJobs();
    if ((theme == "plain") != (board.Background == Brushes.White) || board.LookName != theme) throw new Exception("board-" + theme + ": background does not follow the newest board");
    using var frame = board.CaptureRenderedFrame(); frame?.Save(Path.Combine(output, "board-" + theme + ".png"));
    board.Dismiss();
}
Console.WriteLine("PASS board themes: the newest board sets the background");

var (raised, celebrated) = (0, 0);
var today = DateOnly.FromDateTime(DateTime.Now);
Celebration[] birthdays = [new("胡昊凯 Martin", today), new("许书杨 Sophia", today.AddDays(1))];
var flagBoard = new BoardWindow(() => raised++, () => celebrated++) { Width = 1280, Height = 720 };
var morning = Item("board", new DisplayContent("晨会通知", Enumerable.Range(1, 6).Select(i => $"第{i}条：请同学们按时完成作业并带齐学习用品").ToArray(), Flag: true));
flagBoard.Present([morning], []);
flagBoard.Show(); Dispatcher.UIThread.RunJobs();
if (flagBoard.BirthdayButton.IsVisible) throw new Exception("board-flag: no birthday, no birthday button");
var textBottom = flagBoard.Boards.TranslatePoint(new Point(0, flagBoard.Boards.Bounds.Height), flagBoard)!.Value.Y;
if (!flagBoard.FlagButton.IsVisible || flagBoard.FlagButton.TranslatePoint(default, flagBoard)!.Value.Y < textBottom + 12)
    throw new Exception("board-flag: the flag button must show below the text");
flagBoard.FlagButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
if (raised != 1) throw new Exception("board-flag: the flag button does nothing");
flagBoard.Present([morning], birthdays); Dispatcher.UIThread.RunJobs();
if (!flagBoard.BirthdayButton.IsVisible || !flagBoard.FlagButton.IsVisible) throw new Exception("board-flag: a morning board with a birthday shows both buttons");
flagBoard.BirthdayButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
if (celebrated != 1) throw new Exception("board-flag: the birthday button does nothing");
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = flagBoard.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "board-flag.png"));
flagBoard.Present([Item("board", new DisplayContent("国庆升旗", ["请同学们起立"], Theme: "festive", Flag: true))], birthdays);
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = flagBoard.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "board-flag-festive.png"));
if (flagBoard.BirthdayButton.IsVisible) throw new Exception("board-flag: only the morning meeting board offers the birthday greeting");
flagBoard.Present([Item("board", new DisplayContent("通知", ["没有升旗"]))], []); Dispatcher.UIThread.RunJobs();
if (flagBoard.FlagButton.IsVisible) throw new Exception("board-flag: boards without the flag must hide the button");
flagBoard.Dismiss();
Console.WriteLine("PASS board-flag: button below the text raises the flag");

var anthem = new SilentAudio();
var flag = new PlaybackWindow(anthem, "anthem.wav", new FlagScene()) { WindowState = WindowState.Normal, Width = 1366, Height = 768 };
flag.Show(); Dispatcher.UIThread.RunJobs();
if (!flag.Topmost || flag.ShowInTaskbar || anthem.Played < 1_000_000) throw new Exception("flag: must be topmost and play the anthem");
foreach (var seconds in new[] { 0, 1 })
{
    flag.Scene.Seconds = seconds; flag.Scene.InvalidateVisual();
    AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
    using var frame = flag.CaptureRenderedFrame(); frame?.Save(Path.Combine(output, $"flag-{seconds}.png"));
}
flag.MouseDown(new Point(400, 300), Avalonia.Input.MouseButton.Left);
for (var i = 0; i < 20 && flag.IsVisible; i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
if (flag.IsVisible || !anthem.Stopped) throw new Exception("flag: a tap must stop the anthem and close the window");

// The stars sit on the flag's 30 × 20 grid at any pixel size, and land in place when the screen is scaled.
(byte R, byte G, byte B) Pixel(Avalonia.Media.Imaging.Bitmap bitmap, int x, int y)
{
    var buffer = new byte[4];
    var pin = System.Runtime.InteropServices.GCHandle.Alloc(buffer, System.Runtime.InteropServices.GCHandleType.Pinned);
    try { bitmap.CopyPixels(new PixelRect(x, y, 1, 1), pin.AddrOfPinnedObject(), 4, 4); } finally { pin.Free(); }
    return bitmap.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? (buffer[0], buffer[1], buffer[2]) : (buffer[2], buffer[1], buffer[0]);
}
bool Yellow((byte R, byte G, byte B) p) => p.R > 200 && p.G > 170 && p.B < 90;
bool Red((byte R, byte G, byte B) p) => p.R > 150 && p.G < 80 && p.B < 80;
foreach (var width in new[] { 300, 450, 600 })
{
    using var art = FlagArt.Bitmap(new PixelSize(width, width * 2 / 3));
    int At(double units) => (int)(units * width / 30);
    if (!Yellow(Pixel(art, At(5), At(5))) || !Yellow(Pixel(art, At(10), At(2))) || !Yellow(Pixel(art, At(12), At(7)))
        || !Red(Pixel(art, At(5), At(1.5) - 2)) || !Red(Pixel(art, At(20), At(10))) || !Red(Pixel(art, At(8), At(10))))
        throw new Exception($"flag: stars misplaced at {width}px");
}
var scaled = new FlagScene();
scaled.Measure(new Size(600, 400)); scaled.Arrange(new Rect(0, 0, 600, 400));
using (var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1200, 800), new Vector(192, 192)))
{
    frame.Render(scaled);
    // The flag is 540 × 360 at (30, 20); positions double in a 200% frame.
    int X(double units) => (int)((30 + units * 18) * 2);
    int Y(double units) => (int)((20 + units * 18) * 2);
    if (!Yellow(Pixel(frame, X(5), Y(5))) || !Yellow(Pixel(frame, X(10), Y(2) + 2)) || !Red(Pixel(frame, X(20), Y(10))) || !Red(Pixel(frame, X(8), Y(10))))
        throw new Exception("flag: stars misplaced on a 200% screen");
    frame.Save(Path.Combine(output, "flag-200.png"));
}
Console.WriteLine("PASS flag: anthem plays, a tap ends it, stars in place at any scaling");

var song = new SilentAudio();
var party = new PlaybackWindow(song, "birthday.wav", new BirthdayScene(birthdays, today)) { WindowState = WindowState.Normal, Width = 1366, Height = 768 };
party.Show(); Dispatcher.UIThread.RunJobs();
if (song.Played < 100_000) throw new Exception("birthday: the song must play");
party.Scene.Seconds = 3; party.Scene.Advance();
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = party.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "birthday.png"));
party.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
for (var i = 0; i < 20 && party.IsVisible; i++) { Thread.Sleep(10); Dispatcher.UIThread.RunJobs(); }
if (party.IsVisible) throw new Exception("birthday: Esc must close the window");
if (BirthdayArt.Label(birthdays[1], today) != (today.AddDays(1).DayOfWeek == DayOfWeek.Saturday ? "许书杨 Sophia（周六）" : "许书杨 Sophia（周日）"))
    throw new Exception("birthday: a weekend birthday must name its day");
Console.WriteLine("PASS birthday: the song plays with the greeting and Esc ends it");

var clock = new ServerClock();
var countdown = new CountdownWindow(clock);
countdown.Present(Item("countdown", new DisplayContent(Label: "距离下课")) with { EndsAt = clock.Now.AddMinutes(25).AddSeconds(-0.5) });
countdown.Show(); Dispatcher.UIThread.RunJobs();
if (!countdown.Topmost || countdown.ShowInTaskbar || countdown.Digits.Text != "25:00" || countdown.Label.Text != "距离下课")
    throw new Exception("countdown: must be a topmost corner timer");
countdown.Present(Item("countdown", new DisplayContent(Label: "距离放学")) with { EndsAt = clock.Now.AddHours(10) });
Dispatcher.UIThread.RunJobs();
// "10:00:00" is wider than the column, so it must be scaled down to fit rather than cut off.
if (countdown.Bounds.Width > NotesWindow.ColumnWidth + .5 || countdown.Digits.DesiredSize.Width <= ((Viewbox)countdown.Digits.Parent!).Bounds.Width)
    throw new Exception("countdown: hour digits must shrink to fit the column");
if (CountdownWindow.Format(TimeSpan.FromSeconds(3725)) != "1:02:05" || CountdownWindow.Format(TimeSpan.FromSeconds(-3)) != "00:00")
    throw new Exception("countdown: digit format failed");
using (var frame = countdown.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "countdown.png"));
Console.WriteLine("PASS countdown: topmost, label and digits");
countdown.Dismiss();

string DayText(int ahead) => DateOnly.FromDateTime(clock.Now.LocalDateTime).AddDays(ahead).ToString("yyyy-MM-dd");
string Shown(TextBlock block) => string.Concat(block.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text));
DisplayItem Day(string label, int ahead) => Item("countdown", new DisplayContent(Label: label, Date: DayText(ahead))) with { EndsAt = clock.Now.AddDays(ahead + 1) };
var noteItems = new[] { "yellow", "blue", "green", "pink" }.Select((color, i) =>
    Item("note", new DisplayContent(Text: i == 3 ? string.Concat(Enumerable.Repeat("记得带体育服和水杯，", 6)) : $"第{i + 1}张便签", Color: color))).ToArray();
var notesWindow = new NotesWindow();
notesWindow.Present(noteItems, [], today);
notesWindow.Show(); Dispatcher.UIThread.RunJobs();
if (notesWindow.Topmost || notesWindow.ShowInTaskbar || notesWindow.Cards.Children.Count != 4) throw new Exception("notes: must be four non-topmost cards");
using (var frame = notesWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "notes.png"));
// A short screen pushes the stack into more columns, all within the height limit.
notesWindow.Cards.MaxHeight = 300; Dispatcher.UIThread.RunJobs();
// Headless capture returns the last rendered frame, so a change made after showing needs a fresh render first.
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
var columns = notesWindow.Cards.Children.GroupBy(card => card.Bounds.X).ToArray();
if (columns.Length < 2 || notesWindow.Cards.Children.Any(card => card.Bounds.Bottom > 300.5) || notesWindow.Cards.Children[0].Bounds.X < columns.Max(c => c.Key))
    throw new Exception("notes: overflowing cards must move into a new column");
using (var frame = notesWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "notes-columns.png"));
Console.WriteLine($"PASS notes: {columns.Length} columns within 300px");
notesWindow.Present(noteItems[..2], birthdays, today); notesWindow.Cards.MaxHeight = 1000;
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
if (notesWindow.Cards.Children.Count != 3) throw new Exception("notes: the birthday card must lead the notes");
using (var frame = notesWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "notes-birthday.png"));
notesWindow.Dismiss();

// Notes retain every Unicode scalar, newline and requested font size; oversized text scrolls instead of shrinking or overflowing.
var longNote = string.Concat(Enumerable.Repeat("便签😀\n", 75));
foreach (var font in new[] { 18d, 20d, 28d })
{
    var longWindow = new NotesWindow();
    longWindow.Present([Item("note", new DisplayContent(Text: longNote, FontSize: font))], [], today);
    longWindow.Place(top: 300); longWindow.Show(); Dispatcher.UIThread.RunJobs();
    var card = (Border)longWindow.Cards.Children.Single();
    var bodyScroll = card.GetVisualDescendants().OfType<ScrollViewer>().Single();
    var bodyText = (TextBlock)bodyScroll.Content!;
    if (bodyText.Text != longNote || bodyText.FontSize != font || bodyText.TextWrapping != TextWrapping.Wrap
        || bodyScroll.Extent.Height <= bodyScroll.Viewport.Height || bodyScroll.Viewport.Height <= 24
        || card.Bounds.Height > longWindow.Cards.MaxHeight + .5)
        throw new Exception($"note-300-{font}: text/size/scroll failed; selected={bodyText.FontSize}, extent={bodyScroll.Extent}, viewport={bodyScroll.Viewport}, card={card.Bounds}, max={longWindow.Cards.MaxHeight}");
    bodyScroll.Offset = new Vector(0, bodyScroll.Extent.Height); Dispatcher.UIThread.RunJobs();
    if (bodyScroll.Offset.Y <= 0 || bodyScroll.Offset.Y + bodyScroll.Viewport.Height < bodyScroll.Extent.Height - 1)
        throw new Exception($"note-300-{font}: the final line is unreachable");
    AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
    using (var frame = longWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, $"note-300-{font}.png"));
    // Render the same bounded card at 150% and 200%; DIP size and the readable font must be unchanged.
    foreach (var factor in new[] { 1.5, 2d })
    {
        using var frame = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Math.Ceiling(card.Bounds.Width * factor), (int)Math.Ceiling(card.Bounds.Height * factor)), new Vector(96 * factor, 96 * factor));
        frame.Render(card); frame.Save(Path.Combine(output, $"note-300-{font}-{factor * 100:F0}dpi.png"));
        if (bodyText.FontSize != font) throw new Exception("note: DPI changed the chosen font");
    }
    longWindow.Dismiss();
}
var crowded = new NotesWindow();
crowded.Present(Enumerable.Range(0, 12).Select(_ => Item("note", new DisplayContent(Text: longNote, FontSize: 28))).ToArray(), [], today);
crowded.Show(); Dispatcher.UIThread.RunJobs();
var across = (ScrollViewer)crowded.Content!;
if (across.Extent.Width <= across.Viewport.Width || crowded.Bounds.Width > crowded.Screens.Primary!.WorkingArea.Width / crowded.Screens.Primary.Scaling - 47)
    throw new Exception("notes-300-many: columns must remain reachable within screen width");
across.Offset = new Vector(across.Extent.Width, 0); Dispatcher.UIThread.RunJobs();
if (across.Offset.X <= 0) throw new Exception("notes-300-many: horizontal scroll cannot reach all notes");
crowded.Dismiss();
Console.WriteLine("PASS long notes: 300 Unicode scalars, 18/20/28px, final-line scrolling, bounded columns, 150/200% rendering");

var dutyNote = Item("note", new DisplayContent(Text: "白板：同学甲\n扫地：同学乙", Color: "green", Duty: true));
var ordinary = Item("note", new DisplayContent(Text: "普通绿色便签", Color: "green"));
var dutyWindow = new NotesWindow();
dutyWindow.Present([dutyNote, ordinary], [], today); dutyWindow.Show(); Dispatcher.UIThread.RunJobs();
var dutyCard = (Border)dutyWindow.Cards.Children[0]; var greenCard = (Border)dutyWindow.Cards.Children[1];
if (dutyCard.Tag as string != "roster-card" || dutyCard.Background?.ToString() == greenCard.Background?.ToString()
    || !dutyCard.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "今日值日" && t.FontSize == 21)) throw new Exception("duty: distinct card styling missing");
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = dutyWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "duty-card.png"));
if (Environment.GetEnvironmentVariable("BROADCAST_ROSTER_CAPTURE") is { } capture)
{
    var cards = System.Text.Json.JsonSerializer.Deserialize<DisplayItem[]>(File.ReadAllText(capture), Json.Options)!;
    var rosters = new NotesWindow();
    rosters.Present(cards, [], today);
    WindowLayer.ShowBehindLesson(rosters);
    Dispatcher.UIThread.RunJobs();
    if (rosters.Cards.Children.Count != cards.Length || rosters.ShowInTaskbar || rosters.ShowActivated)
        throw new Exception("weekly roster layout or activation failed");
    AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
    using var frame = rosters.CaptureRenderedFrame();
    frame!.Save(Path.Combine(output, "weekly-rosters.png"));
    rosters.Dismiss();
}
dutyWindow.Dismiss();
Console.WriteLine("PASS duty: dedicated card distinct from green notes");

var orderedBoard = new BoardWindow { Width = 1000, Height = 700 };
orderedBoard.Present([Item("board", new DisplayContent("顺序测试", ["第三条先", "第一条中", "第二条后"]), "李老师")], []);
orderedBoard.Show(); Dispatcher.UIThread.RunJobs();
var boardTexts = orderedBoard.Boards.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
if (!boardTexts.Where(t => new[] { "第三条先", "第一条中", "第二条后" }.Contains(t)).SequenceEqual(new[] { "第三条先", "第一条中", "第二条后" })
    || !boardTexts.Any(t => t?.StartsWith("李老师，") == true))
    throw new Exception("board: received entry order or teacher name changed");
orderedBoard.Dismiss();
Console.WriteLine("PASS board: received entry ordering and teacher name");

var dayWindow = new DayCountWindow(clock);
dayWindow.Present([Day("距离期末", 23), Day("距离中考", 90), Day("距离运动会", 5)]);
dayWindow.Show(); Dispatcher.UIThread.RunJobs();
var firstDigits = (TextBlock)((StackPanel)((Border)dayWindow.Cards.Children[0]).Child!).Children[1];
if (dayWindow.Topmost || dayWindow.ShowInTaskbar || dayWindow.Cards.Children.Count != 3 || Shown(firstDigits) != "23 天")
    throw new Exception("days: must be three day counts in a window others can cover");
if (DayCountWindow.Days(DateOnly.FromDateTime(clock.Now.LocalDateTime), clock.Now) != "今天") throw new Exception("days: the day itself must read 今天");
using (var frame = dayWindow.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "days.png"));
Console.WriteLine($"PASS days: {dayWindow.Bounds.Width:F0}x{dayWindow.Bounds.Height:F0}, not topmost");
dayWindow.Dismiss();

var scheduleClock = new ServerClock();
DateTimeOffset AtTime(int hour, int minute) => new(new DateTime(2026, 10, 12, hour, minute, 0, DateTimeKind.Local));
scheduleClock.Sync(AtTime(8, 50));
var schedule = new ScheduleWindow(scheduleClock);
var monday = new DateOnly(2026, 10, 12);
// The school's bells: four lessons, lunch, then five more; Wednesday's last lesson starts 5 minutes earlier than on any other day.
string[] bell = ["08:30-09:10", "09:25-10:05", "10:20-11:00", "11:15-11:50", "12:40-13:20", "13:35-14:15", "14:30-15:10", "15:25-16:05", "16:20-17:00"];
var catalog = new Catalog(new[] { "english", "chinese", "math", "physics", "chemistry", "biology", "history", "pe", "morality", "art", "it", "club" }
    .ToDictionary(id => id, id => new Subject(id switch { "english" => "英语 English", "math" => "数学 Math", "physics" => "物理 Physics", "chemistry" => "化学 Chemistry", _ => id }))
    .Append(new("lunch", new Subject("午餐 Lunch", true))).ToDictionary(), [bell, bell, [.. bell[..8], "16:15-16:55"], bell, bell]);
Lesson[] Lessons(DayOfWeek day, params string[] ids) => DisplayState.Lessons(ids, catalog, day);
var mondayLessons = Lessons(DayOfWeek.Monday, "english", "math", "physics", "chemistry", "lunch", "morality", "it", "pe", "club");
if (ScheduleWindow.Progress(mondayLessons, new TimeOnly(8, 29)) is not null
    || Math.Abs(ScheduleWindow.Progress(mondayLessons, new TimeOnly(8, 40))!.Value - 0.25) > 0.001
    || Math.Abs(ScheduleWindow.Progress(mondayLessons, new TimeOnly(8, 50))!.Value - 0.5) > 0.001
    || Math.Abs(ScheduleWindow.Progress(mondayLessons, new TimeOnly(9, 17))!.Value - 1.0) > 0.001
    || Math.Abs(ScheduleWindow.Progress(mondayLessons, new TimeOnly(12, 15))!.Value - 4.5) > 0.001
    || ScheduleWindow.Progress(mondayLessons, new TimeOnly(16, 6)) is not null)
    throw new Exception("schedule: linear pointer position calculation failed");
schedule.Present(new DaySchedule(monday, mondayLessons));
schedule.Show(); Dispatcher.UIThread.RunJobs();
if (schedule.PointerPosition is not { } ptr || Math.Abs(ptr - 0.5) > 0.02)
    throw new Exception("schedule: live pointer did not reflect the clock");
TextBlock Cell(int row, int index) =>
    (TextBlock)((StackPanel)((Viewbox)((Border)schedule.Rows.Children[row]).Child!).Child!).Children[index];
var firstLesson = (Border)schedule.Rows.Children[1];
if (firstLesson.Background is null || Cell(0, 1).Text != "上课中，剩余 20 分钟")
    throw new Exception("schedule: current lesson or time remaining missing");
var lunch = (Border)schedule.Rows.Children[5];
if (schedule.Topmost || schedule.ShowInTaskbar || schedule.Rows.Children.Count != 10 || Cell(0, 0).Text != "10月12日  周一"
    || Cell(5, 0).Text != "午餐 Lunch" || lunch.Background is null || Cell(1, 1).Text != "8:30–9:10" || Cell(5, 1).Text != "11:50–12:40")
    throw new Exception("schedule: header, rows, times or lunch row failed");
// 8-4's Wednesday: four lessons, lunch, five more; its last break is 10 minutes, so the 9th lesson starts 5 minutes earlier than any other day.
string[] nine = ["chinese", "chinese", "math", "pe", "lunch", "english", "english", "physics", "biology", "club"];
string Clock(DayOfWeek day) => string.Join(" ", Lessons(day, nine).Select(t => $"{t.Start:H:mm}-{t.End:H:mm}"));
if (Clock(DayOfWeek.Wednesday) != "8:30-9:10 9:25-10:05 10:20-11:00 11:15-11:50 11:50-12:40 12:40-13:20 13:35-14:15 14:30-15:10 15:25-16:05 16:15-16:55")
    throw new Exception("schedule: Wednesday lesson times are wrong: " + Clock(DayOfWeek.Wednesday));
if (!Clock(DayOfWeek.Monday).EndsWith("15:25-16:05 16:20-17:00")) throw new Exception("schedule: other days keep 15-minute breaks: " + Clock(DayOfWeek.Monday));
if (schedule.RowHeight < 40) throw new Exception("schedule: rows must fill the column readably");
using (var frame = schedule.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "schedule.png"));
scheduleClock.Sync(AtTime(12, 15)); schedule.Tick();
if (firstLesson.Background is not null || Cell(0, 1).Text != "休息中，剩余 25 分钟")
    throw new Exception("schedule: lunch status failed");
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = schedule.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "schedule-lunch.png"));
scheduleClock.Sync(AtTime(9, 17)); schedule.Tick();
if (firstLesson.Background is not null || Cell(0, 1).Text != "下一节  9:25")
    throw new Exception("schedule: break status failed: " + Cell(0, 1).Text);
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = schedule.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "schedule-break.png"));
scheduleClock.Sync(AtTime(8, 50));
// A long day under tall day counts leaves short rows; each name and time must still fit its row.
schedule.Present(new DaySchedule(monday, Lessons(DayOfWeek.Monday, "english", "math", "physics", "chemistry", "lunch", "morality", "it", "pe", "club", "art", "history", "biology")));
schedule.Place(top: 560); Dispatcher.UIThread.RunJobs();
foreach (var row in schedule.Rows.Children.OfType<Border>().Skip(1))
{
    if (row.Child is null) throw new Exception("schedule: missing lesson");
    if (row.Child.DesiredSize.Height > schedule.RowHeight) throw new Exception($"schedule: a {schedule.RowHeight}px row overflows");
}
AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs();
using (var frame = schedule.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "schedule-short.png"));
Console.WriteLine($"PASS schedule: {schedule.Bounds.Width:F0}x{schedule.Bounds.Height:F0}, rows {schedule.RowHeight:F0}px");
var screen = schedule.Screens.Primary!;
schedule.Place(top: 720); Dispatcher.UIThread.RunJobs();
if (schedule.RowHeight < 48 && (Cell(0, 1).IsVisible || ((StackPanel)Cell(1, 0).Parent!).Orientation != Avalonia.Layout.Orientation.Horizontal))
    throw new Exception("schedule: compact layout failed");
scheduleClock.Sync(AtTime(17, 1)); schedule.Tick();
if (Cell(0, 1).Text != "今日课程已结束" || schedule.PointerPosition is not null)
    throw new Exception("schedule: stale progress after school");
schedule.Dismiss();

var shrunk = false;
var full = new CountdownWindow(clock, () => shrunk = true) { WindowState = WindowState.Normal, Width = 1366, Height = 768 };
full.Present(Item("countdown", new DisplayContent(Label: "距离考试结束", Fullscreen: true)) with { EndsAt = clock.Now.AddHours(1).AddMinutes(2).AddSeconds(4.5) });
full.Show(); Dispatcher.UIThread.RunJobs();
if (!full.Topmost || full.ShowInTaskbar || !full.IsFullscreen || full.Digits.Text != "1:02:05" || full.ShrinkButton is not { IsVisible: true })
    throw new Exception("countdown-fullscreen: must be a topmost fullscreen timer with a shrink button");
if (full.Digits.Parent is not Viewbox { Bounds.Width: > 900 }) throw new Exception("countdown-fullscreen: digits must fill the screen");
using (var frame = full.CaptureRenderedFrame()) frame?.Save(Path.Combine(output, "countdown-fullscreen.png"));
full.ShrinkButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
if (!shrunk) throw new Exception("countdown-fullscreen: shrink button does nothing");
Console.WriteLine("PASS countdown-fullscreen: digits fill the screen, shrink button works");
full.Dismiss();

// The whole screen through StateDisplay: every window must land in its column, under the topmost ones, and stay on screen.
var (area, scale) = (screen.WorkingArea, screen.Scaling);
var stateDisplay = new StateDisplay(clock, new BroadcastDisplay(), new SilentAudio());
var week = new DaySchedule(monday, Lessons(DayOfWeek.Monday, "english", "math", "physics", "chemistry", "lunch", "morality", "art", "pe"));
var timer = Item("countdown", new DisplayContent(Label: "距离下课")) with { EndsAt = clock.Now.AddMinutes(20) };
var festive = Item("board", new DisplayContent("国庆放假通知", ["10月1日至7日放假，8日正常上课", "假期外出注意安全"], Theme: "festive"));
void Apply(string step, DaySchedule? today, params DisplayItem[] items)
{
    var task = stateDisplay.ApplyAsync(items, today, []);
    Dispatcher.UIThread.RunJobs();
    if (!task.IsCompletedSuccessfully) throw new Exception(step + ": apply did not finish");
    var windows = stateDisplay.Open.Where(w => w is not BoardWindow).ToArray();
    double Top(Window w) => (w.Position.Y - area.Y) / scale;
    double Right(Window w) => area.Width / scale - (w.Position.X - area.X) / scale - w.Bounds.Width;
    foreach (var w in windows)
        if (Top(w) < 23 || Right(w) < 23 || Right(w) + w.Bounds.Width > area.Width / scale - 23 || Top(w) + w.Bounds.Height > area.Height / scale - 23)
            throw new Exception($"{step}: {w.GetType().Name} is off screen");
    var days = windows.OfType<DayCountWindow>().SingleOrDefault();
    var table = windows.OfType<ScheduleWindow>().SingleOrDefault();
    var corner = windows.OfType<CountdownWindow>().SingleOrDefault(c => !c.IsFullscreen);
    var notes = windows.OfType<NotesWindow>().SingleOrDefault();
    var inner = days is not null || table is not null ? ScheduleWindow.ColumnWidth + StateDisplay.Gap : 0;
    void At(Window? w, double right, double top, string what)
    {
        if (w is not null && (Math.Abs(Right(w) - right) > 1.5 || Math.Abs(Top(w) - top) > 1.5))
            throw new Exception($"{step}: {what} at right {Right(w):F0}, top {Top(w):F0}; expected {right:F0}, {top:F0}");
    }
    At(days, 24, 24, "day counts");
    At(table, 24, days is null ? 24 : Top(days) + days.Bounds.Height + StateDisplay.Gap, "schedule");
    At(corner, 24 + inner, 24, "timer");
    At(notes, 24 + inner, corner is null ? 24 : Top(corner) + corner.Bounds.Height + StateDisplay.Gap, "notes");
}
Apply("full", week, [.. noteItems, Day("距离期末", 23), Day("距离中考", 90), timer, festive]);
Apply("no-days", week, [.. noteItems[..2], timer]);
Apply("notes-only", null, [.. noteItems, timer]);
Apply("three-days", week, [noteItems[0], Day("距离期末", 23), Day("距离中考", 90), Day("运动会", 3)]);
Apply("two-days", week, [noteItems[0], Day("距离期末", 23), Day("距离中考", 90)]);
var twelve = Enumerable.Range(1, 12).Select(i => Item("note", new DisplayContent(Text: i % 3 == 0 ? string.Concat(Enumerable.Repeat("记得带体育服和水杯，", 6)) : $"第{i}张便签", Color: "yellow"))).ToArray();
Apply("twelve-notes", week, [.. twelve, Day("距离期末", 23), Day("距离中考", 90), Day("运动会", 3), timer]);
if (stateDisplay.Open.OfType<NotesWindow>().Single().Cards.Children.Select(card => card.Bounds.X).Distinct().Count() < 2)
    throw new Exception("twelve-notes: notes should spread over several columns");
Apply("weekend", null, [Day("距离期末", 23), timer]);
Apply("empty", null);
var birthdayOnly = stateDisplay.ApplyAsync([], null, birthdays); Dispatcher.UIThread.RunJobs();
if (!birthdayOnly.IsCompletedSuccessfully || stateDisplay.Open.OfType<NotesWindow>().SingleOrDefault()?.Cards.Children.Count != 1)
    throw new Exception("birthday-only: the birthday card must show without notes");
Apply("empty-again", null);
if (stateDisplay.Open.Any()) throw new Exception("empty: windows left open");
Console.WriteLine("PASS layout: columns, stacking and on-screen bounds across updates");

Apply("customize", null, twelve[0], Day("运动会", 3), timer);
var prefs = new RelayProfile { NotesCorner = "BL", DaysCorner = "TR", Gap = 20, Margin = 40, Opacity = 80,
    NotesOnTop = true, TimerOnTop = false, NoteSize = 26, LightAlerts = true, Emoji = false, Bold = true,
    BannerPosition = "bottom", BannerSize = 26, FullscreenReview = 5 };
stateDisplay.Configure(prefs);
Dispatcher.UIThread.RunJobs();
var localNotes = stateDisplay.Open.OfType<NotesWindow>().Single();
var localTimer = stateDisplay.Open.OfType<CountdownWindow>().Single();
if (!localNotes.Topmost || localTimer.Topmost || Math.Abs(localNotes.Opacity - .8) > .01 ||
    Math.Abs(localNotes.Position.X - area.X - 40 * scale) > 1 ||
    Math.Abs(localTimer.Position.Y + (localTimer.Bounds.Height + 40) * scale - area.Bottom) > 2 ||
    Math.Abs(localNotes.Position.Y + (localNotes.Bounds.Height + 20) * scale - localTimer.Position.Y) > 2)
    throw new Exception($"Custom layout mismatch: {localNotes.Position} {localNotes.Bounds} {localTimer.Position} {localTimer.Bounds}");
var extraNote = Item("note", new DisplayContent(Text: "放学前交作业", Color: "blue"));
var live = stateDisplay.ApplyAsync([twelve[0], extraNote, Day("运动会", 3), timer], null, []);
Dispatcher.UIThread.RunJobs();
if (!live.IsCompletedSuccessfully) throw new Exception("Failed to update desktop list");
var manager = new DesktopItemsWindow(stateDisplay, () => { });
manager.Show(); Dispatcher.UIThread.RunJobs();
using (var shot = manager.CaptureRenderedFrame()) shot?.Save(Path.Combine(output, "relay-items.png"));
stateDisplay.PinNote(extraNote.Id);
Dispatcher.UIThread.RunJobs();
if (!localNotes.Cards.Children[0].GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == extraNote.Content.Text))
    throw new Exception("Pinned note was not first");
stateDisplay.HideItem(twelve[0].Id, true);
stateDisplay.HideItem(extraNote.Id, true);
if (stateDisplay.Open.OfType<NotesWindow>().Any() || stateDisplay.Items.Count != 4)
    throw new Exception("Hiding an item changed the source or left the note visible");
stateDisplay.RestoreItems();
if (!stateDisplay.Open.OfType<NotesWindow>().Any()) throw new Exception("Note not restored");
stateDisplay.Configure(prefs with { ShowNotes = false, ShowDays = false, ShowTimer = false });
if (stateDisplay.Open.Any()) throw new Exception("Category filter failed");
var clearItems = stateDisplay.ApplyAsync([], null, []);
Dispatcher.UIThread.RunJobs();
if (!clearItems.IsCompletedSuccessfully || !manager.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "暂无桌面内容"))
    throw new Exception("Empty desktop guidance missing");
manager.Close();
manager = new DesktopItemsWindow(stateDisplay, () => { });
manager.Show(); Dispatcher.UIThread.RunJobs();
using (var shot = manager.CaptureRenderedFrame()) shot?.Save(Path.Combine(output, "relay-empty-items.png"));
manager.Close();
stateDisplay.Configure(new());
Apply("reset", null);
var example = new Delivery(Guid.NewGuid(), Guid.NewGuid(), "请带好课本", clock.Now, clock.Now.AddSeconds(30), Emotion: "warning");
var customBanner = new BannerWindow();
customBanner.Present(example, prefs with { BannerHeight = 150, BannerOpacity = 85, CenterBanner = true }); customBanner.Show(); Dispatcher.UIThread.RunJobs();
if (customBanner.Emoji.IsVisible || customBanner.Body.FontSize > 26 || customBanner.Body.FontWeight != FontWeight.Bold ||
    customBanner.Height != 150 || customBanner.Opacity != .85 || customBanner.Body.TextAlignment != TextAlignment.Center ||
    Math.Abs(customBanner.Position.Y + customBanner.Height * scale - area.Bottom) > 2)
    throw new Exception("Personal banner choices were not applied");
customBanner.Dismiss();
var prompt5 = new ReviewWindow(example, clock, prefs);
prompt5.Show(); Dispatcher.UIThread.RunJobs(); prompt5.Tick(TimeSpan.FromSeconds(5));
if (!prompt5.Answer.IsCompletedSuccessfully) throw new Exception("Custom review interval failed");
prompt5.Dismiss();
Console.WriteLine("PASS local docking, item visibility, restore, alert style and review length");

using (var positions = new TestFolder())
{
    var movable = new StateDisplay(clock, new BroadcastDisplay(), new SilentAudio(), positions.Path);
    var cards = new[] { extraNote, Day("运动会", 3), timer };
    void ShowCards(params DisplayItem[] items)
    {
        var result = movable.ApplyAsync(items, null, []);
        Dispatcher.UIThread.RunJobs();
        if (!result.IsCompletedSuccessfully) throw new Exception("Could not show movable cards");
    }

    ShowCards(cards);
    var moving = movable.Open.OfType<NotesWindow>().Single();
    var docked = moving.Position;
    moving.MouseDown(new Point(30, 18), Avalonia.Input.MouseButton.Left);
    moving.MouseMove(new Point(-80, 88), Avalonia.Input.RawInputModifiers.LeftMouseButton);
    moving.MouseUp(new Point(30, 18), Avalonia.Input.MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    var dragged = moving.Position;
    if (dragged.X >= docked.X - 50 || dragged.Y <= docked.Y + 30 ||
        WidgetPosition.Load(positions.Path, DesktopWidget.Notes) != new WidgetPosition(dragged.X, dragged.Y))
        throw new Exception($"Notes drag was not saved at its free position. Moved from {docked} to {dragged}.");
    ShowCards();
    ShowCards(cards);
    moving = movable.Open.OfType<NotesWindow>().Single();
    if (moving.Position != dragged) throw new Exception("Notes forgot their position after reappearing");
    var movableTimer = movable.Open.OfType<CountdownWindow>().Single();
    var timerDocked = movableTimer.Position;
    movableTimer.SetFreePosition(new WidgetPosition(area.X + 100, area.Y + 100));
    if (moving.Position != dragged || movableTimer.Position == timerDocked)
        throw new Exception("Timer must move independently of notes");
    moving.SetFreePosition(null);
    if (moving.Position == dragged || WidgetPosition.Load(positions.Path, DesktopWidget.Notes) is not null)
        throw new Exception("Reset did not restore the default corner");
    ShowCards();
}
Console.WriteLine("PASS desktop dragging, saved placement, independent timer, and reset");

// Stands in for the speakers: holds the sound until it is stopped.
sealed class SilentAudio : IAudioPlayer
{
    public int Played { get; private set; }
    public bool Stopped { get; private set; }
    public async Task PlayAsync(byte[] audio, Action started, CancellationToken ct)
    {
        Played = audio.Length;
        try { await Task.Delay(Timeout.Infinite, ct); } finally { Stopped = true; }
    }
}

sealed class TestFolder : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("relay-widget-");
    public string Path => folder.FullName;
    public void Dispose() => folder.Delete(recursive: true);
}
