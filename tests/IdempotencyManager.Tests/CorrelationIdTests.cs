using IdempotencyManager.AspNetCore;
using IdempotencyManager.Correlation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IdempotencyManager.Tests;

public sealed class CorrelationIdTests
{
    [Fact]
    public async Task Incoming_correlation_id_is_kept_and_returned()
    {
        await using var host = await TestHost.StartAsync(app =>
            app.MapGet("/ping", (ICorrelationIdAccessor accessor) => accessor.CorrelationId));

        var request = new HttpRequestMessage(HttpMethod.Get, "/ping");
        request.Headers.Add("X-Correlation-Id", "abc-123");
        var response = await host.Client.SendAsync(request);

        Assert.Equal("abc-123", response.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("abc-123", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Missing_or_invalid_correlation_id_is_generated()
    {
        await using var host = await TestHost.StartAsync(app => app.MapGet("/ping", () => "pong"));

        var request = new HttpRequestMessage(HttpMethod.Get, "/ping");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", "<script>");
        var response = await host.Client.SendAsync(request);

        var id = response.Headers.GetValues("X-Correlation-Id").Single();
        Assert.NotEqual("<script>", id);
        Assert.Equal(32, id.Length);
    }

    [Fact]
    public async Task Replayed_response_carries_the_new_correlation_id()
    {
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/orders", () => Results.Ok()).RequireIdempotency());

        HttpRequestMessage Create(string correlation)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = new StringContent("{}") };
            r.Headers.Add("Idempotency-Key", "k");
            r.Headers.Add("X-Correlation-Id", correlation);
            return r;
        }

        await host.Client.SendAsync(Create("first"));
        var second = await host.Client.SendAsync(Create("second"));

        Assert.Equal("second", second.Headers.GetValues("X-Correlation-Id").Single());
    }

    [Fact]
    public async Task Outgoing_http_client_propagates_correlation_id()
    {
        var accessor = new CorrelationIdAccessor { CorrelationId = "outgoing-1" };
        var capture = new CaptureHandler();
        var services = new ServiceCollection();
        services.AddCorrelationId();
        services.AddSingleton<ICorrelationIdAccessor>(accessor);
        services.AddHttpClient("x").AddCorrelationIdPropagation().AddIdempotencyKey().ConfigurePrimaryHttpMessageHandler(() => capture);
        services.AddIdempotency();
        using var provider = services.BuildServiceProvider();

        var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("x");
        await client.PostAsync("http://test/orders", new StringContent("{}"));

        Assert.Equal("outgoing-1", capture.Last!.Headers.GetValues("X-Correlation-Id").Single());
        Assert.True(capture.Last.Headers.Contains("Idempotency-Key"));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? Last { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Last = request;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        }
    }
}
