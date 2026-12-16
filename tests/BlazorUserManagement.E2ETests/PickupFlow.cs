using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Playwright;

/// <summary>
/// 到府收件預約派工：依角色走完 登記 → 匯入 → 派工 → 改派 → 列印 → 登錄結果 → 改期 → 取消，並查資料庫確認
/// 需先載入 files/Data/CreatePickupDemoData.sql (由 tests/run-e2e.ps1 處理)
/// 記憶體資料庫測不到的項目也在這裡確認：SEQUENCE、篩選唯一索引、ROW_VERSION
/// </summary>
internal sealed class PickupFlow(IBrowser browser, string baseUrl, string shotDir, Action<string, bool, string> check, Func<string, object?> sql)
{
    private IPage page = default!;

    public async Task RunAsync()
    {
        await ClerkAsync();
        await DispatcherAsync();
        await CourierAsync();
        await RescheduleAndCalendarAsync();
        await CenterDispatcherAsync();
        await AdminAsync();
        DatabaseRules();
    }

    // ========== 受理人員 ==========

    private async Task ClerkAsync()
    {
        Console.WriteLine("[P1] 受理人員：登記、匯入、取消");
        await LoginAsync("clerk1");
        await Check("首頁顯示看板與所屬單位", async () => (await MainText()).Contains("今日收件") && (await page.Locator(".sys-header").InnerTextAsync()).Contains("木柵郵局郵務股"));
        await ShotAsync("p01-home-clerk");
        var menu = await page.Locator(".sys-menu").InnerTextAsync();
        Check("選單只有受理作業", menu.Contains("預約管理") && menu.Contains("EZPost 匯入") && !menu.Contains("派工作業") && !menu.Contains("使用者維護"), menu);
        await page.GotoAsync($"{baseUrl}/pickup/dispatch");
        Check("不可開啟派工作業", (await page.Locator(".msg-error").InnerTextAsync()).Contains("沒有使用此功能的權限"), page.Url);

        await page.GotoAsync($"{baseUrl}/pickup/requests");
        await Check("看得到所屬單位的預約，看不到其他單位", async () => (await MainText()).Contains("蔡小美") && !(await MainText()).Contains("潘小光"));
        await ShotAsync("p02-requests");

        await Button("新增(A)").ClickAsync();
        var dialog = Dialog();
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("空白表單顯示必填訊息", async () => (await dialog.InnerTextAsync()) is var text && text.Contains("聯絡人不可為空") && text.Contains("手機不可為空") && text.Contains("請選擇時段"));
        await Field("聯絡人", dialog).FillAsync("測試客戶");
        await Cell("手機", dialog).Locator("input").Nth(0).FillAsync("0900");
        await Cell("手機", dialog).Locator("input").Nth(1).FillAsync("000099");
        await SelectAsync(Cell("收件地址", dialog), 0, "臺北市");
        await SelectAsync(Cell("收件地址", dialog), 1, "文山區");
        await Check("依行政區帶出負責單位", async () => (await dialog.InnerTextAsync()).Contains("負責單位：木柵郵局郵務股"));
        await Cell("收件地址", dialog).Locator("input").Last.FillAsync("測試路9段9號");
        await SelectAsync(Cell("時段", dialog), 0, "下午");
        await SelectAsync(Cell("郵件", dialog), 0, "包裹");
        await Cell("郵件", dialog).Locator("input").Last.FillAsync("25");
        await page.Keyboard.PressAsync("Tab");
        await ShotAsync("p03-request-new");
        await Check("單件重量超過 20 公斤時限制為 20", async () => await Cell("郵件", dialog).Locator("input").Last.InputValueAsync() is "20" or "20.000");
        await Cell("郵件", dialog).Locator("input").Last.FillAsync("2.5");
        await page.Keyboard.PressAsync("Tab");
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("登記成功並顯示預約編號", () => ToastHasAsync("已登記，預約編號 P"));
        Check("資料庫：待派工、單位與郵遞區號由地址決定",
            Count("SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN POST_OFFICE o ON o.OFFICE_ID = r.OFFICE_ID WHERE r.CONTACT_NAME = N'測試客戶' AND r.STATUS = 'Pending' AND r.SOURCE = 'Staff' AND r.MOBILE = '0900-000099' AND r.ZIP_CODE = '116' AND o.OFFICE_CODE = '100603'") == 1);
        Check("資料庫：郵件明細與狀態歷程",
            Count("SELECT COUNT(*) FROM PICKUP_ITEM i JOIN PICKUP_REQUEST r ON r.PICKUP_ID = i.PICKUP_ID JOIN PICKUP_STATUS_LOG l ON l.PICKUP_ID = r.PICKUP_ID WHERE r.CONTACT_NAME = N'測試客戶' AND i.EST_UNIT_WEIGHT_KG = 2.5 AND l.FROM_STATUS IS NULL AND l.TO_STATUS = 'Pending'") == 1);

        // 修改
        await Button("修改", Row("測試客戶")).ClickAsync();
        dialog = Dialog();
        await Field("聯絡人", dialog).FillAsync("測試客戶甲");
        await Button("增加一項", dialog).ClickAsync();
        var secondItem = dialog.Locator(".pickup-item").Nth(1);
        await SelectAsync(secondItem, 0, "便利箱");
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("修改待派工的預約，增加一項郵件", () => ToastHasAsync("已修改"));
        Check("資料庫：兩項郵件", Count("SELECT COUNT(*) FROM PICKUP_ITEM i JOIN PICKUP_REQUEST r ON r.PICKUP_ID = i.PICKUP_ID WHERE r.CONTACT_NAME = N'測試客戶甲'") == 2);

        // 匯入
        await page.GotoAsync($"{baseUrl}/pickup/import");
        var template = await page.APIRequest.GetAsync($"{baseUrl}/templates/ezpost-sample.csv");
        Check("範本檔可下載且標題正確", (await template.TextAsync()).TrimStart('﻿').StartsWith("EZPost編號,收件日期(民國),時段,聯絡人"));
        var day = Roc(NextWorkday());
        const string header = "EZPost編號,收件日期(民國),時段,聯絡人,手機,市話,縣市,鄉鎮市區,地址,郵件種類,件數,單件重量(公斤),備註\r\n";
        await UploadAsync("bad.csv", header
            + $"EZE2E001,{day},上午,匯入客戶,0900-000101,,臺北市,文山區,測試路1號,包裹,2,3.5,\r\n"
            + $"EZE2E002,{day},晚上,匯入客戶,0900,,臺北市,文山區,測試路1號,包裹,0,3.5,\r\n");
        await Check("任一列有誤整批不匯入，並列出列號", async () => (await MainText()) is var text && text.Contains("整批未匯入") && text.Contains("第 3 列"));
        Check("資料庫：沒有匯入任何一筆", Count("SELECT COUNT(*) FROM PICKUP_REQUEST WHERE EXTERNAL_NO LIKE 'EZE2E%'") == 0);
        await ShotAsync("p04-import-error");
        var good = header
            + $"EZE2E001,{day},上午,匯入客戶,0900-000101,,台北市,文山區,測試路1號,包裹,2,3.5,請先來電\r\n"
            + $"EZE2E002,{day},不指定,匯入商行,0900-000102,02-29390000#12,新北市,石碇區,示範街2號,便利箱,5,,\r\n";
        await UploadAsync("good.csv", good);
        await Check("匯入成功", async () => (await MainText()).Contains("已匯入 2 筆"));
        await UploadAsync("good.csv", good);
        await Check("重複匯入會被拒絕", async () => (await MainText()).Contains("EZE2E001 已匯入過"));
        Check("資料庫：匯入 2 筆，來源為 EZPost", Count("SELECT COUNT(*) FROM PICKUP_REQUEST WHERE EXTERNAL_NO LIKE 'EZE2E%' AND SOURCE = 'EZPost' AND COUNTY IN (N'臺北市', N'新北市')") == 2);

        // 取消
        await page.GotoAsync($"{baseUrl}/pickup/requests");
        await Button("取消", Row("匯入商行")).ClickAsync();
        dialog = Dialog();
        await Button("確定取消預約", dialog).ClickAsync();
        await Check("取消須填原因", async () => (await dialog.InnerTextAsync()).Contains("請填寫取消原因"));
        await Cell("取消原因", dialog).Locator("textarea").FillAsync("客戶來電取消");
        await Button("確定取消預約", dialog).ClickAsync();
        await Check("取消成功", () => ToastHasAsync("已取消"));
        Check("資料庫：已取消並保留原因", Count("SELECT COUNT(*) FROM PICKUP_REQUEST WHERE EXTERNAL_NO = 'EZE2E002' AND STATUS = 'Cancelled' AND CANCEL_REASON = N'客戶來電取消'") == 1);
    }

