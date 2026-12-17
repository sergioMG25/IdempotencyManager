using IdempotencyManager.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.SqlServer;

public static class SqlServerIdempotencyBuilderExtensions
{
    public static IIdempotencyBuilder UseSqlServerStore(
        this IIdempotencyBuilder builder,
        string connectionString,
        Action<SqlServerIdempotencyStoreOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseSqlServerStore(o =>
        {
            o.ConnectionString = connectionString;
            configure?.Invoke(o);
        });
    }

    public static IIdempotencyBuilder UseSqlServerStore(
        this IIdempotencyBuilder builder,
        Action<SqlServerIdempotencyStoreOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.AddOptions<SqlServerIdempotencyStoreOptions>().Configure(configure);
        return builder.UseStore<SqlServerIdempotencyStore>();
    }
}
