using System.Diagnostics;
using IdempotencyManager.Correlation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.AspNetCore.Correlation;

/// <summary>
/// Lee el CorrelationId del header (o genera uno), lo expone con <see cref="ICorrelationIdAccessor"/>,
/// lo agrega al scope de logging y a la Activity actual, y lo devuelve en la respuesta.
/// </summary>
public sealed class CorrelationIdMiddleware(
    RequestDelegate next,
    ICorrelationIdAccessor accessor,
    IOptions<CorrelationIdOptions> options,
    ILogger<CorrelationIdMiddleware> logger)
{
    private readonly CorrelationIdOptions _options = options.Value;

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[_options.HeaderName].ToString();
        var correlationId = IsValid(incoming) ? incoming : _options.Generator();

        accessor.CorrelationId = correlationId;
        Activity.Current?.SetTag("correlation.id", correlationId);
        if (_options.UpdateTraceIdentifier)
        {
            context.TraceIdentifier = correlationId;
        }

        if (_options.IncludeInResponse)
        {
            context.Response.Headers[_options.HeaderName] = correlationId;
            context.Response.OnStarting(() =>
            {
                context.Response.Headers[_options.HeaderName] = correlationId;
                return Task.CompletedTask;
            });
        }

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }

    private bool IsValid(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > _options.MaxLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }
}