    // ========== 派工人員 ==========

    private async Task DispatcherAsync()
    {
        Console.WriteLine("[P2] 派工人員：派工、改派、同時修改、列印");
        await LoginAsync("disp1");
        await ShotAsync("p05-home-dispatcher");
        await page.GotoAsync($"{baseUrl}/pickup/dispatch");
        // 當天剩餘的待派工：洪小雲 (文山)、曾小安 (平溪)
        await Check("列出待派工與各人工作量", async () => (await MainText()) is var text && text.Contains("洪小雲") && text.Contains("收件人員工作量") && text.Contains("張收件"));
        await ShotAsync("p06-dispatch");
        // 當天 張 3 筆、黃 1 筆：建議件數較少的黃
        await Check("建議當日筆數較少的人", async () => (await RowValue("洪小雲")).Contains("黃收件"), () => RowValue("洪小雲"));
        await Button("派工", Row("洪小雲")).ClickAsync();
        await Check("單筆派工成功", () => ToastHasAsync("已派給 黃收件"));
        Check("資料庫：已派工並保存建議人選", Count("SELECT COUNT(*) FROM PICKUP_ASSIGNMENT a JOIN PICKUP_REQUEST r ON r.PICKUP_ID = a.PICKUP_ID JOIN Users u ON u.UserId = a.COURIER_ID WHERE r.CONTACT_NAME = N'洪小雲' AND r.STATUS = 'Assigned' AND a.IS_CURRENT = 1 AND u.Username = 'cour2' AND a.SUGGESTED_COURIER_ID = a.COURIER_ID") == 1);

        await page.Locator(".pickup-date").Nth(1).ClickAsync();
        await Check("切換到次一工作日", async () => (await MainText()).Contains("範例書店"));
        var pending = int.Parse(await page.Locator(".base-grid-count strong").InnerTextAsync());
        await Button("整批派工").ClickAsync();
        var dialog = Dialog();
        await Check("整批派工前列出各人筆數", async () => (await dialog.InnerTextAsync()) is var text && text.Contains($"將 {pending} 筆預約派工") && text.Contains("吳收件 1 筆"), () => dialog.InnerTextAsync());
        await ShotAsync("p07-dispatch-batch");
        await dialog.Locator("fluent-button", new() { HasText = "派工" }).Last.ClickAsync();
        await Check("整批派工成功", () => ToastHasAsync($"已派工 {pending} 筆"));
        Check("資料庫：當日沒有待派工", Count($"SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN POST_OFFICE o ON o.OFFICE_ID = r.OFFICE_ID WHERE o.OFFICE_CODE = '100603' AND r.STATUS = 'Pending' AND r.PICKUP_DATE = '{NextWorkday():yyyyMMdd}'") == 0);

        // 改派 (清單已列印，要提醒以電話通知)
        await page.GotoAsync($"{baseUrl}/pickup/dispatch?status=Assigned");
        await Check("顯示已派工的預約", async () => (await MainText()).Contains("蔡小美"));
        await ShotAsync("p08-dispatch-assigned");
        await Button("改派", Row("蔡小美")).ClickAsync();
        dialog = Dialog();
        await Check("清單已列印時提醒通知收件人員", async () => (await dialog.InnerTextAsync()).Contains("請以電話通知 張收件"));
        await SelectAsync(Cell("新收件人員", dialog), 0, "吳收件");
        await ShotAsync("p09-reassign");
        await Button("改派", dialog).ClickAsync();
        await Check("改派成功", () => ToastHasAsync("已改派給 吳收件"));
        Check("資料庫：舊派工結束、新派工生效 (存檔順序不違反唯一索引)",
            (string?)sql("SELECT STRING_AGG(CONCAT(u.Username, ':', a.IS_CURRENT, ':', ISNULL(a.RESULT, '-')), ',') WITHIN GROUP (ORDER BY a.ASSIGNMENT_ID) FROM PICKUP_ASSIGNMENT a JOIN PICKUP_REQUEST r ON r.PICKUP_ID = a.PICKUP_ID JOIN Users u ON u.UserId = a.COURIER_ID WHERE r.CONTACT_NAME = N'蔡小美'") == "cour1:0:Reassigned,cour3:1:-");

        // 同時修改：畫面開啟後資料被其他人更新
        await Button("改派", Row("鄭小芳")).ClickAsync();
        dialog = Dialog();
        await SelectAsync(Cell("新收件人員", dialog), 0, "黃收件");
        sql("UPDATE PICKUP_REQUEST SET REMARK = N'其他人修改' WHERE CONTACT_NAME = N'鄭小芳'");
        await Button("改派", dialog).ClickAsync();
        await Check("其他人已更新時拒絕儲存 (ROW_VERSION)", () => ToastHasAsync("資料已被其他人更新"));
        Check("資料庫：沒有改派", Count("SELECT COUNT(*) FROM PICKUP_ASSIGNMENT a JOIN PICKUP_REQUEST r ON r.PICKUP_ID = a.PICKUP_ID WHERE r.CONTACT_NAME = N'鄭小芳'") == 1);
        await Button("取消(N)", dialog).ClickAsync();

        // 列印
        await page.GotoAsync($"{baseUrl}/pickup/list");
        await Check("收件清單每人一張", async () => await page.Locator(".pickup-sheet").CountAsync() == 3);
        await ShotAsync("p10-list", fullPage: true);
        // 測試環境不開啟列印對話框，版面另以 PDF 確認
        await page.EvaluateAsync("() => { window.print = () => { window.printCount = (window.printCount ?? 0) + 1; }; }");
        await page.Locator("fluent-button", new() { HasText = "列印" }).ClickAsync();
        Check("開啟瀏覽器列印", await Eventually(async () => await page.EvaluateAsync<int>("() => window.printCount ?? 0") == 1));
        Check("資料庫：記錄列印時間", await Eventually(() => Task.FromResult(Count("SELECT COUNT(*) FROM PICKUP_ASSIGNMENT a JOIN PICKUP_REQUEST r ON r.PICKUP_ID = a.PICKUP_ID WHERE a.IS_CURRENT = 1 AND r.STATUS = 'Assigned' AND a.PICKUP_DATE = CONVERT(DATE, GETDATE()) AND a.PRINTED_AT IS NULL") == 0)));
        await page.PdfAsync(new() { Path = Path.Combine(shotDir, "p10-list.pdf"), PreferCSSPageSize = true, PrintBackground = true });
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        Check("列印時隱藏頁首、選單、查詢區", !await page.Locator(".sys-header").IsVisibleAsync() && !await page.Locator(".sys-menu").IsVisibleAsync() && !await page.Locator(".no-print").IsVisibleAsync() && await page.Locator(".pickup-sheet").First.IsVisibleAsync());
        await page.EmulateMediaAsync(new() { Media = Media.Screen });
    }

