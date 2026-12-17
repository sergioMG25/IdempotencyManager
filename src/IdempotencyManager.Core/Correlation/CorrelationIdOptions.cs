namespace IdempotencyManager.Correlation;

public sealed class CorrelationIdOptions
{
    /// <summary>Header de entrada y salida. Predeterminado: <c>X-Correlation-Id</c>.</summary>
    public string HeaderName { get; set; } = "X-Correlation-Id";

    /// <summary>Devolver el CorrelationId en la respuesta.</summary>
    public bool IncludeInResponse { get; set; } = true;

    /// <summary>Usar el CorrelationId como <c>HttpContext.TraceIdentifier</c>.</summary>
    public bool UpdateTraceIdentifier { get; set; } = true;

    /// <summary>Longitud máxima aceptada; un valor más largo o con caracteres inválidos se reemplaza por uno nuevo.</summary>
    public int MaxLength { get; set; } = 128;

    /// <summary>Generador de nuevos ids. Predeterminado: GUID sin guiones.</summary>
    public Func<string> Generator { get; set; } = () => Guid.NewGuid().ToString("N");
}
