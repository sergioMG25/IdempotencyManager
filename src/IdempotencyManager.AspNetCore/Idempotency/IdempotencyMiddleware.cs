using IdempotencyManager.Abstractions;
using IdempotencyManager.Correlation;
using IdempotencyManager.Models;
using IdempotencyManager.Options;
using IdempotencyManager.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.AspNetCore.Idempotency;

/// <summary>
/// Middleware que aplica idempotencia a los endpoints marcados con <see cref="IdempotentAttribute"/>
/// (o a todos, si <see cref="IdempotencyOptions.ApplyToAllEndpoints"/> está activo).
/// Debe registrarse después del enrutamiento (y de la autenticación, si se usa <c>ClientScopeResolver</c>).
/// </summary>
public sealed partial class IdempotencyMiddleware(
    RequestDelegate next,
    IIdempotencyService service,
    IOptions<IdempotencyOptions> options,
    IOptions<CorrelationIdOptions> correlationOptions,
    ILogger<IdempotencyMiddleware> logger)
{
    private readonly IdempotencyOptions _options = options.Value;
    private readonly string _correlationHeader = correlationOptions.Value.HeaderName;

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is null || endpoint.Metadata.GetMetadata<SkipIdempotencyAttribute>() is not null)
        {
            await next(context);
            return;
        }

        var attribute = endpoint.Metadata.GetMetadata<IdempotentAttribute>();
        var applies = attribute is not null
            || (_options.ApplyToAllEndpoints && _options.Methods.Contains(context.Request.Method));
        if (!applies)
        {
            await next(context);
            return;
        }

        var rawKey = context.Request.Headers[_options.IdempotencyKeyHeader].ToString();
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            var required = attribute?.ResolveRequireKey(_options) ?? _options.RequireKey;
            if (required)
            {
                await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Missing idempotency key",
                    $"Este endpoint requiere el header '{_options.IdempotencyKeyHeader}'.");
                return;
            }

            await next(context);
            return;
        }

        if (rawKey.Length > _options.MaxKeyLength)
        {
            await WriteProblemAsync(context, StatusCodes.Status400BadRequest, "Invalid idempotency key",
                $"El header '{_options.IdempotencyKeyHeader}' excede {_options.MaxKeyLength} caracteres.");
            return;
        }

        var key = BuildKey(context, rawKey);
        var requestHash = await ComputeRequestHashAsync(context);
        var overrides = attribute?.ToRequestOptions();

        var begin = await service.BeginAsync(key, requestHash, overrides, context.RequestAborted);
        switch (begin.Status)
        {
            case IdempotencyBeginStatus.Completed:
                await ReplayAsync(context, begin.ExistingRecord!, attribute?.ResolveCompleted(_options) ?? _options.OnCompleted);
                return;

            case IdempotencyBeginStatus.InProgress:
                var inProgress = attribute?.ResolveInProgress(_options) ?? _options.OnInProgress;
                SetRetryAfter(context);
                if (inProgress == InProgressMode.Accepted)
                {
                    context.Response.StatusCode = StatusCodes.Status202Accepted;
                    return;
                }

                await WriteProblemAsync(context, StatusCodes.Status409Conflict, "Request in progress",
                    "Una petición con la misma key sigue en curso. Reintente más tarde.");
                return;

            case IdempotencyBeginStatus.Mismatch:
                var mismatch = attribute?.ResolveMismatch(_options) ?? _options.OnBodyMismatch;
                await WriteProblemAsync(context,
                    mismatch == MismatchMode.Conflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                    "Idempotency key reused",
                    "La key ya se usó con una petición distinta. Use una key nueva para una operación nueva.");
                return;
        }

        await ExecuteAndStoreAsync(context, key, requestHash, overrides);
    }

    private async Task ExecuteAndStoreAsync(HttpContext context, string key, string requestHash, IdempotencyRequestOptions? overrides)
    {
        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await next(context);
        }
        catch
        {
            context.Response.Body = originalBody;
            await service.ReleaseAsync(key, CancellationToken.None);
            throw;
        }

        context.Response.Body = originalBody;
        var statusCode = context.Response.StatusCode;
        var store = !(statusCode >= 500 && _options.ReleaseKeyOnServerError) && buffer.Length <= _options.MaxResponseBodySize;

        try
        {
            if (store)
            {
                var response = new StoredResponse
                {
                    StatusCode = statusCode,
                    Headers = CaptureHeaders(context.Response.Headers),
                    Body = buffer.ToArray(),
                };
                await service.CompleteAsync(key, requestHash, response, overrides, CancellationToken.None);
            }
            else
            {
                await service.ReleaseAsync(key, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            // La operación ya se ejecutó: se entrega la respuesta aunque el store falle. La key se libera sola al vencer LockTimeout.
            LogStoreFailure(ex, key);
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody, context.RequestAborted);
    }

    private async Task ReplayAsync(HttpContext context, IdempotencyRecord record, CompletedRequestMode mode)
    {
        var stored = record.Response ?? new StoredResponse { StatusCode = StatusCodes.Status200OK };
        context.Response.Headers[_options.ReplayedHeader] = "true";

        if (mode == CompletedRequestMode.ReturnLocation
            && stored.Headers.TryGetValue("Location", out var location) && location.Length > 0)
        {
            context.Response.StatusCode = StatusCodes.Status303SeeOther;
            context.Response.Headers.Location = location;
            return;
        }

        context.Response.StatusCode = stored.StatusCode;
        foreach (var (name, values) in stored.Headers)
        {
            context.Response.Headers[name] = values;
        }

        if (stored.Body is { Length: > 0 } body)
        {
            context.Response.ContentLength = body.Length;
            await context.Response.Body.WriteAsync(body, context.RequestAborted);
        }
    }

    private string BuildKey(HttpContext context, string rawKey)
    {
        var parts = new List<string>(3);
        if (_options.ClientScopeResolver?.Invoke(context) is { Length: > 0 } client)
        {
            parts.Add(client);
        }

        if (_options.ScopeKeyByRoute)
        {
            parts.Add($"{context.Request.Method.ToUpperInvariant()} {context.Request.Path.Value}");
        }

        parts.Add(rawKey);
        return string.Join('|', parts);
    }

    private static async Task<string> ComputeRequestHashAsync(HttpContext context)
    {
        var request = context.Request;
        request.EnableBuffering();
        using var body = new MemoryStream();
        await request.Body.CopyToAsync(body, context.RequestAborted);
        request.Body.Position = 0;
        return IdempotencyHash.Compute(request.Method, request.Path.Value ?? "/", request.QueryString.Value, body.GetBuffer().AsSpan(0, (int)body.Length));
    }

    private Dictionary<string, string[]> CaptureHeaders(IHeaderDictionary headers)
    {
        var result = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, values) in headers)
        {
            if (_options.ExcludedResponseHeaders.Contains(name)
                || string.Equals(name, _correlationHeader, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, _options.ReplayedHeader, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result[name] = values.ToArray()!;
        }

        return result;
    }

    private void SetRetryAfter(HttpContext context) =>
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(_options.RetryAfter.TotalSeconds)).ToString();

    private static Task WriteProblemAsync(HttpContext context, int statusCode, string title, string detail) =>
        Results.Problem(detail: detail, statusCode: statusCode, title: title).ExecuteAsync(context);

    [LoggerMessage(Level = LogLevel.Error, Message = "No se pudo guardar el resultado de la key {Key}")]
    private partial void LogStoreFailure(Exception exception, string key);
}
