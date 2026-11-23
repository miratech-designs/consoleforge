/*
  ConsoleForge schema.
  Idempotent: safe to run on every deployment. No DROP statements.
*/

IF SCHEMA_ID(N'dbo') IS NULL
BEGIN
    EXEC (N'CREATE SCHEMA dbo');
END;
GO

IF OBJECT_ID(N'dbo.Customers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Customers
    (
        Id         uniqueidentifier NOT NULL
            CONSTRAINT PK_Customers PRIMARY KEY
            CONSTRAINT DF_Customers_Id DEFAULT (NEWSEQUENTIALID()),
        Name       nvarchar(200)    NOT NULL,
        Email      nvarchar(320)    NOT NULL,
        Company    nvarchar(200)    NULL,
        Status     nvarchar(32)     NOT NULL
            CONSTRAINT DF_Customers_Status DEFAULT (N'active'),
        Version    int              NOT NULL
            CONSTRAINT DF_Customers_Version DEFAULT (1),
        CreatedUtc datetime2(3)     NOT NULL
            CONSTRAINT DF_Customers_CreatedUtc DEFAULT (SYSUTCDATETIME()),
        UpdatedUtc datetime2(3)     NOT NULL
            CONSTRAINT DF_Customers_UpdatedUtc DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_Customers_Email UNIQUE (Email),
        CONSTRAINT CK_Customers_Status CHECK (Status IN (N'active', N'inactive', N'prospect'))
    );

    CREATE INDEX IX_Customers_Name ON dbo.Customers (Name);
END;
GO
