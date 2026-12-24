-- Schema of the Plenum platform. Every table with customer data carries a TenantId, and SQL Server itself keeps the
-- tenants apart: see 002_isolation.sql.

CREATE TABLE dbo.Tenants
(
    TenantId  varchar(32)   NOT NULL CONSTRAINT PK_Tenants PRIMARY KEY,
    Name      nvarchar(100) NOT NULL,
    CreatedAt datetime2(3)  NOT NULL CONSTRAINT DF_Tenants_CreatedAt DEFAULT SYSUTCDATETIME()
);

-- Finds the tenant of an e-mail address at sign-in, before any tenant is known. Holds nothing else.
CREATE TABLE dbo.Logins
(
    Email    nvarchar(200) NOT NULL CONSTRAINT PK_Logins PRIMARY KEY,
    TenantId varchar(32)   NOT NULL CONSTRAINT FK_Logins_Tenants REFERENCES dbo.Tenants (TenantId)
);

CREATE TABLE dbo.Users
(
    UserId       int IDENTITY  NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    TenantId     varchar(32)   NOT NULL CONSTRAINT FK_Users_Tenants REFERENCES dbo.Tenants (TenantId),
    Email        nvarchar(200) NOT NULL CONSTRAINT UQ_Users_Email UNIQUE,
    Name         nvarchar(100) NOT NULL,
    PasswordHash varchar(200)  NOT NULL,
    Role         varchar(16)   NOT NULL CONSTRAINT CK_Users_Role CHECK (Role IN ('Viewer', 'Operator', 'Admin', 'Agent')),
    Disabled     bit           NOT NULL CONSTRAINT DF_Users_Disabled DEFAULT 0
);

CREATE TABLE dbo.Sites
(
    SiteId   int IDENTITY  NOT NULL CONSTRAINT PK_Sites PRIMARY KEY,
    TenantId varchar(32)   NOT NULL CONSTRAINT FK_Sites_Tenants REFERENCES dbo.Tenants (TenantId),
    Name     nvarchar(100) NOT NULL,
    City     nvarchar(100) NOT NULL,
    CONSTRAINT UQ_Sites_Name UNIQUE (TenantId, Name),
    CONSTRAINT UQ_Sites_Tenant UNIQUE (TenantId, SiteId)
);

-- The gateway name is the device identity in IoT Hub. This table decides which tenant a message belongs to.
CREATE TABLE dbo.Gateways
(
    GatewayId varchar(64) NOT NULL CONSTRAINT PK_Gateways PRIMARY KEY,
    TenantId  varchar(32) NOT NULL,
    SiteId    int         NOT NULL,
    CONSTRAINT FK_Gateways_Sites FOREIGN KEY (TenantId, SiteId) REFERENCES dbo.Sites (TenantId, SiteId)
);

CREATE TABLE dbo.Zones
(
    ZoneId     int IDENTITY  NOT NULL CONSTRAINT PK_Zones PRIMARY KEY,
    TenantId   varchar(32)   NOT NULL,
    SiteId     int           NOT NULL,
    GatewayId  varchar(64)   NOT NULL CONSTRAINT FK_Zones_Gateways REFERENCES dbo.Gateways (GatewayId),
    Controller bigint        NOT NULL,
    Name       nvarchar(100) NOT NULL,
    Floor      nvarchar(40)  NOT NULL,
    CONSTRAINT FK_Zones_Sites FOREIGN KEY (TenantId, SiteId) REFERENCES dbo.Sites (TenantId, SiteId),
    CONSTRAINT UQ_Zones_Controller UNIQUE (GatewayId, Controller),
    CONSTRAINT UQ_Zones_Name UNIQUE (SiteId, Name)
);

