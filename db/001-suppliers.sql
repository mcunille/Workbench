SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;

CREATE TABLE dbo.Suppliers (
    TenantId uniqueidentifier NOT NULL,
    Id uniqueidentifier NOT NULL,
    Name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
    ContactName nvarchar(200) NULL,
    Email nvarchar(320) NULL,
    Phone nvarchar(100) NULL,
    Address nvarchar(2000) NULL,
    Notes nvarchar(max) NULL,
    Website nvarchar(2048) NULL,
    SocialLinks nvarchar(max) NOT NULL,
    CreatedAtUtc datetimeoffset(7) NOT NULL CONSTRAINT DF_Suppliers_Created DEFAULT SYSUTCDATETIME(),
    UpdatedAtUtc datetimeoffset(7) NOT NULL CONSTRAINT DF_Suppliers_Updated DEFAULT SYSUTCDATETIME(),
    ArchivedAtUtc datetimeoffset(7) NULL,
    CONSTRAINT PK_Suppliers PRIMARY KEY (TenantId, Id),
    CONSTRAINT CK_Suppliers_Name CHECK (LEN(Name) > 0),
    CONSTRAINT CK_Suppliers_SocialLinks CHECK (ISJSON(SocialLinks, ARRAY) = 1)
);

CREATE UNIQUE INDEX UX_Suppliers_ActiveName ON dbo.Suppliers (TenantId, Name)
    WHERE ArchivedAtUtc IS NULL;

COMMIT TRANSACTION;
