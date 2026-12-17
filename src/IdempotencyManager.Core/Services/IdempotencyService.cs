using System.Text.Json;
using IdempotencyManager.Abstractions;
using IdempotencyManager.Correlation;
using IdempotencyManager.Exceptions;
using IdempotencyManager.Models;
using IdempotencyManager.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.Services;

public sealed partial class IdempotencyService(
    IIdempotencyStore store,
    IOptions<IdempotencyOptions> options,
    ICorrelationIdAccessor correlation,
    TimeProvider time,
    ILogger<IdempotencyService> logger) : IIdempotencyService
{
    private const int MaxAcquireAttempts = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IdempotencyOptions _options = options.Value;

    public async Task<IdempotencyBeginResult> BeginAsync(
        string key,
        string requestHash,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);

        var mode = overrides?.OnInProgress ?? _options.OnInProgress;
        var waitUntil = time.GetUtcNow() + (overrides?.WaitTimeout ?? _options.WaitTimeout);
        var emptyReads = 0;

        while (true)
        {
            var now = time.GetUtcNow();
            var record = new IdempotencyRecord
            {
                Key = key,
                RequestHash = requestHash,
                Status = IdempotencyStatus.InProgress,
                CorrelationId = correlation.CorrelationId,
                CreatedAtUtc = now,
                ExpiresAtUtc = now + _options.LockTimeout,
            };

            if (await store.TryAddAsync(record, cancellationToken).ConfigureAwait(false))
            {
                LogAcquired(key);
                return new IdempotencyBeginResult(IdempotencyBeginStatus.Acquired);
            }

            var existing = await store.GetAsync(key, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                // El registro expiró o se liberó entre las dos llamadas: se vuelve a intentar tomarlo.
                if (++emptyReads >= MaxAcquireAttempts)
                {
                    return new IdempotencyBeginResult(IdempotencyBeginStatus.InProgress);
                }

                continue;
            }

            if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
            {
                LogMismatch(key);
                return new IdempotencyBeginResult(IdempotencyBeginStatus.Mismatch, existing);
            }

            if (existing.Status == IdempotencyStatus.Completed)
            {
                LogReplay(key);
                return new IdempotencyBeginResult(IdempotencyBeginStatus.Completed, existing);
            }

            if (mode == InProgressMode.Wait && time.GetUtcNow() < waitUntil)
            {
                await Task.Delay(_options.WaitPollInterval, time, cancellationToken).ConfigureAwait(false);
                continue;
            }

            LogInProgress(key);
            return new IdempotencyBeginResult(IdempotencyBeginStatus.InProgress, existing);
        }
    }

    public Task CompleteAsync(
        string key,
        string requestHash,
        StoredResponse response,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(response);
        var now = time.GetUtcNow();
        var record = new IdempotencyRecord
        {
            Key = key,
            RequestHash = requestHash,
            Status = IdempotencyStatus.Completed,
            CorrelationId = correlation.CorrelationId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now + (overrides?.Expiration ?? _options.Expiration),
            Response = response,
        };

        return store.CompleteAsync(record, cancellationToken);
    }

    public Task ReleaseAsync(string key, CancellationToken cancellationToken = default)
    {
        LogReleased(key);
        return store.RemoveAsync(key, cancellationToken);
    }

    public async Task<IdempotentResult<T>> ExecuteAsync<T>(
        string key,
        object? request,
        Func<CancellationToken, Task<T>> operation,
        IdempotencyRequestOptions? overrides = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var requestHash = IdempotencyHash.Compute(JsonSerializer.SerializeToUtf8Bytes(request, Json));
        var begin = await BeginAsync(key, requestHash, overrides, cancellationToken).ConfigureAwait(false);

        switch (begin.Status)
        {
            case IdempotencyBeginStatus.Completed:
                var body = begin.ExistingRecord!.Response?.Body;
                var value = body is null ? default! : JsonSerializer.Deserialize<T>(body, Json)!;
                return new IdempotentResult<T>(value, WasReplayed: true);

            case IdempotencyBeginStatus.InProgress:
                throw new IdempotencyConflictException(key);

            case IdempotencyBeginStatus.Mismatch:
                throw new IdempotencyKeyMismatchException(key);
        }

        T result;
        try
        {
            result = await operation(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseAsync(key, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        var response = new StoredResponse
        {
            StatusCode = 200,
            Body = JsonSerializer.SerializeToUtf8Bytes(result, Json),
        };
        await CompleteAsync(key, requestHash, response, overrides, cancellationToken).ConfigureAwait(false);
        return new IdempotentResult<T>(result, WasReplayed: false);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Idempotency key {Key} tomada")]
    private partial void LogAcquired(string key);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reintento con key {Key}: se repite la respuesta guardada")]
    private partial void LogReplay(string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Key {Key} reutilizada con una petición distinta")]
    private partial void LogMismatch(string key);

    [LoggerMessage(Level = LogLevel.Information, Message = "Key {Key} sigue en curso")]
    private partial void LogInProgress(string key);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Key {Key} liberada")]
    private partial void LogReleased(string key);
}
