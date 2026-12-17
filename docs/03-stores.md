# Stores

Un store guarda el estado de cada key. Todos implementan `IIdempotencyStore`, así que cambiar de uno a otro es cambiar una línea en `Program.cs`. El store se registra como singleton.

| Store | Método | Toma atómica de la key | Expiración | Probado |
| --- | --- | --- | --- | --- |
| Redis | `UseRedisStore()` | `SET NX PX` | TTL nativo de Redis | Contra Redis real |
| SQL Server | `UseSqlServerStore()` | Clave primaria (`INSERT` falla si existe) | Columna `ExpiresAtUtc` + `PurgeExpiredAsync()` | Compila; pruebas listas con variable de entorno |
| Cosmos DB | `UseCosmosStore()` | `CreateItem` falla con 409 si existe | TTL nativo de Cosmos | Compila; pruebas listas con variable de entorno |
| Memoria | `UseInMemoryStore()` | `lock` en proceso | Se revisa al leer | Sí |

Si olvidas elegir un store, la aplicación falla al resolver `IIdempotencyService` con un mensaje que indica qué método llamar.

## Redis

```csharp
using IdempotencyManager.Redis;

// Con cadena de conexión propia
builder.Services.AddIdempotency().UseRedisStore("localhost:6379");

// Reutilizando el IConnectionMultiplexer que tu API ya registra
builder.Services.AddSingleton<IConnectionMultiplexer>(ConnectionMultiplexer.Connect(cs));
builder.Services.AddIdempotency().UseRedisStore();
```

| Opción | Predeterminado | Descripción |
| --- | --- | --- |
| `ConnectionString` | `null` | Si es `null`, usa el `IConnectionMultiplexer` registrado. |
| `KeyPrefix` | `idempotency:` | Prefijo de las keys en Redis. |
| `Database` | -1 | Base de datos de Redis (-1 = la de la conexión). |

Cada key se guarda como un string JSON con TTL. Mientras la petición está en curso, el TTL es `LockTimeout`; al completarse, `Expiration`.

## SQL Server

```csharp
using IdempotencyManager.SqlServer;

builder.Services.AddIdempotency()
    .UseSqlServerStore(builder.Configuration.GetConnectionString("SqlServer")!, o =>
    {
        o.Schema = "infra";
        o.TableName = "IdempotencyRecords";
    });
```

| Opción | Predeterminado | Descripción |
| --- | --- | --- |
| `ConnectionString` | (obligatoria) | Cadena de conexión. |
| `Schema` | `dbo` | Esquema de la tabla. Solo letras, números y `_`. |
| `TableName` | `IdempotencyRecords` | Nombre de la tabla. Solo letras, números y `_`. |
| `AutoCreateTable` | `true` | Crea esquema, tabla e índice al primer uso si no existen. |
| `CommandTimeoutSeconds` | 30 | Timeout de cada comando. |

### Tabla

El script está en [`scripts/sqlserver-create-table.sql`](../scripts/sqlserver-create-table.sql). También se puede obtener desde código con `store.GetCreateTableScript()` para incluirlo en una migración.

| Columna | Tipo | Uso |
| --- | --- | --- |
| `KeyHash` | `CHAR(64)` PK | SHA-256 de la key completa. Garantiza la unicidad. |
| `Key` | `NVARCHAR(1024)` | Key completa, para diagnóstico. |
| `RequestHash` | `CHAR(64)` | Hash de la petición original. |
| `Status` | `TINYINT` | 0 = en curso, 1 = completada. |
| `CorrelationId` | `NVARCHAR(128)` | CorrelationId de la petición original. |
| `ResponseStatusCode` | `INT` | Status guardado. |
| `ResponseHeaders` | `NVARCHAR(MAX)` | Headers guardados en JSON. |
| `ResponseBody` | `VARBINARY(MAX)` | Body guardado. |
| `CreatedAtUtc`, `ExpiresAtUtc` | `DATETIMEOFFSET` | Fechas; índice sobre `ExpiresAtUtc`. |

### Limpieza

SQL Server no borra filas vencidas por sí solo. Las filas vencidas se ignoran y se reemplazan cuando llega la misma key, pero conviene limpiar la tabla con un job:

```csharp
public sealed class IdempotencyCleanupJob(IIdempotencyStore store) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            if (store is SqlServerIdempotencyStore sql)
            {
                await sql.PurgeExpiredAsync(ct);
            }
        }
    }
}
```

## Cosmos DB

```csharp
using IdempotencyManager.Cosmos;

// Con cadena de conexión propia
builder.Services.AddIdempotency().UseCosmosStore(builder.Configuration.GetConnectionString("Cosmos")!);

// Reutilizando el CosmosClient que tu API ya registra
builder.Services.AddSingleton(new CosmosClient(cs));
builder.Services.AddIdempotency().UseCosmosStore(o => o.DatabaseId = "mi-base");
```

| Opción | Predeterminado | Descripción |
| --- | --- | --- |
| `ConnectionString` | `null` | Si es `null`, usa el `CosmosClient` registrado. |
| `DatabaseId` | `idempotency` | Base de datos. |
| `ContainerId` | `records` | Contenedor. |
| `AutoCreateContainer` | `true` | Crea base y contenedor al primer uso, con partición `/id` y TTL activo (`DefaultTimeToLive = -1`). |

Si creas el contenedor a mano, usa **partition key `/id`** y activa el TTL (sin valor predeterminado, "On (no default)"); cada documento define su propio `ttl`.

Cada documento usa como `id` el SHA-256 de la key, porque Cosmos no admite `/` en los ids. Si un documento vencido todavía no fue borrado por el TTL, se reemplaza usando su ETag para que solo una petición lo tome.

## Memoria

```csharp
builder.Services.AddIdempotency().UseInMemoryStore();
```

Solo para pruebas, desarrollo o una API con una sola instancia. Los datos se pierden al reiniciar y no se comparten entre réplicas.

## Escribir un store propio

Implementa `IIdempotencyStore` y regístralo:

```csharp
public sealed class MongoIdempotencyStore : IIdempotencyStore
{
    public Task<IdempotencyRecord?> GetAsync(string key, CancellationToken ct = default) { ... }
    public Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken ct = default) { ... }
    public Task CompleteAsync(IdempotencyRecord record, CancellationToken ct = default) { ... }
    public Task RemoveAsync(string key, CancellationToken ct = default) { ... }
}

builder.Services.AddIdempotency().UseStore<MongoIdempotencyStore>();
// o con fábrica:
builder.Services.AddIdempotency().UseStore(sp => new MongoIdempotencyStore(...));
```

Contrato que debe cumplir:

| Método | Debe |
| --- | --- |
| `GetAsync` | Devolver `null` si la key no existe **o si `ExpiresAtUtc` ya pasó**. |
| `TryAddAsync` | Insertar de forma **atómica** solo si no hay un registro vigente; devolver `true` solo a una de varias llamadas simultáneas. Un registro vencido cuenta como inexistente. |
| `CompleteAsync` | Reemplazar (o insertar) el registro con la versión completada y su nueva expiración. |
| `RemoveAsync` | Borrar la key; no fallar si no existe. |

Para verificarlo, hereda de `StoreContractTests` en el proyecto de pruebas: corre la misma batería que usan los stores incluidos, con una prueba de 10 inserciones simultáneas.
