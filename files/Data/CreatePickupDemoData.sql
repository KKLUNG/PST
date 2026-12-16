-- ============================================
-- 到府收件預約派工：試跑資料 (帳號、責任區、各種狀態的預約)
-- ※ 只供本機試跑與測試，請勿在正式環境執行。只有 RunAll.ps1 加上 -Demo 才會執行本腳本
-- ※ 姓名、電話、地址均為虛構；所有帳號的密碼都是 admin123
-- 可重複執行：帳號不存在才新增；已有任何預約時不再新增預約
-- ============================================

USE BlazorUserManagement;
GO

-- 1. 帳號
INSERT INTO [dbo].[Users] ([Username], [Email], [PasswordHash], [FullName], [IsActive], [CreatedDate], [OFFICE_ID])
SELECT v.Username, v.Username + N'@example.com', '$2a$11$aC.OdDM52jzAE2yLZSaI3OzRQy7TMBJwDU7ul6PluuKre6Nn4w0ca', v.FullName, 1, GETDATE(), o.OFFICE_ID
FROM (VALUES
    (N'clerk1',  N'陳受理', '100603', 1),
    (N'disp1',   N'林派工', '100603', 2),
    (N'cour1',   N'張收件', '100603', 3),
    (N'cour2',   N'黃收件', '100603', 4),
    (N'cour3',   N'吳收件', '100603', 5),
    (N'taipei1', N'周督導', '100',    6)
) AS v (Username, FullName, OfficeCode, SortOrder)
JOIN [dbo].[POST_OFFICE] o ON o.OFFICE_CODE = v.OfficeCode
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[Users] u WHERE u.Username = v.Username)
ORDER BY v.SortOrder;

INSERT INTO [dbo].[USER_ROLE] ([USER_ID], [ROLE_CODE])
SELECT u.UserId, v.RoleCode
FROM (VALUES
    (N'clerk1', 'Clerk'), (N'disp1', 'Dispatcher'), (N'cour1', 'Courier'), (N'cour2', 'Courier'), (N'cour3', 'Courier'),
    (N'taipei1', 'Dispatcher')
) AS v (Username, RoleCode)
JOIN [dbo].[Users] u ON u.Username = v.Username
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[USER_ROLE] r WHERE r.USER_ID = u.UserId);
GO

-- 2. 責任區：文山區由張、黃負責 (張優先)；石碇區、平溪區由吳負責，黃支援石碇區
INSERT INTO [dbo].[COURIER_AREA] ([USER_ID], [COUNTY], [DISTRICT], [PRIORITY])
SELECT u.UserId, v.County, v.District, v.Priority
FROM (VALUES
    (N'cour1', N'臺北市', N'文山區', 1),
    (N'cour2', N'臺北市', N'文山區', 2),
    (N'cour3', N'新北市', N'石碇區', 1),
    (N'cour2', N'新北市', N'石碇區', 2),
    (N'cour3', N'新北市', N'平溪區', 1)
) AS v (Username, County, District, Priority)
JOIN [dbo].[Users] u ON u.Username = v.Username
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[COURIER_AREA] c WHERE c.USER_ID = u.UserId AND c.COUNTY = v.County AND c.DISTRICT = v.District);
GO

