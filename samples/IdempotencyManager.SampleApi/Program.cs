using IdempotencyManager.AspNetCore;
using IdempotencyManager.Cosmos;
using IdempotencyManager.DependencyInjection;
using IdempotencyManager.Options;
using IdempotencyManager.Redis;
using IdempotencyManager.SampleApi.Application;
using IdempotencyManager.SqlServer;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

// 1. Registrar idempotencia + CorrelationId con inyección de dependencias.
var idempotency = builder.Services.AddIdempotency(options =>
{
    options.Expiration = TimeSpan.FromHours(24);
    options.OnInProgress = InProgressMode.Conflict;
    options.OnBodyMismatch = MismatchMode.UnprocessableEntity;
    options.ReleaseKeyOnServerError = true;
});

// 2. Elegir el store (todos implementan IIdempotencyStore). Se controla con "Idempotency:Store" en appsettings.
switch (builder.Configuration["Idempotency:Store"])
{
    case "Redis":
        idempotency.UseRedisStore(builder.Configuration.GetConnectionString("Redis")!);
        break;
    case "SqlServer":
        idempotency.UseSqlServerStore(builder.Configuration.GetConnectionString("SqlServer")!);
        break;
    case "Cosmos":
        idempotency.UseCosmosStore(builder.Configuration.GetConnectionString("Cosmos")!);
        break;
    default:
        idempotency.UseInMemoryStore();
        break;
}

// Clientes salientes: propagan el CorrelationId y mandan una Idempotency-Key estable entre reintentos.
builder.Services.AddHttpClient("downstream")
    .AddCorrelationIdPropagation()
    .AddIdempotencyKey();

builder.Services.AddSingleton<OrderRepository>();
builder.Services.AddScoped<CreateInvoiceHandler>();

var app = builder.Build();

// 3. Middlewares: CorrelationId al inicio; idempotencia después de routing/autenticación.
app.UseCorrelationId();
app.UseIdempotency();

// Minimal API idempotente con la configuración global.
app.MapPost("/orders", (CreateOrderRequest request, OrderRepository orders) =>
{
    var order = orders.Create(request);
    return Results.Created($"/orders/{order.Id}", order);
}).RequireIdempotency();

// Minimal API con sobrescritura: si llega un reintento mientras se procesa, espera hasta 10 s en vez de 409.
app.MapPost("/payments", async (CreatePaymentRequest request, CancellationToken ct) =>
{
    await Task.Delay(TimeSpan.FromSeconds(2), ct);
    return Results.Ok(new { PaymentId = Guid.NewGuid(), request.Amount, Status = "Approved" });
}).RequireIdempotency(a =>
{
    a.OnInProgress = InProgressMode.Wait;
    a.WaitTimeoutSeconds = 10;
});

app.MapGet("/orders/{id:guid}", (Guid id, OrderRepository orders) =>
    orders.Find(id) is { } order ? Results.Ok(order) : Results.NotFound());

app.MapControllers();
app.Run();

public partial class Program;
