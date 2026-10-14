-- ============================================
-- Blazor User Management System
-- SQL Server 資料庫建立腳本
-- 適用版本: SQL Server 2016 SP1 及以上
-- 可重複執行：資料庫、資料表、索引不存在才建立，測試帳號只在沒有任何使用者時新增，不會刪除既有資料
-- 執行方式：
--   1. 雙擊 Data\建立資料庫.cmd (自動讀取 appsettings.json 的連線字串，依序執行本腳本與 CreateCommonTables.sql)
--   2. 或以 SQL Server Management Studio 開啟執行；資料庫名稱不是 BlazorUserManagement 時，請先取代本檔的名稱
-- ※ 需要刪除後重建 (資料全部消失) 時，請使用 建立資料庫.cmd 的「刪除後重建」
-- ============================================

-- 1. 建立資料庫
IF DB_ID(N'BlazorUserManagement') IS NULL
BEGIN
    CREATE DATABASE BlazorUserManagement;
END
GO

USE BlazorUserManagement;
GO

-- 2. 建立使用者資料表
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[Users] (
        [UserId] INT PRIMARY KEY IDENTITY(1,1) NOT NULL,
        [Username] NVARCHAR(50) NOT NULL UNIQUE,
        [Email] NVARCHAR(100) NOT NULL UNIQUE,
        [PasswordHash] NVARCHAR(255) NOT NULL,
        [FullName] NVARCHAR(100),
        [IsActive] BIT NOT NULL DEFAULT 1,
        [CreatedDate] DATETIME NOT NULL DEFAULT GETDATE(),
        [UpdatedDate] DATETIME,
        [LastLoginDate] DATETIME
    );
END
GO

-- 3. 建立索引以提升查詢效能
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_Username' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX [IX_Users_Username] ON [dbo].[Users]([Username]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_Email' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX [IX_Users_Email] ON [dbo].[Users]([Email]);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_IsActive' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX [IX_Users_IsActive] ON [dbo].[Users]([IsActive]);
GO

-- 4. 建立檢查約束
IF OBJECT_ID(N'dbo.CK_Email_Format', N'C') IS NULL
    ALTER TABLE [dbo].[Users]
    ADD CONSTRAINT [CK_Email_Format]
    CHECK (Email LIKE '%@%.%');
GO

-- 5. 插入測試資料 (只在使用者資料表沒有任何資料時新增，正式環境刪除測試帳號後不會再被加回)
-- 備註: 以下密碼均為 'admin123' 使用 BCrypt 加密的結果
INSERT INTO [dbo].[Users]
    ([Username], [Email], [PasswordHash], [FullName], [IsActive], [CreatedDate], [LastLoginDate])
SELECT v.Username, v.Email, v.PasswordHash, v.FullName, 1, GETDATE(), v.LastLoginDate
FROM (VALUES
    ('admin', 'admin@company.com', '$2a$11$aC.OdDM52jzAE2yLZSaI3OzRQy7TMBJwDU7ul6PluuKre6Nn4w0ca', N'系統管理員', GETDATE(), 1),
    ('user1', 'user1@company.com', '$2a$11$aC.OdDM52jzAE2yLZSaI3OzRQy7TMBJwDU7ul6PluuKre6Nn4w0ca', N'李使用者', NULL, 2),
    ('user2', 'user2@company.com', '$2a$11$aC.OdDM52jzAE2yLZSaI3OzRQy7TMBJwDU7ul6PluuKre6Nn4w0ca', N'王使用者', NULL, 3)
) AS v (Username, Email, PasswordHash, FullName, LastLoginDate, SortOrder)
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[Users])
ORDER BY v.SortOrder;
GO

-- 6. 建立檢視表 - 使用者統計
CREATE OR ALTER VIEW [dbo].[vw_UserStatistics] AS
SELECT
    COUNT(*) AS [TotalUsers],
    SUM(CASE WHEN [IsActive] = 1 THEN 1 ELSE 0 END) AS [ActiveUsers],
    SUM(CASE WHEN [IsActive] = 0 THEN 1 ELSE 0 END) AS [InactiveUsers],
    COUNT(DISTINCT CONVERT(DATE, [CreatedDate])) AS [DaysWithNewUsers],
    MAX([CreatedDate]) AS [LatestUserCreated]
FROM [dbo].[Users];

GO

-- 7. 建立預存程序 - 取得使用者總數
CREATE OR ALTER PROCEDURE [sp_GetUserCount]
    @ActiveOnly BIT = 0
AS
BEGIN
    SET NOCOUNT ON;

    IF @ActiveOnly = 1
        SELECT COUNT(*) AS UserCount FROM [dbo].[Users] WHERE [IsActive] = 1;
    ELSE
        SELECT COUNT(*) AS UserCount FROM [dbo].[Users];
END;

GO

-- 8. 建立預存程序 - 更新使用者最後登入時間
CREATE OR ALTER PROCEDURE [sp_UpdateLastLogin]
    @UserId INT
AS
BEGIN
    SET NOCOUNT ON;

    UPDATE [dbo].[Users]
    SET [LastLoginDate] = GETDATE()
    WHERE [UserId] = @UserId;
END;

GO

-- 9. 設定權限 (選用)
-- 建立應用程式專用帳號並設定權限
/*
CREATE LOGIN [BlazorAppUser] WITH PASSWORD = 'Strong#Password123';
CREATE USER [BlazorAppUser] FOR LOGIN [BlazorAppUser];
GRANT SELECT, INSERT, UPDATE, DELETE ON [dbo].[Users] TO [BlazorAppUser];
GRANT EXECUTE ON [sp_GetUserCount] TO [BlazorAppUser];
GRANT EXECUTE ON [sp_UpdateLastLogin] TO [BlazorAppUser];
*/

GO

-- 10. 驗證資料
PRINT '========== 資料庫建立完成 =========='
PRINT ''
PRINT '表格列表:'
SELECT TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = 'dbo'
PRINT ''
PRINT '測試資料:'
SELECT [UserId], [Username], [Email], [FullName], [IsActive], [CreatedDate] FROM [dbo].[Users]
PRINT ''
PRINT '資料庫統計:'
SELECT * FROM [dbo].[vw_UserStatistics]
PRINT ''
PRINT '========== 初始化完成 =========='
