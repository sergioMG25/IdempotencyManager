using IdempotencyManager.DependencyInjection;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdempotencyManager.Cosmos;

public static class CosmosIdempotencyBuilderExtensions
{
    /// <summary>Usa Cosmos DB con una cadena de conexión propia.</summary>
    public static IIdempotencyBuilder UseCosmosStore(
        this IIdempotencyBuilder builder,
        string connectionString,
        Action<CosmosIdempotencyStoreOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseCosmosStore(o =>
        {
            o.ConnectionString = connectionString;
            configure?.Invoke(o);
        });
    }

    /// <summary>
    /// Usa Cosmos DB. Si no se indica <c>ConnectionString</c>, reutiliza el <see cref="CosmosClient"/>
    /// que la API ya tenga registrado.
    /// </summary>
    public static IIdempotencyBuilder UseCosmosStore(
        this IIdempotencyBuilder builder,
        Action<CosmosIdempotencyStoreOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var optionsBuilder = builder.Services.AddOptions<CosmosIdempotencyStoreOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        var probe = new CosmosIdempotencyStoreOptions();
        configure?.Invoke(probe);
        if (!string.IsNullOrWhiteSpace(probe.ConnectionString))
        {
            var connectionString = probe.ConnectionString;
            builder.Services.TryAddSingleton(_ => new CosmosClient(connectionString));
        }

        return builder.UseStore<CosmosIdempotencyStore>();
    }
}
