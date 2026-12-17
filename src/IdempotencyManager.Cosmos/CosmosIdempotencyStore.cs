using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using IdempotencyManager.Abstractions;
using IdempotencyManager.Models;
using IdempotencyManager.Services;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.Cosmos;

public sealed class CosmosIdempotencyStoreOptions
{
    /// <summary>Cadena de conexión. Si es <c>null</c>, se usa el <see cref="CosmosClient"/> ya registrado en DI.</summary>
    public string? ConnectionString { get; set; }

    public string DatabaseId { get; set; } = "idempotency";

    public string ContainerId { get; set; } = "records";

    /// <summary>Crear base de datos y contenedor (partición <c>/id</c>, TTL activo) al primer uso si no existen.</summary>
    public bool AutoCreateContainer { get; set; } = true;
}

/// <summary>
/// Store de Cosmos DB. Cada key es un documento cuyo <c>id</c> (y partición) es el SHA-256 de la key.
/// La toma es atómica porque <c>CreateItem</c> falla con 409 si el id ya existe; la expiración usa el TTL nativo.
/// </summary>
public sealed class CosmosIdempotencyStore(
    CosmosClient client,
    IOptions<CosmosIdempotencyStoreOptions> options,
    TimeProvider time) : IIdempotencyStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly CosmosIdempotencyStoreOptions _options = options.Value;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private Container? _container;

    public async Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var (document, _) = await ReadAsync(key, cancellationToken).ConfigureAwait(false);
        return document is null || document.ExpiresAtUtc <= time.GetUtcNow() ? null : document.ToRecord();
    }

    public async Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        var container = await GetContainerAsync(cancellationToken).ConfigureAwait(false);
        var id = IdempotencyHash.ForStorageId(record.Key);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using (var created = await container.CreateItemStreamAsync(ToStream(record), new PartitionKey(id), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                if (created.IsSuccessStatusCode)
                {
                    return true;
                }

                if (created.StatusCode != HttpStatusCode.Conflict)
                {
                    created.EnsureSuccessStatusCode();
                }
            }

            var (existing, etag) = await ReadAsync(record.Key, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                continue; // Se borró entre ambas llamadas: se reintenta la creación una vez.
            }

            if (existing.ExpiresAtUtc > time.GetUtcNow())
            {
                return false;
            }

            // El documento venció pero el TTL aún no lo eliminó: se reemplaza solo si nadie lo cambió (ETag).
            using var replaced = await container.ReplaceItemStreamAsync(
                ToStream(record), id, new PartitionKey(id),
                new ItemRequestOptions { IfMatchEtag = etag }, cancellationToken).ConfigureAwait(false);
            return replaced.IsSuccessStatusCode;
        }

        return false;
    }

    public async Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        var container = await GetContainerAsync(cancellationToken).ConfigureAwait(false);
        var id = IdempotencyHash.ForStorageId(record.Key);
        using var response = await container.UpsertItemStreamAsync(ToStream(record), new PartitionKey(id), cancellationToken: cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        var container = await GetContainerAsync(cancellationToken).ConfigureAwait(false);
        var id = IdempotencyHash.ForStorageId(key);
        using var response = await container.DeleteItemStreamAsync(id, new PartitionKey(id), cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    private async Task<(CosmosIdempotencyDocument? Document, string? ETag)> ReadAsync(string key, CancellationToken cancellationToken)
    {
        var container = await GetContainerAsync(cancellationToken).ConfigureAwait(false);
        var id = IdempotencyHash.ForStorageId(key);
        using var response = await container.ReadItemStreamAsync(id, new PartitionKey(id), cancellationToken: cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return (null, null);
        }

        response.EnsureSuccessStatusCode();
        var document = await JsonSerializer.DeserializeAsync<CosmosIdempotencyDocument>(response.Content, Json, cancellationToken).ConfigureAwait(false);
        return (document, response.Headers.ETag);
    }

    private MemoryStream ToStream(IdempotencyRecord record)
    {
        var ttl = (int)Math.Ceiling((record.ExpiresAtUtc - time.GetUtcNow()).TotalSeconds);
        var document = CosmosIdempotencyDocument.FromRecord(record, Math.Max(1, ttl));
        return new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(document, Json));
    }

    private async Task<Container> GetContainerAsync(CancellationToken cancellationToken)
    {
        if (_container is not null)
        {
            return _container;
        }

        await _initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_container is null)
            {
                if (_options.AutoCreateContainer)
                {
                    Database database = await client.CreateDatabaseIfNotExistsAsync(_options.DatabaseId, cancellationToken: cancellationToken).ConfigureAwait(false);
                    await database.CreateContainerIfNotExistsAsync(
                        new ContainerProperties(_options.ContainerId, "/id") { DefaultTimeToLive = -1 },
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                _container = client.GetContainer(_options.DatabaseId, _options.ContainerId);
            }

            return _container;
        }
        finally
        {
            _initLock.Release();
        }
    }
}

internal sealed class CosmosIdempotencyDocument
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    public required string Key { get; init; }

    public required string RequestHash { get; init; }

    public IdempotencyStatus Status { get; init; }

    public string? CorrelationId { get; init; }

    public DateTimeOffset CreatedAtUtc { get; init; }

    public DateTimeOffset ExpiresAtUtc { get; init; }

    public StoredResponse? Response { get; init; }

    /// <summary>TTL en segundos que Cosmos usa para borrar el documento.</summary>
    [JsonPropertyName("ttl")]
    public int Ttl { get; init; }

    public static CosmosIdempotencyDocument FromRecord(IdempotencyRecord record, int ttlSeconds) => new()
    {
        Id = IdempotencyHash.ForStorageId(record.Key),
        Key = record.Key,
        RequestHash = record.RequestHash,
        Status = record.Status,
        CorrelationId = record.CorrelationId,
        CreatedAtUtc = record.CreatedAtUtc,
        ExpiresAtUtc = record.ExpiresAtUtc,
        Response = record.Response,
        Ttl = ttlSeconds,
    };

    public IdempotencyRecord ToRecord() => new()
    {
        Key = Key,
        RequestHash = RequestHash,
        Status = Status,
        CorrelationId = CorrelationId,
        CreatedAtUtc = CreatedAtUtc,
        ExpiresAtUtc = ExpiresAtUtc,
        Response = Response,
    };
}
