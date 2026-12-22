using System.Collections.Concurrent;

namespace IdempotencyManager.PaymentsDemo.Api;

public sealed record PaymentRequest(string OrderId, decimal Amount);

public sealed record Payment(Guid Id, string OrderId, decimal Amount, string? CorrelationId);

public sealed class CardProcessorUnavailableException() : Exception("El procesador de tarjetas no responde.");

/// <summary>
/// Simula el procesador de tarjetas. <see cref="ChargesFor"/> es la prueba de la demo: cuántas veces se le
/// cobró de verdad al cliente por un pedido.
/// </summary>
public sealed class CardProcessor
{
    private readonly ConcurrentQueue<Payment> _charges = new();
    private int _pendingFailures;

    public int ChargesFor(string orderId) => _charges.Count(p => p.OrderId == orderId);

    /// <summary>Hace fallar el próximo cobro, antes de mover dinero.</summary>
    public void FailNextCharge() => Interlocked.Exchange(ref _pendingFailures, 1);

    public async Task<Payment> ChargeAsync(PaymentRequest request, string? correlationId, CancellationToken ct)
    {
        await Task.Delay(300, ct);
        if (Interlocked.Exchange(ref _pendingFailures, 0) == 1)
        {
            throw new CardProcessorUnavailableException();
        }

        var payment = new Payment(Guid.NewGuid(), request.OrderId, request.Amount, correlationId);
        _charges.Enqueue(payment);
        return payment;
    }
}
