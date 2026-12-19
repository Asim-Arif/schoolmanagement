-- ============================================================================
-- Modern School Management System — Additive Idempotent Schema Script
-- Database: POS_AWM (100% backward-compatible with legacy VB6 tables & data)
-- ============================================================================

-- 1. FeeVoucher_Template: Add management columns (Global General Template)
IF COL_LENGTH('dbo.FeeVoucher_Template', 'IsActive') IS NULL
BEGIN
    ALTER TABLE dbo.FeeVoucher_Template ADD IsActive BIT NOT NULL CONSTRAINT DF_FVT_IsActive DEFAULT (1);
END
GO

IF COL_LENGTH('dbo.FeeVoucher_Template', 'SortOrder') IS NULL
BEGIN
    ALTER TABLE dbo.FeeVoucher_Template ADD SortOrder INT NULL;
END
GO

IF COL_LENGTH('dbo.FeeVoucher_Template', 'IsSystem') IS NULL
BEGIN
    ALTER TABLE dbo.FeeVoucher_Template ADD IsSystem BIT NOT NULL CONSTRAINT DF_FVT_IsSystem DEFAULT (0);
END
GO

IF COL_LENGTH('dbo.FeeVoucher_Template', 'DefaultAmount') IS NULL
BEGIN
    ALTER TABLE dbo.FeeVoucher_Template ADD DefaultAmount INT NOT NULL CONSTRAINT DF_FVT_DefaultAmount DEFAULT (0);
END
GO

-- Populate initial SortOrder and IsSystem flags once
UPDATE dbo.FeeVoucher_Template
SET SortOrder = EntryID
WHERE SortOrder IS NULL;
GO

UPDATE dbo.FeeVoucher_Template
SET IsSystem = 1
WHERE EntryID IN (1, 5, 8, 10, 11, 12, 13) AND IsSystem = 0;
GO

-- 2. Monthly General Template (finalized per Month/Year before generating vouchers)
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'FeeVoucher_MonthlyTemplate')
BEGIN
    CREATE TABLE dbo.FeeVoucher_MonthlyTemplate (
        EntryID       INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ApplyYear     INT NOT NULL,
        ApplyMonth    INT NOT NULL,
        FV_T_RefID    INT NOT NULL,
        Description   NVARCHAR(500) NOT NULL,
        FieldType     TINYINT NOT NULL DEFAULT (0),
        DefaultAmount INT NOT NULL DEFAULT (0),
        SortOrder     INT NOT NULL DEFAULT (0),
        IsActive      BIT NOT NULL DEFAULT (1),
        IsFinalized   BIT NOT NULL DEFAULT (0),
        FinalizedAt   DATETIME NULL,
        FinalizedBy   VARCHAR(50) NULL,
        CONSTRAINT UQ_FV_MonthlyTemplate UNIQUE (ApplyYear, ApplyMonth, FV_T_RefID)
    );
END
GO

-- 3. Per-Class Monthly Template Override (within a Month/Year)
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'FeeVoucher_MonthlyClassTemplate')
BEGIN
    CREATE TABLE dbo.FeeVoucher_MonthlyClassTemplate (
        EntryID       INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        ApplyYear     INT NOT NULL,
        ApplyMonth    INT NOT NULL,
        ClassID       INT NOT NULL,
        FV_T_RefID    INT NOT NULL,
        Description   NVARCHAR(500) NOT NULL,
        Amount        INT NOT NULL DEFAULT (0),
        IsActive      BIT NOT NULL DEFAULT (1),
        UpdatedAt     DATETIME NOT NULL DEFAULT (GETDATE()),
        UpdatedBy     VARCHAR(50) NULL,
        CONSTRAINT UQ_FV_MonthlyClassTemplate UNIQUE (ApplyYear, ApplyMonth, ClassID, FV_T_RefID)
    );
END
GO

-- 4. School Application Settings (Branding, Bank Info, Late Fine, WhatsApp, SMTP)
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'School_AppSettings')
BEGIN
    CREATE TABLE dbo.School_AppSettings (
        SettingKey   VARCHAR(100) NOT NULL PRIMARY KEY,
        SettingValue NVARCHAR(MAX) NULL,
        UpdatedAt    DATETIME NOT NULL DEFAULT (GETDATE())
    );
