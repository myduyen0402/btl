/* =====================================================================
   JobPortalDb_3Layers - Script tao co so du lieu (SQL Server 2019/2022)
   De tai 14: He thong quan ly viec lam truc tuyen (Job Portal)
   Khop voi ERD (Hinh 3-2). Ghi chu doi ten so voi hinh ve:
     - Bang so nhieu: User -> Users, Company -> Companies, ...
     - Setting.Key / Setting.Value -> SettingKey / SettingValue (Key la tu khoa)
     - Interview.Round -> RoundNo
   Gia tri enum luu bang tieng Anh, giao dien hien thi tieng Viet:
     Role: Admin | Recruiter | Candidate
   Cach chay: sqlcmd -S localhost -U sa -P <mat_khau> -i 01_schema.sql
   Script chay lai duoc (idempotent): chi tao doi tuong neu chua ton tai.
   ===================================================================== */

IF DB_ID(N'JobPortalDb_3Layers') IS NULL
    CREATE DATABASE JobPortalDb_3Layers COLLATE Vietnamese_CI_AS;
GO
USE JobPortalDb_3Layers;
GO

/* ---------- 1. COMPANIES ---------- */
IF OBJECT_ID(N'dbo.Companies', N'U') IS NULL
CREATE TABLE dbo.Companies (
    CompanyId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Companies PRIMARY KEY,
    Name           NVARCHAR(150)  NOT NULL,
    TaxCode        VARCHAR(20)    NOT NULL CONSTRAINT UQ_Companies_TaxCode UNIQUE,
    Industry       NVARCHAR(100)  NULL,
    Size           VARCHAR(30)    NULL,
    Address        NVARCHAR(255)  NULL,
    Website        VARCHAR(200)   NULL,
    Description    NVARCHAR(MAX)  NULL,
    LogoPath       VARCHAR(255)   NULL,
    ApprovalStatus VARCHAR(20)    NOT NULL CONSTRAINT DF_Companies_Status DEFAULT ('Pending'),
    RejectReason   NVARCHAR(255)  NULL,
    IsDeleted      BIT            NOT NULL CONSTRAINT DF_Companies_IsDeleted DEFAULT (0),
    CreatedAt      DATETIME2(3)   NOT NULL CONSTRAINT DF_Companies_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt      DATETIME2(3)   NULL,
    CONSTRAINT CK_Companies_Status CHECK (ApprovalStatus IN ('Pending','Active','Rejected','Locked'))
);
GO

/* ---------- 2. USERS ---------- */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users (
    UserId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
    FullName         NVARCHAR(100) NOT NULL,
    Email            VARCHAR(100)  NOT NULL CONSTRAINT UQ_Users_Email UNIQUE,
    PasswordHash     VARCHAR(255)  NOT NULL,                       -- BCrypt
    Role             VARCHAR(20)   NOT NULL,
    Status           VARCHAR(20)   NOT NULL CONSTRAINT DF_Users_Status DEFAULT ('Active'),
    CompanyId        INT           NULL,                            -- chi dung cho Recruiter
    FailedLoginCount INT           NOT NULL CONSTRAINT DF_Users_Failed DEFAULT (0),
    LockedUntil      DATETIME2(3)  NULL,
    IsDeleted        BIT           NOT NULL CONSTRAINT DF_Users_IsDeleted DEFAULT (0),
    CreatedAt        DATETIME2(3)  NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt        DATETIME2(3)  NULL,
    CONSTRAINT FK_Users_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(CompanyId),
    CONSTRAINT CK_Users_Role   CHECK (Role IN ('Admin','Recruiter','Candidate')),
    CONSTRAINT CK_Users_Status CHECK (Status IN ('Active','Locked')),
    CONSTRAINT CK_Users_RecruiterCompany CHECK (Role <> 'Recruiter' OR CompanyId IS NOT NULL)
);
GO

