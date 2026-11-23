/*
  ConsoleForge stored procedures.

  Contract: all business data access goes through these procedures. The C#
  data layer never sends ad-hoc SQL. Application error numbers:
    50001 validation, 50002 not found, 50003 conflict.
  The host translates them into DataValidationException, RecordNotFoundException
  and ConflictException (see SqlServerExceptionTranslator).

  CREATE OR ALTER keeps this script idempotent.
*/

CREATE OR ALTER PROCEDURE dbo.usp_System_Ping
AS
BEGIN
    SET NOCOUNT ON;

    SELECT
        DatabaseName   = DB_NAME(),
        ServerName     = COALESCE(@@SERVERNAME, CONVERT(nvarchar(256), SERVERPROPERTY('ServerName'))),
        ProductVersion = @@VERSION,
        ServerUtc      = SYSUTCDATETIME();
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_List
    @Search nvarchar(200) = NULL,
    @Limit  int           = 25
AS
BEGIN
    SET NOCOUNT ON;

    IF @Limit IS NULL OR @Limit < 1 SET @Limit = 25;
    IF @Limit > 500 SET @Limit = 500;
    IF @Search = N'' SET @Search = NULL;

    SELECT TOP (@Limit)
           Id, Name, Email, Company, Status, Version, CreatedUtc, UpdatedUtc
    FROM   dbo.Customers
    WHERE  @Search IS NULL
           OR Name    LIKE N'%' + @Search + N'%'
           OR Email   LIKE N'%' + @Search + N'%'
           OR Company LIKE N'%' + @Search + N'%'
    ORDER BY Name, Email;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Get
    @Id uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;

    SELECT Id, Name, Email, Company, Status, Version, CreatedUtc, UpdatedUtc
    FROM   dbo.Customers
    WHERE  Id = @Id;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Create
    @Name    nvarchar(200),
    @Email   nvarchar(320),
    @Company nvarchar(200) = NULL,
    @Status  nvarchar(32)  = N'active'
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Name IS NULL OR LTRIM(RTRIM(@Name)) = N''
        THROW 50001, N'Customer name is required.', 1;

    IF @Email IS NULL OR LTRIM(RTRIM(@Email)) = N'' OR CHARINDEX(N'@', @Email, 2) = 0
        THROW 50001, N'Customer email is required and must look like an email address.', 1;

    IF @Status NOT IN (N'active', N'inactive', N'prospect')
        THROW 50001, N'Status must be active, inactive or prospect.', 1;

    IF EXISTS (SELECT 1 FROM dbo.Customers WHERE Email = @Email)
        THROW 50003, N'A customer with this email already exists.', 1;

    DECLARE @Id uniqueidentifier = NEWID();

    INSERT INTO dbo.Customers (Id, Name, Email, Company, Status)
    VALUES (@Id, LTRIM(RTRIM(@Name)), LTRIM(RTRIM(@Email)),
            NULLIF(LTRIM(RTRIM(@Company)), N''), @Status);

    SELECT Id, Name, Email, Company, Status, Version, CreatedUtc, UpdatedUtc
    FROM   dbo.Customers
    WHERE  Id = @Id;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Update
    @Id      uniqueidentifier,
    @Name    nvarchar(200),
    @Email   nvarchar(320),
    @Company nvarchar(200) = NULL,
    @Status  nvarchar(32)  = N'active',
    @Version int
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM dbo.Customers WHERE Id = @Id)
        THROW 50002, N'Customer was not found.', 1;

    IF EXISTS (SELECT 1 FROM dbo.Customers WHERE Id = @Id AND Version <> @Version)
        THROW 50003, N'Customer was modified by someone else. Refresh and try again.', 1;

    IF @Name IS NULL OR LTRIM(RTRIM(@Name)) = N''
        THROW 50001, N'Customer name is required.', 1;

    IF @Email IS NULL OR LTRIM(RTRIM(@Email)) = N'' OR CHARINDEX(N'@', @Email, 2) = 0
        THROW 50001, N'Customer email is required and must look like an email address.', 1;

    IF @Status NOT IN (N'active', N'inactive', N'prospect')
        THROW 50001, N'Status must be active, inactive or prospect.', 1;

    IF EXISTS (SELECT 1 FROM dbo.Customers WHERE Email = @Email AND Id <> @Id)
        THROW 50003, N'Another customer already uses this email.', 1;

    UPDATE dbo.Customers
    SET    Name       = LTRIM(RTRIM(@Name)),
           Email      = LTRIM(RTRIM(@Email)),
           Company    = NULLIF(LTRIM(RTRIM(@Company)), N''),
           Status     = @Status,
           Version    = Version + 1,
           UpdatedUtc = SYSUTCDATETIME()
    WHERE  Id = @Id;

    SELECT Id, Name, Email, Company, Status, Version, CreatedUtc, UpdatedUtc
    FROM   dbo.Customers
    WHERE  Id = @Id;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Delete
    @Id uniqueidentifier
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM dbo.Customers WHERE Id = @Id;

    IF @@ROWCOUNT = 0
        THROW 50002, N'Customer was not found.', 1;

    RETURN 1;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Customer_Upsert
    @Name    nvarchar(200),
    @Email   nvarchar(320),
    @Company nvarchar(200) = NULL,
    @Status  nvarchar(32)  = N'active'
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Name IS NULL OR LTRIM(RTRIM(@Name)) = N''
        THROW 50001, N'Customer name is required.', 1;

    IF @Email IS NULL OR LTRIM(RTRIM(@Email)) = N'' OR CHARINDEX(N'@', @Email, 2) = 0
        THROW 50001, N'Customer email is required and must look like an email address.', 1;

    IF @Status NOT IN (N'active', N'inactive', N'prospect')
        THROW 50001, N'Status must be active, inactive or prospect.', 1;

    IF EXISTS (SELECT 1 FROM dbo.Customers WHERE Email = @Email)
    BEGIN
        UPDATE dbo.Customers
        SET    Name       = LTRIM(RTRIM(@Name)),
               Company    = NULLIF(LTRIM(RTRIM(@Company)), N''),
               Status     = @Status,
               Version    = Version + 1,
               UpdatedUtc = SYSUTCDATETIME()
        WHERE  Email = @Email;
    END
    ELSE
    BEGIN
        INSERT INTO dbo.Customers (Name, Email, Company, Status)
        VALUES (LTRIM(RTRIM(@Name)), LTRIM(RTRIM(@Email)),
                NULLIF(LTRIM(RTRIM(@Company)), N''), @Status);
    END;
END;
GO