END
GO

;WITH SeedSettings(SettingKey, SettingValue) AS (
    SELECT 'SchoolName',       N'Allied Schools, Pirmahal Campus' UNION ALL
    SELECT 'SchoolAddress',    N'Pirmahal' UNION ALL
    SELECT 'SchoolPhone',      N'' UNION ALL
    SELECT 'Bank1Title',       N'Askari Bank Ltd. Pirmahal' UNION ALL
    SELECT 'Bank1Account',     N'A/C # 1600100002770' UNION ALL
    SELECT 'Bank2Title',       N'Habib Bank Ltd. Pirmahal' UNION ALL
    SELECT 'Bank2Account',     N'A/C # 0174900674703' UNION ALL
    SELECT 'DefaultLateFine',  N'600' UNION ALL
    SELECT 'DefaultDueDay',    N'10' UNION ALL
    SELECT 'DefaultVoucherNote', N'' UNION ALL
    SELECT 'WhatsAppApiUrl',   N'http://localhost:3000' UNION ALL
    SELECT 'WhatsAppEnabled',  N'False' UNION ALL
    SELECT 'SmtpHost',         N'' UNION ALL
    SELECT 'SmtpPort',         N'587' UNION ALL
    SELECT 'SmtpUseSsl',       N'True' UNION ALL
    SELECT 'SmtpUsername',     N'' UNION ALL
    SELECT 'SmtpPassword',     N'' UNION ALL
    SELECT 'SmtpFromEmail',    N'' UNION ALL
    SELECT 'SmtpFromName',     N'Allied Schools, Pirmahal Campus' UNION ALL
    SELECT 'EmailEnabled',     N'False' UNION ALL
    SELECT 'MinimizeToTray',   N'True'
)
INSERT INTO dbo.School_AppSettings (SettingKey, SettingValue)
SELECT s.SettingKey, s.SettingValue
FROM SeedSettings s
WHERE NOT EXISTS (SELECT 1 FROM dbo.School_AppSettings a WHERE a.SettingKey = s.SettingKey);
GO

-- 5. Scheduled Email & WhatsApp Alerts
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'School_ScheduledAlerts')
BEGIN
    CREATE TABLE dbo.School_ScheduledAlerts (
        AlertID          INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        Title            NVARCHAR(150) NOT NULL,
        ReportKey        VARCHAR(50) NOT NULL,   -- DAILY_SUMMARY, FEE_RECEIVING, VAN_CHARGES, DEFAULTERS, DAILY_EXPENSES
        SendEmail        BIT NOT NULL DEFAULT (0),
        EmailRecipients  NVARCHAR(1000) NULL,
        SendWhatsApp     BIT NOT NULL DEFAULT (0),
        WhatsAppNumbers  NVARCHAR(1000) NULL,
        ScheduleType     VARCHAR(20) NOT NULL DEFAULT ('Daily'), -- Daily, Weekly, Monthly
        ScheduleTime     VARCHAR(5) NOT NULL DEFAULT ('17:00'),  -- HH:mm (24h)
        ScheduleDay      INT NULL,                               -- DayOfWeek (0-6) or DayOfMonth (1-28)
        CatchUpOnStartup BIT NOT NULL DEFAULT (1),
        IsActive         BIT NOT NULL DEFAULT (1),
        LastRunAt        DATETIME NULL,
        LastStatus       NVARCHAR(500) NULL,
        CreatedAt        DATETIME NOT NULL DEFAULT (GETDATE())
    );
END
GO

-- 6. Alert Delivery Execution Log
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'School_AlertExecutionLog')
BEGIN
    CREATE TABLE dbo.School_AlertExecutionLog (
        LogID        INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        AlertID      INT NULL,
        Channel      VARCHAR(20) NOT NULL, -- Email, WhatsApp
        Recipient    NVARCHAR(255) NOT NULL,
        Subject      NVARCHAR(255) NULL,
        Status       VARCHAR(20) NOT NULL, -- Sent, Failed
        Details      NVARCHAR(MAX) NULL,
        ExecutedAt   DATETIME NOT NULL DEFAULT (GETDATE())
    );
END
GO