/* ---------- 3. TOKENS ---------- */
IF OBJECT_ID(N'dbo.RefreshTokens', N'U') IS NULL
CREATE TABLE dbo.RefreshTokens (
    RefreshTokenId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_RefreshTokens PRIMARY KEY,
    UserId         INT           NOT NULL,
    TokenHash      VARCHAR(255)  NOT NULL,                          -- luu dang bam, khong luu token goc
    ExpiresAt      DATETIME2(3)  NOT NULL,
    RevokedAt      DATETIME2(3)  NULL,
    ReplacedById   INT           NULL,                              -- token moi thay the (rotation)
    CreatedAt      DATETIME2(3)  NOT NULL CONSTRAINT DF_RefreshTokens_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_RefreshTokens_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
    CONSTRAINT FK_RefreshTokens_Replaced FOREIGN KEY (ReplacedById) REFERENCES dbo.RefreshTokens(RefreshTokenId)
);
GO
IF OBJECT_ID(N'dbo.PasswordResetTokens', N'U') IS NULL
CREATE TABLE dbo.PasswordResetTokens (
    ResetTokenId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PasswordResetTokens PRIMARY KEY,
    UserId       INT           NOT NULL,
    TokenHash    VARCHAR(255)  NOT NULL,
    ExpiresAt    DATETIME2(3)  NOT NULL,
    UsedAt       DATETIME2(3)  NULL,
    CreatedAt    DATETIME2(3)  NOT NULL CONSTRAINT DF_PasswordResetTokens_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_PasswordResetTokens_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
);
GO

/* ---------- 4. DANH MUC ---------- */
IF OBJECT_ID(N'dbo.Categories', N'U') IS NULL
CREATE TABLE dbo.Categories (
    CategoryId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Categories PRIMARY KEY,
    Name       NVARCHAR(100) NOT NULL CONSTRAINT UQ_Categories_Name UNIQUE,
    IsActive   BIT           NOT NULL CONSTRAINT DF_Categories_IsActive DEFAULT (1)
);
GO
IF OBJECT_ID(N'dbo.Skills', N'U') IS NULL
CREATE TABLE dbo.Skills (
    SkillId  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Skills PRIMARY KEY,
    Name     NVARCHAR(100) NOT NULL CONSTRAINT UQ_Skills_Name UNIQUE,   -- collation CI: khong phan biet hoa thuong
    IsActive BIT           NOT NULL CONSTRAINT DF_Skills_IsActive DEFAULT (1)
);
GO