    // ========== 收件人員 ==========

    private async Task CourierAsync()
    {
        Console.WriteLine("[P3] 收件人員：只看到自己的預約、登錄結果");
        await LoginAsync("cour1");
        await page.GotoAsync($"{baseUrl}/pickup/results");
        await Check("只列出自己的預約", async () => (await MainText()) is var text && text.Contains("鄭小芳") && text.Contains("示範文具行") && !text.Contains("蔡小美") && !text.Contains("郭小玉"));
        await ShotAsync("p11-results");

        await Button("登錄", Row("鄭小芳")).ClickAsync();
        var dialog = Dialog();
        await dialog.Locator("fluent-radio", new() { HasText = "其他原因" }).ClickAsync();
        await Button("登錄", dialog).ClickAsync();
        await Check("選擇其他原因須填說明", () => ToastHasAsync("須填寫說明"));
        await Field("說明", dialog).FillAsync("社區停電無法進入");
        await ShotAsync("p12-result-failed");
        await Button("登錄", dialog).ClickAsync();
        await Check("登錄未收成", () => ToastHasAsync("已登錄：其他原因"));
        Check("資料庫：未收成，派工結束", Count("SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN PICKUP_ASSIGNMENT a ON a.PICKUP_ID = r.PICKUP_ID WHERE r.CONTACT_NAME = N'鄭小芳' AND r.STATUS = 'Failed' AND a.IS_CURRENT = 0 AND a.RESULT = 'Other' AND a.RESULT_REMARK = N'社區停電無法進入'") == 1);

        await page.GetByLabel("選取 ").First.CheckAsync();
        await Button("整批登錄成功").ClickAsync();
        dialog = Dialog();
        await Button("整批登錄", dialog).ClickAsync();
        await Check("整批登錄收件成功", () => ToastHasAsync("筆收件成功"));
        Check("資料庫：實收件數帶入預約件數", Count("SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN PICKUP_ITEM i ON i.PICKUP_ID = r.PICKUP_ID JOIN PICKUP_ASSIGNMENT a ON a.PICKUP_ID = r.PICKUP_ID WHERE r.CONTACT_NAME = N'示範文具行' AND r.STATUS = 'Collected' AND i.ACTUAL_QUANTITY = i.QUANTITY AND a.IS_CURRENT = 1 AND a.RESULT = 'Collected'") == 1);

        await page.GotoAsync($"{baseUrl}/pickup/list");
        await Check("收件清單只有自己", async () => (await Cell("收件人員").InnerTextAsync()).Contains("張收件") && !(await MainText()).Contains("黃收件"));
    }

