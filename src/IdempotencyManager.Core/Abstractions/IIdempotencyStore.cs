using IdempotencyManager.Models;

namespace IdempotencyManager.Abstractions;

/// <summary>
/// Almacenamiento de registros de idempotencia. Implementaciones incluidas: memoria, Redis, SQL Server y Cosmos DB.
/// Para usar otro almacenamiento basta con implementar esta interfaz y registrarla con <c>UseStore&lt;T&gt;()</c>.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Devuelve el registro vigente de la key, o <c>null</c> si no existe o ya expiró.</summary>
    Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserta el registro de forma atómica solo si no existe otro vigente con la misma key.
    /// Devuelve <c>true</c> si esta llamada obtuvo la key.
    /// </summary>
    Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken cancellationToken = default);

    /// <summary>Reemplaza el registro de la key con su versión completada (respuesta y nueva expiración).</summary>
    Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken = default);

    /// <summary>Elimina la key para que la operación pueda volver a ejecutarse.</summary>
    Task RemoveAsync(string key, CancellationToken cancellationToken = default);
}
