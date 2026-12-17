namespace IdempotencyManager.Exceptions;

public abstract class IdempotencyException(string key, string message) : Exception(message)
{
    public string Key { get; } = key;
}

/// <summary>La operación original con esta key sigue en ejecución.</summary>
public sealed class IdempotencyConflictException(string key)
    : IdempotencyException(key, $"La operación con la key '{key}' sigue en curso. Reintente más tarde.");

/// <summary>La key ya se usó con una petición distinta.</summary>
public sealed class IdempotencyKeyMismatchException(string key)
    : IdempotencyException(key, $"La key '{key}' ya se usó con una petición distinta.");
