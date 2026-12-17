using System.Data;
using System.Text.Json;
using System.Text.RegularExpressions;
using IdempotencyManager.Abstractions;
using IdempotencyManager.Models;
using IdempotencyManager.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace IdempotencyManager.SqlServer;

public sealed class SqlServerIdempotencyStoreOptions
{
    public string ConnectionString { get; set; } = string.Empty;

    public string Schema { get; set; } = "dbo";

    public string TableName { get; set; } = "IdempotencyRecords";

    /// <summary>Crear la tabla al primer uso si no existe. Desactívelo si la tabla se crea por migración o script.</summary>
    public bool AutoCreateTable { get; set; } = true;

    public int CommandTimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Store de SQL Server. La toma de la key se apoya en la clave primaria: dos inserciones simultáneas
/// no pueden tener éxito a la vez. Los registros vencidos se ignoran y se reemplazan; use
/// <see cref="PurgeExpiredAsync"/> en un job periódico para limpiar la tabla.
/// </summary>
public sealed partial class SqlServerIdempotencyStore : IIdempotencyStore
{
    private const int PrimaryKeyViolation = 2627;
    private const int UniqueIndexViolation = 2601;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SqlServerIdempotencyStoreOptions _options;
    private readonly TimeProvider _time;
    private readonly string _table;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private volatile bool _initialized;

    public SqlServerIdempotencyStore(IOptions<SqlServerIdempotencyStoreOptions> options, TimeProvider time)
    {
        _options = options.Value;
        _time = time;
        if (string.IsNullOrWhiteSpace(_options.ConnectionString))
        {
            throw new InvalidOperationException("SqlServerIdempotencyStoreOptions.ConnectionString es obligatorio.");
        }

        if (!IdentifierRegex().IsMatch(_options.Schema) || !IdentifierRegex().IsMatch(_options.TableName))
        {
            throw new InvalidOperationException("Schema y TableName solo admiten letras, números y '_'.");
        }

        _table = $"[{_options.Schema}].[{_options.TableName}]";
    }

    public async Task<IdempotencyRecord?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateCommand(connection, $"""
            SELECT [Key], RequestHash, Status, CorrelationId, ResponseStatusCode, ResponseHeaders, ResponseBody, CreatedAtUtc, ExpiresAtUtc
            FROM {_table} WHERE KeyHash = @KeyHash AND ExpiresAtUtc > @Now
            """);
        command.Parameters.Add("@KeyHash", SqlDbType.Char, 64).Value = IdempotencyHash.ForStorageId(key);
        command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = _time.GetUtcNow();

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        StoredResponse? response = null;
        if (!reader.IsDBNull(4))
        {
            response = new StoredResponse
            {
                StatusCode = reader.GetInt32(4),
                Headers = reader.IsDBNull(5)
                    ? new(StringComparer.OrdinalIgnoreCase)
                    : new(JsonSerializer.Deserialize<Dictionary<string, string[]>>(reader.GetString(5), Json)!, StringComparer.OrdinalIgnoreCase),
                Body = reader.IsDBNull(6) ? null : (byte[])reader.GetValue(6),
            };
        }

        return new IdempotencyRecord
        {
            Key = reader.GetString(0),
            RequestHash = reader.GetString(1),
            Status = (IdempotencyStatus)reader.GetByte(2),
            CorrelationId = reader.IsDBNull(3) ? null : reader.GetString(3),
            Response = response,
            CreatedAtUtc = reader.GetDateTimeOffset(7),
            ExpiresAtUtc = reader.GetDateTimeOffset(8),
        };
    }

