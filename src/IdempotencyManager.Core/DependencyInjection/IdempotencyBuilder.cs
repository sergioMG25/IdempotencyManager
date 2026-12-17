using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.DependencyInjection;

/// <summary>Punto de extensión para elegir el store: <c>UseInMemoryStore()</c>, <c>UseRedisStore()</c>, etc.</summary>
public interface IIdempotencyBuilder
{
    IServiceCollection Services { get; }
}

internal sealed class IdempotencyBuilder(IServiceCollection services) : IIdempotencyBuilder
{
    public IServiceCollection Services { get; } = services;
}
