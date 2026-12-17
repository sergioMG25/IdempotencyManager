using System.Net;
using System.Net.Http.Json;
using IdempotencyManager.AspNetCore;
using IdempotencyManager.Options;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace IdempotencyManager.Tests;

public sealed class IdempotencyMiddlewareTests
{
    private static HttpRequestMessage Post(string path, object body, string? key = "key-1")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return request;
    }

    [Fact]
    public async Task Retry_with_same_key_replays_response_and_runs_handler_once()
    {
        var executions = 0;
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/orders", () => Results.Created("/orders/1", new { Id = ++executions })).RequireIdempotency());

        var first = await host.Client.SendAsync(Post("/orders", new { Total = 10 }));
        var second = await host.Client.SendAsync(Post("/orders", new { Total = 10 }));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal("/orders/1", second.Headers.Location?.ToString());
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task Missing_key_returns_400()
    {
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/orders", () => Results.Ok()).RequireIdempotency());

        var response = await host.Client.SendAsync(Post("/orders", new { Total = 10 }, key: null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Missing_key_is_allowed_when_not_required()
    {
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/orders", () => Results.Ok()).RequireIdempotency(a => a.RequireKey = false));

        var response = await host.Client.SendAsync(Post("/orders", new { Total = 10 }, key: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Same_key_with_different_body_returns_422()
    {
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/orders", () => Results.Ok()).RequireIdempotency());

        await host.Client.SendAsync(Post("/orders", new { Total = 10 }));
        var response = await host.Client.SendAsync(Post("/orders", new { Total = 99 }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Mismatch_mode_can_be_configured_to_409()
    {
        await using var host = await TestHost.StartAsync(
            app => app.MapPost("/orders", () => Results.Ok()).RequireIdempotency(),
            o => o.OnBodyMismatch = MismatchMode.Conflict);

        await host.Client.SendAsync(Post("/orders", new { Total = 10 }));
        var response = await host.Client.SendAsync(Post("/orders", new { Total = 99 }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Same_key_on_another_route_does_not_collide()
    {
        await using var host = await TestHost.StartAsync(app =>
        {
            app.MapPost("/a", () => Results.Ok("a")).RequireIdempotency();
            app.MapPost("/b", () => Results.Ok("b")).RequireIdempotency();
        });

        var a = await host.Client.SendAsync(Post("/a", new { }));
        var b = await host.Client.SendAsync(Post("/b", new { }));

        Assert.Equal("\"a\"", await a.Content.ReadAsStringAsync());
        Assert.Equal("\"b\"", await b.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Request_in_progress_returns_409_with_retry_after()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/slow", async () =>
            {
                entered.SetResult();
                await release.Task;
                return Results.Ok("done");
            }).RequireIdempotency());

        var firstTask = host.Client.SendAsync(Post("/slow", new { }));
        await entered.Task;
        var second = await host.Client.SendAsync(Post("/slow", new { }));
        release.SetResult();
        var first = await firstTask;

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.NotNull(second.Headers.RetryAfter);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
    }

    [Fact]
    public async Task Request_in_progress_waits_when_configured()
    {
        var executions = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/slow", async () =>
            {
                executions++;
                entered.SetResult();
                await release.Task;
                return Results.Ok("done");
            }).RequireIdempotency(a => a.OnInProgress = InProgressMode.Wait));

        var firstTask = host.Client.SendAsync(Post("/slow", new { }));
        await entered.Task;
        var secondTask = host.Client.SendAsync(Post("/slow", new { }));
        await Task.Delay(200);
        release.SetResult();

        var second = await secondTask;
        await firstTask;

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("true", second.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task Request_in_progress_returns_202_when_configured()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/slow", async () =>
            {
                entered.SetResult();
                await release.Task;
                return Results.Ok();
            }).RequireIdempotency(a => a.OnInProgress = InProgressMode.Accepted));

        var firstTask = host.Client.SendAsync(Post("/slow", new { }));
        await entered.Task;
        var second = await host.Client.SendAsync(Post("/slow", new { }));
        release.SetResult();
        await firstTask;

        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
    }

    [Fact]
    public async Task Server_error_releases_key_so_retry_executes_again()
    {
        var executions = 0;
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/flaky", () => ++executions == 1 ? Results.StatusCode(503) : Results.Ok("ok")).RequireIdempotency());

        var first = await host.Client.SendAsync(Post("/flaky", new { }));
        var second = await host.Client.SendAsync(Post("/flaky", new { }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, executions);
    }

    [Fact]
    public async Task Server_error_is_replayed_when_release_is_disabled()
    {
        var executions = 0;
        await using var host = await TestHost.StartAsync(
            app => app.MapPost("/flaky", () => ++executions == 1 ? Results.StatusCode(503) : Results.Ok()).RequireIdempotency(),
            o => o.ReleaseKeyOnServerError = false);

        await host.Client.SendAsync(Post("/flaky", new { }));
        var second = await host.Client.SendAsync(Post("/flaky", new { }));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, second.StatusCode);
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task Exception_releases_key()
    {
        var executions = 0;
        await using var host = await TestHost.StartAsync(app =>
            app.MapPost("/boom", () => ++executions == 1 ? throw new InvalidOperationException("boom") : Results.Ok()).RequireIdempotency());

        await Assert.ThrowsAnyAsync<Exception>(() => host.Client.SendAsync(Post("/boom", new { })));
        var second = await host.Client.SendAsync(Post("/boom", new { }));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, executions);
    }

    [Fact]
    public async Task Return_location_mode_answers_303()
    {
        await using var host = await TestHost.StartAsync(
            app => app.MapPost("/orders", () => Results.Created("/orders/42", new { Id = 42 })).RequireIdempotency(),
            o => o.OnCompleted = CompletedRequestMode.ReturnLocation);

        await host.Client.SendAsync(Post("/orders", new { }));
        var second = await host.Client.SendAsync(Post("/orders", new { }));

        Assert.Equal(HttpStatusCode.SeeOther, second.StatusCode);
        Assert.Equal("/orders/42", second.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Endpoints_without_attribute_are_not_affected()
    {
        var executions = 0;
        await using var host = await TestHost.StartAsync(app => app.MapPost("/free", () => ++executions));

        await host.Client.SendAsync(Post("/free", new { }));
        await host.Client.SendAsync(Post("/free", new { }));

        Assert.Equal(2, executions);
    }

    [Fact]
    public async Task Apply_to_all_endpoints_protects_unmarked_post_and_honors_skip()
    {
        var protectedRuns = 0;
        var skippedRuns = 0;
        await using var host = await TestHost.StartAsync(
            app =>
            {
                app.MapPost("/all", () => ++protectedRuns);
                app.MapPost("/skip", () => ++skippedRuns).SkipIdempotency();
            },
            o => o.ApplyToAllEndpoints = true);

        await host.Client.SendAsync(Post("/all", new { }));
        await host.Client.SendAsync(Post("/all", new { }));
        await host.Client.SendAsync(Post("/skip", new { }));
        await host.Client.SendAsync(Post("/skip", new { }));

        Assert.Equal(1, protectedRuns);
        Assert.Equal(2, skippedRuns);
    }
}
