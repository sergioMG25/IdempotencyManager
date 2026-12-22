using IdempotencyManager.AspNetCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace IdempotencyManager.PaymentsDemo.Client;

public static class PaymentsClientRegistration
{
    public static IServiceCollection AddPaymentsClient(this IServiceCollection services, Uri baseAddress)
    {
        var client = services.AddHttpClient<PaymentsClient>(c => c.BaseAddress = baseAddress)
            .AddCorrelationIdPropagation()
            .AddIdempotencyKey(); // antes de los reintentos, para que todos lleven la misma key

        client.AddStandardResilienceHandler(o => o.Retry.Delay = TimeSpan.FromMilliseconds(200));

        // Va al final porque simula la red: queda por debajo de los reintentos.
        client.AddHttpMessageHandler(() => new LostResponseHandler());
        return services;
    }
}
