using IdempotencyManager.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace IdempotencyManager.Redis;

public static class RedisIdempotencyBuilderExtensions
{
    /// <summary>Usa Redis con una cadena de conexión propia.</summary>
    public static IIdempotencyBuilder UseRedisStore(
        this IIdempotencyBuilder builder,
        string connectionString,
        Action<RedisIdempotencyStoreOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseRedisStore(o =>
        {
            o.ConnectionString = connectionString;
            configure?.Invoke(o);
        });
    }

    /// <summary>
    /// Usa Redis. Si no se indica <c>ConnectionString</c>, reutiliza el <see cref="IConnectionMultiplexer"/>
    /// que la API ya tenga registrado.
    /// </summary>
    public static IIdempotencyBuilder UseRedisStore(
        this IIdempotencyBuilder builder,
        Action<RedisIdempotencyStoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var optionsBuilder = builder.Services.AddOptions<RedisIdempotencyStoreOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        var probe = new RedisIdempotencyStoreOptions();
        configure?.Invoke(probe);
        if (!string.IsNullOrWhiteSpace(probe.ConnectionString))
        {
            var connectionString = probe.ConnectionString;
            builder.Services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(connectionString));
        }

        return builder.UseStore<RedisIdempotencyStore>();
    }
}
