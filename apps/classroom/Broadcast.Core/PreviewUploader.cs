using static Broadcast.Core.RelayText;
namespace Broadcast.Core;

public sealed record PreviewWindow(DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed record PreviewPlan(string Classroom, DateTimeOffset Since, PreviewWindow[] Windows);
public sealed record PreviewRequest(string Classroom, DateTimeOffset Since, PreviewWindow Window);
public enum PreviewMode { Live, File, Folder, Decline, Ignore }
public sealed record PreviewChoice(PreviewMode Mode, string? Path = null)
{
    public bool Shares => Mode is PreviewMode.Live or PreviewMode.File or PreviewMode.Folder;
}
public sealed record PreviewStatus(PreviewRequest? Request, PreviewChoice? Choice = null, string? Error = null,
    DateTimeOffset? LastUploadedAt = null);

public sealed class PreviewUploader(Func<PreviewChoice, int, CancellationToken, Task<byte[]>> capture,
    Func<string, byte[], CancellationToken, Task> upload, Func<PreviewRequest, PreviewChoice?> defaultChoice)
{
    private readonly object _gate = new();
    private PreviewStatus _status = new(null);
    private CancellationTokenSource? _inFlight;
    private DateTimeOffset _nextAt;
    private byte[]? _last;
    private int _sample;

    public event Action<PreviewStatus>? Changed;
    public PreviewStatus Status { get { lock (_gate) return _status; } }

    public void SetChoice(PreviewRequest request, PreviewChoice choice)
    {
        lock (_gate)
        {
            if (_status.Request != request) return;
            Reset(new(request, choice));
        }
    }

    public void ChangeDefault(PreviewPreferences preferences, PreviewChoice? choice)
    {
        lock (_gate)
        {
            var previous = preferences.DefaultChoice;
            var stopped = previous is { Shares: true } && previous != choice && _status.Choice == previous
                ? _status.Request : null;
            preferences.SetDefault(choice, stopped);
            if (stopped is not null) Reset(new(stopped, new(PreviewMode.Ignore)));
        }
    }

    public void UpdateRequest(PreviewPlan? plan, DateTimeOffset now)
    {
        var window = plan?.Windows.FirstOrDefault(w => now >= w.StartsAt && now < w.EndsAt);
        var request = plan is null || window is null ? null : new PreviewRequest(plan.Classroom, plan.Since, window);
        lock (_gate)
        {
            if (_status.Request == request) return;
            Reset(new(request, request is null ? null : defaultChoice(request)));
        }
    }

    public void Suspend()
    {
        lock (_gate) _inFlight?.Cancel();
    }

    private void Reset(PreviewStatus status)
    {
        _inFlight?.Cancel();
        _nextAt = default;
        _last = null;
        _sample = 0;
        Publish(status);
    }

    private void Publish(PreviewStatus status)
    {
        if (_status == status) return;
        _status = status;
        Changed?.Invoke(status);
    }

    public async Task TickAsync(DateTimeOffset now, CancellationToken ct)
    {
        PreviewRequest request;
        PreviewChoice choice;
        CancellationTokenSource attempt;
        int sample;
        byte[]? previous;
        lock (_gate)
        {
            if (_status is not { Request: { } current, Choice: { Shares: true } selected }
                || now < current.Window.StartsAt || now >= current.Window.EndsAt || now < _nextAt || _inFlight is not null)
                return;
            request = current;
            choice = selected;
            sample = _sample;
            previous = _last;
            attempt = _inFlight = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(current.Window.EndsAt - now);
            _nextAt = now.AddSeconds(30);
        }

        var captured = false;
        try
        {
            var jpeg = await capture(choice, sample, attempt.Token);
            captured = true;
            attempt.Token.ThrowIfCancellationRequested();
            var changed = !jpeg.AsSpan().SequenceEqual(previous);
            if (changed)
                await upload(request.Classroom, jpeg, attempt.Token);
            lock (_gate)
            {
                if (attempt.IsCancellationRequested) return;
                _last = jpeg;
                _sample++;
                Publish(_status with { Error = null, LastUploadedAt = changed ? now : _status.LastUploadedAt });
            }
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested) { }
        catch (Exception)
        {
            lock (_gate)
            {
                if (!attempt.IsCancellationRequested)
                {
                    // A bad file does not stall the rest of a selected folder.
                    if (!captured && choice.Mode == PreviewMode.Folder) _sample++;
                    Publish(_status with { Error = L("无法更新预览。Relay 会重试所选来源。") });
                }
            }
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _inFlight = null;
                attempt.Dispose();
            }
        }
    }
}
