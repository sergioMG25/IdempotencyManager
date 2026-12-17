using IdempotencyManager.Abstractions;
using IdempotencyManager.Cosmos;
using IdempotencyManager.Models;
using IdempotencyManager.Redis;
using IdempotencyManager.SqlServer;
using IdempotencyManager.Stores;
using Microsoft.Azure.Cosmos;
using StackExchange.Redis;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace IdempotencyManager.Tests;

/// <summary>
/// Misma batería de pruebas para todos los stores. Memoria corre siempre; Redis, SQL Server y Cosmos DB
/// corren solo si están definidas las variables IDEMPOTENCY_TEST_REDIS, IDEMPOTENCY_TEST_SQLSERVER e
/// IDEMPOTENCY_TEST_COSMOS con su cadena de conexión.
/// </summary>
public abstract class StoreContractTests
{
    protected abstract IIdempotencyStore CreateStore();

    protected virtual bool Enabled => true;

    private static string NewKey() => $"test|{Guid.NewGuid():N}";

    private static IdempotencyRecord InProgress(string key, TimeSpan lockFor) => new()
    {
        Key = key,
        RequestHash = new string('A', 64),
        Status = IdempotencyStatus.InProgress,
        CorrelationId = "corr-1",
        CreatedAtUtc = DateTimeOffset.UtcNow,
        ExpiresAtUtc = DateTimeOffset.UtcNow + lockFor,
    };

    [SkippableFact]
    public async Task TryAdd_only_succeeds_once()
    {
        Skip.IfNot(Enabled);
        var store = CreateStore();
        var key = NewKey();

        Assert.True(await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30))));
        Assert.False(await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30))));
    }

    [SkippableFact]
    public async Task Concurrent_TryAdd_has_a_single_winner()
    {
        Skip.IfNot(Enabled);
        var store = CreateStore();
        var key = NewKey();

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30)))));

        Assert.Equal(1, results.Count(r => r));
    }

    [SkippableFact]
    public async Task Complete_then_Get_returns_stored_response()
    {
        Skip.IfNot(Enabled);
        var store = CreateStore();
        var key = NewKey();
        var started = InProgress(key, TimeSpan.FromSeconds(30));
        await store.TryAddAsync(started);

        await store.CompleteAsync(started with
        {
            Status = IdempotencyStatus.Completed,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(5),
            Response = new StoredResponse
            {
                StatusCode = 201,
                Headers = new(StringComparer.OrdinalIgnoreCase) { ["Location"] = ["/orders/1"] },
                Body = [1, 2, 3],
            },
        });

        var record = await store.GetAsync(key);
        Assert.NotNull(record);
        Assert.Equal(IdempotencyStatus.Completed, record.Status);
        Assert.Equal(201, record.Response!.StatusCode);
        Assert.Equal(["/orders/1"], record.Response.Headers["location"]);
        Assert.Equal([1, 2, 3], record.Response.Body);
        Assert.Equal("corr-1", record.CorrelationId);
    }

    [SkippableFact]
    public async Task Remove_allows_TryAdd_again()
    {
        Skip.IfNot(Enabled);
        var store = CreateStore();
        var key = NewKey();
        await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30)));

        await store.RemoveAsync(key);

        Assert.Null(await store.GetAsync(key));
        Assert.True(await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30))));
    }

    [SkippableFact]
    public async Task Expired_lock_can_be_taken_again()
    {
        Skip.IfNot(Enabled);
        var store = CreateStore();
        var key = NewKey();
        await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(1)));

        await Task.Delay(TimeSpan.FromSeconds(2.5));

        Assert.Null(await store.GetAsync(key));
        Assert.True(await store.TryAddAsync(InProgress(key, TimeSpan.FromSeconds(30))));
    }
}

public sealed class InMemoryStoreContractTests : StoreContractTests
{
    protected override IIdempotencyStore CreateStore() => new InMemoryIdempotencyStore(TimeProvider.System);
}

public sealed class RedisStoreContractTests : StoreContractTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("IDEMPOTENCY_TEST_REDIS");
    private static readonly Lazy<IConnectionMultiplexer> Connection = new(() => ConnectionMultiplexer.Connect(ConnectionString!));

    protected override bool Enabled => !string.IsNullOrWhiteSpace(ConnectionString);

    protected override IIdempotencyStore CreateStore() =>
        new RedisIdempotencyStore(Connection.Value, MsOptions.Create(new RedisIdempotencyStoreOptions { KeyPrefix = "idempotency-test:" }), TimeProvider.System);
}

public sealed class SqlServerStoreContractTests : StoreContractTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("IDEMPOTENCY_TEST_SQLSERVER");

    protected override bool Enabled => !string.IsNullOrWhiteSpace(ConnectionString);

    protected override IIdempotencyStore CreateStore() =>
        new SqlServerIdempotencyStore(MsOptions.Create(new SqlServerIdempotencyStoreOptions { ConnectionString = ConnectionString! }), TimeProvider.System);
}

public sealed class CosmosStoreContractTests : StoreContractTests
{
    private static readonly string? ConnectionString = Environment.GetEnvironmentVariable("IDEMPOTENCY_TEST_COSMOS");
    private static readonly Lazy<CosmosClient> Client = new(() => new CosmosClient(ConnectionString));

    protected override bool Enabled => !string.IsNullOrWhiteSpace(ConnectionString);

    protected override IIdempotencyStore CreateStore() =>
        new CosmosIdempotencyStore(Client.Value, MsOptions.Create(new CosmosIdempotencyStoreOptions { ContainerId = "records-test" }), TimeProvider.System);
}
