namespace IdempotencyManager.Models;

/// <summary>Respuesta guardada para repetirla en los reintentos.</summary>
public sealed record StoredResponse
{
    private readonly Dictionary<string, string[]> _headers = new(StringComparer.OrdinalIgnoreCase);

    public required int StatusCode { get; init; }

    /// <summary>Headers de la respuesta. La búsqueda siempre ignora mayúsculas, también tras deserializar desde un store.</summary>
    public Dictionary<string, string[]> Headers
    {
        get => _headers;
        init => _headers = ReferenceEquals(value.Comparer, StringComparer.OrdinalIgnoreCase)
            ? value
            : new Dictionary<string, string[]>(value, StringComparer.OrdinalIgnoreCase);
    }

    public byte[]? Body { get; init; }
}