/* ---------- 5. JOBS ---------- */
IF OBJECT_ID(N'dbo.Jobs', N'U') IS NULL
CREATE TABLE dbo.Jobs (
    JobId        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Jobs PRIMARY KEY,
    CompanyId    INT            NOT NULL,
    CategoryId   INT            NOT NULL,
    CreatedBy    INT            NOT NULL,                           -- Users.UserId (nguoi dang)
    Title        NVARCHAR(200)  NOT NULL,
    Description  NVARCHAR(MAX)  NOT NULL,
    Requirements NVARCHAR(MAX)  NULL,
    Benefits     NVARCHAR(MAX)  NULL,
    Level        VARCHAR(30)    NOT NULL CONSTRAINT DF_Jobs_Level DEFAULT ('Junior'),
    JobType      VARCHAR(30)    NOT NULL CONSTRAINT DF_Jobs_JobType DEFAULT ('FullTime'),
    Location     NVARCHAR(100)  NULL,                               -- tinh/thanh
    Quantity     INT            NOT NULL CONSTRAINT DF_Jobs_Quantity DEFAULT (1),
    SalaryMin    INT            NULL,                               -- dong/thang; NULL ca hai = thoa thuan
    SalaryMax    INT            NULL,
    Deadline     DATE           NOT NULL,
    Status       VARCHAR(20)    NOT NULL CONSTRAINT DF_Jobs_Status DEFAULT ('Draft'),
    RejectReason NVARCHAR(255)  NULL,
    IsDeleted    BIT            NOT NULL CONSTRAINT DF_Jobs_IsDeleted DEFAULT (0),
    CreatedAt    DATETIME2(3)   NOT NULL CONSTRAINT DF_Jobs_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt    DATETIME2(3)   NULL,
    CONSTRAINT FK_Jobs_Companies  FOREIGN KEY (CompanyId)  REFERENCES dbo.Companies(CompanyId),
    CONSTRAINT FK_Jobs_Categories FOREIGN KEY (CategoryId) REFERENCES dbo.Categories(CategoryId),
    CONSTRAINT FK_Jobs_Users      FOREIGN KEY (CreatedBy)  REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Jobs_Status   CHECK (Status IN ('Draft','Pending','Approved','Rejected','Closed','Expired')),
    CONSTRAINT CK_Jobs_Level    CHECK (Level IN ('Intern','Fresher','Junior','Middle','Senior','Manager')),
    CONSTRAINT CK_Jobs_JobType  CHECK (JobType IN ('FullTime','PartTime','Internship','Remote')),
    CONSTRAINT CK_Jobs_Quantity CHECK (Quantity > 0),
    CONSTRAINT CK_Jobs_Salary   CHECK ((SalaryMin IS NULL OR SalaryMin >= 0)
                                   AND (SalaryMax IS NULL OR SalaryMax >= 0)
                                   AND (SalaryMin IS NULL OR SalaryMax IS NULL OR SalaryMin <= SalaryMax))
);
GO
IF OBJECT_ID(N'dbo.JobSkills', N'U') IS NULL
CREATE TABLE dbo.JobSkills (
    JobId      INT NOT NULL,
    SkillId    INT NOT NULL,
    IsRequired BIT NOT NULL CONSTRAINT DF_JobSkills_IsRequired DEFAULT (0),
    CONSTRAINT PK_JobSkills PRIMARY KEY (JobId, SkillId),
    CONSTRAINT FK_JobSkills_Jobs   FOREIGN KEY (JobId)   REFERENCES dbo.Jobs(JobId),
    CONSTRAINT FK_JobSkills_Skills FOREIGN KEY (SkillId) REFERENCES dbo.Skills(SkillId)
);
GO

