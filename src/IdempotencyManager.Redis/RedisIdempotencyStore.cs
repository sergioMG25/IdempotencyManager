using System.Text.Json;
using IdempotencyManager.Abstractions;
using IdempotencyManager.Models;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace IdempotencyManager.Redis;

public sealed class RedisIdempotencyStoreOptions
{
    /// <summary>Cadena de conexión. Si es <c>null</c>, se usa el <see cref="IConnectionMultiplexer"/> ya registrado en DI.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Prefijo de las keys en Redis. Predeterminado: <c>idempotency:</c>.</summary>
    public string KeyPrefix { get; set; } = "idempotency:";

    /// <summary>Base de datos de Redis. -1 = la predeterminada de la conexión.</summary>
    public int Database { get; set; } = -1;
}

/// <summary>
/// Store de Redis. La toma de la key usa <c>SET NX PX</c>, que es atómico; la expiración usa el TTL nativo de Redis.
/// </summary>
public sealed class RedisIdempotencyStore(
    IConnectionMultiplexer connection,
    IOptions<RedisIdempotencyStoreOptions> options,
    TimeProvider time) : IIdempotencyStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly RedisIdempotencyStoreOptions _options = options.Value;

    private IDatabase Db => connection.GetDatabase(_options.Database);

    public async Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var value = await Db.StringGetAsync(RedisKeyFor(key)).ConfigureAwait(false);
        return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<IdempotencyRecord>((byte[])value!, Json);
    }

    public Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken cancellationToken = default) =>
        Db.StringSetAsync(RedisKeyFor(record.Key), Serialize(record), TtlFor(record), When.NotExists);

    public Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken = default) =>
        Db.StringSetAsync(RedisKeyFor(record.Key), Serialize(record), TtlFor(record));

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        Db.KeyDeleteAsync(RedisKeyFor(key));

    private RedisKey RedisKeyFor(string key) => _options.KeyPrefix + key;

    private static RedisValue Serialize(IdempotencyRecord record) => JsonSerializer.SerializeToUtf8Bytes(record, Json);

    private TimeSpan TtlFor(IdempotencyRecord record)
    {
        var ttl = record.ExpiresAtUtc - time.GetUtcNow();
        return ttl > TimeSpan.Zero ? ttl : TimeSpan.FromMilliseconds(1);
    }
}