-- 3. 預約
IF NOT EXISTS (SELECT 1 FROM [dbo].[PICKUP_REQUEST])
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    -- 以執行當天為基準，找出前一、當天 (假日則為下一個工作日)、次一、次二工作日
    DECLARE @today DATE = CONVERT(DATE, SYSDATETIME());
    DECLARE @days TABLE (DayNo INT, WorkDate DATE);
    ;WITH n AS (SELECT TOP (80) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 41 AS Offset FROM sys.all_objects),
    w AS (
        SELECT DATEADD(DAY, n.Offset, @today) AS WorkDate
        FROM n LEFT JOIN [dbo].[HOLIDAY] h ON h.HOLIDAY_DATE = DATEADD(DAY, n.Offset, @today)
        -- 1900-01-01 是星期一，餘數 0 至 4 為週一至週五
        WHERE h.IS_WORKDAY = 1 OR (h.HOLIDAY_DATE IS NULL AND DATEDIFF(DAY, '19000101', DATEADD(DAY, n.Offset, @today)) % 7 < 5)
    )
    INSERT INTO @days (DayNo, WorkDate)
    SELECT ROW_NUMBER() OVER (ORDER BY WorkDate) - 1, WorkDate FROM w WHERE WorkDate >= @today
    UNION ALL
    SELECT -ROW_NUMBER() OVER (ORDER BY WorkDate DESC), WorkDate FROM w WHERE WorkDate < @today;

    -- 目標狀態與派工對象：先以資料表變數列出，再一次寫入各資料表
    DECLARE @demo TABLE (
        Seq INT PRIMARY KEY, DayNo INT, Slot NVARCHAR(20), Contact NVARCHAR(50), Mobile VARCHAR(20), County NVARCHAR(10), District NVARCHAR(10),
        Detail NVARCHAR(200), MailType NVARCHAR(30), Qty INT, Weight DECIMAL(6,3), Status VARCHAR(10), Courier NVARCHAR(50), Result VARCHAR(20),
        Remark NVARCHAR(200), ExternalNo VARCHAR(30), Printed BIT, No VARCHAR(20), PickupId BIGINT);
    INSERT INTO @demo (Seq, DayNo, Slot, Contact, Mobile, County, District, Detail, MailType, Qty, Weight, Status, Courier, Result, Remark, ExternalNo, Printed) VALUES
        -- 前一工作日：已完成，其中一筆未收成待改期
        ( 1, -1, N'上午',   N'王小明', '0900-000001', N'臺北市', N'文山區', N'測試路1段1號2樓',   N'1', 3, 2.5,  'Collected', N'cour1', 'Collected', NULL,                    NULL, 1),
        ( 2, -1, N'上午',   N'李小華', '0900-000002', N'臺北市', N'文山區', N'測試路1段18號',     N'2', 5, 1.2,  'Collected', N'cour1', 'Collected', NULL,                    NULL, 1),
        ( 3, -1, N'下午',   N'範例商行', '0900-000003', N'新北市', N'石碇區', N'示範街12號',      N'1', 8, 4,    'Collected', N'cour3', 'Collected', N'請由後門進入',         NULL, 1),
        ( 4, -1, N'下午',   N'林大同', '0900-000004', N'臺北市', N'文山區', N'範例街20巷3號',     N'1', 1, 6.5,  'Failed',    N'cour2', 'NotHome',   NULL,                    NULL, 1),
        ( 5, -1, N'不指定', N'許測試', '0900-000005', N'臺北市', N'文山區', N'範例街36號4樓',     N'3', 2, 0.8,  'Cancelled', NULL,     NULL,        NULL,                    NULL, 0),
        -- 當天：部分已派工並列印，部分待派工
        ( 6,  0, N'上午',   N'蔡小美', '0900-000006', N'臺北市', N'文山區', N'測試路2段5號',      N'1', 2, 3,    'Assigned',  N'cour1', NULL,        N'管理室代收',           NULL, 1),
        ( 7,  0, N'上午',   N'示範文具行', '0900-000007', N'臺北市', N'文山區', N'測試路2段88號', N'1', 12, 5,   'Assigned',  N'cour1', NULL,        N'數量較多，請開車前往', NULL, 1),
        ( 8,  0, N'下午',   N'鄭小芳', '0900-000008', N'臺北市', N'文山區', N'範例街7號6樓',      N'2', 4, 1,    'Assigned',  N'cour1', NULL,        NULL,                    NULL, 1),
        ( 9,  0, N'下午',   N'謝小強', '0900-000009', N'新北市', N'石碇區', N'示範街50號',        N'1', 1, 15,   'Assigned',  N'cour3', NULL,        NULL,                    NULL, 0),
        (10,  0, N'不指定', N'郭小玉', '0900-000010', N'臺北市', N'文山區', N'測試路3段2號',      N'3', 6, 0.5,  'Assigned',  N'cour2', NULL,        NULL,                    'EZDEMO0001', 0),
        (11,  0, N'下午',   N'洪小雲', '0900-000011', N'臺北市', N'文山區', N'範例街101號',       N'1', 2, 2,    'Pending',   NULL,     NULL,        NULL,                    'EZDEMO0002', 0),
        (12,  0, N'不指定', N'曾小安', '0900-000012', N'新北市', N'平溪區', N'示範路9號',         N'1', 1, 8,    'Pending',   NULL,     NULL,        N'到達前請先來電',       'EZDEMO0003', 0),
        -- 次一工作日：多數待派工
        (13,  1, N'上午',   N'邱小文', '0900-000013', N'臺北市', N'文山區', N'測試路1段30號3樓',  N'1', 3, 2,    'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        (14,  1, N'上午',   N'廖小宇', '0900-000014', N'臺北市', N'文山區', N'測試路2段14號',     N'2', 2, 1.5,  'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        (15,  1, N'下午',   N'範例書店', '0900-000015', N'臺北市', N'文山區', N'範例街66號',      N'1', 10, 7.5, 'Pending',   NULL,     NULL,        N'請攜帶推車',           NULL, 0),
        (16,  1, N'下午',   N'賴小晴', '0900-000016', N'新北市', N'石碇區', N'示範街3號',         N'3', 3, 0.6,  'Pending',   NULL,     NULL,        NULL,                    'EZDEMO0004', 0),
        (17,  1, N'不指定', N'徐小杰', '0900-000017', N'臺北市', N'文山區', N'測試路1段77號',     N'1', 1, 19.5, 'Assigned',  N'cour1', NULL,        NULL,                    NULL, 0),
        -- 次二工作日
        (18,  2, N'上午',   N'葉小婷', '0900-000018', N'臺北市', N'文山區', N'範例街8號',         N'2', 4, 1.1,  'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        (19,  2, N'下午',   N'蘇小龍', '0900-000019', N'新北市', N'平溪區', N'示範路21號',        N'1', 2, 3.3,  'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        -- 其他單位 (木柵的人員看不到；臺北責任局看得到士林、中山)
        (20,  0, N'下午',   N'潘小光', '0900-000020', N'臺北市', N'士林區', N'測試路100號',       N'1', 2, 4,    'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        (21,  1, N'上午',   N'簡小如', '0900-000021', N'臺北市', N'中山區', N'測試路200號5樓',    N'2', 3, 1,    'Pending',   NULL,     NULL,        NULL,                    NULL, 0),
        (22,  1, N'下午',   N'朱小平', '0900-000022', N'基隆市', N'仁愛區', N'示範街1號',         N'1', 1, 5,    'Pending',   NULL,     NULL,        NULL,                    NULL, 0);

    UPDATE d SET No = 'P' + CONVERT(CHAR(8), @today, 112) + RIGHT('000000' + CONVERT(VARCHAR(20), NEXT VALUE FOR [dbo].[SEQ_PICKUP_NO]), 6) FROM @demo d;

    DECLARE @clerk INT = (SELECT UserId FROM [dbo].[Users] WHERE Username = N'clerk1');
    DECLARE @dispatcher INT = (SELECT UserId FROM [dbo].[Users] WHERE Username = N'disp1');
    DECLARE @admin INT = ISNULL((SELECT UserId FROM [dbo].[Users] WHERE Username = N'admin'), @dispatcher);
    DECLARE @createdAt DATETIME2(0) = DATEADD(HOUR, 10, CONVERT(DATETIME2(0), (SELECT WorkDate FROM @days WHERE DayNo = -2)));
    DECLARE @assignedAt DATETIME2(0) = DATEADD(HOUR, 5, @createdAt);

    INSERT INTO [dbo].[PICKUP_REQUEST]
        ([PICKUP_NO], [SOURCE], [EXTERNAL_NO], [OFFICE_ID], [CONTACT_NAME], [MOBILE], [COUNTY], [DISTRICT], [ZIP_CODE], [ADDRESS_DETAIL],
         [PICKUP_DATE], [SLOT_ID], [STATUS], [REMARK], [CANCEL_REASON], [CREATED_BY], [CREATED_AT], [UPDATED_AT])
    SELECT d.No, CASE WHEN d.ExternalNo IS NULL THEN 'Staff' ELSE 'EZPost' END, d.ExternalNo, oa.OFFICE_ID, d.Contact, d.Mobile, d.County, d.District, a.ZipCode, d.Detail,
           w.WorkDate, s.SLOT_ID, d.Status, d.Remark, CASE WHEN d.Status = 'Cancelled' THEN N'客戶改為自行到郵局交寄' END,
           CASE WHEN d.Seq >= 20 THEN @admin ELSE @clerk END, @createdAt, CASE WHEN d.Status <> 'Pending' THEN @assignedAt END
    FROM @demo d
    JOIN @days w ON w.DayNo = d.DayNo
    JOIN [dbo].[PICKUP_TIME_SLOT] s ON s.SLOT_NAME = d.Slot
    JOIN [dbo].[AddressAreas] a ON a.County = d.County AND a.District = d.District
    JOIN [dbo].[OFFICE_AREA] oa ON oa.COUNTY = d.County AND oa.DISTRICT = d.District
    ORDER BY d.Seq;
    UPDATE d SET PickupId = r.PICKUP_ID FROM @demo d JOIN [dbo].[PICKUP_REQUEST] r ON r.PICKUP_NO = d.No;

    INSERT INTO [dbo].[PICKUP_ITEM] ([PICKUP_ID], [LINE_NO], [MAIL_TYPE], [QUANTITY], [EST_UNIT_WEIGHT_KG], [ACTUAL_QUANTITY], [ACTUAL_WEIGHT_KG])
    SELECT PickupId, 1, MailType, Qty, Weight, CASE WHEN Status = 'Collected' THEN Qty END, CASE WHEN Status = 'Collected' THEN Qty * Weight END FROM @demo;

    INSERT INTO [dbo].[PICKUP_ASSIGNMENT]
        ([PICKUP_ID], [COURIER_ID], [SUGGESTED_COURIER_ID], [PICKUP_DATE], [SLOT_ID], [ASSIGNED_BY], [ASSIGNED_AT], [IS_CURRENT], [PRINTED_AT], [RESULT], [RESULT_AT])
    SELECT r.PICKUP_ID, u.UserId, u.UserId, r.PICKUP_DATE, r.SLOT_ID, @dispatcher, @assignedAt, CASE WHEN d.Status = 'Failed' THEN 0 ELSE 1 END,
           CASE WHEN d.Printed = 1 THEN DATEADD(MINUTE, 30, @assignedAt) END, d.Result,
           CASE WHEN d.Result IS NOT NULL THEN DATEADD(MINUTE, 5 * d.Seq, DATEADD(HOUR, DATEPART(HOUR, s.START_TIME) + 1, CONVERT(DATETIME2(0), r.PICKUP_DATE))) END
    FROM @demo d
    JOIN [dbo].[PICKUP_REQUEST] r ON r.PICKUP_ID = d.PickupId
    JOIN [dbo].[PICKUP_TIME_SLOT] s ON s.SLOT_ID = r.SLOT_ID
    JOIN [dbo].[Users] u ON u.Username = d.Courier;

    INSERT INTO [dbo].[PICKUP_STATUS_LOG] ([PICKUP_ID], [FROM_STATUS], [TO_STATUS], [REASON], [CHANGED_BY], [CHANGED_AT])
    SELECT PickupId, NULL, 'Pending', CASE WHEN ExternalNo IS NULL THEN N'登記' ELSE N'匯入 試跑資料.csv' END, CASE WHEN Seq >= 20 THEN @admin ELSE @clerk END, @createdAt FROM @demo
    UNION ALL
    SELECT d.PickupId, 'Pending', 'Assigned', N'派工給 ' + u.FullName, @dispatcher, @assignedAt FROM @demo d JOIN [dbo].[Users] u ON u.Username = d.Courier
    UNION ALL
    SELECT d.PickupId, 'Assigned', d.Status, CASE d.Status WHEN 'Collected' THEN N'收件成功' ELSE N'無人在家' END, @dispatcher, DATEADD(MINUTE, 30, DATEADD(HOUR, 17, CONVERT(DATETIME2(0), w.WorkDate)))
    FROM @demo d JOIN @days w ON w.DayNo = d.DayNo WHERE d.Result IS NOT NULL
    UNION ALL
    SELECT PickupId, 'Pending', 'Cancelled', N'客戶改為自行到郵局交寄', @clerk, @assignedAt FROM @demo WHERE Status = 'Cancelled';

    COMMIT;
END
GO

PRINT N'========== 到府收件試跑資料建立完成 =========='
GO