/* ---------- 6. UNG VIEN ---------- */
IF OBJECT_ID(N'dbo.Applicants', N'U') IS NULL
CREATE TABLE dbo.Applicants (
    ApplicantId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Applicants PRIMARY KEY,
    UserId          INT           NOT NULL CONSTRAINT UQ_Applicants_UserId UNIQUE,   -- quan he 1-0..1
    Phone           VARCHAR(20)   NULL,
    BirthDate       DATE          NULL,
    Location        NVARCHAR(100) NULL,
    Summary         NVARCHAR(MAX) NULL,
    DesiredPosition NVARCHAR(100) NULL,
    DesiredSalary   INT           NULL,
    Experience      NVARCHAR(MAX) NULL,
    Education       NVARCHAR(MAX) NULL,
    IsDeleted       BIT           NOT NULL CONSTRAINT DF_Applicants_IsDeleted DEFAULT (0),
    CreatedAt       DATETIME2(3)  NOT NULL CONSTRAINT DF_Applicants_CreatedAt DEFAULT (SYSUTCDATETIME()),
    UpdatedAt       DATETIME2(3)  NULL,
    CONSTRAINT FK_Applicants_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Applicants_Salary CHECK (DesiredSalary IS NULL OR DesiredSalary >= 0)
);
GO
IF OBJECT_ID(N'dbo.ApplicantSkills', N'U') IS NULL
CREATE TABLE dbo.ApplicantSkills (
    ApplicantId     INT          NOT NULL,
    SkillId         INT          NOT NULL,
    Level           VARCHAR(20)  NOT NULL CONSTRAINT DF_ApplicantSkills_Level DEFAULT ('Basic'),
    YearsExperience DECIMAL(3,1) NULL,
    CONSTRAINT PK_ApplicantSkills PRIMARY KEY (ApplicantId, SkillId),
    CONSTRAINT FK_ApplicantSkills_Applicants FOREIGN KEY (ApplicantId) REFERENCES dbo.Applicants(ApplicantId),
    CONSTRAINT FK_ApplicantSkills_Skills     FOREIGN KEY (SkillId)     REFERENCES dbo.Skills(SkillId),
    CONSTRAINT CK_ApplicantSkills_Level CHECK (Level IN ('Basic','Good','Expert')),
    CONSTRAINT CK_ApplicantSkills_Years CHECK (YearsExperience IS NULL OR YearsExperience >= 0)
);
GO
IF OBJECT_ID(N'dbo.Resumes', N'U') IS NULL
CREATE TABLE dbo.Resumes (
    ResumeId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Resumes PRIMARY KEY,
    ApplicantId  INT           NOT NULL,
    DisplayName  NVARCHAR(100) NOT NULL,
    OriginalName NVARCHAR(255) NOT NULL,
    StoredName   VARCHAR(100)  NOT NULL CONSTRAINT UQ_Resumes_StoredName UNIQUE,   -- ten GUID, khong tiet lo duong dan
    ContentType  VARCHAR(100)  NOT NULL,
    SizeBytes    BIGINT        NOT NULL,
    IsDefault    BIT           NOT NULL CONSTRAINT DF_Resumes_IsDefault DEFAULT (0),
    IsDeleted    BIT           NOT NULL CONSTRAINT DF_Resumes_IsDeleted DEFAULT (0),
    UploadedAt   DATETIME2(3)  NOT NULL CONSTRAINT DF_Resumes_UploadedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_Resumes_Applicants FOREIGN KEY (ApplicantId) REFERENCES dbo.Applicants(ApplicantId),
    CONSTRAINT CK_Resumes_Size CHECK (SizeBytes > 0 AND SizeBytes <= 5242880)       -- toi da 5 MB
);
GO

