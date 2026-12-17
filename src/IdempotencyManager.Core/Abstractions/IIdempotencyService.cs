using IdempotencyManager.Models;

namespace IdempotencyManager.Abstractions;

/// <summary>
/// Servicio de idempotencia inyectable. El middleware HTTP lo usa internamente, y la capa Application
/// puede usarlo directamente con <see cref="ExecuteAsync{T}"/> sin depender de ASP.NET Core ni de MediatR.
/// </summary>
public interface IIdempotencyService
{
    /// <summary>Intenta tomar la key. Si ya existe, informa si está completada, en curso o con otra petición.</summary>
    Task<IdempotencyBeginResult> BeginAsync(
        string key,
        string requestHash,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default);

    /// <summary>Guarda la respuesta de una operación que tomó la key con <see cref="BeginAsync"/>.</summary>
    Task CompleteAsync(
        string key,
        string requestHash,
        StoredResponse response,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default);

    /// <summary>Libera la key (por ejemplo tras un error) para que un reintento vuelva a ejecutar la operación.</summary>
    Task ReleaseAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ejecuta <paramref name="operation"/> una sola vez por key. Los reintentos reciben el resultado guardado.
    /// </summary>
    /// <exception cref="Exceptions.IdempotencyConflictException">La operación original sigue en curso.</exception>
    /// <exception cref="Exceptions.IdempotencyKeyMismatchException">La key se usó con una petición distinta.</exception>
    Task<IdempotentResult<T>> ExecuteAsync<T>(
        string key,
        object? request,
        Func<CancellationToken, Task<T>> operation,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default);
}

public enum IdempotencyBeginStatus
{
    /// <summary>Esta petición tomó la key y debe ejecutar la operación.</summary>
    Acquired,

    /// <summary>La operación ya terminó; <see cref="IdempotencyBeginResult.ExistingRecord"/> trae la respuesta.</summary>
    Completed,

    /// <summary>Otra petición con la misma key sigue en ejecución.</summary>
    InProgress,

    /// <summary>La key ya se usó con una petición distinta (otro body, ruta o parámetros).</summary>
    Mismatch,
}

public sealed record IdempotencyBeginResult(IdempotencyBeginStatus Status, IdempotencyRecord? ExistingRecord = null);

/// <summary>Resultado de <see cref="IIdempotencyService.ExecuteAsync{T}"/>.</summary>
public sealed record IdempotentResult<T>(T Value, bool WasReplayed);