    // ========== 改期、行事曆 ==========

    private async Task RescheduleAndCalendarAsync()
    {
        Console.WriteLine("[P4] 派工人員：改期、行事曆、明細");
        await LoginAsync("disp1");
        await page.GotoAsync($"{baseUrl}/pickup/dispatch?status=Failed");
        await Check("列出未收成的預約", async () => (await MainText()).Contains("鄭小芳") && (await MainText()).Contains("林大同"));
        await Button("改期", Row("鄭小芳")).ClickAsync();
        var dialog = Dialog();
        await Check("改期帶出原本的時段", async () => (await SelectText(Cell("時段", dialog))).Contains("下午"));
        await Field("改期原因", dialog).FillAsync("客戶約次日");
        await ShotAsync("p13-reschedule");
        await Button("改期", dialog).ClickAsync();
        await Check("改期後退回待派工", () => ToastHasAsync("已改期至"));
        Check("資料庫：待派工、新日期，舊派工保留原日期", Count($"SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN PICKUP_ASSIGNMENT a ON a.PICKUP_ID = r.PICKUP_ID WHERE r.CONTACT_NAME = N'鄭小芳' AND r.STATUS = 'Pending' AND r.PICKUP_DATE = '{NextWorkday():yyyyMMdd}' AND a.PICKUP_DATE = CONVERT(DATE, GETDATE())") == 1);

        await page.GotoAsync($"{baseUrl}/pickup/calendar");
        await Check("行事曆依狀態顯示筆數", async () => await page.Locator(".base-calendar-event", new() { HasText = "已收件" }).CountAsync() > 0 && await page.Locator(".base-calendar-event", new() { HasText = "已派工" }).CountAsync() > 0);
        await Check("點選日期列出明細", async () => (await MainText()).Contains("示範文具行"));
        await ShotAsync("p14-calendar", fullPage: true);

        await Row("蔡小美").Locator(".pickup-link").ClickAsync();
        dialog = Dialog();
        await Check("明細顯示派工紀錄與歷程", async () => (await dialog.InnerTextAsync()) is var text && text.Contains("已改派他人") && text.Contains("由 張收件 改派給 吳收件") && text.Contains("派工給 張收件"));
        await ShotAsync("p15-detail");
        await Button("關閉", dialog).ClickAsync();
    }

