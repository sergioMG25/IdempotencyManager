namespace IdempotencyManager.Correlation;

/// <summary>Acceso al CorrelationId de la operación actual desde cualquier capa (inyectable).</summary>
public interface ICorrelationIdAccessor
{
    string? CorrelationId { get; set; }
}

/// <summary>Implementación basada en <see cref="AsyncLocal{T}"/>: el valor fluye con la ejecución asíncrona.</summary>
public sealed class CorrelationIdAccessor : ICorrelationIdAccessor
{
    private static readonly AsyncLocal<string?> Current = new();

    public string? CorrelationId
    {
        get => Current.Value;
        set => Current.Value = value;
    }
}
