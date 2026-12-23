namespace Broadcast.Core;

// One banner at a time, shown as soon as it is claimed; a newer banner replaces the current one.
public sealed class BannerLane(IBackend backend, IBannerDisplay display, ReceiptOutbox outbox, ServerClock clock,
    Func<TimeSpan, CancellationToken, Task>? delay = null, AlertReview? review = null)
{
    public static readonly TimeSpan Duration = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<Guid> _handled = [];
    private readonly object _lock = new();
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private CancellationTokenSource? _current;
    private CancellationTokenSource? _reviewing;
    public event Action<Exception>? Error;

    public void Offer(Delivery item, CancellationToken ct)
    {
        if (item.ExpiresAt <= clock.Now) return;
        lock (_lock) if (!_handled.Add(item.DeliveryId)) return;
        outbox.Enqueue(new Receipt(item.DeliveryId, "received", clock.Now));
        _ = PlayAsync(item, ct);
    }

    private async Task PlayAsync(Delivery item, CancellationToken ct)
    {
        var claimed = false;
        var original = true;
        using var pending = CancellationTokenSource.CreateLinkedTokenSource(ct);
        CancellationTokenSource? life = null;
        try
        {
            await _gate.WaitAsync(ct);
            try
            {
                if (item.ExpiresAt <= clock.Now) return;
                claimed = await backend.ClaimAsync(item.DeliveryId, ct);
                if (!claimed) return;
                if (review is not null)
                {
                    _reviewing?.Cancel();
                    _reviewing = pending;
                    _gate.Release();
                    Delivery? approved;
                    try { approved = await ReviewedAlert.ResolveAsync(item, review, clock, outbox, pending.Token); }
                    finally
                    {
                        await _gate.WaitAsync(CancellationToken.None);
                        if (_reviewing == pending) _reviewing = null;
                    }
                    if (approved is null) return;
                    pending.Token.ThrowIfCancellationRequested();
                    original = approved.Body == item.Body;
                    item = approved;
                }
                if (_current is not null) await _current.CancelAsync();
                life = _current = CancellationTokenSource.CreateLinkedTokenSource(ct);
                try { await display.ShowAsync(item, ct); }
                catch { _current = null; await display.HideAsync(); throw; }
                Report("displayed");
            }
            finally { _gate.Release(); }
            try { await _delay(Duration, life.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            await _gate.WaitAsync(ct);
            try
            {
                if (_current == life) { _current = null; await display.HideAsync(); }
            }
            finally { _gate.Release(); }
            Report("finished");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { await display.HideAsync(); }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { Report("failed"); }
        catch (Exception e)
        {
            if (!claimed) { lock (_lock) _handled.Remove(item.DeliveryId); }
            else Report("failed", "横幅显示未完成");
            Error?.Invoke(e);
        }
        finally { life?.Dispose(); }
        void Report(string kind, string? error = null)
        {
            if (original) outbox.Enqueue(new Receipt(item.DeliveryId, kind, clock.Now, error));
        }
    }
}
