using IdempotencyManager.AspNetCore.Correlation;
using IdempotencyManager.AspNetCore.Http;
using IdempotencyManager.AspNetCore.Idempotency;
using IdempotencyManager.Correlation;
using IdempotencyManager.DependencyInjection;
using IdempotencyManager.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IdempotencyManager.AspNetCore;

public static class IdempotencyServiceCollectionExtensions
{
    /// <summary>
    /// Registra idempotencia y CorrelationId en el contenedor de DI. Encadene el store a usar:
    /// <c>.UseRedisStore()</c>, <c>.UseSqlServerStore()</c>, <c>.UseCosmosStore()</c> o <c>.UseInMemoryStore()</c>.
    /// </summary>
    public static IIdempotencyBuilder AddIdempotency(
        this IServiceCollection services,
        Action<IdempotencyOptions>? configure = null,
        Action<CorrelationIdOptions>? configureCorrelation = null)
    {
        var builder = services.AddIdempotencyCore(configure);
        services.AddCorrelationId(configureCorrelation);
        services.TryAddTransient<IdempotencyKeyDelegatingHandler>();
        return builder;
    }

    /// <summary>Registra solo el manejo de CorrelationId.</summary>
    public static IServiceCollection AddCorrelationId(
        this IServiceCollection services,
        Action<CorrelationIdOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var optionsBuilder = services.AddOptions<CorrelationIdOptions>();
        if (configure is not null)
        {
            optionsBuilder.Configure(configure);
        }

        services.TryAddSingleton<ICorrelationIdAccessor, CorrelationIdAccessor>();
        services.TryAddTransient<CorrelationIdDelegatingHandler>();
        return services;
    }
}

public static class IdempotencyApplicationBuilderExtensions
{
    /// <summary>Agrega el middleware de CorrelationId. Conviene ponerlo al inicio del pipeline.</summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>();

    /// <summary>Agrega el middleware de idempotencia. Va después de UseRouting y UseAuthentication, si se usan.</summary>
    public static IApplicationBuilder UseIdempotency(this IApplicationBuilder app) =>
        app.UseMiddleware<IdempotencyMiddleware>();
}

public static class IdempotencyEndpointConventionBuilderExtensions
{
    /// <summary>Marca una minimal API o un grupo como idempotente, con sobrescrituras opcionales.</summary>
    public static TBuilder RequireIdempotency<TBuilder>(this TBuilder builder, Action<IdempotentAttribute>? configure = null)
        where TBuilder : IEndpointConventionBuilder
    {
        var attribute = new IdempotentAttribute();
        configure?.Invoke(attribute);
        return builder.WithMetadata(attribute);
    }

    /// <summary>Excluye una minimal API cuando ApplyToAllEndpoints está activo.</summary>
    public static TBuilder SkipIdempotency<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new SkipIdempotencyAttribute());
}

public static class IdempotencyHttpClientBuilderExtensions
{
    /// <summary>Propaga el CorrelationId actual en las llamadas de este HttpClient.</summary>
    public static IHttpClientBuilder AddCorrelationIdPropagation(this IHttpClientBuilder builder)
    {
        builder.Services.TryAddTransient<CorrelationIdDelegatingHandler>();
        return builder.AddHttpMessageHandler<CorrelationIdDelegatingHandler>();
    }

    /// <summary>Agrega una Idempotency-Key estable por petición a las llamadas POST/PATCH de este HttpClient.</summary>
    public static IHttpClientBuilder AddIdempotencyKey(this IHttpClientBuilder builder)
    {
        builder.Services.TryAddTransient<IdempotencyKeyDelegatingHandler>();
        return builder.AddHttpMessageHandler<IdempotencyKeyDelegatingHandler>();
    }
}