    // ========== 責任局派工人員 ==========

    private async Task CenterDispatcherAsync()
    {
        Console.WriteLine("[P5] 責任局人員：看得到底下所有單位");
        await LoginAsync("taipei1");
        await page.GotoAsync($"{baseUrl}/pickup/dispatch");
        await Check("看得到士林的預約，且可依單位篩選", async () => (await MainText()).Contains("潘小光") && (await MainText()).Contains("收投單位"));
        await page.Locator(".pickup-dates").WaitForAsync();
        var shown = Regex.Matches(await page.Locator(".pickup-dates").InnerTextAsync(), @"（(\d+)）").Sum(m => int.Parse(m.Groups[1].Value));
        var all = Count("SELECT COUNT(*) FROM PICKUP_REQUEST WHERE STATUS = 'Pending'");
        var taipei = Count("SELECT COUNT(*) FROM PICKUP_REQUEST r JOIN POST_OFFICE o ON o.OFFICE_ID = r.OFFICE_ID JOIN POST_OFFICE c ON c.OFFICE_ID = o.PARENT_OFFICE_ID WHERE r.STATUS = 'Pending' AND c.OFFICE_NAME = N'臺北郵局'");
        Check("待派工筆數只含臺北郵局底下的單位，不含基隆", shown == taipei && taipei < all, $"畫面 {shown}，臺北 {taipei}，全部 {all}");
        await ShotAsync("p16-dispatch-center");
    }

