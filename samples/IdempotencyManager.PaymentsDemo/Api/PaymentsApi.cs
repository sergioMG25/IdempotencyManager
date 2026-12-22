using IdempotencyManager.AspNetCore;
using IdempotencyManager.Correlation;
using IdempotencyManager.DependencyInjection;
using IdempotencyManager.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IdempotencyManager.PaymentsDemo.Api;

/// <summary>API de pagos protegida con IdempotencyManager.</summary>
public static class PaymentsApi
{
    public const string ClientIdHeader = "X-Client-Id";

    public static WebApplication Build()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0"); // puerto libre cualquiera
        builder.Logging.ClearProviders();              // la salida de la demo son los escenarios

        builder.Services.AddSingleton<CardProcessor>();
        builder.Services.AddIdempotency(options =>
        {
            // Dos comercios pueden generar la misma key sin ver el pago del otro.
            // En una API real use la identidad autenticada, no un header que el cliente puede falsificar:
            //   ctx => ((HttpContext)ctx).User.FindFirst("sub")?.Value
            options.ClientScopeResolver = ctx => ((HttpContext)ctx).Request.Headers[ClientIdHeader];
        }).UseInMemoryStore(); // con varias instancias: UseRedisStore, UseSqlServerStore o UseCosmosStore

        var app = builder.Build();
        app.UseCorrelationId();
        app.UseIdempotency();

        app.MapPost("/payments", PayAsync).RequireIdempotency(a =>
        {
            // Un doble clic espera el resultado del primero en vez de recibir 409.
            a.OnInProgress = InProgressMode.Wait;
            a.WaitTimeoutSeconds = 10;
        });

        return app;
    }

    private static async Task<IResult> PayAsync(
        PaymentRequest request, CardProcessor cards, ICorrelationIdAccessor correlation, CancellationToken ct)
    {
        try
        {
            var payment = await cards.ChargeAsync(request, correlation.CorrelationId, ct);
            return Results.Created($"/payments/{payment.Id}", payment);
        }
        catch (CardProcessorUnavailableException ex)
        {
            // Un 5xx no se guarda: la key se libera y el reintento vuelve a intentar el cobro.
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
