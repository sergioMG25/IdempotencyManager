-- Tabla del store de SQL Server de IdempotencyManager.
-- Úsala si desactivas AutoCreateTable y prefieres crearla por migración.
IF SCHEMA_ID(N'dbo') IS NULL EXEC(N'CREATE SCHEMA [dbo]');
IF OBJECT_ID(N'[dbo].[IdempotencyRecords]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[IdempotencyRecords] (
        KeyHash CHAR(64) NOT NULL CONSTRAINT [PK_IdempotencyRecords] PRIMARY KEY,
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
    CREATE INDEX [IX_IdempotencyRecords_ExpiresAtUtc] ON [dbo].[IdempotencyRecords] (ExpiresAtUtc);
END
