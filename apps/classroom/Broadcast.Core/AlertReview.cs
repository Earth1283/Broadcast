namespace Broadcast.Core;

// A null result cancels. Only the body is editable, never the sender or delivery identity.
public delegate Task<string?> AlertReview(Delivery alert, CancellationToken ct);

internal static class ReviewedAlert
{
    public static async Task<Delivery?> ResolveAsync(Delivery alert, AlertReview review, ServerClock clock,
        ReceiptOutbox outbox, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var remaining = alert.ExpiresAt - clock.Now;
        if (remaining <= TimeSpan.Zero) return Fail();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(remaining);
        string? body;
        try { body = await review(alert, deadline.Token); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            return Fail();
        }
        // An explicit local dismissal has no outcome receipt.
        if (string.IsNullOrWhiteSpace(body)) return null;
        ct.ThrowIfCancellationRequested();
        if (deadline.IsCancellationRequested || clock.Now >= alert.ExpiresAt) return Fail();
        if (body == alert.Body) return alert;
        // The protocol has no edited event. Never acknowledge the original as displayed or spoken.
        Fail();
        return alert with { Body = body, TeacherName = RelayText.L("本地修改") };

        Delivery? Fail()
        {
            outbox.Enqueue(new Receipt(alert.DeliveryId, "failed", clock.Now));
            return null;
        }
    }
}