/* ---------- 7. UNG TUYEN ---------- */
IF OBJECT_ID(N'dbo.Applications', N'U') IS NULL
CREATE TABLE dbo.Applications (
    ApplicationId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Applications PRIMARY KEY,
    JobId         INT           NOT NULL,
    ApplicantId   INT           NOT NULL,
    ResumeId      INT           NOT NULL,
    CoverLetter   NVARCHAR(MAX) NULL,
    Status        VARCHAR(20)   NOT NULL CONSTRAINT DF_Applications_Status DEFAULT ('Applied'),
    AppliedAt     DATETIME2(3)  NOT NULL CONSTRAINT DF_Applications_AppliedAt DEFAULT (SYSUTCDATETIME()),
    RowVer        ROWVERSION    NOT NULL,                           -- dung cho kiem soat dong thoi (409)
    CONSTRAINT FK_Applications_Jobs       FOREIGN KEY (JobId)       REFERENCES dbo.Jobs(JobId),
    CONSTRAINT FK_Applications_Applicants FOREIGN KEY (ApplicantId) REFERENCES dbo.Applicants(ApplicantId),
    CONSTRAINT FK_Applications_Resumes    FOREIGN KEY (ResumeId)    REFERENCES dbo.Resumes(ResumeId),
    CONSTRAINT UQ_Applications_Job_Applicant UNIQUE (JobId, ApplicantId),       -- chong nop trung
    CONSTRAINT CK_Applications_Status CHECK (Status IN ('Applied','Screening','Interview','Offer','Hired','Rejected','Withdrawn'))
);
GO
IF OBJECT_ID(N'dbo.ApplicationStatusHistory', N'U') IS NULL
CREATE TABLE dbo.ApplicationStatusHistory (
    HistoryId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ApplicationStatusHistory PRIMARY KEY,
    ApplicationId INT           NOT NULL,
    FromStatus    VARCHAR(20)   NULL,                               -- NULL o lan tao don dau tien
    ToStatus      VARCHAR(20)   NOT NULL,
    Reason        NVARCHAR(255) NULL,
    ChangedBy     INT           NOT NULL,
    ChangedAt     DATETIME2(3)  NOT NULL CONSTRAINT DF_ASH_ChangedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_ASH_Applications FOREIGN KEY (ApplicationId) REFERENCES dbo.Applications(ApplicationId),
    CONSTRAINT FK_ASH_Users        FOREIGN KEY (ChangedBy)     REFERENCES dbo.Users(UserId)
);
GO
IF OBJECT_ID(N'dbo.Interviews', N'U') IS NULL
CREATE TABLE dbo.Interviews (
    InterviewId    INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Interviews PRIMARY KEY,
    ApplicationId  INT           NOT NULL,
    InterviewerId  INT           NOT NULL,                          -- Users.UserId
    RoundNo        INT           NOT NULL CONSTRAINT DF_Interviews_RoundNo DEFAULT (1),
    StartAt        DATETIME2(0)  NOT NULL,
    DurationMin    INT           NOT NULL CONSTRAINT DF_Interviews_Duration DEFAULT (60),
    Mode           VARCHAR(20)   NOT NULL CONSTRAINT DF_Interviews_Mode DEFAULT ('Onsite'),
    LocationOrLink NVARCHAR(255) NULL,
    Status         VARCHAR(25)   NOT NULL CONSTRAINT DF_Interviews_Status DEFAULT ('Scheduled'),
    Result         VARCHAR(20)   NOT NULL CONSTRAINT DF_Interviews_Result DEFAULT ('Pending'),
    Score          TINYINT       NULL,
    Note           NVARCHAR(MAX) NULL,                              -- nhan xet noi bo, khong hien cho ung vien
    CreatedAt      DATETIME2(3)  NOT NULL CONSTRAINT DF_Interviews_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_Interviews_Applications FOREIGN KEY (ApplicationId) REFERENCES dbo.Applications(ApplicationId),
    CONSTRAINT FK_Interviews_Users        FOREIGN KEY (InterviewerId) REFERENCES dbo.Users(UserId),
    CONSTRAINT CK_Interviews_Duration CHECK (DurationMin BETWEEN 15 AND 480),
    CONSTRAINT CK_Interviews_Mode     CHECK (Mode IN ('Onsite','Online')),
    CONSTRAINT CK_Interviews_Status   CHECK (Status IN ('Scheduled','Confirmed','RescheduleRequested','Completed','Cancelled')),
    CONSTRAINT CK_Interviews_Result   CHECK (Result IN ('Pending','Passed','Failed','NeedMore','NoShow')),
    CONSTRAINT CK_Interviews_Score    CHECK (Score IS NULL OR Score BETWEEN 1 AND 5)
);
GO
IF OBJECT_ID(N'dbo.Offers', N'U') IS NULL
CREATE TABLE dbo.Offers (
    OfferId          INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Offers PRIMARY KEY,
    ApplicationId    INT           NOT NULL CONSTRAINT UQ_Offers_ApplicationId UNIQUE,   -- quan he 1-0..1
    Position         NVARCHAR(100) NOT NULL,
    Salary           INT           NOT NULL,
    StartDate        DATE          NULL,
    Benefits         NVARCHAR(500) NULL,
    ResponseDeadline DATETIME2(0)  NOT NULL,
    Status           VARCHAR(20)   NOT NULL CONSTRAINT DF_Offers_Status DEFAULT ('Sent'),
    RespondedAt      DATETIME2(3)  NULL,
    CreatedAt        DATETIME2(3)  NOT NULL CONSTRAINT DF_Offers_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_Offers_Applications FOREIGN KEY (ApplicationId) REFERENCES dbo.Applications(ApplicationId),
    CONSTRAINT CK_Offers_Salary CHECK (Salary > 0),
    CONSTRAINT CK_Offers_Status CHECK (Status IN ('Sent','Accepted','Declined','Expired','Withdrawn'))
);
GO