CREATE TABLE dbo.Alarms
(
    AlarmId        bigint IDENTITY NOT NULL CONSTRAINT PK_Alarms PRIMARY KEY,
    TenantId       varchar(32)     NOT NULL,
    ZoneId         int             NOT NULL CONSTRAINT FK_Alarms_Zones REFERENCES dbo.Zones (ZoneId) ON DELETE CASCADE,
    Kind           varchar(16)     NOT NULL CONSTRAINT CK_Alarms_Kind CHECK (Kind IN ('too-warm', 'too-cold', 'offline')),
    Severity       varchar(8)      NOT NULL CONSTRAINT CK_Alarms_Severity CHECK (Severity IN ('high', 'medium', 'low')),
    Detail         nvarchar(400)   NOT NULL,
    RaisedAt       datetime2(3)    NOT NULL,
    ClearedAt      datetime2(3)    NULL,
    AcknowledgedBy nvarchar(200)   NULL,
    AcknowledgedAt datetime2(3)    NULL,
    WorkOrder      int             NULL,
    Diagnosis      nvarchar(max)   NULL CONSTRAINT CK_Alarms_Diagnosis CHECK (ISJSON(Diagnosis) = 1),
    UpdatedAt      datetime2(3)    NOT NULL CONSTRAINT DF_Alarms_UpdatedAt DEFAULT SYSUTCDATETIME()
);
-- A message may arrive twice. These two indexes make sure that it still raises one alarm only.
CREATE UNIQUE INDEX UX_Alarms_Open ON dbo.Alarms (ZoneId, Kind) WHERE ClearedAt IS NULL;
CREATE UNIQUE INDEX UX_Alarms_Raised ON dbo.Alarms (ZoneId, Kind, RaisedAt);
CREATE INDEX IX_Alarms_Tenant ON dbo.Alarms (TenantId, AlarmId DESC) INCLUDE (ClearedAt, ZoneId);
CREATE INDEX IX_Alarms_Updated ON dbo.Alarms (TenantId, UpdatedAt);

CREATE TABLE dbo.Proposals
(
    ProposalId   bigint IDENTITY NOT NULL CONSTRAINT PK_Proposals PRIMARY KEY,
    TenantId     varchar(32)     NOT NULL,
    AlarmId      bigint          NOT NULL CONSTRAINT FK_Proposals_Alarms REFERENCES dbo.Alarms (AlarmId) ON DELETE CASCADE
                                          CONSTRAINT UQ_Proposals_Alarm UNIQUE,
    Action       varchar(16)     NOT NULL CONSTRAINT CK_Proposals_Action CHECK (Action IN ('setpoint', 'work-order')),
    CoolSetpoint decimal(4, 1)   NULL,
    HeatSetpoint decimal(4, 1)   NULL,
    Reason       nvarchar(500)   NOT NULL,
    Status       varchar(16)     NOT NULL CONSTRAINT DF_Proposals_Status DEFAULT 'pending'
                                          CONSTRAINT CK_Proposals_Status CHECK (Status IN ('pending', 'approved', 'rejected')),
    DecidedBy    nvarchar(200)   NULL,
    DecidedAt    datetime2(3)    NULL,
    CONSTRAINT CK_Proposals_Setpoints CHECK (Action = 'work-order' OR (CoolSetpoint IS NOT NULL AND HeatSetpoint IS NOT NULL))
);

CREATE TABLE dbo.SetpointChanges
(
    ChangeId     uniqueidentifier NOT NULL CONSTRAINT PK_SetpointChanges PRIMARY KEY NONCLUSTERED,
    TenantId     varchar(32)      NOT NULL,
    ZoneId       int              NOT NULL CONSTRAINT FK_SetpointChanges_Zones REFERENCES dbo.Zones (ZoneId) ON DELETE CASCADE,
    CoolSetpoint decimal(4, 1)    NOT NULL,
    HeatSetpoint decimal(4, 1)    NOT NULL,
    Reason       nvarchar(300)    NOT NULL,
    RequestedBy  nvarchar(200)    NOT NULL,
    RequestedAt  datetime2(3)     NOT NULL,
    Status       varchar(16)      NOT NULL CONSTRAINT CK_SetpointChanges_Status CHECK (Status IN ('sent', 'confirmed', 'failed')),
    RoundTripMs  int              NULL,
    INDEX IX_SetpointChanges_Zone CLUSTERED (ZoneId, RequestedAt)
);

-- An append-only ledger table: SQL Server refuses updates and deletes, and can prove that no row was changed later.
CREATE TABLE dbo.AuditLog
(
    AuditId  bigint IDENTITY NOT NULL CONSTRAINT PK_AuditLog PRIMARY KEY,
    TenantId varchar(32)     NOT NULL,
    At       datetime2(3)    NOT NULL,
    Actor    nvarchar(200)   NOT NULL,
    Action   varchar(64)     NOT NULL,
    Target   nvarchar(200)   NOT NULL,
    Detail   nvarchar(1000)  NOT NULL,
    INDEX IX_AuditLog_Tenant (TenantId, AuditId DESC)
)
WITH (LEDGER = ON (APPEND_ONLY = ON));
