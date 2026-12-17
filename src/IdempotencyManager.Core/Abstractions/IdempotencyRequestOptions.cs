using IdempotencyManager.Options;

namespace IdempotencyManager.Abstractions;

/// <summary>Sobrescrituras por operación o por endpoint. Lo que quede en <c>null</c> toma el valor global.</summary>
public sealed record IdempotencyRequestOptions
{
    public TimeSpan? Expiration { get; init; }

    public InProgressMode? OnInProgress { get; init; }

    public TimeSpan? WaitTimeout { get; init; }
}
