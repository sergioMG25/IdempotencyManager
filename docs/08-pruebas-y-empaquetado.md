# Pruebas y empaquetado

## Requisitos

- .NET SDK 10.0
- Opcional: Redis, SQL Server y Cosmos DB (o su emulador) para las pruebas de stores reales.

## Ejecutar las pruebas

```bash
dotnet test
```

Sin variables de entorno corren las pruebas de middleware, servicio, CorrelationId, la API de ejemplo y el store en memoria. Las de Redis, SQL Server y Cosmos DB aparecen como omitidas.

## Probar los stores reales

Define la cadena de conexión del store que quieras probar y vuelve a correr las pruebas:

```bash
export IDEMPOTENCY_TEST_REDIS="localhost:6379"
export IDEMPOTENCY_TEST_SQLSERVER="Server=localhost,1433;Database=Idempotency;User Id=sa;Password=<password>;TrustServerCertificate=True"
export IDEMPOTENCY_TEST_COSMOS="AccountEndpoint=https://localhost:8081/;AccountKey=<key>"
dotnet test
```

Para levantarlos rápido con Docker:

```bash
docker run -d -p 6379:6379 redis:7
docker run -d -p 1433:1433 -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='<password>' mcr.microsoft.com/mssql/server:2022-latest
docker run -d -p 8081:8081 mcr.microsoft.com/cosmosdb/linux/azure-cosmos-emulator:vnext-preview
```

La base `Idempotency` de SQL Server debe existir; la tabla se crea sola. Cada store corre las mismas cinco pruebas de contrato, incluida una de 10 inserciones simultáneas con un solo ganador.

## Qué cubren las pruebas

| Archivo | Cubre |
| --- | --- |
| `IdempotencyMiddlewareTests` | Repetición de respuesta, 400, 422/409 por body distinto, 409/espera/202 en curso, liberación tras 5xx y excepciones, 303, aislamiento por ruta, `ApplyToAllEndpoints` y `SkipIdempotency` |
| `IdempotencyServiceTests` | `ExecuteAsync`: repetición, mismatch, liberación tras error, concurrencia y error claro sin store |
| `CorrelationIdTests` | Header entrante, generación, valores inválidos, respuestas repetidas y propagación en `HttpClient` |
| `SampleApiTests` | La API de ejemplo completa con `WebApplicationFactory` |
| `PaymentsDemoTests` | Los seis escenarios de la demo de pagos |
| `StoreContractTests` | El contrato de `IIdempotencyStore` para cada store |

## Ejecutar la API de ejemplo

```bash
cd samples/IdempotencyManager.SampleApi
dotnet run
```

Escucha en `http://localhost:5080`. El archivo `requests.http` tiene peticiones listas para VS Code (REST Client) o Visual Studio. Cambia `Idempotency:Store` en `appsettings.json` a `Redis`, `SqlServer` o `Cosmos` para probar otro store.

## Ejecutar la demo de pagos

```bash
dotnet run --project samples/IdempotencyManager.PaymentsDemo
```

Cliente, API y worker en un solo proceso, sin infraestructura. Los escenarios se explican en su [README](../samples/IdempotencyManager.PaymentsDemo/README.md).

## Generar los paquetes NuGet

```bash
dotnet pack -c Release -o ./artifacts
```

Genera `IdempotencyManager.Core`, `.AspNetCore`, `.Redis`, `.SqlServer` y `.Cosmos`, todos con la versión de `Directory.Build.props` (`1.0.0`).

Publicarlos en un feed:

```bash
# Carpeta local como feed
dotnet nuget add source ~/nuget-local --name local
dotnet nuget push "artifacts/*.nupkg" --source local

# GitHub Packages
dotnet nuget push "artifacts/*.nupkg" --source "https://nuget.pkg.github.com/<owner>/index.json" --api-key <token>

# Azure Artifacts
dotnet nuget push "artifacts/*.nupkg" --source "<url-del-feed>" --api-key az
```

## Usar solo la DLL

Si prefieres copiar las DLL en vez de usar NuGet, compílalas con `dotnet build -c Release` y toma los archivos de `src/*/bin/Release/net10.0/`. Tu API también debe referenciar los paquetes de los que dependen (por ejemplo, `StackExchange.Redis` para el store de Redis), por eso NuGet es la opción recomendada.
