using System.Collections.Concurrent;
using IdempotencyManager.Abstractions;

namespace IdempotencyManager.PaymentsDemo.Worker;

public sealed record PaymentConfirmed(string MessageId, string OrderId, decimal Amount);

public sealed record Receipt(string Number, string OrderId);

/// <summary>Simula el envío de correos y recuerda lo enviado.</summary>
public sealed class ReceiptMailer
{
    private readonly ConcurrentQueue<Receipt> _sent = new();

    public int SentFor(string orderId) => _sent.Count(r => r.OrderId == orderId);

    public Task<Receipt> SendAsync(string orderId)
    {
        var receipt = new Receipt($"R-{Guid.NewGuid():N}"[..10], orderId);
        _sent.Enqueue(receipt);
        return Task.FromResult(receipt);
    }
}

/// <summary>
/// Consumidor de una cola, sin HTTP. Las colas suelen entregar "al menos una vez", así que el mismo mensaje
/// puede llegar repetido; el id del mensaje sirve como key.
/// </summary>
public sealed class PaymentConfirmedHandler(IIdempotencyService idempotency, ReceiptMailer mailer)
{
    public Task<IdempotentResult<Receipt>> HandleAsync(PaymentConfirmed message, CancellationToken ct = default) =>
        idempotency.ExecuteAsync(
            key: $"receipt:{message.MessageId}",
            request: message,
            operation: _ => mailer.SendAsync(message.OrderId),
            cancellationToken: ct);
}
