using static Broadcast.Core.RelayText;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Broadcast.Core;

namespace Broadcast.Classroom;

// The optional WPF renderer receives lessons and local settings state over an inherited pipe.
// A stalled renderer must never block heartbeat, delivery or the Avalonia dispatcher.
internal sealed class ScheduleHost : IStateDisplay, IDisposable
{
    private static string Executable => Path.Combine(AppContext.BaseDirectory, "Schedule", "ClassSchedule.exe");
    public static bool Installed => File.Exists(Executable);
    private readonly StateDisplay _screen;
    private readonly Channel<string> _messages = Channel.CreateUnbounded<string>();
    private readonly object _launch = new();
    private readonly bool _showWidget;
    private bool _started;
    private ScheduleSnapshot? _week;
    private bool? _online;
    private PreviewMode? _privacyMode;
    public static async Task PreviewAsync()
    {
        using var process = Process.Start(new ProcessStartInfo(Executable, "--settings") { UseShellExecute = false });
        if (process is not null) await process.WaitForExitAsync();
    }
    private volatile bool _failed;
    public bool Failed => _failed;
    public bool? ScheduleAvailable { get { lock (_launch) return _week?.Available; } }
    private DaySchedule? _today;
    private IReadOnlyList<DisplayItem> _items = [];
    private IReadOnlyList<Celebration> _birthdays = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _disposed;

    public static ScheduleHost? Create(StateDisplay screen, bool showWidget, Action openPrivacy) =>
        Installed ? new ScheduleHost(screen, showWidget, openPrivacy) : null;

    private readonly Action _openPrivacy;

    private ScheduleHost(StateDisplay screen, bool showWidget, Action openPrivacy)
    {
        _screen = screen;
        _showWidget = showWidget;
        _openPrivacy = openPrivacy;
    }

    public event Action<RelayProfile>? ProfileSaved;
    public event Action? LocaleSaved;

    public void LanguageChanged()
    {
        lock (_launch)
            if (_started) _messages.Writer.TryWrite("language-changed");
    }

    public bool Settings() => Request("settings");
    public bool Open() => Request("open");

    private bool Request(string command)
    {
        lock (_launch) return EnsureStarted() && _messages.Writer.TryWrite(command);
    }

    // Before launch, hold just the latest state. The first request is queued after that state.
    private bool EnsureStarted()
    {
        if (_disposed || _failed) return false;
        if (_started) return true;
        _started = true;
        if (_week is not null) _messages.Writer.TryWrite(JsonSerializer.Serialize(_week));
        if (_online.HasValue) _messages.Writer.TryWrite(_online.Value ? "online" : "offline");
        _messages.Writer.TryWrite(PrivacyState(_privacyMode));
        _ = Task.Run(PumpAsync);
        return true;
    }

    public void Publish(ScheduleSnapshot snapshot)
    {
        lock (_launch)
        {
            if (_disposed || _failed) return;
            _week = snapshot;
            if (_started) _messages.Writer.TryWrite(JsonSerializer.Serialize(snapshot));
            else if (_showWidget && snapshot.Available) EnsureStarted();
        }
    }

    public void Connectivity(bool online)
    {
        lock (_launch)
        {
            _online = online;
            if (_started) _messages.Writer.TryWrite(online ? "online" : "offline");
        }
    }

    public void PublishPrivacy(PreviewMode? mode)
    {
        lock (_launch)
        {
            _privacyMode = mode;
            if (_started) _messages.Writer.TryWrite(PrivacyState(mode));
        }
    }

    private static string PrivacyState(PreviewMode? mode) => $"privacy-default {mode?.ToString() ?? "ask"}";

    private void HandleOutput(object sender, DataReceivedEventArgs e)
    {
        var command = e.Data;
        if (command is not ("saved" or "privacy-open" or "language-changed")) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            if (command == "saved")
            {
                var profile = RelayProfile.Load();
                ProfileSaved?.Invoke(profile);
                _screen.Configure(profile);
            }
            else if (command == "language-changed") LocaleSaved?.Invoke();
            else _openPrivacy();
        });
    }

    private async Task PumpAsync()
    {
        try
        {
            if (_disposed) return;
            using var process = Process.Start(new ProcessStartInfo(Executable)
            {
                UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false),
            }) ?? throw new InvalidOperationException(L("无法启动课表程序"));
            process.OutputDataReceived += HandleOutput;
            process.BeginOutputReadLine();
            var exited = process.WaitForExitAsync();
            _ = exited.ContinueWith(_ => _messages.Writer.TryComplete(), TaskScheduler.Default);
            using (var input = process.StandardInput)
                await foreach (var message in _messages.Reader.ReadAllAsync().ConfigureAwait(false))
                    await input.WriteLineAsync(message).ConfigureAwait(false);
            await exited.ConfigureAwait(false);
        }
        catch (Exception e) { if (!_disposed) LocalState.Log(e); }
        finally
        {
            _failed = true;
            _messages.Writer.TryComplete();
            await _gate.WaitAsync();
            try
            {
                if (!_disposed) await _screen.ApplyAsync(_items, _today, _birthdays);
            }
            catch (Exception e) { LocalState.Log(e); }
            finally { _gate.Release(); }
        }
    }

    public async Task ApplyAsync(IReadOnlyList<DisplayItem> visible, DaySchedule? today, IReadOnlyList<Celebration> birthdays)
    {
        await _gate.WaitAsync();
        try
        {
            _items = visible; _today = today; _birthdays = birthdays;
            await _screen.ApplyAsync(visible, _failed ? today : null, birthdays);
        }
        finally { _gate.Release(); }
    }

    public void Dispose() { _disposed = true; _messages.Writer.TryComplete(); }
}