    public async Task<bool> TryAddAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateCommand(connection, $"""
            DELETE FROM {_table} WHERE KeyHash = @KeyHash AND ExpiresAtUtc <= @Now;
            INSERT INTO {_table} (KeyHash, [Key], RequestHash, Status, CorrelationId, ResponseStatusCode, ResponseHeaders, ResponseBody, CreatedAtUtc, ExpiresAtUtc)
            VALUES (@KeyHash, @Key, @RequestHash, @Status, @CorrelationId, @ResponseStatusCode, @ResponseHeaders, @ResponseBody, @CreatedAtUtc, @ExpiresAtUtc);
            """);
        AddRecordParameters(command, record);
        command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = _time.GetUtcNow();

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SqlException ex) when (ex.Number is PrimaryKeyViolation or UniqueIndexViolation)
        {
            return false;
        }
    }

    public async Task CompleteAsync(IdempotencyRecord record, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateCommand(connection, $"""
            UPDATE {_table}
            SET Status = @Status, CorrelationId = @CorrelationId, ResponseStatusCode = @ResponseStatusCode,
                ResponseHeaders = @ResponseHeaders, ResponseBody = @ResponseBody, ExpiresAtUtc = @ExpiresAtUtc
            WHERE KeyHash = @KeyHash;
            IF @@ROWCOUNT = 0
                INSERT INTO {_table} (KeyHash, [Key], RequestHash, Status, CorrelationId, ResponseStatusCode, ResponseHeaders, ResponseBody, CreatedAtUtc, ExpiresAtUtc)
                VALUES (@KeyHash, @Key, @RequestHash, @Status, @CorrelationId, @ResponseStatusCode, @ResponseHeaders, @ResponseBody, @CreatedAtUtc, @ExpiresAtUtc);
            """);
        AddRecordParameters(command, record);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateCommand(connection, $"DELETE FROM {_table} WHERE KeyHash = @KeyHash");
        command.Parameters.Add("@KeyHash", SqlDbType.Char, 64).Value = IdempotencyHash.ForStorageId(key);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Borra los registros vencidos. Devuelve cuántos se borraron.</summary>
    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = CreateCommand(connection, $"DELETE FROM {_table} WHERE ExpiresAtUtc <= @Now");
        command.Parameters.Add("@Now", SqlDbType.DateTimeOffset).Value = _time.GetUtcNow();
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Script de creación de la tabla, para ejecutarlo en una migración si <c>AutoCreateTable</c> está desactivado.</summary>
    public string GetCreateTableScript() => $"""
        IF SCHEMA_ID(N'{_options.Schema}') IS NULL EXEC(N'CREATE SCHEMA [{_options.Schema}]');
        IF OBJECT_ID(N'{_table}', N'U') IS NULL
        BEGIN
            CREATE TABLE {_table} (
                KeyHash CHAR(64) NOT NULL CONSTRAINT [PK_{_options.TableName}] PRIMARY KEY,
                [Key] NVARCHAR(1024) NOT NULL,
                RequestHash CHAR(64) NOT NULL,
                Status TINYINT NOT NULL,
                CorrelationId NVARCHAR(128) NULL,
                ResponseStatusCode INT NULL,
                ResponseHeaders NVARCHAR(MAX) NULL,
                ResponseBody VARBINARY(MAX) NULL,
                CreatedAtUtc DATETIMEOFFSET NOT NULL,
                ExpiresAtUtc DATETIMEOFFSET NOT NULL
            );
            CREATE INDEX [IX_{_options.TableName}_ExpiresAtUtc] ON {_table} (ExpiresAtUtc);
        END
        """;

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(_options.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await EnsureTableAsync(connection, cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task EnsureTableAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        if (_initialized || !_options.AutoCreateTable)
        {
            return;
        }

        await _initLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_initialized)
            {
                await using var command = CreateCommand(connection, GetCreateTableScript());
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                _initialized = true;
            }
        }
        finally
        {
            _initLock.Release();
        }
    }

    private SqlCommand CreateCommand(SqlConnection connection, string sql) =>
        new(sql, connection) { CommandTimeout = _options.CommandTimeoutSeconds };

    private static void AddRecordParameters(SqlCommand command, IdempotencyRecord record)
    {
        var p = command.Parameters;
        p.Add("@KeyHash", SqlDbType.Char, 64).Value = IdempotencyHash.ForStorageId(record.Key);
        p.Add("@Key", SqlDbType.NVarChar, 1024).Value = record.Key;
        p.Add("@RequestHash", SqlDbType.Char, 64).Value = record.RequestHash;
        p.Add("@Status", SqlDbType.TinyInt).Value = (byte)record.Status;
        p.Add("@CorrelationId", SqlDbType.NVarChar, 128).Value = (object?)record.CorrelationId ?? DBNull.Value;
        p.Add("@ResponseStatusCode", SqlDbType.Int).Value = (object?)record.Response?.StatusCode ?? DBNull.Value;
        p.Add("@ResponseHeaders", SqlDbType.NVarChar, -1).Value =
            record.Response is null ? DBNull.Value : JsonSerializer.Serialize(record.Response.Headers, Json);
        p.Add("@ResponseBody", SqlDbType.VarBinary, -1).Value = (object?)record.Response?.Body ?? DBNull.Value;
        p.Add("@CreatedAtUtc", SqlDbType.DateTimeOffset).Value = record.CreatedAtUtc;
        p.Add("@ExpiresAtUtc", SqlDbType.DateTimeOffset).Value = record.ExpiresAtUtc;
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,127}$")]
    private static partial Regex IdentifierRegex();
}