/* ---------- 8. THONG BAO, NHAT KY, CAU HINH, FILE ---------- */
IF OBJECT_ID(N'dbo.Notifications', N'U') IS NULL
CREATE TABLE dbo.Notifications (
    NotificationId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
    UserId         INT           NOT NULL,
    Type           VARCHAR(30)   NOT NULL,
    Content        NVARCHAR(500) NOT NULL,
    IsRead         BIT           NOT NULL CONSTRAINT DF_Notifications_IsRead DEFAULT (0),
    CreatedAt      DATETIME2(3)  NOT NULL CONSTRAINT DF_Notifications_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_Notifications_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
);
GO
IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NULL
CREATE TABLE dbo.AuditLogs (
    AuditLogId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLogs PRIMARY KEY,
    UserId     INT           NULL,                                  -- NULL: tac vu he thong hoac dang nhap that bai
    Action     VARCHAR(50)   NOT NULL,
    ObjectType VARCHAR(50)   NOT NULL,
    ObjectId   VARCHAR(50)   NULL,
    OldValue   NVARCHAR(MAX) NULL,
    NewValue   NVARCHAR(MAX) NULL,                                  -- khong ghi mat khau, token
    IpAddress  VARCHAR(45)   NULL,
    CreatedAt  DATETIME2(3)  NOT NULL CONSTRAINT DF_AuditLogs_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CONSTRAINT FK_AuditLogs_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId)
);
GO
IF OBJECT_ID(N'dbo.Settings', N'U') IS NULL
CREATE TABLE dbo.Settings (
    SettingId    INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Settings PRIMARY KEY,
    SettingKey   VARCHAR(100)  NOT NULL CONSTRAINT UQ_Settings_Key UNIQUE,
    SettingValue NVARCHAR(500) NOT NULL,
    UpdatedAt    DATETIME2(3)  NOT NULL CONSTRAINT DF_Settings_UpdatedAt DEFAULT (SYSUTCDATETIME())
);
GO
IF OBJECT_ID(N'dbo.FileAttachments', N'U') IS NULL
CREATE TABLE dbo.FileAttachments (
    FileId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_FileAttachments PRIMARY KEY,
    OwnerType    VARCHAR(30)   NOT NULL,                            -- vi du: Company, Job (khong co FK cung)
    OwnerId      INT           NOT NULL,
    OriginalName NVARCHAR(255) NOT NULL,
    StoredName   VARCHAR(100)  NOT NULL CONSTRAINT UQ_FileAttachments_StoredName UNIQUE,
    ContentType  VARCHAR(100)  NOT NULL,
    SizeBytes    BIGINT        NOT NULL,
    CreatedAt    DATETIME2(3)  NOT NULL CONSTRAINT DF_FileAttachments_CreatedAt DEFAULT (SYSUTCDATETIME())
);
GO