    // ========== 系統管理員 ==========

    private async Task AdminAsync()
    {
        Console.WriteLine("[P6] 系統管理員：郵局轄區、責任區、時段假日、使用者");
        await LoginAsync("admin");
        await page.GotoAsync($"{baseUrl}/pickup/offices");
        await Check("列出 19 個責任局", async () => await page.Locator(".pickup-split-side [role=treeitem]").CountAsync() >= 19);
        await page.Locator(".pickup-split-side input").First.FillAsync("木柵");
        await page.WaitForTimeoutAsync(400);
        await ShotAsync("p17-offices-search");
        await ExpandAsync("臺北郵局");
        await page.Locator(".pickup-split-side").GetByText("木柵郵局郵務股", new() { Exact = true }).ClickAsync();
        await Check("顯示單位轄區與責任區人員", async () => (await page.Locator(".pickup-split-main").InnerTextAsync()) is var text && text.Contains("石碇區") && text.Contains("1. 張收件、2. 黃收件"), () => page.Locator(".pickup-split-main").InnerTextAsync());
        await ShotAsync("p18-office-detail");

        var area = page.Locator(".pickup-split-main tr", new() { HasText = "平溪區" });
        await Button("設定人員", area).ClickAsync();
        var dialog = Dialog();
        await Cell("張收件", dialog).Locator("fluent-checkbox").ClickAsync();
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("設定責任區人員", () => ToastHasAsync("收件人員已儲存"));
        Check("資料庫：平溪區有 2 位收件人員", Count("SELECT COUNT(*) FROM COURIER_AREA WHERE DISTRICT = N'平溪區'") == 2);

        await Button("增加轄區").ClickAsync();
        dialog = Dialog();
        await SelectAsync(Cell("縣市", dialog), 0, "新北市");
        await SelectAsync(Cell("鄉鎮市區", dialog), 0, "深坑區");
        await ShotAsync("p19-area-add");
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("調整轄區", () => ToastHasAsync("新北市深坑區已改由"));
        Check("資料庫：深坑區改由木柵負責，仍只有一個負責單位", Count("SELECT COUNT(*) FROM OFFICE_AREA a JOIN POST_OFFICE o ON o.OFFICE_ID = a.OFFICE_ID WHERE a.DISTRICT = N'深坑區' AND o.OFFICE_CODE = '100603'") == 1
            && Count("SELECT COUNT(*) FROM OFFICE_AREA WHERE DISTRICT = N'深坑區'") == 1);

        await page.GotoAsync($"{baseUrl}/pickup/settings");
        await Check("時段與假日", async () => (await MainText()) is var text && text.Contains("不指定") && text.Contains("行憲紀念日"));
        await ShotAsync("p20-settings", fullPage: true);

        await page.GotoAsync($"{baseUrl}/users");
        await Check("使用者清單顯示單位與角色", async () => (await Row("cour1").InnerTextAsync()) is var text && text.Contains("木柵郵局郵務股") && text.Contains("收件人員"));
        await ShotAsync("p21-users");
        await Button("刪除", Row("cour1")).ClickAsync();
        dialog = Dialog();
        await dialog.Locator("fluent-button", new() { HasText = "刪除" }).Last.ClickAsync();
        await Check("有派工紀錄的使用者不可刪除", () => ToastHasAsync("請改為停用"));
        await Button("編輯", Row("user2")).ClickAsync();
        dialog = Dialog();
        await Cell("角色", dialog).Locator("fluent-checkbox").Nth(3).ClickAsync();
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("收件人員必須設定所屬單位", () => ToastHasAsync("必須設定所屬單位"));
        await SelectAsync(Cell("所屬單位", dialog), 0, "木柵郵局郵務股深坑");
        await ShotAsync("p22-user-edit");
        await Button("儲存(Y)", dialog).ClickAsync();
        await Check("設定單位與角色", () => ToastHasAsync("已更新"));
        Check("資料庫：角色已儲存", Count("SELECT COUNT(*) FROM USER_ROLE r JOIN Users u ON u.UserId = r.USER_ID WHERE u.Username = 'user2' AND r.ROLE_CODE = 'Courier' AND u.OFFICE_ID IS NOT NULL") == 1);

        await page.GotoAsync($"{baseUrl}/pickup/requests");
        await Button("新增(A)").ClickAsync();
        dialog = Dialog();
        await Check("admin：表單顯示資料庫欄位", async () => (await dialog.InnerTextAsync()).Contains("PICKUP_REQUEST：CONTACT_NAME"));
        await ShotAsync("p23-request-admin");
        await Button("取消(N)", dialog).ClickAsync();
    }

