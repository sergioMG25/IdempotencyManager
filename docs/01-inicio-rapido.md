# Inicio rápido

Esta guía agrega idempotencia a una API existente sin modificar sus controladores, salvo para marcar los endpoints.

## 1. Referenciar los paquetes

Con los NuGet publicados en tu feed:

```bash
dotnet add package IdempotencyManager.AspNetCore
dotnet add package IdempotencyManager.Redis        # o .SqlServer / .Cosmos
```

Sin feed, referencia los proyectos o las DLL directamente:

```xml
<ItemGroup>
  <ProjectReference Include="..\IdempotencyManager\src\IdempotencyManager.AspNetCore\IdempotencyManager.AspNetCore.csproj" />
  <ProjectReference Include="..\IdempotencyManager\src\IdempotencyManager.Redis\IdempotencyManager.Redis.csproj" />
</ItemGroup>
```

## 2. Registrar servicios y elegir el store

```csharp
using IdempotencyManager.AspNetCore;
using IdempotencyManager.Redis;

builder.Services
    .AddIdempotency()
    .UseRedisStore(builder.Configuration.GetConnectionString("Redis")!);
```

`AddIdempotency()` sin parámetros usa los valores predeterminados: respuestas guardadas 24 horas, 409 si la petición sigue en curso, 422 si el body es distinto y liberación de la key tras un 5xx.

## 3. Agregar los middlewares

```csharp
var app = builder.Build();

app.UseCorrelationId();     // lo antes posible

app.UseAuthentication();    // si tu API los usa
app.UseAuthorization();

app.UseIdempotency();       // después de autenticación, antes de los endpoints

app.MapControllers();
```

> Si tu API llama `app.UseRouting()` explícitamente, `UseIdempotency()` debe ir **después** de `UseRouting()`, porque necesita saber qué endpoint se va a ejecutar.

## 4. Marcar los endpoints

Controladores:

```csharp
using IdempotencyManager.AspNetCore.Idempotency;

[HttpPost]
[Idempotent]
public async Task<IActionResult> Create(CreateOrderRequest request) { ... }
```

Minimal APIs:

```csharp
app.MapPost("/orders", CreateOrder).RequireIdempotency();
```

Para proteger todos los POST y PATCH sin marcarlos uno por uno, usa `options.ApplyToAllEndpoints = true` (ver [Configuración](02-configuracion.md)).

## 5. Probar

```http
POST /orders
Content-Type: application/json
Idempotency-Key: 6d1c5a1e-8f0b-4a51-9a43-1b6c1e2f9b70

{ "customer": "ACME", "total": 150.25 }
```

| Envío | Resultado |
| --- | --- |
| Primera vez | Se ejecuta el endpoint. Respuesta normal (por ejemplo 201). |
| Mismo body y key | La misma respuesta, con `Idempotent-Replayed: true`. El endpoint no se ejecuta. |
| Misma key, otro body | 422 Unprocessable Entity. |
| Sin `Idempotency-Key` | 400 Bad Request. |
| Mientras la primera sigue en curso | 409 Conflict con `Retry-After`. |

Las respuestas de error usan el formato `application/problem+json` (RFC 9457).

## Qué debe hacer el cliente

1. Generar una key única (un GUID) **por operación de negocio**, no por intento.
2. Reenviar exactamente la misma key y el mismo body en cada reintento.
3. Ante 409, esperar lo indicado en `Retry-After` y reintentar.
4. Ante 422, no reintentar: la key ya se usó para otra cosa.
