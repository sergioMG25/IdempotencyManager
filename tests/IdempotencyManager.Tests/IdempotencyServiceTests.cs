using IdempotencyManager.Abstractions;
using IdempotencyManager.DependencyInjection;
using IdempotencyManager.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.Tests;

public sealed class IdempotencyServiceTests
{
    private static IIdempotencyService CreateService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdempotencyCore().UseInMemoryStore();
        return services.BuildServiceProvider().GetRequiredService<IIdempotencyService>();
    }

    [Fact]
    public async Task ExecuteAsync_runs_operation_once_and_replays_value()
    {
        var service = CreateService();
        var runs = 0;

        var first = await service.ExecuteAsync("k", new { A = 1 }, _ => Task.FromResult(new Result(++runs)));
        var second = await service.ExecuteAsync("k", new { A = 1 }, _ => Task.FromResult(new Result(++runs)));

        Assert.False(first.WasReplayed);
        Assert.True(second.WasReplayed);
        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task ExecuteAsync_with_different_request_throws_mismatch()
    {
        var service = CreateService();
        await service.ExecuteAsync("k", new { A = 1 }, _ => Task.FromResult(1));

        await Assert.ThrowsAsync<IdempotencyKeyMismatchException>(() =>
            service.ExecuteAsync("k", new { A = 2 }, _ => Task.FromResult(1)));
    }

    [Fact]
    public async Task ExecuteAsync_failure_releases_key()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteAsync<int>("k", null, _ => throw new InvalidOperationException()));
        var retry = await service.ExecuteAsync("k", null, _ => Task.FromResult(7));

        Assert.False(retry.WasReplayed);
        Assert.Equal(7, retry.Value);
    }

    [Fact]
    public async Task Concurrent_execution_throws_conflict()
    {
        var service = CreateService();
        var release = new TaskCompletionSource<int>();

        var first = service.ExecuteAsync("k", null, _ => release.Task);
        await Assert.ThrowsAsync<IdempotencyConflictException>(() => service.ExecuteAsync("k", null, _ => Task.FromResult(2)));
        release.SetResult(1);

        Assert.Equal(1, (await first).Value);
    }

    [Fact]
    public void Missing_store_gives_clear_error()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdempotencyCore();
        var provider = services.BuildServiceProvider();

        var ex = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IIdempotencyService>());
        Assert.Contains("UseRedisStore", ex.Message);
    }

    private sealed record Result(int Run);
}
