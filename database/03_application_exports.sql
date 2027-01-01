USE JobPortalDb_3Layers;
GO
-- Additive upgrade for installations with the populated 8.2 schema. Safe to rerun.
IF OBJECT_ID(N'dbo.ApplicationExports', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ApplicationExports (
        ExportId UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ApplicationExports PRIMARY KEY,
        JobId INT NOT NULL REFERENCES dbo.Jobs(JobId),
        ScopeCompanyId INT NOT NULL REFERENCES dbo.Companies(CompanyId),
        UserId INT NOT NULL REFERENCES dbo.Users(UserId),
        Role VARCHAR(20) NOT NULL CONSTRAINT CK_ApplicationExports_Role CHECK (Role IN ('Recruiter','Admin')),
        Status VARCHAR(20) NOT NULL CONSTRAINT CK_ApplicationExports_Status CHECK (Status IN ('Queued','Processing','Ready','Failed','Denied','Expired')),
        RequestedAt DATETIME2(3) NOT NULL CONSTRAINT DF_ApplicationExports_RequestedAt DEFAULT SYSUTCDATETIME(),
        CompletedAt DATETIME2(3) NULL,
        ExpiresAt DATETIME2(3) NULL,
        ClaimToken UNIQUEIDENTIFIER NULL,
        LeaseUntil DATETIME2(3) NULL,
        Attempts INT NOT NULL CONSTRAINT DF_ApplicationExports_Attempts DEFAULT 0,
        [RowCount] INT NULL,
        Content VARBINARY(MAX) NULL,
        CONSTRAINT CK_ApplicationExports_Content CHECK (
            (Status='Ready' AND Content IS NOT NULL AND [RowCount] IS NOT NULL AND ExpiresAt IS NOT NULL)
            OR (Status<>'Ready' AND Content IS NULL))
    );
END;
GO
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ApplicationExports') AND name=N'IX_ApplicationExports_Queue')
    CREATE INDEX IX_ApplicationExports_Queue ON dbo.ApplicationExports(Status,RequestedAt,ExportId) INCLUDE(LeaseUntil,Attempts);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ApplicationExports') AND name=N'IX_ApplicationExports_User')
    CREATE INDEX IX_ApplicationExports_User ON dbo.ApplicationExports(UserId,RequestedAt DESC,ExportId);
GO