    // ========== 資料庫限制 ==========

    private void DatabaseRules()
    {
        Console.WriteLine("[P7] 資料庫限制");
        Check("同一預約不可有兩筆有效派工", Violates(
            "INSERT INTO PICKUP_ASSIGNMENT (PICKUP_ID, COURIER_ID, PICKUP_DATE, SLOT_ID, ASSIGNED_BY) SELECT TOP 1 PICKUP_ID, COURIER_ID, PICKUP_DATE, SLOT_ID, ASSIGNED_BY FROM PICKUP_ASSIGNMENT WHERE IS_CURRENT = 1",
            "UX_PICKUP_ASSIGNMENT_CURRENT"));
        Check("EZPost 編號不可重複", Violates("UPDATE PICKUP_REQUEST SET EXTERNAL_NO = 'EZE2E001' WHERE EXTERNAL_NO = 'EZE2E002'", "UX_PICKUP_REQUEST_EXTERNAL_NO"));
        Check("取消必須有原因", Violates("UPDATE PICKUP_REQUEST SET STATUS = 'Cancelled', CANCEL_REASON = NULL WHERE CONTACT_NAME = N'鄭小芳'", "CK_PICKUP_REQUEST_CANCEL"));
        Check("每筆預約的最後一筆歷程與目前狀態一致", Count(
            "SELECT COUNT(*) FROM PICKUP_REQUEST r CROSS APPLY (SELECT TOP 1 TO_STATUS FROM PICKUP_STATUS_LOG l WHERE l.PICKUP_ID = r.PICKUP_ID ORDER BY LOG_ID DESC) l WHERE l.TO_STATUS <> r.STATUS") == 0);
        Check("已派工、已收件的預約都有一筆有效派工，其他狀態沒有", Count(
            "SELECT COUNT(*) FROM PICKUP_REQUEST r WHERE (SELECT COUNT(*) FROM PICKUP_ASSIGNMENT a WHERE a.PICKUP_ID = r.PICKUP_ID AND a.IS_CURRENT = 1) <> CASE WHEN r.STATUS IN ('Assigned', 'Collected') THEN 1 ELSE 0 END") == 0);
    }

    private bool Violates(string statement, string constraint)
    {
        try
        {
            sql(statement);
            return false;
        }
        catch (SqlException ex)
        {
            return ex.Message.Contains(constraint);
        }
    }

    // ========== 共用 ==========

    /// <summary>每個角色使用獨立的瀏覽器環境，等同不同人登入</summary>
    private async Task LoginAsync(string username)
    {
        if (page is not null)
        {
            await page.Context.CloseAsync();
        }

        var context = await browser.NewContextAsync(new() { ViewportSize = new() { Width = 1500, Height = 950 }, Locale = "zh-TW" });
        page = await context.NewPageAsync();
        page.SetDefaultTimeout(10000);
        page.PageError += (_, err) => Console.WriteLine($"  [page error] {err}");
        await page.GotoAsync($"{baseUrl}/Account/Login");
        await page.Locator("input[autocomplete=username]").FillAsync(username);
        await page.Locator("input[type=password]").FillAsync("admin123");
        await page.GetByRole(AriaRole.Button, new() { Name = "登入(L)" }).ClickAsync();
        await page.Locator(".sys-user-name", new() { HasText = username }).WaitForAsync();
        await page.Locator(".sys-main .section-title").First.WaitForAsync();
    }

