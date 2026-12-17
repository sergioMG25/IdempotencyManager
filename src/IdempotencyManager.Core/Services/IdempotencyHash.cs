using System.Security.Cryptography;
using System.Text;

namespace IdempotencyManager.Services;

/// <summary>Calcula el hash SHA-256 que identifica una petición, para detectar reusos de key con otro contenido.</summary>
public static class IdempotencyHash
{
    public static string Compute(string method, string path, string? query, ReadOnlySpan<byte> body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"{method.ToUpperInvariant()}\n{path}\n{query}\n"));
        hash.AppendData(body);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static string Compute(ReadOnlySpan<byte> content) => Convert.ToHexString(SHA256.HashData(content));

    /// <summary>Hash estable de una clave que puede contener caracteres no válidos para algunos stores (por ejemplo, '/').</summary>
    public static string ForStorageId(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
