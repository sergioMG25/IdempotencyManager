namespace IdempotencyManager.Models;

/// <summary>Estado de una operación registrada bajo una Idempotency-Key.</summary>
public enum IdempotencyStatus
{
    /// <summary>La primera petición está en ejecución y tiene la key bloqueada.</summary>
    InProgress = 0,

    /// <summary>La primera petición terminó y su respuesta está guardada.</summary>
    Completed = 1,
}