/* ---------- 9. CHI MUC (INDEX) ---------- */
-- Tim viec: loc tin con hieu luc theo trang thai + han nop
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_Status_Deadline' AND object_id = OBJECT_ID(N'dbo.Jobs'))
    CREATE INDEX IX_Jobs_Status_Deadline ON dbo.Jobs (Status, Deadline) INCLUDE (CompanyId, CategoryId, Location, SalaryMax) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_Company_Status' AND object_id = OBJECT_ID(N'dbo.Jobs'))
    CREATE INDEX IX_Jobs_Company_Status ON dbo.Jobs (CompanyId, Status) WHERE IsDeleted = 0;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JobSkills_Skill' AND object_id = OBJECT_ID(N'dbo.JobSkills'))
    CREATE INDEX IX_JobSkills_Skill ON dbo.JobSkills (SkillId, JobId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ApplicantSkills_Skill' AND object_id = OBJECT_ID(N'dbo.ApplicantSkills'))
    CREATE INDEX IX_ApplicantSkills_Skill ON dbo.ApplicantSkills (SkillId, ApplicantId);
-- Ung tuyen
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Applications_Job_Status' AND object_id = OBJECT_ID(N'dbo.Applications'))
    CREATE INDEX IX_Applications_Job_Status ON dbo.Applications (JobId, Status) INCLUDE (ApplicantId, AppliedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Applications_Applicant' AND object_id = OBJECT_ID(N'dbo.Applications'))
    CREATE INDEX IX_Applications_Applicant ON dbo.Applications (ApplicantId, AppliedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ASH_Application' AND object_id = OBJECT_ID(N'dbo.ApplicationStatusHistory'))
    CREATE INDEX IX_ASH_Application ON dbo.ApplicationStatusHistory (ApplicationId, ChangedAt);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Resumes_Applicant' AND object_id = OBJECT_ID(N'dbo.Resumes'))
    CREATE INDEX IX_Resumes_Applicant ON dbo.Resumes (ApplicantId) WHERE IsDeleted = 0;
-- Phong van: tra cuu lich theo nguoi phong van; bo qua lich da huy/hoan thanh.
-- Dong thoi chan 2 lich cung gio bat dau; viec chong lan khoang thoi gian (Start1 < End2 va Start2 < End1)
-- duoc kiem tra o tang service trong transaction (UPDLOCK, HOLDLOCK).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Interviews_Interviewer_StartAt' AND object_id = OBJECT_ID(N'dbo.Interviews'))
    CREATE UNIQUE INDEX UX_Interviews_Interviewer_StartAt ON dbo.Interviews (InterviewerId, StartAt) INCLUDE (DurationMin) WHERE Status <> 'Cancelled' AND Status <> 'Completed';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Interviews_Application' AND object_id = OBJECT_ID(N'dbo.Interviews'))
    CREATE INDEX IX_Interviews_Application ON dbo.Interviews (ApplicationId);
-- Token, thong bao, nhat ky
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_RefreshTokens_TokenHash' AND object_id = OBJECT_ID(N'dbo.RefreshTokens'))
    CREATE UNIQUE INDEX UX_RefreshTokens_TokenHash ON dbo.RefreshTokens (TokenHash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_RefreshTokens_User' AND object_id = OBJECT_ID(N'dbo.RefreshTokens'))
    CREATE INDEX IX_RefreshTokens_User ON dbo.RefreshTokens (UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_PasswordResetTokens_TokenHash' AND object_id = OBJECT_ID(N'dbo.PasswordResetTokens'))
    CREATE UNIQUE INDEX UX_PasswordResetTokens_TokenHash ON dbo.PasswordResetTokens (TokenHash);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Notifications_User_Read' AND object_id = OBJECT_ID(N'dbo.Notifications'))
    CREATE INDEX IX_Notifications_User_Read ON dbo.Notifications (UserId, IsRead, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_User_Time' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_User_Time ON dbo.AuditLogs (UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Object' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_Object ON dbo.AuditLogs (ObjectType, ObjectId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_Company' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX IX_Users_Company ON dbo.Users (CompanyId) WHERE CompanyId IS NOT NULL;
GO

/* ---------- 10. CAU HINH MAC DINH ---------- */
INSERT INTO dbo.Settings (SettingKey, SettingValue)
SELECT v.k, v.v
FROM (VALUES
    ('Resume.MaxSizeMB','5'),
    ('Resume.MaxPerApplicant','5'),
    ('Auth.AccessTokenMinutes','15'),
    ('Auth.RefreshTokenDays','7'),
    ('Auth.MaxFailedLogins','5'),
    ('Auth.LockoutMinutes','15'),
    ('Interview.ReminderHours','24'),
    ('Job.MaxExtendDays','90'),
    ('Recommend.MinScore','0.3'),
    ('Recommend.WeightSkill','0.6'),
    ('Recommend.WeightLocation','0.25'),
    ('Recommend.WeightSalary','0.15')
) AS v(k, v)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Settings s WHERE s.SettingKey = v.k);
GO

PRINT N'JobPortalDb_3Layers: tao schema thanh cong.';
GO
