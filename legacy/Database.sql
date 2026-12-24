-- Work orders of all tenants. Run this in the target database. Running it again is safe.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF OBJECT_ID(N'dbo.WorkOrders', N'U') IS NULL
CREATE TABLE dbo.WorkOrders
(
    Number      int IDENTITY(1001, 1) NOT NULL CONSTRAINT PK_WorkOrders PRIMARY KEY,
    -- Binary collation: tenants and external ids must match exactly, upper and lower case included.
    TenantId    nvarchar(64)   COLLATE Latin1_General_100_BIN2 NOT NULL,
    ExternalId  nvarchar(100)  COLLATE Latin1_General_100_BIN2 NOT NULL,
    Site        nvarchar(100)  NOT NULL,
    Location    nvarchar(100)  NOT NULL,
    Title       nvarchar(200)  NOT NULL,
    Description nvarchar(2000) NOT NULL,
    Priority    int            NOT NULL CONSTRAINT CK_WorkOrders_Priority CHECK (Priority BETWEEN 1 AND 3),
    Status      nvarchar(10)   NOT NULL CONSTRAINT DF_WorkOrders_Status DEFAULT N'Open'
                               CONSTRAINT CK_WorkOrders_Status CHECK (Status IN (N'Open', N'Assigned', N'Closed')),
    -- AssignedTo and Resolution are empty until they are known.
    AssignedTo  nvarchar(100)  NOT NULL CONSTRAINT DF_WorkOrders_AssignedTo DEFAULT N'',
    CreatedAt   datetime2(3)   NOT NULL CONSTRAINT DF_WorkOrders_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt   datetime2(3)   NOT NULL CONSTRAINT DF_WorkOrders_UpdatedAt DEFAULT SYSUTCDATETIME(),
    ClosedAt    datetime2(3)   NULL,
    Resolution  nvarchar(2000) NOT NULL CONSTRAINT DF_WorkOrders_Resolution DEFAULT N'',
    Version     rowversion     NOT NULL,
    CONSTRAINT CK_WorkOrders_Assigned CHECK (Status <> N'Assigned' OR AssignedTo <> N''),
    CONSTRAINT CK_WorkOrders_Closed CHECK (Status <> N'Closed' OR (ClosedAt IS NOT NULL AND Resolution <> N''))
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkOrders') AND name = N'UX_WorkOrders_ExternalId')
    CREATE UNIQUE INDEX UX_WorkOrders_ExternalId ON dbo.WorkOrders (TenantId, ExternalId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkOrders') AND name = N'IX_WorkOrders_Location')
    CREATE INDEX IX_WorkOrders_Location ON dbo.WorkOrders (TenantId, Site, Location, Number DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.WorkOrders') AND name = N'IX_WorkOrders_Status')
    CREATE INDEX IX_WorkOrders_Status ON dbo.WorkOrders (TenantId, Status);
GO

-- In all procedures, the parameters for stored text are wider than their columns. SQL Server cuts a long parameter
-- without a word, but it refuses to store a value that does not fit the column.

CREATE OR ALTER PROCEDURE dbo.WorkOrder_Create
    @TenantId nvarchar(4000), @ExternalId nvarchar(4000), @Site nvarchar(4000), @Location nvarchar(4000),
    @Title nvarchar(4000), @Description nvarchar(4000), @Priority int
AS
SET NOCOUNT ON;
DECLARE @Number int = (SELECT Number FROM dbo.WorkOrders WHERE TenantId = @TenantId AND ExternalId = @ExternalId);
IF @Number IS NULL
BEGIN TRY
    INSERT dbo.WorkOrders (TenantId, ExternalId, Site, Location, Title, Description, Priority)
    VALUES (@TenantId, @ExternalId, @Site, @Location, @Title, @Description, @Priority);
    SET @Number = SCOPE_IDENTITY();
END TRY
BEGIN CATCH
    -- 2601 and 2627: the unique index stopped us, because another call with the same external id was faster.
    -- That call has committed by now, so its number can be read.
    IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
    SELECT @Number = Number FROM dbo.WorkOrders WHERE TenantId = @TenantId AND ExternalId = @ExternalId;
END CATCH;
SELECT @Number AS Number;
GO

CREATE OR ALTER PROCEDURE dbo.WorkOrder_Get
    @TenantId nvarchar(64), @Number int
AS
SET NOCOUNT ON;
SELECT Number, ExternalId, Site, Location, Title, Description, Priority, Status, AssignedTo, CreatedAt, UpdatedAt,
    ClosedAt, Resolution, Version
FROM dbo.WorkOrders
WHERE TenantId = @TenantId AND Number = @Number;
GO

CREATE OR ALTER PROCEDURE dbo.WorkOrder_FindByLocation
    @TenantId nvarchar(64), @Site nvarchar(100), @Location nvarchar(100), @Max int
AS
SET NOCOUNT ON;
SELECT TOP (@Max) Number, ExternalId, Site, Location, Title, Description, Priority, Status, AssignedTo, CreatedAt,
    UpdatedAt, ClosedAt, Resolution, Version
FROM dbo.WorkOrders
WHERE TenantId = @TenantId AND Site = @Site AND Location = @Location
ORDER BY Number DESC;
GO

CREATE OR ALTER PROCEDURE dbo.WorkOrder_List
    @TenantId nvarchar(64), @Status nvarchar(10), @Search nvarchar(100), @Sort nvarchar(20), @Descending bit,
    @Page int, @PageSize int
AS
SET NOCOUNT ON;
-- The sort column is compared, never executed: there is no dynamic SQL here.
SELECT Number, ExternalId, Site, Location, Title, Description, Priority, Status, AssignedTo, CreatedAt, UpdatedAt,
    ClosedAt, Resolution, Version, COUNT(*) OVER () AS Total
FROM dbo.WorkOrders
CROSS APPLY
(
    SELECT
        CASE @Sort
            WHEN N'Title' THEN Title
            WHEN N'Site' THEN CONCAT(Site, N' ', Location)
            WHEN N'AssignedTo' THEN AssignedTo
        END AS TextKey,
        CASE @Sort
            WHEN N'Number' THEN Number
            WHEN N'CreatedAt' THEN Number -- numbers grow with time
            WHEN N'Priority' THEN Priority
            WHEN N'Status' THEN CASE Status WHEN N'Open' THEN 1 WHEN N'Assigned' THEN 2 ELSE 3 END
        END AS NumberKey
) AS SortKeys
WHERE TenantId = @TenantId
    AND (@Status = N'' OR Status = @Status)
    AND (@Search = N'' OR CHARINDEX(@Search, CONCAT_WS(N'|', Number, Title, Site, Location, AssignedTo)) > 0)
ORDER BY
    CASE WHEN @Descending = 0 THEN TextKey END,
    CASE WHEN @Descending = 1 THEN TextKey END DESC,
    CASE WHEN @Descending = 0 THEN NumberKey END,
    CASE WHEN @Descending = 1 THEN NumberKey END DESC,
    Number DESC
OFFSET CAST(@Page - 1 AS bigint) * @PageSize ROWS FETCH NEXT @PageSize ROWS ONLY
OPTION (RECOMPILE); -- a plan for these values: the filters and the sort order differ a lot between calls
GO

-- Assign and Close return 1 when the row was changed and 0 when it no longer has the version the user saw.

CREATE OR ALTER PROCEDURE dbo.WorkOrder_Assign
    @TenantId nvarchar(64), @Number int, @Version binary(8), @AssignedTo nvarchar(4000)
AS
SET NOCOUNT ON;
UPDATE dbo.WorkOrders
SET Status = N'Assigned', AssignedTo = @AssignedTo, UpdatedAt = SYSUTCDATETIME()
WHERE TenantId = @TenantId AND Number = @Number AND Version = @Version AND Status <> N'Closed';
SELECT @@ROWCOUNT AS Changed;
GO

CREATE OR ALTER PROCEDURE dbo.WorkOrder_Close
    @TenantId nvarchar(64), @Number int, @Version binary(8), @Resolution nvarchar(4000)
AS
SET NOCOUNT ON;
UPDATE dbo.WorkOrders
SET Status = N'Closed', Resolution = @Resolution, ClosedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME()
WHERE TenantId = @TenantId AND Number = @Number AND Version = @Version AND Status <> N'Closed';
SELECT @@ROWCOUNT AS Changed;
GO
