using IdempotencyManager.Abstractions;
using IdempotencyManager.Correlation;

namespace IdempotencyManager.SampleApi.Application;

public sealed record CreateInvoiceCommand(string IdempotencyKey, Guid OrderId, decimal Amount);

public sealed record Invoice(Guid Id, Guid OrderId, decimal Amount, string? CorrelationId);

/// <summary>
/// Ejemplo de uso en la capa Application, sin MediatR ni ASP.NET Core: el handler recibe
/// <see cref="IIdempotencyService"/> por inyección de dependencias.
/// </summary>
public sealed class CreateInvoiceHandler(IIdempotencyService idempotency, ICorrelationIdAccessor correlation)
{
    public async Task<IdempotentResult<Invoice>> HandleAsync(CreateInvoiceCommand command, CancellationToken ct)
    {
        return await idempotency.ExecuteAsync(
            key: $"invoice:{command.IdempotencyKey}",
            request: new { command.OrderId, command.Amount },
            operation: _ => Task.FromResult(new Invoice(Guid.NewGuid(), command.OrderId, command.Amount, correlation.CorrelationId)),
            cancellationToken: ct);
    }
}
