using IdempotencyManager.Abstractions;
using IdempotencyManager.Correlation;
using IdempotencyManager.Options;
using IdempotencyManager.Services;
using IdempotencyManager.Stores;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdempotencyManager.DependencyInjection;

public static class IdempotencyCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registra el núcleo (servicio, opciones y CorrelationId) sin ASP.NET Core, por ejemplo para workers o
    /// consumidores de colas. En una API web use <c>AddIdempotency()</c> del paquete AspNetCore.
    /// </summary>
    public static IIdempotencyBuilder AddIdempotencyCore(
        this IServiceCollection services,
        Action<IdempotencyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var optionsBuilder = services.AddOptions<IdempotencyOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        optionsBuilder.Validate(o => o.Expiration > TimeSpan.Zero, "Expiration debe ser mayor que cero.")
            .Validate(o => o.LockTimeout > TimeSpan.Zero, "LockTimeout debe ser mayor que cero.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.IdempotencyKeyHeader), "IdempotencyKeyHeader es obligatorio.")
            .ValidateOnStart();

        services.AddOptions<CorrelationIdOptions>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICorrelationIdAccessor, CorrelationIdAccessor>();
        services.TryAddSingleton<IIdempotencyService, IdempotencyService>();
        services.TryAddSingleton<IIdempotencyStore>(_ => throw new InvalidOperationException(
            "No se configuró un store de idempotencia. Llame a UseInMemoryStore(), UseRedisStore(), " +
            "UseSqlServerStore(), UseCosmosStore() o UseStore<T>() después de AddIdempotency()."));

        return new IdempotencyBuilder(services);
    }

    /// <summary>Usa el store en memoria (solo pruebas, desarrollo o una sola instancia).</summary>
    public static IIdempotencyBuilder UseInMemoryStore(this IIdempotencyBuilder builder) =>
        builder.UseStore<InMemoryIdempotencyStore>();

    /// <summary>Usa una implementación propia de <see cref="IIdempotencyStore"/>.</summary>
    public static IIdempotencyBuilder UseStore<TStore>(this IIdempotencyBuilder builder)
        where TStore : class, IIdempotencyStore
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IIdempotencyStore, TStore>());
        return builder;
    }

    /// <summary>Usa un store creado por una fábrica.</summary>
    public static IIdempotencyBuilder UseStore(
        this IIdempotencyBuilder builder,
        Func<IServiceProvider, IIdempotencyStore> factory)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(factory);
        builder.Services.Replace(ServiceDescriptor.Singleton(factory));
        return builder;
    }
}
