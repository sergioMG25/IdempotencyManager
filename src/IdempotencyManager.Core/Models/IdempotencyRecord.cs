namespace IdempotencyManager.Models;

/// <summary>Registro que un <see cref="Abstractions.IIdempotencyStore"/> guarda por cada key.</summary>
public sealed record IdempotencyRecord
{
    /// <summary>Key completa (incluye el prefijo de ruta si <c>ScopeKeyByRoute</c> está activo).</summary>
    public required string Key { get; init; }

    /// <summary>Hash SHA-256 de la petición original, para detectar un body distinto con la misma key.</summary>
    public required string RequestHash { get; init; }

    public required IdempotencyStatus Status { get; init; }

    public string? CorrelationId { get; init; }

    public required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>
    /// Momento en que el registro deja de ser válido. Mientras está <see cref="IdempotencyStatus.InProgress"/>
    /// equivale al fin del bloqueo (<c>LockTimeout</c>); al completarse, al fin de la retención (<c>Expiration</c>).
    /// </summary>
    public required DateTimeOffset ExpiresAtUtc { get; init; }

    public StoredResponse? Response { get; init; }
}
