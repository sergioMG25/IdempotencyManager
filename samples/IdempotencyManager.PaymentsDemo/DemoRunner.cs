using System.Net;
using IdempotencyManager.AspNetCore;
using IdempotencyManager.Correlation;
using IdempotencyManager.DependencyInjection;
using IdempotencyManager.PaymentsDemo.Api;
using IdempotencyManager.PaymentsDemo.Client;
using IdempotencyManager.PaymentsDemo.Worker;
using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.PaymentsDemo;

/// <summary>Levanta la API en un puerto local, ejecuta los escenarios y comprueba cada resultado.</summary>
public static class DemoRunner
{
    public static async Task<bool> RunAsync(TextWriter output)
    {
        await using var api = PaymentsApi.Build();
        await api.StartAsync();
        var cards = api.Services.GetRequiredService<CardProcessor>();

        // La tienda es otro proceso en la vida real: por eso tiene su propio contenedor de DI.
        await using var shop = new ServiceCollection()
            .AddLogging()
            .AddIdempotency().UseInMemoryStore().Services
            .AddPaymentsClient(new Uri(api.Urls.First()))
            .BuildServiceProvider();
        var client = shop.GetRequiredService<PaymentsClient>();

        // El worker solo necesita el paquete Core.
        await using var worker = new ServiceCollection()
            .AddLogging()
            .AddIdempotencyCore().UseInMemoryStore().Services
            .AddSingleton<ReceiptMailer>()
            .AddSingleton<PaymentConfirmedHandler>()
            .BuildServiceProvider();

        var report = new Report(output);

        report.Scenario("1. La respuesta se pierde y el cliente reintenta");
        shop.GetRequiredService<ICorrelationIdAccessor>().CorrelationId = "demo-pedido-1";
        var lost = await client.PayAsync(new("pedido-1", 100m), loseFirstResponse: true);
        report.Check("el reintento recibe el pago original", lost is { Status: HttpStatusCode.Created, Replayed: true });
        report.Check("se cobró una sola vez", cards.ChargesFor("pedido-1") == 1);
        report.Check("el X-Correlation-Id de la tienda llegó a la API", lost.Payment?.CorrelationId == "demo-pedido-1");

        report.Scenario("2. Cinco clics simultáneos en \"Pagar\"");
        var clicks = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => client.PayAsync(new("pedido-2", 50m), "pago-pedido-2")));
        report.Check("los cinco reciben el mismo pago",
            clicks.All(c => c.Payment is not null) && clicks.Select(c => c.Payment!.Id).Distinct().Count() == 1);
        report.Check("se cobró una sola vez", cards.ChargesFor("pedido-2") == 1);

        report.Scenario("3. La misma key con otro importe");
        var mismatch = await client.PayAsync(new("pedido-2", 999m), "pago-pedido-2");
        report.Check("se rechaza con 422", mismatch.Status == HttpStatusCode.UnprocessableEntity);
        report.Check("no hay cobro nuevo", cards.ChargesFor("pedido-2") == 1);

        report.Scenario("4. El procesador de tarjetas falla una vez (503)");
        cards.FailNextCharge();
        var recovered = await client.PayAsync(new("pedido-4", 75m));
        report.Check("la key se libera y el reintento sí cobra", recovered is { Status: HttpStatusCode.Created, Replayed: false });
        report.Check("se cobró una sola vez", cards.ChargesFor("pedido-4") == 1);

        report.Scenario("5. Dos comercios usan la misma key");
        var a = await client.PayAsync(new("pedido-5", 20m), "0001", merchant: "tienda-a");
        var b = await client.PayAsync(new("pedido-5", 20m), "0001", merchant: "tienda-b");
        report.Check("cada uno obtiene su propio pago",
            a.Payment is not null && b.Payment is not null && a.Payment.Id != b.Payment.Id);

        report.Scenario("6. La cola entrega dos veces el mismo mensaje");
        var handler = worker.GetRequiredService<PaymentConfirmedHandler>();
        var message = new PaymentConfirmed("msg-1", "pedido-1", 100m);
        var first = await handler.HandleAsync(message);
        var second = await handler.HandleAsync(message);
        report.Check("la segunda entrega devuelve el mismo recibo", second.WasReplayed && first.Value == second.Value);
        report.Check("se envió un solo correo", worker.GetRequiredService<ReceiptMailer>().SentFor("pedido-1") == 1);

        await api.StopAsync();
        return report.Finish();
    }

    private sealed class Report(TextWriter output)
    {
        private int _failures;

        public void Scenario(string title) => output.WriteLine($"{Environment.NewLine}{title}");

        public void Check(string expectation, bool ok)
        {
            _failures += ok ? 0 : 1;
            output.WriteLine($"   [{(ok ? "OK" : "FALLO")}] {expectation}");
        }

        public bool Finish()
        {
            output.WriteLine();
            output.WriteLine(_failures == 0 ? "Todos los escenarios pasaron." : $"Comprobaciones fallidas: {_failures}.");
            return _failures == 0;
        }
    }
}
