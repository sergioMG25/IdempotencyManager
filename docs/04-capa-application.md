# Uso desde la capa Application

El middleware protege endpoints HTTP. Cuando la idempotencia pertenece a un caso de uso (por ejemplo, un comando que también se dispara desde una cola), usa `IIdempotencyService` directamente. Solo depende del paquete Core y se obtiene por inyección de dependencias; no requiere MediatR.

## ExecuteAsync

```csharp
using IdempotencyManager.Abstractions;
using IdempotencyManager.Exceptions;

public sealed class CreateInvoiceHandler(IIdempotencyService idempotency, IInvoiceRepository invoices)
{
    public async Task<Invoice> HandleAsync(CreateInvoiceCommand command, CancellationToken ct)
    {
        var result = await idempotency.ExecuteAsync(
            key: $"invoice:{command.IdempotencyKey}",
            request: command,
            operation: token => invoices.CreateAsync(command, token),
            cancellationToken: ct);

        // result.WasReplayed indica si se devolvió el resultado guardado.
        return result.Value;
    }
}
```

| Parámetro | Descripción |
| --- | --- |
| `key` | Key de la operación. Conviene prefijarla con el nombre del caso de uso para que no choque con otros. |
| `request` | Objeto que identifica la petición. Se serializa a JSON y se hashea; si un reintento trae otro contenido, se lanza `IdempotencyKeyMismatchException`. Puede ser `null`. |
| `operation` | La lógica a ejecutar una sola vez. |
| `overrides` | Opcional: `IdempotencyRequestOptions` con `Expiration`, `OnInProgress` o `WaitTimeout` para esta operación. |

El resultado se guarda serializado con `System.Text.Json`, así que `T` debe ser serializable y deserializable.

| Situación | Comportamiento |
| --- | --- |
| Key nueva | Ejecuta `operation`, guarda el resultado y devuelve `WasReplayed = false`. |
| Key completada con el mismo `request` | Devuelve el resultado guardado con `WasReplayed = true`, sin ejecutar. |
| Key en curso | Lanza `IdempotencyConflictException` (o espera, si `OnInProgress = Wait`). |
| Key usada con otro `request` | Lanza `IdempotencyKeyMismatchException`. |
| `operation` lanza una excepción | Libera la key y relanza la excepción; el reintento vuelve a ejecutar. |

Ambas excepciones heredan de `IdempotencyException` y exponen la propiedad `Key`. Un manejador global de excepciones puede traducirlas a 409 y 422:

```csharp
app.UseExceptionHandler(errors => errors.Run(async ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var status = ex switch
    {
        IdempotencyConflictException => StatusCodes.Status409Conflict,
        IdempotencyKeyMismatchException => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status500InternalServerError,
    };
    await Results.Problem(detail: ex?.Message, statusCode: status).ExecuteAsync(ctx);
}));
```

## API de bajo nivel

Para flujos que necesitan controlar cada paso (por ejemplo, un consumidor de mensajes que decide cuándo confirmar):

```csharp
var hash = IdempotencyHash.Compute(messageBytes);
var begin = await idempotency.BeginAsync(key, hash, cancellationToken: ct);

switch (begin.Status)
{
    case IdempotencyBeginStatus.Acquired:
        try
        {
            await ProcessAsync(message, ct);
            await idempotency.CompleteAsync(key, hash, new StoredResponse { StatusCode = 200 }, cancellationToken: ct);
        }
        catch
        {
            await idempotency.ReleaseAsync(key);
            throw;
        }
        break;

    case IdempotencyBeginStatus.Completed:   // ya procesado: confirmar el mensaje y seguir
    case IdempotencyBeginStatus.InProgress:  // otro consumidor lo está procesando
    case IdempotencyBeginStatus.Mismatch:    // mismo id con otro contenido
        break;
}
```

## Workers y servicios sin HTTP

En un Worker Service no hace falta el paquete AspNetCore:

```csharp
builder.Services
    .AddIdempotencyCore(o => o.Expiration = TimeSpan.FromDays(7))
    .UseRedisStore("localhost:6379");
```

## Usarlo con MediatR u otro mediador

La librería no depende de MediatR, pero si tu API ya lo usa puedes escribir un pipeline behavior propio de pocas líneas:

```csharp
public interface IIdempotentCommand { string IdempotencyKey { get; } }

public sealed class IdempotencyBehavior<TRequest, TResponse>(IIdempotencyService idempotency)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : IIdempotentCommand
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct) =>
        (await idempotency.ExecuteAsync($"{typeof(TRequest).Name}:{request.IdempotencyKey}", request, _ => next(), cancellationToken: ct)).Value;
}
```
