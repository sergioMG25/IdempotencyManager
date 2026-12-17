using IdempotencyManager.Abstractions;
using IdempotencyManager.Models;

namespace IdempotencyManager.Stores;

/// <summary>
/// Store en memoria del proceso. Útil para pruebas y desarrollo; no se comparte entre instancias,
/// así que no debe usarse en producción con más de una réplica.
/// </summary>
public sealed class InMemoryIdempotencyStore(TimeProvider time) : IIdempotencyStore
{
    private readonly Dictionary<string, IdempotencyRecord> _records = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_records.TryGetValue(key, out var record))
            {
                if (record.ExpiresAtUtc > time.GetUtcNow())
                {
                    return Task.FromResult<IdempotencyRecord?>(record);
                }

                _records.Remove(key);
            }

            return Task.FromResult<IdempotencyRecord?>(null);
        }
    }

    public Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_records.TryGetValue(record.Key, out var existing) && existing.ExpiresAtUtc > time.GetUtcNow())
            {
                return Task.FromResult(false);
            }

            _records[record.Key] = record;
            return Task.FromResult(true);
        }
    }

    public Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _records[record.Key] = record;
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _records.Remove(key);
        }

        return Task.CompletedTask;
    }
}
