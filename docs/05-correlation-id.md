# CorrelationId

El CorrelationId identifica una operación de punta a punta: la petición entrante, sus logs, las llamadas a otros servicios y la respuesta.

## Qué hace `UseCorrelationId()`

1. Lee el header `X-Correlation-Id`. Si falta, mide más de 128 caracteres o tiene caracteres fuera de `A-Z a-z 0-9 - _ . :`, genera uno nuevo (GUID sin guiones). La validación evita inyección de texto en logs.
2. Lo guarda en `ICorrelationIdAccessor`, que lo hace disponible en cualquier capa durante la petición.
3. Lo usa como `HttpContext.TraceIdentifier`.
4. Lo agrega como tag `correlation.id` a la `Activity` actual (OpenTelemetry).
5. Abre un scope de logging con la propiedad `CorrelationId`, así cada log de la petición la incluye.
6. Lo devuelve en el header de la respuesta.

Colócalo lo antes posible en el pipeline para que todo lo que sigue lo tenga disponible.

## Leerlo desde cualquier capa

```csharp
public sealed class AuditService(ICorrelationIdAccessor correlation)
{
    public void Record(string action) =>
        Save(new AuditEntry(action, correlation.CorrelationId));
}
```

`ICorrelationIdAccessor` vive en el paquete Core, así que la capa Application no depende de ASP.NET Core. El valor viaja con `AsyncLocal`, por lo que se conserva a través de `await`.

## Verlo en los logs

El scope solo aparece si el proveedor de logging incluye scopes:

```json
{
  "Logging": {
    "Console": { "IncludeScopes": true }
  }
}
```

Con Serilog, usa `Enrich.FromLogContext()`.

## Respuestas repetidas

Cuando una petición se repite por idempotencia, la respuesta lleva el CorrelationId **del reintento**, no el de la petición original. El CorrelationId original queda guardado en el registro del store (campo `CorrelationId`) para diagnóstico.

## Usarlo sin idempotencia

```csharp
builder.Services.AddCorrelationId(o => o.HeaderName = "X-Request-Id");
app.UseCorrelationId();
```