    private void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

    private async Task Check(string name, Func<Task<bool>> condition, Func<Task<string>>? detail = null)
    {
        var ok = await Eventually(condition);
        check(name, ok, ok || detail is null ? "" : await detail());
    }

    private int Count(string query) => Convert.ToInt32(sql(query));

    private async Task ShotAsync(string name, bool fullPage = false)
    {
        // 等資料讀取與動畫完成
        await page.WaitForTimeoutAsync(500);
        await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, $"{name}.png"), FullPage = fullPage });
    }

    private static async Task<bool> Eventually(Func<Task<bool>> condition, int timeoutMs = 6000)
    {
        var until = DateTime.Now.AddMilliseconds(timeoutMs);
        while (true)
        {
            try { if (await condition()) return true; } catch (PlaywrightException) { }
            if (DateTime.Now > until) return false;
            await Task.Delay(150);
        }
    }

    private Task<string> MainText() => page.Locator(".sys-main").InnerTextAsync();

    private ILocator Dialog() => page.Locator("fluent-dialog").Last;

    private ILocator Cell(string label, ILocator? scope = null) =>
        (scope ?? page.Locator("body")).Locator($"xpath=.//div[contains(@class,'base-field-label')][starts-with(normalize-space(.),'{label}')]/following-sibling::div[1]").First;

    private ILocator Field(string label, ILocator? scope = null) => Cell(label, scope).Locator("input").First;

    /// <summary>名稱完全相同的按鈕，快速鍵可省略 (「改派」不會找到「改派原因」)</summary>
    private ILocator Button(string name, ILocator? scope = null) =>
        (scope ?? page.Locator("body")).GetByRole(AriaRole.Button, new() { NameRegex = new Regex($@"^\s*{Regex.Escape(name)}(\([A-Z]\))?\s*$") }).First;

    private ILocator Row(string text) => page.Locator("table.base-grid tbody tr", new() { HasText = text }).First;

    /// <summary>列中下拉選單目前的文字 (收件人員)</summary>
    private Task<string> RowValue(string text) => SelectText(Row(text));

    private static async Task<string> SelectText(ILocator scope) => await scope.Locator("fluent-select").First.EvaluateAsync<string>("e => (e.currentValue ?? '') + ' ' + (e.selectedOptions?.[0]?.text ?? '')");

    private static async Task SelectAsync(ILocator scope, int index, string option)
    {
        var select = scope.Locator("fluent-select").Nth(index);
        await select.ClickAsync();
        await select.Locator("fluent-option", new() { HasText = option }).First.ClickAsync();
    }

    private async Task<bool> ToastHasAsync(string text) => await page.Locator(".fluent-toast-provider, [class*=toast]").GetByText(text).CountAsync() > 0;

    private async Task ExpandAsync(string name)
    {
        var item = page.Locator(".pickup-split-side [role=treeitem]", new() { HasText = name }).First;
        if (await item.GetAttributeAsync("aria-expanded") == "false")
        {
            await item.Locator(".base-tree-toggle, [class*=toggle]").First.ClickAsync();
        }
    }

    private async Task UploadAsync(string name, string content)
    {
        await page.Locator("input[type=file]").SetInputFilesAsync(new FilePayload { Name = name, MimeType = "text/csv", Buffer = System.Text.Encoding.UTF8.GetBytes(content) });
        await page.Locator("fluent-button", new() { HasText = "匯入" }).First.ClickAsync();
    }

    /// <summary>今天之後的第一個工作日 (與系統相同：週一至週五，扣除 HOLIDAY 的例外)</summary>
    private DateTime NextWorkday()
    {
        var date = DateTime.Today;
        do
        {
            date = date.AddDays(1);
        }
        while (Count($"SELECT COALESCE((SELECT 1 - IS_WORKDAY FROM HOLIDAY WHERE HOLIDAY_DATE = '{date:yyyyMMdd}'), {(date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 1 : 0)})") == 1);
        return date;
    }

    private static string Roc(DateTime date) => $"{date.Year - 1911:000}/{date:MM/dd}";
}
