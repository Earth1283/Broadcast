using Broadcast.Classroom;
using Broadcast.Core;
using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;

var tests = new (string Name, Func<Task> Run)[]
{
    ("Per-user appearance saves, migrates and recovers", Personalization),
    ("All four app locales resolve, fall back and persist", Languages),
    ("Local audio limits and quiet mode preserve receipts", LocalAudio),
    ("External configuration validates, persists and pins the server", ConfigFiles),
    ("Review controls both lanes and preserves original receipts", ReviewAlerts),
    ("Queued receipts omit local review and mute details", LegacyPrivateReceipts),
    ("Preview boundaries, retries and duplicate suppression", Preview),
    ("Send RPC examples and argument schemas agree", SendSchemas),
    ("Repeated audio synthesizes once and reports playback in order", Repeats),
    ("Zero repeats is an intentional text-only broadcast", ZeroRepeats),
    ("A newer broadcast interrupts one waiting to be closed, which returns afterwards", ManualCloseInterrupted),
    ("TTS failure displays only text for ten seconds", TextOnly),
    ("FIFO skips a queued broadcast that expires", ExpiredQueue),
    ("Duplicate notifications and restart do not replay", Duplicates),
    ("Uncommitted claim failure retries on next sync", Retry),
    ("Receipts survive restart and flush idempotently", Persistence),
    ("A rejected receipt is dropped, a throttled one retries", RejectedReceipt),
    ("Failed display emits a failure receipt", DisplayFailure),
    ("A banner shows text only and does not delay a fullscreen broadcast", BannerBesideAlert),
    ("A failed banner display does not block the next banner", BannerDisplayFailure),
    ("A newer banner replaces the current one", BannerReplace),
    ("Display items appear and end on the server clock, countdowns linger", DisplaySchedule),
    ("Unchanged display state is not re-applied, removal is", DisplayDiff),
    ("Schedule loading, unavailable, offline, untimed and empty states", ScheduleViews),
    ("The schedule shows the local weekday's lessons, Monday to Friday", ScheduleDays),
    ("Lessons take the grade's bells in order, and a rest row the gap between them", ScheduleTimes),
    ("Birthdays are greeted on the day, and weekend ones on Friday", BirthdayDays),
    ("Files save without overwriting and survive receipt loss and restart", FileDownloads),
    ("Files reject unsafe names, partial downloads and expired work", FileFailures),
};
var failed = 0;
foreach (var test in tests)
{
    try { await test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL " + test.Name + ": " + e.Message); }
}
Console.WriteLine($"{tests.Length - failed} passed, {failed} failed");
if (args.Contains("--realtime"))
{
    try { await RealtimeSmoke(); Console.WriteLine("PASS Real WebSocket join, subscription readiness and heartbeat acknowledgement"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Realtime smoke: " + e.Message); }
    try { await RefreshSmoke(false); Console.WriteLine("PASS Concurrent token refresh rotates credentials once"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Token refresh: " + e.Message); }
    try { await RefreshSmoke(true); Console.WriteLine("PASS Revoked refresh token requires a new binding"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Revoked token: " + e.Message); }
    try { await DeviceSignInSmoke(); Console.WriteLine("PASS Device credential signs in again after a restored refresh token fails"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Device sign-in: " + e.Message); }
    try { await VoidRpcSmoke(); Console.WriteLine("PASS A function returning void accepts the empty response"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Void RPC: " + e.Message); }
    try { await SendRpcSmoke(); Console.WriteLine("PASS Send uses the authenticated RPC route and preserves error and empty responses"); }
    catch (Exception e) { failed++; Console.WriteLine("FAIL Send RPC: " + e.Message); }
}
return failed == 0 ? 0 : 1;

static async Task FileDownloads()
{
    var folder = Path.Combine(Path.GetTempPath(), "broadcast-files-" + Guid.NewGuid());
    var desktop = Path.Combine(folder, "desktop"); Directory.CreateDirectory(desktop);
    try
    {
        await File.WriteAllTextAsync(Path.Combine(desktop, "资料.pdf"), "original");
        var backend = new FakeFileBackend();
        var transfer = Guid.NewGuid();
        backend.Items = [new FileTransfer(Guid.NewGuid(), transfer, "资料.pdf", 3, transfer + "/file", DateTimeOffset.UtcNow.AddHours(1))];
        var receiptPath = Path.Combine(folder, "receipts.json");
        var state = Path.Combine(folder, "state");
        var outbox = new ReceiptOutbox(receiptPath);
        var receiver = new FileTransferReceiver(backend, outbox, new ServerClock(), desktop, state);
        await receiver.SyncAsync(default);
        Check(await File.ReadAllTextAsync(Path.Combine(desktop, "资料.pdf")) == "original");
        Check(await File.ReadAllTextAsync(Path.Combine(desktop, "资料 (1).pdf")) == "abc");
        Check(backend.Downloads == 1);
        var receipts = new FakeBackend();
        await new ReceiptOutbox(receiptPath).FlushAsync(receipts, default);
        Check(receipts.Receipts.Select(r => r.Event).SequenceEqual(new[] { "received", "downloaded" }));
        Check(receipts.Receipts.All(r => r.Kind == "file") && receipts.Receipts.Last().SavedName == "资料 (1).pdf");
        // Simulate a server still returning this delivery after a lost receipt, with no pending local outbox.
        var restarted = new FileTransferReceiver(backend, new ReceiptOutbox(receiptPath), new ServerClock(), desktop, state);
        await restarted.SyncAsync(default);
        Check(backend.Downloads == 1 && Directory.GetFiles(desktop).Length == 2);
    }
    finally { Directory.Delete(folder, true); }
}
static async Task FileFailures()
{
    var folder = Path.Combine(Path.GetTempPath(), "broadcast-files-" + Guid.NewGuid()); Directory.CreateDirectory(folder);
    try
    {
        var transfer = Guid.NewGuid();
        var file = new FileTransfer(Guid.NewGuid(), transfer, "ok.pdf", 3, transfer + "/file", DateTimeOffset.UtcNow.AddHours(1));
        foreach (var name in new[] { "../escape", "CON.txt", "LPT¹.txt", "file.", "file:ads" })
        {
            try { FileTransferReceiver.Validate(file with { Filename = name }); throw new Exception("Unsafe filename accepted"); }
            catch (IOException) { }
        }
        var backend = new FakeFileBackend { Items = [file], Content = "a" };
        var receipts = new FakeBackend();
        var outbox = new ReceiptOutbox(Path.Combine(folder, "receipts.json"));
        var desktop = Path.Combine(folder, "desktop");
        var receiver = new FileTransferReceiver(backend, outbox, new ServerClock(), desktop, Path.Combine(folder, "state"));
        await receiver.SyncAsync(default);
        Check(Directory.GetFiles(desktop).Length == 0, "Partial download reached the desktop");
        await outbox.FlushAsync(receipts, default);
        Check(receipts.Receipts.Any(r => r.Event == "failed") && !receipts.Receipts.Any(r => r.Event == "downloaded"));
        backend.Items = [file with { DeliveryId = Guid.NewGuid(), ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1) }];
        await receiver.SyncAsync(default);
        Check(backend.Downloads == 1, "Expired file was downloaded");

        var retry = file with { DeliveryId = Guid.NewGuid() };
        backend.Items = [retry];
        backend.DownloadError = new HttpRequestException("connection reset");
        await receiver.SyncAsync(default);
        Check(!outbox.HasFileResult(retry.DeliveryId), "Network failure was treated as a permanent failure");
        backend.DownloadError = null;
        backend.Content = "abc";
        await receiver.SyncAsync(default);
        await outbox.FlushAsync(receipts, default);
        Check(receipts.Receipts.Any(r => r.DeliveryId == retry.DeliveryId && r.Event == "downloaded"));
        Check(await File.ReadAllTextAsync(Path.Combine(desktop, retry.Filename)) == "abc");
    }
    finally { Directory.Delete(folder, true); }
}

static async Task RefreshSmoke(bool invalid)
{
    using var backend = new BackendClient(new ServiceConfig("http://127.0.0.1:54329", "fixture-key"),
        new AuthSession("expired", invalid ? "invalid" : "valid-refresh", 1,
            new AuthUser("20000000-0000-4000-8000-000000000001", [])));
    if (invalid)
    {
        try { await backend.AccessTokenAsync(default); } catch (SessionExpiredException) { return; }
        throw new Exception("Expected a session expiry");
    }
    var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => backend.AccessTokenAsync(default)));
    Check(tokens.All(t => t == "rotated-token") && backend.Session!.RefreshToken == "rotated-refresh");
}

static async Task DeviceSignInSmoke()
{
    var config = new ServiceConfig("http://127.0.0.1:54329", "fixture-key");
    var device = new DeviceCredential("20000000-0000-4000-8000-000000000001", "device@devices.broadcast.invalid", "device-password");
    using (var fresh = new BackendClient(config, device: device))
        Check(await fresh.AccessTokenAsync(default) == "device-token" && fresh.Session!.User.Id == device.Id);
    using (var restored = new BackendClient(config, new AuthSession("expired", "invalid", 1, new AuthUser(device.Id, [])), device))
        Check(await restored.AccessTokenAsync(default) == "device-token");
    using var wrong = new BackendClient(config, device: device with { Password = "wrong" });
    try { await wrong.AccessTokenAsync(default); } catch (SessionExpiredException) { return; }
    throw new Exception("Expected a session expiry");
}

static async Task VoidRpcSmoke()
{
    using var backend = new BackendClient(new ServiceConfig("http://127.0.0.1:54329", "fixture-key"),
        device: new DeviceCredential("20000000-0000-4000-8000-000000000001", "device@devices.broadcast.invalid", "device-password"));
    await backend.RpcAsync("unbind_device", new { p_classroom = "8-1" });
}

static Task SendSchemas()
{
    foreach (var request in RpcRequests.Device.Concat(RpcRequests.TeacherAccount))
    {
        Check(request.Parse(request.Example()).ValueKind == JsonValueKind.Object, request.Label);
        using var schema = JsonDocument.Parse(request.Schema());
        Check(schema.RootElement.GetProperty("type").GetString() == "object", request.Label);
    }

    var heartbeat = RpcRequests.Device.Single(request => request.Name == "device_heartbeat");
    var required = RpcRequests.Device.Single(request => request.Name == "start_delivery");
    Reject(heartbeat, "[]");
    Reject(heartbeat, """{"p_connected":"true"}""");
    Reject(heartbeat, """{"p_connected":true,"p_connected":false}""");
    Reject(heartbeat, """{"device_id":"mine"}""");
    Reject(required, "{}");
    Reject(required, """{"p_delivery":"invalid"}""");
    var banner = RpcRequests.TeacherAccount.Single(request => request.Label == "create_broadcast · banner");
    var example = banner.Example();
    Reject(banner, example.Replace("\"banner\"", "\"fullscreen\"", StringComparison.Ordinal));
    Reject(banner, example.Replace("\"Test\"", "42", StringComparison.Ordinal));
    Check(banner.Parse(example).GetProperty("p_id").GetGuid() != banner.Parse(banner.Example()).GetProperty("p_id").GetGuid());
    return Task.CompletedTask;

    static void Reject(RpcRequest request, string input)
    {
        try { request.Parse(input); }
        catch (FormatException) { return; }
        throw new Exception("Invalid arguments were accepted for " + request.Label);
    }
}

static async Task SendRpcSmoke()
{
    var config = new ServiceConfig("http://127.0.0.1:54329", "fixture-key");
    using var device = new BackendClient(config, device: new DeviceCredential(
        "20000000-0000-4000-8000-000000000001", "device@devices.broadcast.invalid", "device-password"));
    var request = RpcRequests.TeacherAccount.Single(request => request.Name == "set_feedback_status");
    var json = request.Example();
    var traffic = new List<string>();
    device.Traffic += traffic.Add;
    var rejected = await device.SendRpcAsync(request, json);
    Check(traffic.Count == 2 && traffic[0].Contains("POST auth/v1/token  HTTP 200") &&
        traffic[1].Contains("POST rest/v1/rpc/set_feedback_status  HTTP 403") &&
        traffic.All(line => !line.Contains("password") && !line.Contains("fixture")));
    Check(rejected.Status == System.Net.HttpStatusCode.Forbidden && rejected.Body.Contains("teacher session required"));
    using var teacher = new BackendClient(config);
    await teacher.LoginAdminAsync("teacher-password");
    var accepted = await teacher.SendRpcAsync(request, json);
    Check(accepted.Status == System.Net.HttpStatusCode.NoContent && accepted.Body.Length == 0);
}

static async Task RealtimeSmoke()
{
    using var backend = new BackendClient(new ServiceConfig("http://127.0.0.1:54329", "fixture-public-key"),
        new AuthSession("fixture-access-token", "fixture-refresh-token", DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
            new AuthUser("20000000-0000-4000-8000-000000000001", [])));
    using var life = new CancellationTokenSource(TimeSpan.FromSeconds(20));
    var changes = 0; var beats = 0; var displayChanges = 0; var fileChanges = 0; var recoveries = 0;
    // 50 ms keepalives: the status heartbeat fires every 6th and the missed-broadcast check every 2nd.
    try
    {
        await new RealtimeConnection(backend, TimeSpan.FromMilliseconds(50)).RunAsync(() => changes++, () => displayChanges++, async ct =>
        {
            var result = await backend.RpcAsync<Heartbeat>("device_heartbeat", new { p_connected = true }, ct);
            Check(result.Active && result.ClassroomId == "8-1");
            if (++beats == 3) life.Cancel();
        }, life.Token, () => fileChanges++, () => recoveries++);
    }
    catch (OperationCanceledException) when (beats == 3) { }
    // beats: 1 on join + 1 per 6 keepalives; changes: 1 on join + 1 per 2 keepalives.
    Check(beats == 3 && recoveries >= 1 + 3 * (beats - 1), "Subscription/heartbeat did not confirm recovery");
    Check(changes == 1, "A delivery event must request an immediate broadcast check");
    Check(displayChanges == 3, "Display item, schedule and classroom changes were not routed separately");
    Check(fileChanges == 1, "File delivery changes were not routed separately");
    using var http = new HttpClient();
    var stats = await http.GetFromJsonAsync<JsonElement>("http://127.0.0.1:54329/stats");
    Check(stats.GetProperty("keepalives").GetInt32() >= 12, "Keepalives were not sent on the fast cycle");
}

static void Check(bool condition, string message = "Assertion failed") { if (!condition) throw new Exception(message); }
static async Task Until(Func<bool> condition)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    while (!condition()) await Task.Delay(5, timeout.Token);
}
static async Task Receipt(Harness h, Guid id, string kind)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    while (true)
    {
        await h.Outbox.FlushAsync(h.Backend, default);
        if (h.Backend.Receipts.Any(r => r.DeliveryId == id && r.Event == kind)) return;
        await Task.Delay(5, timeout.Token);
    }
}
static Task Personalization()
{
    var dir = Directory.CreateTempSubdirectory("relay-settings-");
    try
    {
        var f = dir.FullName;
        File.WriteAllText(Path.Combine(f, "widget.json"), """{"WidgetScale":125}""");
        File.WriteAllText(Path.Combine(f, "review.disabled"), "");
        var previous = RelayProfile.Load(f);
        Check(!previous.ReviewEnabled && previous.ReviewSeconds(banner: false) == 0 && previous.ReviewSeconds(banner: true) == 0);
        Check((previous with { ReviewEnabled = true }).ReviewSeconds(banner: false) == 15);
        var draft = previous with { NotesCorner = "BL", DaysCorner = "TR", Gap = 18, ShowBirthdays = false,
            FullscreenReview = 10, BannerReview = 5, CancelInReview = false, QuietUntil = DateTimeOffset.UtcNow.AddMinutes(5) };
        Check(RelayProfile.Load(f).NotesCorner == "TR");
        draft.Save(f);
        var reopened = RelayProfile.Load(f);
        Check(reopened.NotesCorner == "BL" && reopened.Gap == 18 && !reopened.ShowBirthdays);
        Check(reopened.Schedule?.GetProperty("WidgetScale").GetInt32() == 125);
        Check(!reopened.ShowScheduleWidget);
        Check(new RelayProfile().ShowScheduleWidget);
        var shownWidget = draft with { Schedule = JsonSerializer.SerializeToElement(new { WidgetEnabled = true }) };
        Check(shownWidget.ShowScheduleWidget);
        var hiddenWidget = draft with { Schedule = JsonSerializer.SerializeToElement(new { WidgetEnabled = false }) };
        Check(!hiddenWidget.ShowScheduleWidget);
        Check(reopened.Repeats(2, DateTimeOffset.UtcNow) == 0 && reopened.Repeats(2, DateTimeOffset.UtcNow.AddHours(1)) == 2);
        Check(!reopened.ReviewEnabled && !reopened.CancelInReview);
        Check(reopened.ReviewSeconds(banner: false) == 0 && reopened.ReviewSeconds(banner: true) == 0);
        var enabled = reopened with { ReviewEnabled = true };
        Check(enabled.ReviewSeconds(banner: false) == 10 && enabled.ReviewSeconds(banner: true) == 5);
        File.WriteAllText(Path.Combine(f, "relay-profile.json"), "{");
        Check(RelayProfile.Load(f).ShowBirthdays);
    }
    finally { dir.Delete(true); }
    return Task.CompletedTask;
}

static Task Languages()
{
    var folder = Directory.CreateTempSubdirectory("relay-language-");
    try
    {
        Check(RelayText.LoadLanguage(folder.FullName) == "zh-CN");
        foreach (var (code, name) in RelayText.Languages)
        {
            Check(!string.IsNullOrWhiteSpace(name));
            RelayText.SaveLanguage(code, folder.FullName);
            var loaded = RelayText.LoadLanguage(folder.FullName);
            Check(loaded == code);
            RelayText.UseLanguage(loaded);
            Check(RelayText.L("{0}{1} 秒后过期", "", 3).Contains('3'));
            Check(RelayText.L("老师自定义的文字") == "老师自定义的文字");
        }
        Check(RelayText.In("en-US-fun", "停止共享") == "Stop sharing");
        Check(RelayText.In("en-US-fun", "今天没有课程") != RelayText.In("en-US", "今天没有课程"));
        Check(RelayText.In("zh-CN-fun", "今天没有课程") != RelayText.In("zh-CN", "今天没有课程"));
        RelayText.SaveLanguage("unsupported", folder.FullName);
        Check(RelayText.LoadLanguage(folder.FullName) == "zh-CN");
    }
    finally
    {
        RelayText.UseLanguage("zh-CN");
        folder.Delete(recursive: true);
    }
    return Task.CompletedTask;
}

static async Task LocalAudio()
{
    foreach (var limit in new[] { 0, 1, 2 })
    {
        await using var h = new Harness(profile: new RelayProfile { RepeatLimit = limit });
        var alert = h.Item("speech") with { RepeatCount = 3 };
        h.Backend.Items = [alert];
        await h.Start();
        await Receipt(h, alert.DeliveryId, "finished");
        Check(h.Display.Shown.Count == 1 && h.Audio.Played == limit);
        Check(h.Speech.Calls == (limit > 0 ? 1 : 0));
        Check(h.Backend.Receipts.Any(r => r.Event == "played") == (limit > 0));
        Check(h.Backend.Receipts.Any(r => r.Event == "audio_failed") == (limit == 0));
        Check(h.Backend.Receipts.All(r => r.Error is null));
    }
}

static Task ConfigFiles()
{
    var folder = Directory.CreateTempSubdirectory("broadcast-config-");
    var app = folder.FullName;
    var state = Path.Combine(app, "profile");
    var location = new ConfigLocation(app, state);
    var config = new ServiceConfig("https://school.example", "anon", "admin@example.org",
        new TencentTtsConfig("id", "test-secret"));
    var other = config with { SupabaseUrl = "https://other.example" };
    var selected = Path.Combine(app, "custom.json");
    void Write(string path, ServiceConfig value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Json.Options));
    void Reject<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    Check(!location.Load().IsConfigured);
    Write(Path.Combine(app, "appsettings.json"), other);
    Write(Path.Combine(app, "appsettings.local.json"), config);
    Check(location.Load() == config, "Local override lost");
    var original = ConfigLocation.ResolveSource(Path.Combine(app, "Broadcast.Classroom.exe"), false);
    Check(original == Path.Combine(app, "appsettings.local.json"));
    Check(ConfigLocation.ResolveSource(app, true) == original);
    Check(ConfigLocation.ResolveSource(selected, false) == selected);
    Reject<InvalidDataException>(() => ConfigLocation.ResolveSource(Path.Combine(app, "CampusRelay.exe"), false));
    File.WriteAllText(selected, "{");
    Reject<JsonException>(() => ConfigLocation.Read(selected));
    File.WriteAllText(selected, "{}");
    Reject<InvalidDataException>(() => ConfigLocation.Read(selected));
    Write(selected, other);
    Reject<InvalidDataException>(() => location.Save(selected, other, config));
    Write(selected, config);
    location.Save(selected, config, config);
    Check(!File.ReadAllText(Directory.GetFiles(state).Single()).Contains("test-secret"));
    var restarted = new ConfigLocation(app, state);
    Check(restarted.Load() == config && restarted.CurrentPath == selected);
    Write(selected, other);
    Reject<InvalidDataException>(() => restarted.Load());
    Reject<InvalidDataException>(() => restarted.Save(selected, config, config));
    File.Delete(selected);
    Reject<FileNotFoundException>(() => restarted.Load());
    folder.Delete(true);
    return Task.CompletedTask;
}

static async Task LegacyPrivateReceipts()
{
    var folder = Directory.CreateTempSubdirectory("relay-receipts-");
    try
    {
        var path = Path.Combine(folder.FullName, "outbox.json");
        var old = new Receipt(Guid.NewGuid(), "failed", DateTimeOffset.UtcNow, "教室端已取消显示");
        var failed = old with { DeliveryId = Guid.NewGuid(), Error = "确认期间广播已过期" };
        var edited = failed with { DeliveryId = Guid.NewGuid(), Error = "教室端已修改内容，未按原文显示" };
        var replaced = failed with { DeliveryId = Guid.NewGuid(), Error = "确认期间被新横幅替换" };
        var muted = failed with { DeliveryId = Guid.NewGuid(), Event = "audio_failed", Error = "教室端已静音" };
        var other = failed with { DeliveryId = Guid.NewGuid(), Error = "广播显示未完成" };
        File.WriteAllText(path, JsonSerializer.Serialize(new[] { old, failed, edited, replaced, muted, other }, Json.Options));
        var backend = new FakeBackend();
        await new ReceiptOutbox(path).FlushAsync(backend, default);
        Check(backend.Receipts.SequenceEqual([failed with { Error = null }, edited with { Error = null },
            replaced with { Error = null }, muted with { Error = null }, other]));
    }
    finally { folder.Delete(recursive: true); }
}

static async Task ReviewAlerts()
{
    foreach (var style in new[] { "fullscreen", "banner" })
    foreach (var answer in new[] { "original", "edited" })
    {
        var choice = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var h = new Harness((_, ct) => choice.Task.WaitAsync(ct));
        var item = h.Item("original") with { Style = style, RepeatCount = 0 };
        h.Backend.Items = [item];
        await h.Start();
        await Receipt(h, item.DeliveryId, "received");
        Check(h.Display.Shown.IsEmpty && h.Banners.Shown.IsEmpty);
        choice.SetResult(answer);
        await Receipt(h, item.DeliveryId, answer == "original" ? "finished" : "failed");
        var shown = style == "banner" ? h.Banners.Shown : h.Display.Shown;
        await Until(() => !shown.IsEmpty);
        Check(shown.Single().Body == answer);
        if (answer == "edited") Check(shown.Single().TeacherName == "本地修改");
        Check(h.Backend.Receipts.All(r => r.Error is null));
        await h.Outbox.FlushAsync(h.Backend, default);
        Check(h.Backend.Receipts.Any(r => r.Event == "displayed") == (answer == "original"));
    }
    foreach (var style in new[] { "fullscreen", "banner" })
    {
        await using var h = new Harness((item, _) => Task.FromResult<string?>(item.Body == "skip" ? null : item.Body));
        var skipped = h.Item("skip") with { Style = style };
        var followUp = h.Item("next") with { Style = style, CreatedAt = skipped.CreatedAt.AddMilliseconds(1) };
        h.Backend.Items = [skipped, followUp];
        await h.Start();
        await Receipt(h, followUp.DeliveryId, "finished");
        var shown = style == "banner" ? h.Banners.Shown : h.Display.Shown;
        Check(shown.Single().DeliveryId == followUp.DeliveryId);
        Check(h.Backend.Claims.ContainsKey(skipped.DeliveryId));
        Check(h.Backend.Receipts.Where(receipt => receipt.DeliveryId == skipped.DeliveryId)
            .Select(receipt => receipt.Event).SequenceEqual(["received"]));
    }

    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var banners = new Harness(async (item, ct) =>
    {
        if (item.Body == "older")
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }
        return item.Body;
    });
    var old = banners.Item("older") with { Style = "banner" };
    var next = banners.Item("newer") with { Style = "banner" };
    banners.Backend.Items = [old];
    await banners.Start();
    await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
    banners.Backend.Items = [next];
    await banners.Queue.SyncAsync(default);
    await Receipt(banners, old.DeliveryId, "failed");
    await Receipt(banners, next.DeliveryId, "finished");
    Check(banners.Banners.Shown.Single().Body == "newer");
    Check(banners.Backend.Receipts.All(r => r.Error is null));

    await using var expired = new Harness(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return "late"; });
    var late = expired.Item("late") with { ExpiresAt = DateTimeOffset.UtcNow.AddMilliseconds(300) };
    expired.Backend.Items = [late];
    await expired.Start();
    await Receipt(expired, late.DeliveryId, "failed");
    Check(expired.Display.Shown.IsEmpty);
    Check(expired.Backend.Receipts.All(r => r.Error is null));
}

static async Task Preview()
{
    var start = DateTimeOffset.UtcNow;
    var window = new PreviewWindow(start, start.AddMinutes(10));
    var plan = new PreviewPlan("8-1", start, [window, new(start.AddHours(1), start.AddHours(1).AddMinutes(10))]);
    List<(PreviewChoice Choice, int Sample)> captures = [];
    var attempts = 0;
    byte pixel = 1;
    var allowByDefault = false;
    var uploader = new PreviewUploader((choice, sample, _) =>
    {
        captures.Add((choice, sample));
        return Task.FromResult<byte[]>([pixel]);
    }, (classroom, _, _) =>
    {
        Check(classroom == "8-1");
        return ++attempts == 1 ? Task.FromException(new IOException()) : Task.CompletedTask;
    }, _ => allowByDefault ? new(PreviewMode.Live) : null);
    List<PreviewStatus> changes = [];
    uploader.Changed += changes.Add;

    uploader.UpdateRequest(plan, start.AddSeconds(-1));
    await uploader.TickAsync(start.AddSeconds(-1), default);
    Check(uploader.Status.Request is null);
    uploader.UpdateRequest(plan, start);
    var request = uploader.Status.Request ?? throw new Exception("Missing preview request");
    Check(uploader.Status.Choice is null);
    await uploader.TickAsync(start, default);
    foreach (var mode in new[] { PreviewMode.Decline, PreviewMode.Ignore })
    {
        uploader.SetChoice(request, new(mode));
        uploader.UpdateRequest(plan, start);
        await uploader.TickAsync(start, default);
        Check(uploader.Status.Choice?.Mode == mode);
    }
    Check(captures.Count == 0 && attempts == 0);

    var media = new PreviewChoice(PreviewMode.Folder, "chosen");
    uploader.SetChoice(request, media);
    try { await uploader.TickAsync(start, default); } catch (IOException) { }
    Check(uploader.Status.Error is not null && uploader.Status.LastUploadedAt is null);
    await uploader.TickAsync(start.AddSeconds(29), default);
    await uploader.TickAsync(start.AddSeconds(30), default);
    var countAfterUpload = changes.Count;
    await uploader.TickAsync(start.AddMinutes(1), default);
    Check(attempts == 2 && captures.SequenceEqual(new[] { (media, 0), (media, 0), (media, 1) }));
    Check(uploader.Status.Error is null && uploader.Status.LastUploadedAt == start.AddSeconds(30));
    Check(changes.Count == countAfterUpload, "An identical frame changed the displayed upload state");

    pixel++;
    await uploader.TickAsync(start.AddMinutes(2), default);
    Check(uploader.Status.LastUploadedAt == start.AddMinutes(2) && changes[^1].LastUploadedAt == start.AddMinutes(2));
    await uploader.TickAsync(window.EndsAt, default);
    Check(attempts == 3 && captures.Count == 4);
    allowByDefault = true;
    var next = start.AddHours(1);
    uploader.UpdateRequest(plan, next);
    Check(uploader.Status.Choice?.Mode == PreviewMode.Live && uploader.Status.LastUploadedAt is null);
    uploader.SetChoice(request, new(PreviewMode.Decline)); // A stale dialog cannot control a new request.
    await uploader.TickAsync(next, default);
    Check(attempts == 4 && captures.Last() == (new PreviewChoice(PreviewMode.Live), 0));
    uploader.UpdateRequest(null, next);
    Check(uploader.Status.Request is null);

    var folder = Directory.CreateTempSubdirectory();
    try
    {
        var device = Guid.NewGuid();
        var preferences = new PreviewPreferences(folder.FullName, device);
        Check(preferences.ChoiceFor(request) is null);
        File.WriteAllText(Path.Combine(folder.FullName, $"preview-{device:N}.json"), """{"AutoLive":true}""");
        Check(preferences.DefaultChoice?.Mode == PreviewMode.Live);
        preferences.Remember(request, new(PreviewMode.Decline));
        var restarted = new PreviewPreferences(folder.FullName, device);
        Check(restarted.ChoiceFor(request)?.Mode == PreviewMode.Decline);
        Check(restarted.ChoiceFor(request with { Since = next })?.Mode == PreviewMode.Live);
        restarted.Remember(request, media);
        Check(preferences.ChoiceFor(request)?.Mode == PreviewMode.Ignore);
        Check(new PreviewPreferences(folder.FullName, Guid.NewGuid()).ChoiceFor(request) is null);
        restarted.SetDefault(null, request with { Since = next });
        Check(preferences.DefaultChoice is null);
        Check(preferences.ChoiceFor(request with { Since = next })?.Mode == PreviewMode.Ignore);
        Check(preferences.ChoiceFor(request with { Since = next.AddHours(1) }) is null);

        var pickedFile = Path.Combine(folder.FullName, "chosen.png");
        File.WriteAllText(pickedFile, "sample");
        var fileChoice = new PreviewChoice(PreviewMode.File, pickedFile);
        var folderChoice = new PreviewChoice(PreviewMode.Folder, folder.FullName);
        var freshRequest = request with { Since = next.AddHours(1) };
        List<PreviewChoice> used = [];
        var idle = new PreviewUploader((choice, _, _) =>
        {
            used.Add(choice);
            return Task.FromResult<byte[]>([1]);
        }, (_, _, _) => Task.CompletedTask, preferences.ChoiceFor);
        idle.ChangeDefault(preferences, fileChoice);
        await idle.TickAsync(start, default);
        Check(idle.Status.Request is null && used.Count == 0);
        Check(restarted.DefaultChoice == fileChoice);
        Check(restarted.ChoiceFor(freshRequest) == fileChoice);
        File.Delete(pickedFile);
        Check(restarted.ChoiceFor(freshRequest) is null);

        idle.ChangeDefault(preferences, folderChoice);
        idle.UpdateRequest(plan with { Since = freshRequest.Since }, start);
        await idle.TickAsync(start, default);
        Check(used.SequenceEqual([folderChoice]));
        idle.ChangeDefault(preferences, new(PreviewMode.Decline));
        Check(idle.Status.Choice?.Mode == PreviewMode.Ignore);
        Check(restarted.ChoiceFor(freshRequest)?.Mode == PreviewMode.Ignore);
        Check(restarted.ChoiceFor(freshRequest with { Since = next.AddHours(2) })?.Mode == PreviewMode.Decline);
        idle.ChangeDefault(preferences, new(PreviewMode.Ignore));
        Check(restarted.DefaultChoice?.Mode == PreviewMode.Ignore);
    }
    finally { folder.Delete(recursive: true); }

    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var stopped = new PreviewUploader(async (_, _, _) =>
    {
        entered.SetResult();
        await release.Task;
        return [1];
    }, (_, _, _) => throw new Exception("Stopped preview must not upload"), _ => new(PreviewMode.Live));
    stopped.UpdateRequest(plan, start);
    var inFlight = stopped.TickAsync(start, default);
    await entered.Task;
    stopped.SetChoice(request, new(PreviewMode.Decline));
    release.SetResult();
    await inFlight;
}

static async Task Repeats()
{
    await using var h = new Harness(); h.Backend.Items = [h.Item("repeat") with { RepeatCount = 3, VoiceType = 101013 }];
    await h.Start(); await Until(() => h.Display.Hidden == 1); await h.Outbox.FlushAsync(h.Backend, default);
    Check(h.Speech.Calls == 1 && h.Speech.VoiceTypes.Single() == 101013); Check(h.Audio.Played == 3);
    Check(h.Backend.Receipts.Select(r => r.Event).SequenceEqual(new[] { "received", "displayed", "playing", "played", "finished" }));
    Check(h.Delays.Single() == TimeSpan.FromSeconds(3));
}
static async Task ZeroRepeats()
{
    await using var h = new Harness(); h.Backend.Items = [h.Item("text only") with { RepeatCount = 0 }];
    await h.Start(); await Until(() => h.Display.Hidden == 1); await h.Outbox.FlushAsync(h.Backend, default);
    Check(h.Speech.Calls == 0 && h.Audio.Played == 0); Check(h.Delays.Single().TotalSeconds is > 9 and <= 10);
    Check(!h.Backend.Receipts.Any(r => r.Event is "playing" or "played" or "audio_failed"));
}
static async Task ManualCloseInterrupted()
{
    await using var h = new Harness(); var one = h.Item("keep") with { AutoClose = false };
    h.Backend.Items = [one]; await h.Start(); await Until(() => h.Display.CloseShown == 1);
    var two = h.Item("urgent") with { CreatedAt = one.CreatedAt.AddSeconds(1) }; h.Backend.Items = [one, two];
    await h.Queue.SyncAsync(default); await Until(() => h.Display.Shown.Count == 3 && h.Display.CloseShown == 2);
    Check(h.Display.Shown.Select(item => item.Body).SequenceEqual(new[] { "keep", "urgent", "keep" }), "The earlier broadcast did not come back");
    Check(h.Display.Hidden == 2, "The interrupted broadcast should be hidden while the newer one plays");
    await h.Outbox.FlushAsync(h.Backend, default);
    Check(!h.Backend.Receipts.Any(r => r.DeliveryId == one.DeliveryId && r.Event == "finished"), "Interrupted broadcast finished early");
    Check(h.Backend.Receipts.Count(r => r.DeliveryId == two.DeliveryId && r.Event == "finished") == 1);
    h.Display.CloseGate.SetResult(); await Until(() => h.Display.Hidden == 3); await h.Outbox.FlushAsync(h.Backend, default);
    Check(h.Backend.Receipts.Count(r => r.DeliveryId == one.DeliveryId && r.Event == "displayed") == 1);
    Check(h.Backend.Receipts.Any(r => r.DeliveryId == one.DeliveryId && r.Event == "finished"));
}
static async Task TextOnly()
{
    await using var h = new Harness(); h.Backend.Items = [h.Item("text")]; h.Speech.Fail = true;
    await h.Start(); await Until(() => h.Display.Hidden == 1); await h.Outbox.FlushAsync(h.Backend, default);
    Check(h.Display.Shown.Single().Body == "text"); Check(h.Audio.Played == 0);
    Check(h.Delays.Single().TotalSeconds is > 9 and <= 10);
    Check(h.Backend.Receipts.Any(r => r.Event == "audio_failed") && !h.Backend.Receipts.Any(r => r.Event == "played"));
}
static async Task ExpiredQueue()
{
    await using var h = new Harness(); var one = h.Item("first"); var two = h.Item("second") with { CreatedAt = one.CreatedAt.AddSeconds(1) };
    h.Backend.Items = [two, one]; h.Audio.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    await h.Start(); await Until(() => h.Audio.Played == 1); h.Clock.Sync(DateTimeOffset.UtcNow.AddMinutes(1)); h.Audio.Gate.SetResult();
    await Until(() => h.Display.Hidden == 1); await Task.Delay(30);
    Check(h.Display.Shown.Select(item => item.Body).SequenceEqual(new[] { "first" })); Check(h.Backend.Claims.Count == 1);
}
static async Task Duplicates()
{
    await using var h = new Harness(); h.Backend.Items = [h.Item("once")]; await h.Start();
    await Until(() => h.Display.Hidden == 1); await h.Queue.SyncAsync(default); await Task.Delay(30);
    Check(h.Display.Shown.Count == 1);
    using var life = new CancellationTokenSource();
    var restarted = new DeliveryQueue(h.Backend, h.Display, h.Speech, h.Audio, h.Outbox, h.Clock,
        new BannerLane(h.Backend, h.Banners, h.Outbox, h.Clock), (_, _) => Task.CompletedTask);
    await restarted.SyncAsync(default); var task = restarted.RunAsync(life.Token); await Task.Delay(30);
    life.Cancel(); try { await task; } catch (OperationCanceledException) { }
    Check(h.Display.Shown.Count == 1);
}
static async Task Retry()
{
    await using var h = new Harness(); h.Backend.Items = [h.Item("retry")]; h.Backend.FailClaim = true;
    await h.Start(); await Until(() => h.Errors.Count == 1); await h.Queue.SyncAsync(default);
    await Until(() => h.Display.Hidden == 1); Check(h.Display.Shown.Count == 1);
}
static async Task Persistence()
{
    await using var h = new Harness(); var receipt = new Receipt(Guid.NewGuid(), "received", DateTimeOffset.UtcNow);
    h.Outbox.Enqueue(receipt); h.Outbox.Enqueue(receipt);
    var recovered = new ReceiptOutbox(h.Path); await recovered.FlushAsync(h.Backend, default); await recovered.FlushAsync(h.Backend, default);
    Check(h.Backend.Receipts.Count == 1);
}
static async Task RejectedReceipt()
{
    await using var h = new Harness(); var rejected = new Receipt(Guid.NewGuid(), "received", DateTimeOffset.UtcNow);
    h.Outbox.Enqueue(rejected); h.Outbox.Enqueue(new Receipt(Guid.NewGuid(), "received", DateTimeOffset.UtcNow));
    h.Backend.Reject[rejected.DeliveryId] = System.Net.HttpStatusCode.TooManyRequests;
    try { await h.Outbox.FlushAsync(h.Backend, default); throw new Exception("Throttled receipt was dropped"); } catch (BackendException) { }
    h.Backend.Reject[rejected.DeliveryId] = System.Net.HttpStatusCode.BadRequest;
    await h.Outbox.FlushAsync(h.Backend, default); await new ReceiptOutbox(h.Path).FlushAsync(h.Backend, default);
    Check(h.Backend.Receipts.Count == 1 && h.Backend.Receipts.Single().DeliveryId != rejected.DeliveryId);
}
static async Task DisplayFailure()
{
    await using var h = new Harness(); h.Display.Fail = true; h.Backend.Items = [h.Item("oops")];
    await h.Start(); await Until(() => h.Errors.Count == 1); await h.Outbox.FlushAsync(h.Backend, default);
    Check(h.Backend.Receipts.Any(r => r.Event == "failed")); Check(!h.Backend.Receipts.Any(r => r.Event == "played"));
}
static async Task BannerBesideAlert()
{
    await using var h = new Harness(); var alert = h.Item("alert"); var banner = h.Item("banner") with { Style = "banner", RepeatCount = 0, CreatedAt = alert.CreatedAt.AddSeconds(-1) };
    h.Backend.Items = [banner, alert]; h.BannerDelay = new(TaskCreationOptions.RunContinuationsAsynchronously);
    await h.Start(); await Until(() => h.Display.Hidden == 1 && h.Banners.Shown.Count == 1);
    Check(h.Display.Shown.Single().Body == "alert" && h.Banners.Hidden == 0, "Banner delayed the alert");
    h.BannerDelay.SetResult(); await Receipt(h, banner.DeliveryId, "finished");
    var events = h.Backend.Receipts.Where(r => r.DeliveryId == banner.DeliveryId).Select(r => r.Event);
    Check(events.SequenceEqual(new[] { "received", "displayed", "finished" }));
}
static async Task BannerDisplayFailure()
{
    await using var h = new Harness();
    var first = h.Item("first") with { Style = "banner" };
    h.Banners.Fail = true;
    h.Backend.Items = [first];
    await h.Start();
    await Receipt(h, first.DeliveryId, "failed");

    h.Banners.Fail = false;
    var next = h.Item("next") with { Style = "banner" };
    h.Backend.Items = [next];
    await h.Queue.SyncAsync(default);
    await Receipt(h, next.DeliveryId, "finished");
    Check(h.Banners.Shown.Single().Body == "next");
}

static async Task BannerReplace()
{
    await using var h = new Harness(); h.BannerDelay = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var one = h.Item("one") with { Style = "banner" }; h.Backend.Items = [one];
    await h.Start(); await Until(() => h.Banners.Shown.Count == 1);
    var two = h.Item("two") with { Style = "banner", BannerPosition = "bottom" }; h.Backend.Items = [one, two];
    await h.Queue.SyncAsync(default); await Until(() => h.Banners.Shown.Count == 2);
    await Receipt(h, one.DeliveryId, "finished");
    Check(h.Banners.Hidden == 0, "Replacing should not hide the strip");
    Check(!h.Backend.Receipts.Any(r => r.DeliveryId == two.DeliveryId && r.Event == "finished"));
    h.BannerDelay.SetResult(); await Receipt(h, two.DeliveryId, "finished"); Check(h.Banners.Hidden == 1);
    Check(h.Banners.Shown.Select(b => b.Body).SequenceEqual(new[] { "one", "two" }));
}
static DisplayItem Shown(string kind, DateTimeOffset start, DateTimeOffset end, DisplayContent? content = null) =>
    new(Guid.NewGuid(), kind, content ?? new DisplayContent(Text: kind), start, end, "李老师");
static async Task DisplaySchedule()
{
    var clock = new ServerClock(); var now = DateTimeOffset.UtcNow; var screen = new FakeScreen();
    var state = new DisplayState(screen, clock);
    var note = Shown("note", now.AddMinutes(10), now.AddMinutes(30)); var countdown = Shown("countdown", now, now.AddMinutes(5));
    await state.UpdateAsync([note, countdown], null, null, default);
    Check(screen.Last.Select(i => i.Kind).SequenceEqual(new[] { "countdown" }), "Scheduled note shown early");
    clock.Sync(now.AddMinutes(10)); await state.UpdateAsync([note, countdown], null, null, default);
    Check(screen.Last.Select(i => i.Kind).SequenceEqual(new[] { "note" }), "Note not shown at its start");
    Check(DisplayState.Visible(countdown, now.AddMinutes(5).AddSeconds(4)) && !DisplayState.Visible(countdown, now.AddMinutes(5).AddSeconds(5)));
    Check(!DisplayState.Visible(note, note.EndsAt));
}
static async Task DisplayDiff()
{
    var clock = new ServerClock(); var now = clock.Now; var screen = new FakeScreen();
    var state = new DisplayState(screen, clock);
    var note = Shown("note", now.AddMinutes(-1), now.AddMinutes(30));
    await state.UpdateAsync([note], null, null, default); await state.UpdateAsync([note with { }], null, null, default);
    Check(screen.Applied.Count == 1, "Same state was applied twice");
    await state.UpdateAsync([], null, null, default); Check(screen.Applied.Count == 2 && screen.Last.Count == 0);
}
static async Task BirthdayDays()
{
    Birthday[] list = [new("周四", "10-15"), new("周五", "10-16"), new("周六", "10-17"), new("周日", "10-18"), new("闰日", "02-29")];
    DateTimeOffset At(int year, int month, int day) => new(new DateTime(year, month, day, 9, 0, 0, DateTimeKind.Local));
    Check(DisplayState.Celebrations(list, At(2026, 10, 15)).Select(c => c.Name).SequenceEqual(["周四"]), "Thursday");
    var friday = DisplayState.Celebrations(list, At(2026, 10, 16));
    Check(friday.Select(c => c.Name).SequenceEqual(["周五", "周六", "周日"]) && friday[1].On == new DateOnly(2026, 10, 17), "Friday must greet the weekend");
    Check(DisplayState.Celebrations(list, At(2026, 10, 19)).Length == 0, "Monday greets the weekend again");
    Check(DisplayState.Celebrations(list, At(2027, 2, 28)).Single().Name == "闰日" && DisplayState.Celebrations(list, At(2028, 2, 28)).Length == 0
        && DisplayState.Celebrations(list, At(2028, 2, 29)).Single().Name == "闰日", "29 February");
    Check(DisplayState.Celebrations(null, At(2026, 10, 16)).Length == 0, "Missing list");
    var clock = new ServerClock(); var screen = new FakeScreen();
    var state = new DisplayState(screen, clock);
    clock.Sync(At(2026, 10, 15)); await state.UpdateAsync([], null, list, default);
    Check(screen.Birthdays.Single().Name == "周四", "Birthday not applied");
    clock.Sync(At(2026, 10, 16)); await state.UpdateAsync([], null, list, default);
    Check(screen.Applied.Count == 2 && screen.Birthdays.Count == 3, "Birthdays did not move to the next day");
}
static Task ScheduleTimes()
{
    var catalog = new Catalog(new() { ["english"] = new("英语 English"), ["math"] = new("数学 Math"), ["lunch"] = new("午餐 Lunch", true), ["午休"] = new("午休", true) },
        [["08:30-09:10", "09:25-10:05", "10:20-11:00"], ["08:00-08:45"], [], [], []]);
    static string Clock(Lesson lesson) => lesson.Start is { } start && lesson.End is { } end ? $"{start:HH:mm}-{end:HH:mm}" : "";
    var monday = DisplayState.Lessons(["english", "lunch", "math", "午休", "english", "math"], catalog, DayOfWeek.Monday);
    Check(monday.Select(l => l.Name).SequenceEqual(["英语 English", "午餐 Lunch", "数学 Math", "午休", "英语 English", "数学 Math"]), "Subject names not resolved");
    Check(monday.Select(Clock).SequenceEqual(["08:30-09:10", "09:10-09:25", "09:25-10:05", "10:05-10:20", "10:20-11:00", ""]), "Lesson times wrong: " + string.Join(" ", monday.Select(Clock)));
    Check(monday[1].Rest && !monday[0].Rest, "Rest flag not carried");
    Check(DisplayState.Lessons(["lunch", "math"], catalog, DayOfWeek.Monday).Select(Clock).SequenceEqual(["", "08:30-09:10"]), "A rest row without a lesson before it was timed");
    Check(DisplayState.Lessons(["math", "lunch"], catalog, DayOfWeek.Monday).Select(Clock).SequenceEqual(["08:30-09:10", ""]), "A rest row without a lesson after it was timed");
    Check(DisplayState.Lessons(["math", "math"], catalog, DayOfWeek.Tuesday).Select(Clock).SequenceEqual(["08:00-08:45", ""]), "Day with fewer bells than lessons");
    Check(DisplayState.Lessons(["math"], catalog, DayOfWeek.Wednesday).Select(Clock).SequenceEqual([""]), "Day with no bells");
    Check(DisplayState.Lessons(["实验课"], null, DayOfWeek.Monday).Single() is { Name: "实验课", Start: null }, "Without a catalog a subject shows its id and no time");
    Check(JsonSerializer.Deserialize<Heartbeat>("{\"active\":true,\"server_now\":\"2026-10-12T01:00:00Z\",\"catalog\":{\"subjects\":{\"math\":{\"label\":\"数学 Math\",\"rest\":false}},\"bells\":[[\"08:30-09:10\"],[],[],[],[]]}}", Json.Options)
        is { Catalog.Bells.Length: 5 } beat && beat.Catalog.Subjects["math"].Label == "数学 Math", "Catalog JSON not read");
    return Task.CompletedTask;
}
static async Task ScheduleViews()
{
    var date = new DateOnly(2026, 10, 12);
    var state = new DisplayState(new FakeScreen(), new ServerClock());
    var updates = new List<ScheduleSnapshot>();
    state.WeekChanged += updates.Add;
    using var stop = new CancellationTokenSource();
    var running = state.RunAsync(stop.Token);
    Check(updates.Count == 0, "Startup published a fake empty week");
    await state.UpdateAsync([], null, null, default);
    Check(updates.Single().Available == false);
    stop.Cancel();
    try { await running; } catch (OperationCanceledException) { }
    ScheduleView View(ScheduleSnapshot? s, bool day = false, bool offline = false) =>
        ScheduleSnapshot.View(s, date, day, offline);
    Check(View(null) == ScheduleView.Connecting && View(null, offline: true) == ScheduleView.Offline);
    Check(View(updates.Single()) == ScheduleView.Unavailable);
    Check(View(new(true, [])) == ScheduleView.EmptyWeek);
    var untimed = new Lesson("艺术", false, null, null);
    var next = new ScheduleSnapshot(true, [new(date.AddDays(1), [new Lesson("数学", false, new(9, 0), new(9, 45))])]);
    Check(View(next, true) == ScheduleView.EmptyDay);
    Check(View(next, offline: true) == ScheduleView.Grid);
    var mixed = new ScheduleSnapshot(true, [new(date, [untimed]), .. next.Days]);
    Check(View(mixed, true) == ScheduleView.Untimed && View(mixed) == ScheduleView.Grid);
}

static async Task ScheduleDays()
{
    string[][] week = [["english", "lunch"], ["math"], [], ["art"], ["club"]];
    DateTimeOffset At(int day) => new(new DateTime(2026, 10, day, 9, 0, 0, DateTimeKind.Local));
    Check(DisplayState.Today(week, null, At(12)) is { Lessons: [{ Name: "english" }, { Name: "lunch" }] } monday && monday.Date == new DateOnly(2026, 10, 12), "Monday");
    Check(DisplayState.Today(week, null, At(16))?.Lessons.Single().Name == "club", "Friday");
    Check(DisplayState.Today(week, null, At(14)) is null && DisplayState.Today(week, null, At(17)) is null && DisplayState.Today(week, null, At(18)) is null, "Empty day or weekend shown");
    var makeup = JsonSerializer.Deserialize<Catalog>("""{"subjects":{},"bells":[[],["09:25-10:05"],[],[],[]],"makeup_days":{"2026-10-17":2,"2026-10-18":5}}""", Json.Options);
    var projected = DisplayState.CurrentWeek(week, makeup, At(18));
    Check(projected.Select(d => d.Date.Day).SequenceEqual([12, 13, 15, 16, 17, 18])
        && projected[4].Lessons.Single().Start == new TimeOnly(9, 25), "Weekly grid lost makeup bells");
    var saturday = DisplayState.Today(week, makeup, At(17));
    Check(saturday?.Date == new DateOnly(2026, 10, 17) && saturday.Lessons.Single().Name == "math"
        && saturday.Lessons.Single().Start == new TimeOnly(9, 25), "Saturday should borrow Tuesday lessons and bells");
    Check(DisplayState.Today(week, makeup, At(18))?.Lessons.Single().Name == "club", "Sunday should borrow Friday");
    Check(DisplayState.Today(week, makeup, At(24)) is null, "Makeup repeated the next weekend");
    Check(DisplayState.Today(null, null, At(12)) is null, "Missing schedule shown");
    var clock = new ServerClock(); var screen = new FakeScreen();
    var state = new DisplayState(screen, clock);
    var updates = new List<ScheduleSnapshot>();
    state.WeekChanged += updates.Add;
    clock.Sync(At(12)); await state.UpdateAsync([], week, null, default);
    Check(screen.Today?.Lessons.Length == 2, "Schedule not applied");
    await state.UpdateAsync([], week, null, default); Check(screen.Applied.Count == 1, "Same schedule applied twice");
    Check(updates.Count == 1, "Redundant week update");
    await state.UpdateAsync([], [.. week[..4], ["science"]], null, default);
    Check(updates.Count == 2 && updates.Last().Days.Last().Lessons.Single().Name == "science", "Future change lost");
    clock.Sync(At(13)); await state.UpdateAsync([], week, null, default);
    Check(screen.Applied.Count == 2 && screen.Today?.Lessons.Single().Name == "math", "Schedule did not move to the next day");
    clock.Sync(At(17)); await state.UpdateAsync([], week, null, default); Check(screen.Today is null, "Weekend still shows a schedule");
    await state.UpdateAsync([], null, null, default);
    Check(updates.Last() is { Available: false, Days.Length: 0 }, "Server-hidden timetable still visible");
    await state.UpdateAsync([], [[], [], [], [], []], null, default);
    Check(updates.Last() is { Available: true, Days.Length: 0 }, "Empty week conflated with unavailable week");
}

sealed class Harness : IAsyncDisposable
{
    public readonly FakeBackend Backend = new(); public readonly FakeDisplay Display = new(); public readonly FakeBanners Banners = new();
    public TaskCompletionSource? BannerDelay; public readonly FakeSpeech Speech = new(); public readonly FakeAudio Audio = new();
    public readonly ServerClock Clock = new(); public readonly ConcurrentBag<TimeSpan> Delays = []; public readonly ConcurrentBag<Exception> Errors = [];
    public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "broadcast-tests-" + Guid.NewGuid(), "outbox.json");
    public readonly ReceiptOutbox Outbox; public readonly DeliveryQueue Queue;
    private readonly CancellationTokenSource _life = new(); private Task? _task;
    public Harness(AlertReview? review = null, RelayProfile? profile = null)
    {
        Outbox = new(Path);
        var banners = new BannerLane(Backend, Banners, Outbox, Clock, (_, ct) => BannerDelay?.Task.WaitAsync(ct) ?? Task.CompletedTask, review);
        Queue = new(Backend, Display, Speech, Audio, Outbox, Clock, banners, (span, _) => { Delays.Add(span); return Task.CompletedTask; }, review, () => profile ?? new());
        Queue.Error += Errors.Add; banners.Error += Errors.Add;
    }
    public Delivery Item(string body) => new(Guid.NewGuid(), Guid.NewGuid(), body, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddSeconds(30));
    public async Task Start() { await Queue.SyncAsync(_life.Token); _task = Queue.RunAsync(_life.Token); }
    public async ValueTask DisposeAsync()
    {
        await _life.CancelAsync(); if (_task is not null) try { await _task; } catch (OperationCanceledException) { }
        _life.Dispose(); if (Directory.Exists(System.IO.Path.GetDirectoryName(Path))) Directory.Delete(System.IO.Path.GetDirectoryName(Path)!, true);
    }
}
sealed class FakeBackend : IBackend
{
    public Delivery[] Items = []; public bool FailClaim; public readonly ConcurrentDictionary<Guid, System.Net.HttpStatusCode> Reject = [];
    public readonly ConcurrentDictionary<Guid, byte> Claims = []; public readonly ConcurrentQueue<Receipt> Receipts = [];
    public Task<PendingBatch> PendingAsync(CancellationToken ct) => Task.FromResult(new PendingBatch(DateTimeOffset.UtcNow, Items));
    public Task<bool> ClaimAsync(Guid id, CancellationToken ct)
    { if (FailClaim) { FailClaim = false; throw new IOException("offline"); } return Task.FromResult(Claims.TryAdd(id, 0)); }
    public Task AcknowledgeAsync(Receipt r, CancellationToken ct)
    { if (Reject.TryGetValue(r.DeliveryId, out var status)) throw new BackendException("回执时间无效", status); Receipts.Enqueue(r); return Task.CompletedTask; }
}
sealed class FakeDisplay : IDisplay
{
    public readonly ConcurrentQueue<Delivery> Shown = []; public readonly TaskCompletionSource CloseGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int Hidden; public int CloseShown; public bool Fail;
    public Task ShowAsync(Delivery delivery, CancellationToken ct) { if (Fail) throw new IOException("display unavailable"); Shown.Enqueue(delivery); return Task.CompletedTask; }
    public Task ShowCloseButtonAsync() { Interlocked.Increment(ref CloseShown); return Task.CompletedTask; }
    public Task WaitForCloseAsync(CancellationToken ct) => CloseGate.Task.WaitAsync(ct);
    public Task HideAsync() { Interlocked.Increment(ref Hidden); return Task.CompletedTask; }
}
sealed class FakeScreen : IStateDisplay
{
    public readonly ConcurrentQueue<IReadOnlyList<DisplayItem>> Applied = [];
    public IReadOnlyList<DisplayItem> Last => Applied.Last();
    public DaySchedule? Today;
    public IReadOnlyList<Celebration> Birthdays = [];
    public Task ApplyAsync(IReadOnlyList<DisplayItem> visible, DaySchedule? today, IReadOnlyList<Celebration> birthdays)
    { Applied.Enqueue(visible); Today = today; Birthdays = birthdays; return Task.CompletedTask; }
}
sealed class FakeBanners : IBannerDisplay
{
    public readonly ConcurrentQueue<Delivery> Shown = []; public int Hidden; public bool Fail;
    public Task ShowAsync(Delivery delivery, CancellationToken ct)
    {
        if (Fail) throw new IOException("banner display unavailable");
        Shown.Enqueue(delivery);
        return Task.CompletedTask;
    }
    public Task HideAsync() { Interlocked.Increment(ref Hidden); return Task.CompletedTask; }
}
sealed class FakeAudio : IAudioPlayer
{
    public int Played; public TaskCompletionSource? Gate;
    public async Task PlayAsync(byte[] audio, Action started, CancellationToken ct)
    { Interlocked.Increment(ref Played); started(); if (Gate is not null) await Gate.Task.WaitAsync(ct); }
}
sealed class FakeSpeech : ISpeechSynthesizer
{
    public bool Fail; public int Calls; public readonly ConcurrentQueue<int> VoiceTypes = [];
    public Task<byte[]> SynthesizeAsync(string text, int voiceType, CancellationToken ct)
    { Interlocked.Increment(ref Calls); VoiceTypes.Enqueue(voiceType); return Fail
        ? Task.FromException<byte[]>(new InvalidOperationException("tts failed"))
        : Task.FromResult(new byte[] { 1 }); }
}

sealed class FakeFileBackend : IFileTransferBackend
{
    public FileTransfer[] Items = [];
    public string Content = "abc";
    public Exception? DownloadError;
    public int Downloads;
    public Task<FileTransferBatch> PendingFilesAsync(CancellationToken ct) => Task.FromResult(new FileTransferBatch(DateTimeOffset.UtcNow, Items));
    public async Task DownloadFileAsync(FileTransfer file, string destination, CancellationToken ct)
    {
        Downloads++;
        if (DownloadError is not null) throw DownloadError;
        await File.WriteAllTextAsync(destination, Content, ct);
    }
}
