using System.Net;
using System.Net.Http.Json;
using IdempotencyManager.SampleApi.Application;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.Tests;

public sealed class SampleApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Orders_endpoint_creates_a_single_order_on_retries()
    {
        var client = factory.CreateClient();
        var repository = factory.Services.GetRequiredService<OrderRepository>();
        var before = repository.Count;

        for (var i = 0; i < 3; i++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/orders")
            {
                Content = JsonContent.Create(new CreateOrderRequest("ACME", 150.25m)),
            };
            request.Headers.Add("Idempotency-Key", "sample-order-1");
            var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        Assert.Equal(before + 1, repository.Count);
    }

    [Fact]
    public async Task Controller_with_attribute_and_application_service_are_idempotent()
    {
        var client = factory.CreateClient();

        async Task<HttpResponseMessage> Send(string path)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(new { OrderId = Guid.Empty, Amount = 10m }),
            };
            request.Headers.Add("Idempotency-Key", "sample-invoice-1");
            return await client.SendAsync(request);
        }

        var a1 = await Send("/invoices");
        var a2 = await Send("/invoices");
        Assert.Equal(await a1.Content.ReadAsStringAsync(), await a2.Content.ReadAsStringAsync());
        Assert.Equal("true", a2.Headers.GetValues("Idempotent-Replayed").Single());

        var b1 = await Send("/invoices/from-application");
        var b2 = await Send("/invoices/from-application");
        Assert.Equal(await b1.Content.ReadAsStringAsync(), await b2.Content.ReadAsStringAsync());
        Assert.Equal("true", b2.Headers.GetValues("Idempotent-Replayed").Single());
    }
}
