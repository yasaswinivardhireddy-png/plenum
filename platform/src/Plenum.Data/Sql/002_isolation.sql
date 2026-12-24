-- Tenant isolation inside the database (row-level security).
--
-- The application puts the tenant into SESSION_CONTEXT when it opens a connection, read-only until the connection
-- closes. The policy below then filters every read and refuses every write that belongs to another tenant. A query that
-- forgets its WHERE clause, or an injected one, still sees one tenant only.

CREATE SCHEMA security;
GO

CREATE FUNCTION security.IsCurrentTenant (@TenantId varchar(32))
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN SELECT 1 AS Allowed WHERE @TenantId = CAST(SESSION_CONTEXT(N'tenant') AS varchar(32));
GO

CREATE SECURITY POLICY security.TenantIsolation
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Tenants,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Users,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Users,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Sites,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Sites,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Zones,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Zones,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Alarms,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Alarms,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Proposals,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.Proposals,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.SetpointChanges,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.SetpointChanges,
    ADD FILTER PREDICATE security.IsCurrentTenant(TenantId) ON dbo.AuditLog,
    ADD BLOCK PREDICATE security.IsCurrentTenant(TenantId) ON dbo.AuditLog
WITH (STATE = ON);
GO

-- Two lookups have to work before the tenant is known. They return the tenant's name tag and nothing else.
CREATE PROCEDURE dbo.FindTenantOfLogin @Email nvarchar(200)
AS
SET NOCOUNT ON;
SELECT TenantId FROM dbo.Logins WHERE Email = @Email;
GO

CREATE PROCEDURE dbo.FindTenantOfGateway @GatewayId varchar(64)
AS
SET NOCOUNT ON;
SELECT TenantId, SiteId FROM dbo.Gateways WHERE GatewayId = @GatewayId;
GO

CREATE PROCEDURE dbo.ListGateways
AS
SET NOCOUNT ON;
SELECT g.GatewayId, g.SiteId, s.Name AS SiteName
FROM dbo.Gateways AS g
JOIN dbo.Sites AS s ON s.SiteId = g.SiteId  -- Sites are filtered by the policy.
ORDER BY g.GatewayId;
GO

-- Called by the ingest service. @At is the time of the reading, so a repeated message raises the same alarm again,
-- which the unique indexes turn into nothing.
CREATE PROCEDURE dbo.RaiseAlarm
    @ZoneId int, @Kind varchar(16), @Severity varchar(8), @Detail nvarchar(400), @At datetime2(3)
AS
SET NOCOUNT ON;
BEGIN TRY
    INSERT dbo.Alarms (TenantId, ZoneId, Kind, Severity, Detail, RaisedAt)
    SELECT TenantId, ZoneId, @Kind, @Severity, @Detail, @At FROM dbo.Zones WHERE ZoneId = @ZoneId;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
END CATCH;
GO

CREATE PROCEDURE dbo.ClearAlarm @ZoneId int, @Kind varchar(16), @At datetime2(3)
AS
SET NOCOUNT ON;
UPDATE dbo.Alarms SET ClearedAt = @At, UpdatedAt = SYSUTCDATETIME()
WHERE ZoneId = @ZoneId AND Kind = @Kind AND ClearedAt IS NULL AND RaisedAt <= @At;
GO

CREATE PROCEDURE dbo.OnboardTenant
    @TenantId varchar(32), @TenantName nvarchar(100), @SiteName nvarchar(100), @City nvarchar(100), @GatewayId varchar(64)
AS
SET NOCOUNT, XACT_ABORT ON;
BEGIN TRANSACTION;
IF NOT EXISTS (SELECT 1 FROM dbo.Tenants WHERE TenantId = @TenantId)
    INSERT dbo.Tenants (TenantId, Name) VALUES (@TenantId, @TenantName);
IF NOT EXISTS (SELECT 1 FROM dbo.Sites WHERE TenantId = @TenantId AND Name = @SiteName)
    INSERT dbo.Sites (TenantId, Name, City) VALUES (@TenantId, @SiteName, @City);
IF NOT EXISTS (SELECT 1 FROM dbo.Gateways WHERE GatewayId = @GatewayId)
    INSERT dbo.Gateways (GatewayId, TenantId, SiteId)
    SELECT @GatewayId, TenantId, SiteId FROM dbo.Sites WHERE TenantId = @TenantId AND Name = @SiteName;
COMMIT;
GO

-- The services sign in as members of this role: they can work with rows and procedures, but not change the schema,
-- switch off the policy, or list the logins and gateways of other tenants.
CREATE ROLE plenum_service;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.Users TO plenum_service;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.Sites TO plenum_service;
GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.Zones TO plenum_service;
GRANT SELECT, INSERT, UPDATE ON dbo.Alarms TO plenum_service;
GRANT SELECT, INSERT, UPDATE ON dbo.Proposals TO plenum_service;
GRANT SELECT, INSERT, UPDATE ON dbo.SetpointChanges TO plenum_service;
GRANT SELECT, INSERT ON dbo.AuditLog TO plenum_service;
GRANT SELECT ON dbo.Tenants TO plenum_service;
GRANT INSERT ON dbo.Logins TO plenum_service;
GRANT EXECUTE ON dbo.FindTenantOfLogin TO plenum_service;
GRANT EXECUTE ON dbo.FindTenantOfGateway TO plenum_service;
GRANT EXECUTE ON dbo.ListGateways TO plenum_service;
GRANT EXECUTE ON dbo.RaiseAlarm TO plenum_service;
GRANT EXECUTE ON dbo.ClearAlarm TO plenum_service;
GO
