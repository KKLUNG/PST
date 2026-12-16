// 瀏覽器端對端測試：以 Edge 實際操作 Blazor 互動畫面，並直接查詢資料庫確認結果
// 由 tests/run-e2e.ps1 執行 (會先重設 LocalDB 測試資料庫 BlazorUserManagement_E2E 並啟動系統)
// 參數：[截圖資料夾] [--pickup 只執行到府收件流程，需先載入試跑資料]；環境變數 E2E_BASE_URL、E2E_DB 可覆寫網址與連線字串
using Microsoft.Data.SqlClient;
using Microsoft.Playwright;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var BaseUrl = Environment.GetEnvironmentVariable("E2E_BASE_URL") ?? "http://localhost:5199";
var Db = Environment.GetEnvironmentVariable("E2E_DB")
    ?? @"Server=(localdb)\MSSQLLocalDB;Database=BlazorUserManagement_E2E;Integrated Security=true;TrustServerCertificate=true;";
var pickupOnly = args.Contains("--pickup");
var shotDir = args.FirstOrDefault(a => !a.StartsWith("--")) ?? Path.Combine(Path.GetTempPath(), "pst-e2e-shots");
Directory.CreateDirectory(shotDir);
int pass = 0, fail = 0;

void Check(string name, bool ok, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"  ✓ {name}"); }
    else { fail++; Console.WriteLine($"  ✗ {name} {detail}"); }
}

object? Sql(string sql)
{
    using var conn = new SqlConnection(Db);
    conn.Open();
    using var cmd = new SqlCommand(sql, conn);
    return cmd.ExecuteScalar();
}

using var pw = await Playwright.CreateAsync();
await using var browser = await pw.Chromium.LaunchAsync(new() { Channel = "msedge", Headless = true });
var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1300, Height = 900 }, Locale = "zh-TW" });
page.SetDefaultTimeout(10000);
page.PageError += (_, err) => Console.WriteLine($"  [page error] {err}");

// 依 BaseField 標籤找到同列的內容區
ILocator Cell(string label, ILocator? scope = null) =>
    (scope ?? page.Locator("body")).Locator($"xpath=.//div[contains(@class,'base-field-label')][starts-with(normalize-space(.),'{label}')]/following-sibling::div[1]").First;
// 文字方框內的 input (CSS 選擇器可穿透 Fluent 元件的 Shadow DOM)
ILocator Field(string label, ILocator? scope = null) => Cell(label, scope).Locator("input").First;
// 欄位標籤下方的開發資訊 (admin 才會顯示資料庫欄位)
ILocator DbInfo(string label, ILocator? scope = null) =>
    (scope ?? page.Locator("body")).Locator($"xpath=.//div[contains(@class,'base-field-label')][starts-with(normalize-space(.),'{label}')]").First.Locator(".base-field-dbinfo");
ILocator Button(string name, ILocator? scope = null) =>
    (scope ?? page.Locator("body")).GetByRole(AriaRole.Button, new() { Name = name });
ILocator Dialog() => page.Locator("fluent-dialog").Last;
async Task<bool> ToastHas(string text)
{
    try { await page.Locator(".fluent-toast-provider, [class*=toast]").GetByText(text).First.WaitForAsync(new() { Timeout = 5000 }); return true; }
    catch (TimeoutException) { return false; }
}
async Task<string> Count() => await page.Locator(".base-grid-count strong").InnerTextAsync();
async Task WaitCount(string n)
{
    try { await page.Locator(".base-grid-count strong", new() { HasText = n }).WaitForAsync(new() { Timeout = 5000 }); } catch (TimeoutException) { }
}
async Task SelectOption(string label, string option, ILocator? scope = null)
{
    await Cell(label, scope).Locator("fluent-select").ClickAsync();
    await Cell(label, scope).Locator("fluent-option", new() { HasText = option }).ClickAsync();
}
async Task SetCheckbox(ILocator scope, bool check)
{
    var box = scope.Locator("fluent-checkbox").First;
    var isChecked = await box.GetAttributeAsync("aria-checked") == "true";
    if (isChecked != check) await box.ClickAsync();
}
async Task<string> ActiveTag() => await page.EvaluateAsync<string>("() => { const a = document.activeElement; return a ? a.tagName.toLowerCase() + (a.dataset.basePrimary ? '[primary]' : '') + (a.dataset.uppercase ? '[upper]' : '') : ''; }");
async Task<string> GalleryValues() => await page.Locator(".gallery-values").InnerTextAsync();
async Task<bool> Eventually(Func<Task<bool>> condition, int timeoutMs = 4000)
{
    var until = DateTime.Now.AddMilliseconds(timeoutMs);
    while (true)
    {
        try { if (await condition()) return true; } catch (PlaywrightException) { }
        if (DateTime.Now > until) return false;
        await Task.Delay(150);
    }
}
Task<bool> ValuesHave(string text) => Eventually(async () => (await GalleryValues()).Contains(text));

// 到府收件預約派工：試跑資料會增加使用者，所以在既有測試之後另外執行
if (pickupOnly)
{
    await new PickupFlow(browser, BaseUrl, shotDir, Check, Sql).RunAsync();
    Console.WriteLine($"== 通過 {pass}，失敗 {fail} ==");
    return fail == 0 ? 0 : 1;
}

Console.WriteLine("[1] 登入");
await page.GotoAsync($"{BaseUrl}/users");
Check("未登入導向登入頁", page.Url.Contains("/Account/Login?ReturnUrl=%2Fusers"), page.Url);
await page.Locator("input[autocomplete=username]").FillAsync("admin");
await page.Locator("input[type=password]").FillAsync("wrong");
await page.GetByRole(AriaRole.Button, new() { Name = "登入(L)" }).ClickAsync();
Check("密碼錯誤顯示錯誤訊息", await page.Locator(".msg-error").InnerTextAsync() == "使用者名稱或密碼不正確");
await page.Locator("input[autocomplete=username]").FillAsync("admin");
await page.Locator("input[type=password]").FillAsync("admin123");
await page.GetByRole(AriaRole.Button, new() { Name = "登入(L)" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/users");
Check("登入成功並導回 /users", page.Url == $"{BaseUrl}/users", page.Url);
await WaitCount("3");
Check("清單顯示 3 筆", await Count() == "3", await Count());
Check("頁首顯示登入者", (await page.Locator(".sys-user-name").InnerTextAsync()).Contains("admin - 系統管理員"));

Console.WriteLine("[2] 查詢");
Check("admin：查詢欄位顯示資料庫欄位 Users：Username", await Eventually(async () => await DbInfo("帳號").InnerTextAsync() == "Users：Username"));
Check("admin：麵包屑顯示程式檔名", await Eventually(async () => await page.Locator(".sys-page-file").InnerTextAsync() == "Components/Pages/Users/UserList.razor"));
await Field("姓名").FillAsync("李");
await Button("查詢(Y)").ClickAsync();
await WaitCount("1");
Check("姓名查「李」得 1 筆", await Count() == "1", await Count());
Check("結果為 user1", (await page.Locator("table.base-grid").InnerTextAsync()).Contains("user1@company.com"));
Check("按鈕快速鍵屬性 查詢=y、重設=c、新增=a",
    await page.Locator("fluent-button[data-base-primary]").First.GetAttributeAsync("accesskey") == "y"
    && await page.Locator("fluent-button[accesskey=c]").CountAsync() == 1
    && await page.Locator("fluent-button[accesskey=a]").CountAsync() == 1);
await Button("重設(C)").ClickAsync();
await WaitCount("3");
Check("重設後回到 3 筆", await Count() == "3", await Count());
Check("重設後欄位清空", await Field("姓名").InputValueAsync() == "");
await SelectOption("狀態", "停用");
await Button("查詢(Y)").ClickAsync();
await WaitCount("0");
Check("狀態選「停用」查得 0 筆", await Count() == "0", await Count());
Check("顯示無資料訊息", await page.Locator(".base-grid-empty", new() { HasText = "查無符合條件的資料" }).IsVisibleAsync());
await Button("重設(C)").ClickAsync();
await WaitCount("3");
await Field("帳號").FocusAsync();
await page.Keyboard.PressAsync("Enter");
Check("查詢欄位按 Enter 跳下一欄 (電子郵件)", await page.EvaluateAsync<bool>("() => document.activeElement?.closest('.base-field-content') === document.querySelectorAll('.base-field-content')[1]"));

Console.WriteLine("[3] 新增");
await Button("新增(A)").ClickAsync();
var dlg = Dialog();
await dlg.Locator("fluent-button").First.WaitForAsync();
Check("開啟新增對話框", (await dlg.InnerTextAsync()).Contains("使用者新增"));
await Field("帳號", dlg).FillAsync("test1");
await Field("電子郵件", dlg).FillAsync("bad-email");
await Field("姓名", dlg).FillAsync("測試人員");
await Button("儲存(Y)", dlg).ClickAsync();
Check("Email 格式錯誤顯示欄位訊息", await dlg.GetByText("電子郵件格式不正確").IsVisibleAsync());
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "dialog-validation.png") });
await Field("電子郵件", dlg).FillAsync("test1@company.com");
await Button("儲存(Y)", dlg).ClickAsync();
Check("未填密碼顯示錯誤", await ToastHas("新增使用者時必須設定密碼"));
await Field("密碼", dlg).FillAsync("pass1234");
await SetCheckbox(Cell("狀態", dlg), false);
await Button("儲存(Y)", dlg).ClickAsync();
Check("新增成功訊息", await ToastHas("已新增"));
await dlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
await WaitCount("4");
Check("新增後清單 4 筆", await Count() == "4", await Count());
Check("資料庫中 test1 為停用", Convert.ToInt32(Sql("SELECT IsActive FROM Users WHERE Username='test1'")) == 0);
Check("資料庫中姓名中文正確", (string?)Sql("SELECT FullName FROM Users WHERE Username='test1'") == "測試人員");
await Button("新增(A)").ClickAsync();
dlg = Dialog();
await Field("帳號", dlg).FillAsync("user1");
await Field("電子郵件", dlg).FillAsync("x@company.com");
await Field("密碼", dlg).FillAsync("pass1234");
await Button("儲存(Y)", dlg).ClickAsync();
Check("帳號重複顯示錯誤、對話框不關閉", await ToastHas("已存在") && await dlg.Locator("fluent-button").First.IsVisibleAsync());
await Button("取消(N)", dlg).ClickAsync();
await dlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });

Console.WriteLine("[4] 編輯");
var id = Convert.ToInt32(Sql("SELECT UserId FROM Users WHERE Username='test1'"));
var hash = (string?)Sql($"SELECT PasswordHash FROM Users WHERE UserId={id}");
var row = page.Locator("table.base-grid tr", new() { HasText = "test1@company.com" });
await Button("編輯", row).ClickAsync();
dlg = Dialog();
await dlg.Locator("fluent-button").First.WaitForAsync();
await Field("電子郵件", dlg).WaitForAsync();
Check("編輯對話框帶出原資料", await Field("電子郵件", dlg).InputValueAsync() == "test1@company.com");
Check("帳號唯讀", await Cell("帳號", dlg).Locator("fluent-text-field").GetAttributeAsync("readonly") != null);
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "dialog-edit.png") });
await Field("姓名", dlg).FillAsync("已修改");
await SetCheckbox(Cell("狀態", dlg), true);
await Button("儲存(Y)", dlg).ClickAsync();
Check("更新成功訊息", await ToastHas("已更新"));
await dlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
Check("資料庫：姓名已修改、狀態啟用", (string?)Sql($"SELECT FullName + ',' + CAST(IsActive AS varchar) FROM Users WHERE UserId={id}") == "已修改,1");
Check("密碼留空維持原密碼", (string?)Sql($"SELECT PasswordHash FROM Users WHERE UserId={id}") == hash);
Check("清單即時更新", await Eventually(async () => (await page.Locator("table.base-grid").InnerTextAsync()).Contains("已修改")));
row = page.Locator("table.base-grid tr", new() { HasText = "admin@company.com" });
await Button("編輯", row).ClickAsync();
dlg = Dialog();
await Field("電子郵件", dlg).WaitForAsync();
await SetCheckbox(Cell("狀態", dlg), false);
await Button("儲存(Y)", dlg).ClickAsync();
Check("不可停用自己", await ToastHas("不可停用目前登入的帳號"));
await Button("取消(N)", dlg).ClickAsync();
await dlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });

Console.WriteLine("[5] 刪除");
row = page.Locator("table.base-grid tr", new() { HasText = "admin@company.com" });
await Button("刪除", row).ClickAsync();
Check("不可刪除自己", await ToastHas("不可刪除目前登入的帳號"));
row = page.Locator("table.base-grid tr", new() { HasText = "test1@company.com" });
await Button("刪除", row).ClickAsync();
dlg = Dialog();
await dlg.Locator("fluent-button").First.WaitForAsync();
Check("顯示刪除確認", (await dlg.InnerTextAsync()).Contains("確認要刪除使用者「test1」嗎"));
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "dialog-confirm.png") });
await Button("取消", dlg).ClickAsync();
await dlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
Check("取消刪除後資料仍在", Convert.ToInt32(Sql($"SELECT COUNT(*) FROM Users WHERE UserId={id}")) == 1);
await Button("刪除", row).ClickAsync();
dlg = Dialog();
await Button("刪除", dlg).ClickAsync();
Check("刪除成功訊息", await ToastHas("已刪除"));
await WaitCount("3");
Check("資料庫中 test1 已刪除", Convert.ToInt32(Sql($"SELECT COUNT(*) FROM Users WHERE UserId={id}")) == 0);
Check("清單回到 3 筆", await Count() == "3", await Count());

Console.WriteLine("[5-1] 清單像 Excel：拖拉調整欄位順序、拖拉調整欄寬、記在瀏覽器");
ILocator HeaderCell(string title) => page.Locator("table.base-grid th", new() { HasText = title }).First;
async Task<List<string>> HeaderTitles() =>
    (await page.Locator("table.base-grid th").AllInnerTextsAsync()).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
async Task<float> HeaderWidth(string title) => (await HeaderCell(title).BoundingBoxAsync())!.Width;
// 拖拉表頭右側邊界調整欄寬：右邊相鄰欄跟著縮放，清單永遠填滿、右邊界不動
async Task DragBorder(string title, int dx)
{
    var box = (await HeaderCell(title).Locator(".base-grid-resizer").BoundingBoxAsync())!;
    var (x, y) = (box.X + box.Width / 2, box.Y + box.Height / 2);
    await page.Mouse.MoveAsync(x, y);
    await page.Mouse.DownAsync();
    await page.Mouse.MoveAsync(x + dx / 2f, y, new() { Steps = 5 });
    await page.Mouse.MoveAsync(x + dx, y, new() { Steps = 5 });
    await page.Mouse.UpAsync();
}
// 最後一欄的右緣 = 清單外框的內緣，且沒有水平捲軸
Task<bool> FillsWidth() => page.EvaluateAsync<bool>(@"() => {
    const s = document.querySelector('.base-grid-scroll');
    const ths = s.querySelectorAll('table.base-grid th');
    const inner = s.getBoundingClientRect().left + s.clientLeft + s.clientWidth;
    return Math.abs(ths[ths.length - 1].getBoundingClientRect().right - inner) < 2 && s.scrollWidth <= s.clientWidth + 1;
}");
async Task<string> Widths() => string.Join(",", await Task.WhenAll((await HeaderTitles()).Select(async t => Math.Round(await HeaderWidth(t)))));
Task<string?> SavedGrid(string key) => page.EvaluateAsync<string?>($"() => localStorage.getItem('base-grid:{key}')");

Check("預設順序：帳號、電子郵件…操作", await Eventually(async () => { var h = await HeaderTitles(); return h.Count == 7 && h[0] == "帳號" && h[1] == "電子郵件" && h[^1] == "操作"; }),
    string.Join(",", await HeaderTitles()));
Check("預設清單填滿畫面", await FillsWidth(), await Widths());
await HeaderCell("電子郵件").DragToAsync(HeaderCell("帳號"));
Check("拖拉表頭：電子郵件移到帳號之前", await Eventually(async () => { var h = await HeaderTitles(); return h[0] == "電子郵件" && h[1] == "帳號"; }), string.Join(",", await HeaderTitles()));
Check("內容跟著表頭移動", await Eventually(async () =>
{
    var cells = await page.Locator("table.base-grid tr", new() { HasText = "admin@company.com" }).First.Locator("td").AllInnerTextsAsync();
    return cells.Count > 1 && cells[0].Contains("admin@company.com") && cells[1].Trim() == "admin";
}));
await HeaderCell("操作").DragToAsync(HeaderCell("電子郵件"));
Check("操作欄不可移動，固定在最後", await Eventually(async () => (await HeaderTitles())[^1] == "操作"));

// 等上一步的通知訊息消失 (通知浮在清單上方會擋住表頭的邊界)
await Eventually(async () => await page.Locator(".fluent-toast").CountAsync() == 0, 15000);
var widthBefore = await HeaderWidth("帳號");
var neighborBefore = await HeaderWidth("姓名");
var othersBefore = (await Widths()).Split(',').Skip(3).ToList();
Check("最後一欄沒有調整欄寬的把手 (右邊界固定)", await HeaderCell("操作").Locator(".base-grid-resizer").CountAsync() == 0);
await DragBorder("帳號", 30);
Check("拖拉邊界：帳號加寬、右邊相鄰欄同量變窄 (邊界跟著滑鼠)", await Eventually(async () =>
    Math.Abs(await HeaderWidth("帳號") - widthBefore - 30) <= 3 && Math.Abs(await HeaderWidth("姓名") - neighborBefore + 30) <= 3),
    $"{widthBefore}/{neighborBefore} → {await Widths()}");
Check("其他欄位寬度不變", (await Widths()).Split(',').Skip(3).Zip(othersBefore).All(p => Math.Abs(double.Parse(p.First) - double.Parse(p.Second)) <= 2), await Widths());
Check("加寬後清單仍填滿 (右邊界不動)", await FillsWidth(), await Widths());
await DragBorder("帳號", 3000);
Check("拉到很遠：相鄰欄停在最小寬度，清單仍填滿", await Eventually(async () => await HeaderWidth("姓名") <= 102 && await FillsWidth()), await Widths());
await DragBorder("帳號", -3000);
Check("往左拉到底：停在最小寬度，清單仍填滿", await Eventually(async () => await HeaderWidth("帳號") <= 102 && await FillsWidth()), await Widths());
await DragBorder("帳號", 120);
Check("調整後出現「重設欄位」", await Eventually(async () => await page.Locator(".base-grid-reset").CountAsync() == 1));
Check("設定記在瀏覽器 (依帳號)", await Eventually(async () => (await SavedGrid("users:admin") ?? "").Contains("Email")));
var widthsAfter = await Widths();

await page.ReloadAsync();
await page.Locator("table.base-grid").WaitForAsync();
Check("重新整理後仍保留欄位順序", await Eventually(async () => { var h = await HeaderTitles(); return h.Count == 7 && h[0] == "電子郵件" && h[1] == "帳號"; }, 8000), string.Join(",", await HeaderTitles()));
Check("重新整理後仍保留欄寬、清單填滿", await Eventually(async () =>
    (await Widths()).Split(',').Zip(widthsAfter.Split(',')).All(p => Math.Abs(double.Parse(p.First) - double.Parse(p.Second)) <= 3) && await FillsWidth()),
    $"{widthsAfter} / {await Widths()}");
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "grid-columns.png") });
await page.SetViewportSizeAsync(1100, 900);
Check("縮小視窗後清單仍填滿", await Eventually(FillsWidth), await Widths());
await page.SetViewportSizeAsync(1300, 900);
await page.Locator(".base-grid-reset").ClickAsync();
Check("重設欄位：回到預設順序與欄寬", await Eventually(async () => (await HeaderTitles())[0] == "帳號" && Math.Abs(await HeaderWidth("帳號") - widthBefore) < 3),
    $"{string.Join(",", await HeaderTitles())} / {await HeaderWidth("帳號")}");
Check("重設後清單填滿", await FillsWidth(), await Widths());
Check("重設後清除瀏覽器的設定", await SavedGrid("users:admin") is null);
// 再調整一次，留給 [10] 確認換人登入時各自記住
await HeaderCell("電子郵件").DragToAsync(HeaderCell("帳號"));
Check("admin 的欄位順序已保存", await Eventually(async () => (await SavedGrid("users:admin") ?? "").Contains("Email")));

Console.WriteLine("[6] 底層元件展示頁");
await page.GetByRole(AriaRole.Link, new() { Name = "底層元件展示" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/dev/components");
await Field("帳號").WaitForAsync();
await Button("儲存(Y)").ClickAsync();
Check("必填驗證訊息 (帳號、局號、單位、日期)", await Eventually(async () => { var body = await page.Locator(".base-keyboard-nav").InnerTextAsync(); return body.Contains("請輸入帳號") && body.Contains("請輸入局號") && body.Contains("請選擇單位") && body.Contains("請選擇日期"); }), await page.Locator(".base-keyboard-nav").InnerTextAsync());
await Field("帳號").FillAsync("demo");
await Field("帳號").PressAsync("Enter");
Check("Enter 跳到下一欄 (局號)", await page.EvaluateAsync<bool>("() => document.activeElement?.closest('.base-field-content')?.previousElementSibling?.textContent.includes('局號')"));
await page.Keyboard.TypeAsync("123456");
Check("局號輸入滿 6 碼自動跳到產品代碼", await Eventually(async () => (await ActiveTag()).Contains("[upper]")), await ActiveTag());
await page.Keyboard.TypeAsync("abcd1234");   // 模擬條碼機連續快速輸入 8 碼 (滿長度自動跳欄)
await page.Keyboard.PressAsync("Tab");
Check("產品代碼快速輸入自動轉大寫且不掉字", await ValuesHave("\"ProductCode\": \"ABCD1234\""), await GalleryValues());
await SelectOption("單位", "B - 台中郵局");
Check("下拉選單選取", await ValuesHave("\"Unit\": \"B\""));
await Field("數量").FillAsync("0");
await Field("數量").PressAsync("Tab");
Check("數量 0 超出範圍：顯示驗證訊息或自動修正為 1", await Eventually(async () => await page.GetByText("數量須介於 1-9999").IsVisibleAsync() || (await GalleryValues()).Contains("\"Qty\": 1,")), await GalleryValues());
await page.WaitForTimeoutAsync(400);   // 等前一次修正 (0 → 1) 回到畫面後再輸入
await Field("數量").FillAsync("12");
await Field("數量").PressAsync("Tab");
Check("數量綁定為數字", await ValuesHave("\"Qty\": 12"));

// ---------- 數字千分位 ----------
var amount = Field("金額");
await amount.FocusAsync();
await page.Keyboard.TypeAsync("1234567.891");   // 第 3 位小數會被擋下
Check("金額小數超過 2 位的輸入被擋下", await amount.InputValueAsync() == "1234567.89", await amount.InputValueAsync());
await page.Keyboard.TypeAsync("abc");
Check("金額不可輸入文字", await amount.InputValueAsync() == "1234567.89", await amount.InputValueAsync());
await amount.PressAsync("Tab");
Check("離開欄位顯示千分位 1,234,567.89", await Eventually(async () => await amount.InputValueAsync() == "1,234,567.89"), await amount.InputValueAsync());
Check("金額綁定為數字", await ValuesHave("\"Amount\": 1234567.89"));
await amount.FocusAsync();
Check("進入欄位顯示原始數字方便修改", await Eventually(async () => await amount.InputValueAsync() == "1234567.89"), await amount.InputValueAsync());
await page.Keyboard.PressAsync("Tab");
Check("未修改離開時恢復千分位", await Eventually(async () => await amount.InputValueAsync() == "1,234,567.89"), await amount.InputValueAsync());
await Field("日期（西元）").FillAsync("2026/10/12");
await Field("日期（西元）").PressAsync("Tab");
Check("西元日期輸入", await ValuesHave("\"AdDate\": \"2026-10-12T00:00:00\""), await GalleryValues());
await Field("日期（民國）").FillAsync("115/10/13");
await Field("日期（民國）").PressAsync("Tab");
Check("民國日期輸入 115/10/13 → 2026-10-13", await ValuesHave("\"RocDate\": \"2026-10-13T00:00:00\""), await GalleryValues());
Check("民國日期顯示為 115/10/13", await Field("日期（民國）").InputValueAsync() == "115/10/13", await Field("日期（民國）").InputValueAsync());
await page.WaitForTimeoutAsync(300);
await Field("日期（民國）").FillAsync("2026/10/14");   // 誤把西元年輸入到民國年欄位
await Field("日期（民國）").PressAsync("Tab");
Check("民國欄位誤輸入西元 2026/10/14 自動修正為 115/10/14", await ValuesHave("\"RocDate\": \"2026-10-14T00:00:00\""), await GalleryValues());
Check("修正後顯示民國年", await Eventually(async () => await Field("日期（民國）").InputValueAsync() == "115/10/14"), await Field("日期（民國）").InputValueAsync());
await Cell("性別").Locator("fluent-radio", new() { HasText = "女" }).ClickAsync();
Check("單選按鈕", await ValuesHave("\"Gender\": \"F\""));
await Cell("同意").Locator("fluent-checkbox").ClickAsync();
Check("核取方塊", await ValuesHave("\"Agree\": true"));

// ---------- 參數檔下拉選單 ----------
await Cell("付款方式").Locator("fluent-select").ClickAsync();
var payOptions = await Cell("付款方式").Locator("fluent-option").AllInnerTextsAsync();
Check("參數檔選項來自資料庫 (含代碼)", payOptions.Any(o => o.Contains("2 - 信用卡")) && payOptions.Any(o => o.Contains("4 - 郵政劃撥")), string.Join("|", payOptions));
await Cell("付款方式").Locator("fluent-option", new() { HasText = "2 - 信用卡" }).ClickAsync();
Check("參數檔選取", await ValuesHave("\"PayType\": \"2\""));
await Cell("單位（參數檔）").Locator("fluent-select").ClickAsync();
var unitOptions = await Cell("單位（參數檔）").Locator("fluent-option").AllInnerTextsAsync();
Check("參數檔不顯示已刪除、ShowCode=false 不含代碼", unitOptions.Count == 4 && unitOptions.Contains("台北郵局") && !unitOptions.Any(o => o.Contains("花蓮")), string.Join("|", unitOptions));
await page.Keyboard.PressAsync("Escape");

// ---------- 起訖日期 ----------
var startDate = Cell("查詢期間").Locator("input").Nth(0);
var endDate = Cell("查詢期間").Locator("input").Nth(1);
await page.WaitForTimeoutAsync(400);
await startDate.FillAsync("115/10/12");
await startDate.PressAsync("Tab");
await page.WaitForTimeoutAsync(400);
await endDate.FillAsync("115/10/01");
await endDate.PressAsync("Tab");
Check("起日大於迄日顯示錯誤", await Eventually(() => Cell("查詢期間").GetByText("起日不可大於迄日").IsVisibleAsync()));
await page.WaitForTimeoutAsync(400);
await endDate.FillAsync("116/02/01");
await endDate.PressAsync("Tab");
Check("超過 3 個月顯示錯誤", await Eventually(() => Cell("查詢期間").GetByText("請重新設定").IsVisibleAsync()));
await page.WaitForTimeoutAsync(400);
await endDate.FillAsync("115/12/31");
await endDate.PressAsync("Tab");
Check("區間正確後錯誤消失、值已綁定",
    await Eventually(async () => !await Cell("查詢期間").GetByText("請重新設定").IsVisibleAsync())
    && await ValuesHave("\"StartDate\": \"2026-10-12T00:00:00\"") && await ValuesHave("\"EndDate\": \"2026-12-31T00:00:00\""));

// ---------- 手機、電話 ----------
var mobile = Cell("手機").Locator("input");
await mobile.Nth(0).FocusAsync();
await page.Keyboard.TypeAsync("0912");
Check("手機前 4 碼滿自動跳到後段", await Eventually(() => mobile.Nth(1).EvaluateAsync<bool>("el => el.getRootNode().activeElement === el")));
await page.Keyboard.TypeAsync("34a5x678");
Check("手機只接受數字、組成 0912-345678", await ValuesHave("\"Mobile\": \"0912-345678\""), await GalleryValues());
await mobile.Nth(1).FillAsync("345");
await mobile.Nth(1).PressAsync("Tab");
Check("手機格式錯誤顯示訊息", await Eventually(() => Cell("手機").GetByText("手機號碼格式應為").IsVisibleAsync()));
await mobile.Nth(1).FillAsync("345678");
var tel = Cell("電話").Locator("input");
await tel.Nth(0).FillAsync("02");
await tel.Nth(1).FocusAsync();
await page.Keyboard.TypeAsync("23456789");
Check("電話號碼滿 8 碼自動跳到分機", await Eventually(() => tel.Nth(2).EvaluateAsync<bool>("el => el.getRootNode().activeElement === el")));
await page.Keyboard.TypeAsync("123");
Check("電話組成 02-23456789#123", await ValuesHave("\"Tel\": \"02-23456789#123\""), await GalleryValues());

// ---------- 地址 ----------
var addressSelects = Cell("地址").Locator("fluent-select");
await addressSelects.Nth(0).ClickAsync();
await addressSelects.Nth(0).Locator("fluent-option", new() { HasText = "臺北市" }).ClickAsync();
await addressSelects.Nth(1).ClickAsync();
var districtOptions = await addressSelects.Nth(1).Locator("fluent-option").AllInnerTextsAsync();
Check("選縣市後載入鄉鎮市區", districtOptions.Contains("大安區") && !districtOptions.Contains("板橋區"), string.Join("|", districtOptions));
await addressSelects.Nth(1).Locator("fluent-option", new() { HasText = "大安區" }).ClickAsync();
Check("選鄉鎮市區自動帶出郵遞區號 106", await ValuesHave("\"ZipCode\": \"106\"") && await Cell("地址").GetByText("106").IsVisibleAsync());
await Cell("地址").Locator("fluent-text-field input").FillAsync("忠孝東路一段1號");
Check("完整地址組合", await ValuesHave("\"FullAddress\": \"臺北市大安區忠孝東路一段1號\""), await GalleryValues());
await addressSelects.Nth(0).ClickAsync();
await addressSelects.Nth(0).Locator("fluent-option", new() { HasText = "新北市" }).ClickAsync();
Check("更換縣市清空鄉鎮市區與郵遞區號", await ValuesHave("\"District\": null") && await ValuesHave("\"ZipCode\": null"));
await addressSelects.Nth(1).ClickAsync();
await addressSelects.Nth(1).Locator("fluent-option", new() { HasText = "板橋區" }).ClickAsync();
Check("新北市板橋區郵遞區號 220", await ValuesHave("\"ZipCode\": \"220\""));

// ---------- 最後一欄 Enter → 儲存 ----------
await Cell("地址").Locator("fluent-text-field input").FocusAsync();
await page.Keyboard.PressAsync("Enter");
Check("最後一欄按 Enter 移到儲存按鈕", await Eventually(async () => (await ActiveTag()).Contains("[primary]")), await ActiveTag());
await page.Keyboard.PressAsync("Enter");
Check("在儲存按鈕按 Enter 送出、驗證通過", await ToastHas("驗證通過"), await page.Locator(".base-keyboard-nav").InnerTextAsync());

// ---------- 儲存到 CMSData ----------
string? CmsValue(string pageName, string column) =>
    Sql($"SELECT TOP 1 CONVERT(nvarchar(1024), {column}, 23) FROM CMSData WHERE PageName = N'{pageName}' ORDER BY CreateDate DESC") as string;
int CmsCount(string pageName) => Convert.ToInt32(Sql($"SELECT COUNT(*) FROM CMSData WHERE PageName = N'{pageName}'"));

Check("CMSData 新增 1 筆", await Eventually(async () => { await Task.CompletedTask; return CmsCount("ComponentGallery") == 1; }));
Check("CMSData：帳號存在 SX01", CmsValue("ComponentGallery", "SX01") == "demo", CmsValue("ComponentGallery", "SX01") ?? "null");
Check("CMSData：金額以固定格式存在 SX07", CmsValue("ComponentGallery", "SX07") == "1234567.89", CmsValue("ComponentGallery", "SX07") ?? "null");
Check("CMSData：是否以 Y/N 存在 SX09", CmsValue("ComponentGallery", "SX09") == "Y", CmsValue("ComponentGallery", "SX09") ?? "null");
Check("CMSData：民國日期以西元存在 DA02 (DATE)", CmsValue("ComponentGallery", "DA02") == "2026-10-14", CmsValue("ComponentGallery", "DA02") ?? "null");
Check("CMSData：中文地址", CmsValue("ComponentGallery", "SX18") == "新北市板橋區忠孝東路一段1號", CmsValue("ComponentGallery", "SX18") ?? "null");
Check("CMSData：密碼不儲存", Convert.ToInt32(Sql("SELECT COUNT(*) FROM CMSData WHERE PageName = N'ComponentGallery' AND (SX19 IS NOT NULL OR SX20 IS NOT NULL)")) == 0);
Check("CMSData：建立時間有值、修改時間為空", CmsValue("ComponentGallery", "ModifiedDate") is null && CmsValue("ComponentGallery", "CreateDate") is not null);

var savedGrid = page.Locator("table.base-grid").First;
Check("已儲存清單顯示 1 筆", await Eventually(async () => (await savedGrid.InnerTextAsync()).Contains("demo")));

// 重新整理頁面後仍在 (確實存在資料庫)
await page.ReloadAsync();
await Field("帳號").WaitForAsync();
savedGrid = page.Locator("table.base-grid").First;
Check("重新整理後已儲存清單仍在", await Eventually(async () => (await savedGrid.InnerTextAsync()).Contains("demo")));
Check("重新整理後表單為新增模式", await page.GetByText("新增模式").IsVisibleAsync());

// 載入 → 修改 → 儲存 (更新同一筆)
await Button("載入", savedGrid.Locator("tr", new() { HasText = "demo" })).ClickAsync();
Check("載入後欄位帶出資料", await Eventually(async () => await Field("帳號").InputValueAsync() == "demo"));
Check("載入後顯示千分位金額", await Eventually(async () => await Field("金額").InputValueAsync() == "1,234,567.89"), await Field("金額").InputValueAsync());
Check("載入後民國日期", await Field("日期（民國）").InputValueAsync() == "115/10/14", await Field("日期（民國）").InputValueAsync());
Check("載入後為修改模式", await page.GetByText("修改模式").IsVisibleAsync());
await Field("帳號").FillAsync("demo2");
await Field("帳號").PressAsync("Tab");
await page.WaitForTimeoutAsync(300);
await Button("儲存(Y)").ClickAsync();
Check("修改成功", await ToastHas("已更新 CMSData"));
Check("修改後仍為 1 筆", CmsCount("ComponentGallery") == 1);
Check("CMSData：帳號已更新", await Eventually(async () => { await Task.CompletedTask; return CmsValue("ComponentGallery", "SX01") == "demo2"; }), CmsValue("ComponentGallery", "SX01") ?? "null");
Check("CMSData：修改時間有值", CmsValue("ComponentGallery", "ModifiedDate") is not null);

// 刪除
await Button("刪除", savedGrid.Locator("tr", new() { HasText = "demo2" })).ClickAsync();
var galleryConfirm = Dialog();
await galleryConfirm.Locator("fluent-button").First.WaitForAsync();
await Button("刪除", galleryConfirm).ClickAsync();
Check("刪除後 CMSData 無資料", await Eventually(async () => { await Task.CompletedTask; return CmsCount("ComponentGallery") == 0; }));
Check("刪除後回到新增模式", await Eventually(() => page.GetByText("新增模式").IsVisibleAsync()));

// ---------- 檔案上傳 ----------
var tmpDir = Path.Combine(Path.GetTempPath(), "uitest-upload");
Directory.CreateDirectory(tmpDir);
var goodCsv = Path.Combine(tmpDir, "good.csv");
var badCsv = Path.Combine(tmpDir, "bad.csv");
var txtFile = Path.Combine(tmpDir, "note.txt");
File.WriteAllText(goodCsv, "帳號,電子郵件,姓名\nu1,u1@a.com,甲\nu2,u2@a.com,乙\nu3,u3@a.com,丙\n");
File.WriteAllText(badCsv, "帳號,電子郵件,姓名\nu1,,甲\n");
File.WriteAllText(txtFile, "hello");
var fileInput = page.Locator(".base-upload input[type=file]");
Check("範本下載連結", await page.Locator(".base-upload-template").GetAttributeAsync("href") == "templates/users-sample.csv");
Check("匯入按鈕未選檔前停用", await Button("匯入(I)").IsDisabledAsync());
await fileInput.SetInputFilesAsync(new[] { txtFile });
Check("副檔名不符顯示錯誤", await Eventually(() => page.Locator(".base-upload").GetByText("檔案格式不符").IsVisibleAsync()));
await fileInput.SetInputFilesAsync(new[] { goodCsv });
Check("選檔後列出檔名", await Eventually(() => page.Locator(".base-upload-files").GetByText("good.csv").IsVisibleAsync()));
await Button("匯入(I)").ClickAsync();
Check("匯入成功顯示結果", await Eventually(() => page.Locator(".base-upload-result.success").GetByText("檢查通過，共 3 筆").IsVisibleAsync()));
await fileInput.SetInputFilesAsync(new[] { badCsv });
await Eventually(() => page.Locator(".base-upload-files").GetByText("bad.csv").IsVisibleAsync());
await Button("匯入(I)").ClickAsync();
Check("匯入失敗顯示錯誤列", await Eventually(() => page.Locator(".base-upload-result.error").GetByText("第 2 列").IsVisibleAsync()));
var templateStatus = await page.APIRequest.GetAsync($"{BaseUrl}/templates/users-sample.csv");
Check("範本檔可下載", templateStatus.Status == 200);
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "gallery.png"), FullPage = true });
await Button("處理中示範").ClickAsync();
Check("執行中按鈕自動停用", await Eventually(() => Button("處理中示範").IsDisabledAsync(), 1500));
Check("處理完成後恢復", await ToastHas("處理完成") && await Eventually(async () => !await Button("處理中示範").IsDisabledAsync()));

Console.WriteLine("[7] 寄件登記（範例畫面）");
await page.GetByRole(AriaRole.Link, new() { Name = "寄件登記（範例）" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/demo/shipment");
var sender = page.Locator(".base-field-grid").Nth(0);
var receiver = page.Locator(".base-field-grid").Nth(1);
var mail = page.Locator(".base-field-grid").Nth(2);
await Field("姓名", sender).WaitForAsync();
Check("寄件日期預設為今天", await Field("寄件日期", mail).InputValueAsync() == BaseRoc(DateTime.Today), await Field("寄件日期", mail).InputValueAsync());

await Button("儲存(Y)").ClickAsync();
var formText = await page.Locator(".base-keyboard-nav").InnerTextAsync();
Check("未填資料顯示必填訊息", await Eventually(async () =>
{
    var t = await page.Locator(".base-keyboard-nav").InnerTextAsync();
    return t.Contains("請輸入寄件人姓名") && t.Contains("請輸入收件人手機") && t.Contains("請選擇郵件種類") && t.Contains("請輸入重量");
}), formText);

async Task PickAddressAsync(ILocator scope, string county, string district, string detail)
{
    var selects = Cell("地址", scope).Locator("fluent-select");
    await selects.Nth(0).ClickAsync();
    await selects.Nth(0).Locator("fluent-option", new() { HasText = county }).ClickAsync();
    await selects.Nth(1).ClickAsync();
    await selects.Nth(1).Locator("fluent-option", new() { HasText = district }).ClickAsync();
    await Cell("地址", scope).Locator("fluent-text-field input").FillAsync(detail);
}

async Task TypeInto(ILocator field, string text)
{
    await field.FocusAsync();
    await page.Keyboard.TypeAsync(text);
    await page.Keyboard.PressAsync("Tab");
}

// 寄件人 (先不填手機、電話，檢查跨欄位規則)
await Field("姓名", sender).FillAsync("王小明");
await PickAddressAsync(sender, "臺北市", "大安區", "忠孝東路一段1號");
// 收件人
await Field("姓名", receiver).FillAsync("李大華");
var receiverMobile = Cell("手機", receiver).Locator("input");
await receiverMobile.Nth(0).FocusAsync();
await page.Keyboard.TypeAsync("0922111222");   // 前 4 碼滿自動跳到後段
await PickAddressAsync(receiver, "新北市", "板橋區", "文化路一段100號");
// 郵件資訊
await Cell("郵件種類", mail).Locator("fluent-select").ClickAsync();
await Cell("郵件種類", mail).Locator("fluent-option", new() { HasText = "2 - 快捷郵件" }).ClickAsync();
await Cell("付款方式", mail).Locator("fluent-select").ClickAsync();
await Cell("付款方式", mail).Locator("fluent-option", new() { HasText = "1 - 現金" }).ClickAsync();
await TypeInto(Field("件數", mail), "2");
await TypeInto(Field("重量", mail), "1.2505");   // 小數第 4 位被擋下
await TypeInto(Field("保價金額", mail), "12345");

await Button("儲存(Y)").ClickAsync();
Check("跨欄位規則：寄件人手機、電話至少填一項", await Eventually(() => page.GetByText("寄件人手機、電話至少填寫一項").IsVisibleAsync()));

var senderMobile = Cell("手機", sender).Locator("input");
await senderMobile.Nth(0).FocusAsync();
await page.Keyboard.TypeAsync("0912345678");
await page.Keyboard.PressAsync("Tab");
await page.WaitForTimeoutAsync(300);
await Button("儲存(Y)").ClickAsync();
Check("儲存成功", await ToastHas("第 1 筆寄件已登記"), await page.Locator(".base-keyboard-nav").InnerTextAsync());

var confirm = page.Locator(".confirm-table");
Check("顯示登記內容確認", await Eventually(() => confirm.IsVisibleAsync()));
var confirmText = await confirm.InnerTextAsync();
string Row(string label) => confirmText.Split('\n').FirstOrDefault(l => l.StartsWith(label + "\t"))?.Split('\t').Last().Trim() ?? "";
Check("確認：寄件人手機", Row("寄件人手機") == "0912-345678", Row("寄件人手機"));
Check("確認：寄件人地址含郵遞區號", Row("寄件人地址") == "106 臺北市大安區忠孝東路一段1號", Row("寄件人地址"));
Check("確認：收件人手機", Row("收件人手機") == "0922-111222", Row("收件人手機"));
Check("確認：收件人地址", Row("收件人地址") == "220 新北市板橋區文化路一段100號", Row("收件人地址"));
Check("確認：郵件種類 (參數檔名稱)", Row("郵件種類") == "快捷郵件", Row("郵件種類"));
Check("確認：付款方式", Row("付款方式") == "現金", Row("付款方式"));
Check("確認：件數", Row("件數") == "2 件", Row("件數"));
Check("確認：重量 (小數 3 位)", Row("重量") == "1.25 公斤", Row("重量"));
Check("確認：保價金額千分位", Row("保價金額") == "NT$ 12,345", Row("保價金額"));
Check("確認：寄件日期民國與西元", Row("寄件日期") == $"{BaseRoc(DateTime.Today)}（西元 {DateTime.Today:yyyy/MM/dd}）", Row("寄件日期"));
Check("確認：寄件方式預設臨櫃", Row("寄件方式") == "臨櫃交寄", Row("寄件方式"));
Check("儲存後表單清空", await Eventually(async () => await Field("姓名", sender).InputValueAsync() == ""));
Check("清單 1 筆", await Count() == "1", await Count());
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "shipment.png"), FullPage = true });

// 批次匯入：下載範本後上傳
var template = await page.APIRequest.GetAsync($"{BaseUrl}/templates/shipments-sample.csv");
Check("寄件範本可下載", template.Status == 200);
var templateFile = Path.Combine(Path.GetTempPath(), "pst-e2e-shipments.csv");
await File.WriteAllBytesAsync(templateFile, await template.BodyAsync());
var shipmentUpload = page.Locator(".base-upload input[type=file]");
await shipmentUpload.SetInputFilesAsync(new[] { templateFile });
await Eventually(() => page.Locator(".base-upload-files").GetByText("pst-e2e-shipments.csv").IsVisibleAsync());
await Button("匯入(I)").ClickAsync();
Check("匯入範本 2 筆", await Eventually(() => page.Locator(".base-upload-result.success").GetByText("共匯入 2 筆").IsVisibleAsync()));
Check("清單共 3 筆", await Eventually(async () => await Count() == "3"), await Count());

var badShipments = Path.Combine(Path.GetTempPath(), "pst-e2e-bad.csv");
await File.WriteAllTextAsync(badShipments, "寄件日期(民國),收件人姓名,收件人手機,收件人地址,件數,重量(公斤)\n116/12/01,甲,0912-345678,臺北市,1,1\n116/12/01,乙,0912345678,臺北市,0,1\n");
await shipmentUpload.SetInputFilesAsync(new[] { badShipments });
await Eventually(() => page.Locator(".base-upload-files").GetByText("pst-e2e-bad.csv").IsVisibleAsync());
await Button("匯入(I)").ClickAsync();
Check("匯入檔有錯誤時整批不匯入並標示列號", await Eventually(() => page.Locator(".base-upload-result.error").GetByText("第 3 列").IsVisibleAsync()));
Check("清單仍為 3 筆", await Count() == "3", await Count());

// ---------- 寄件資料存在 CMSData ----------
Check("CMSData：寄件 3 筆 (畫面 1 + 匯入 2)", CmsCount("ShipmentRegister") == 3, CmsCount("ShipmentRegister").ToString());
Check("CMSData：寄件人姓名", Convert.ToInt32(Sql("SELECT COUNT(*) FROM CMSData WHERE PageName = N'ShipmentRegister' AND SX01 = N'王小明' AND SX21 = N'畫面'")) == 1);
Check("CMSData：保價金額 SX17 = 12345、重量 SX16 = 1.25",
    Convert.ToInt32(Sql("SELECT COUNT(*) FROM CMSData WHERE PageName = N'ShipmentRegister' AND SX17 = N'12345' AND SX16 = N'1.25'")) == 1);
Check("CMSData：寄件日期 DA01 為今天",
    Convert.ToInt32(Sql($"SELECT COUNT(*) FROM CMSData WHERE PageName = N'ShipmentRegister' AND SX21 = N'畫面' AND DA01 = '{DateTime.Today:yyyy-MM-dd}'")) == 1);
Check("CMSData：匯入 2 筆標示來源", Convert.ToInt32(Sql("SELECT COUNT(*) FROM CMSData WHERE PageName = N'ShipmentRegister' AND SX21 = N'匯入'")) == 2);

await page.ReloadAsync();
await Field("姓名", page.Locator(".base-field-grid").Nth(0)).WaitForAsync();
Check("重新整理後清單仍為 3 筆", await Eventually(async () => await Count() == "3"), await Count());

var shipmentGrid = page.Locator("table.base-grid");
await Button("刪除", shipmentGrid.Locator("tr", new() { HasText = "李大華" }).First).ClickAsync();
var shipmentConfirm = Dialog();
await shipmentConfirm.Locator("fluent-button").First.WaitForAsync();
await Button("刪除", shipmentConfirm).ClickAsync();
Check("刪除後清單 2 筆", await Eventually(async () => await Count() == "2"), await Count());
Check("刪除後 CMSData 2 筆", CmsCount("ShipmentRegister") == 2);

Console.WriteLine("[8] 行事曆（範例畫面）");
// 以本月 20、22、24 日測試 (任何月份都存在)
var thisMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
var day20 = thisMonth.AddDays(19);
var day22 = thisMonth.AddDays(21);
var day24 = thisMonth.AddDays(23);
string MonthTitle(DateTime m) => $"{new System.Globalization.TaiwanCalendar().GetYear(m)} 年 {m.Month} 月";
ILocator CalDay(DateTime d) => page.Locator($".base-calendar-day[data-date='{d:yyyy-MM-dd}']");
int CalCount() => Convert.ToInt32(Sql("SELECT COUNT(*) FROM CMSData WHERE PageName = N'CalendarEvents'"));
string? CalValue(string title, string column) =>
    Sql($"SELECT TOP 1 CONVERT(nvarchar(1024), {column}, 23) FROM CMSData WHERE PageName = N'CalendarEvents' AND SX01 = N'{title}'") as string;

await page.GetByRole(AriaRole.Link, new() { Name = "行事曆（範例）" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/demo/calendar");
await page.Locator(".base-calendar-title").WaitForAsync();
Check("選單進入行事曆，標題為本月民國年", await Eventually(async () => await page.Locator(".base-calendar-title").InnerTextAsync() == MonthTitle(thisMonth)),
    await page.Locator(".base-calendar-title").InnerTextAsync());
Check("月曆 42 格", await page.Locator(".base-calendar-day").CountAsync() == 42);
Check("admin：麵包屑顯示行事曆程式檔名", await Eventually(async () => await page.Locator(".sys-page-file").InnerTextAsync() == "Components/Pages/Demo/CalendarDemo.razor"));

// 新增單日事件：點日期 → 對話框預帶起日
await CalDay(day20).ClickAsync();
var calDlg = Dialog();
await calDlg.Locator("fluent-button").First.WaitForAsync();
Check("點日期開啟新增對話框", (await calDlg.InnerTextAsync()).Contains("新增事件"));
Check("起日預帶點選的日期", await Field("日期", calDlg).InputValueAsync() == BaseRoc(day20), await Field("日期", calDlg).InputValueAsync());
Check("admin：對話框欄位顯示資料庫欄位 (標題 SX01、日期 DA01、DA02)", await Eventually(async () =>
    await DbInfo("標題", calDlg).InnerTextAsync() == "CMSData：SX01"
    && await DbInfo("日期", calDlg).InnerTextAsync() == "CMSData：DA01、DA02"));
Check("admin：對話框顯示程式檔名", await Eventually(async () =>
    await calDlg.Locator(".base-dev-file").InnerTextAsync() == "Components/Pages/Demo/CalendarEventDialog.razor"));
await Button("儲存(Y)", calDlg).ClickAsync();
Check("未填標題顯示欄位訊息", await Eventually(() => calDlg.GetByText("請輸入標題").IsVisibleAsync()));
await Field("標題", calDlg).FillAsync("E2E 會議");
// 在儲存按鈕上按 Enter 只新增一筆
await calDlg.Locator("fluent-button[data-base-primary]").FocusAsync();
await page.Keyboard.PressAsync("Enter");
Check("新增成功訊息", await ToastHas("已新增"));
await calDlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
Check("CMSData 新增 1 筆 (Enter 不重複新增)", await Eventually(async () => { await Task.CompletedTask; return CalCount() == 1; }), CalCount().ToString());
Check("CMSData：起日 DA01、迄日空白",
    CalValue("E2E 會議", "DA01") == $"{day20:yyyy-MM-dd}" && CalValue("E2E 會議", "DA02") is null);
Check("事件顯示在該日期格", await Eventually(async () => (await CalDay(day20).InnerTextAsync()).Contains("E2E 會議")));

// 新增多日事件
await CalDay(day22).ClickAsync();
calDlg = Dialog();
await Field("標題", calDlg).FillAsync("E2E 訓練");
var endInput = Cell("日期", calDlg).Locator("input").Nth(1);
await endInput.FillAsync(BaseRoc(day24));
await endInput.PressAsync("Tab");
await Button("儲存(Y)", calDlg).ClickAsync();
await calDlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
Check("CMSData：多日事件迄日 DA02", await Eventually(async () => { await Task.CompletedTask; return CalValue("E2E 訓練", "DA02") == $"{day24:yyyy-MM-dd}"; }),
    CalValue("E2E 訓練", "DA02") ?? "null");
Check("多日事件在起訖每一天都顯示", await Eventually(async () =>
    (await CalDay(day22).InnerTextAsync()).Contains("E2E 訓練")
    && (await CalDay(day22.AddDays(1)).InnerTextAsync()).Contains("E2E 訓練")
    && (await CalDay(day24).InnerTextAsync()).Contains("E2E 訓練")
    && !(await CalDay(day24.AddDays(1)).InnerTextAsync()).Contains("E2E 訓練")));
await page.ScreenshotAsync(new() { Path = Path.Combine(shotDir, "calendar.png"), FullPage = true });

// 點事件修改 (不會觸發點日期的新增)
await CalDay(day20).Locator(".base-calendar-event", new() { HasText = "E2E 會議" }).ClickAsync();
calDlg = Dialog();
await calDlg.Locator("fluent-button").First.WaitForAsync();
Check("點事件開啟修改對話框", (await calDlg.InnerTextAsync()).Contains("修改事件"));
Check("修改對話框帶入原標題", await Eventually(async () => await Field("標題", calDlg).InputValueAsync() == "E2E 會議"));
await Field("標題", calDlg).FillAsync("E2E 會議改");
await Button("儲存(Y)", calDlg).ClickAsync();
Check("修改成功訊息", await ToastHas("已更新"));
await calDlg.WaitForAsync(new() { State = WaitForSelectorState.Detached });
Check("修改後仍為 2 筆、標題已更新、修改時間有值", await Eventually(async () =>
{
    await Task.CompletedTask;
    return CalCount() == 2 && CalValue("E2E 會議改", "ModifiedDate") is not null;
}), CalCount().ToString());
Check("月曆顯示新標題", await Eventually(async () => (await CalDay(day20).InnerTextAsync()).Contains("E2E 會議改")));

// 本月事件清單：刪除
var calGrid = page.Locator("table.base-grid");
Check("本月事件清單 2 筆", await Eventually(async () => await Count() == "2"), await Count());
await Button("刪除", calGrid.Locator("tr", new() { HasText = "E2E 訓練" })).ClickAsync();
var calConfirm = Dialog();
await calConfirm.Locator("fluent-button").First.WaitForAsync();
await Button("刪除", calConfirm).ClickAsync();
Check("刪除後 CMSData 1 筆", await Eventually(async () => { await Task.CompletedTask; return CalCount() == 1; }), CalCount().ToString());
Check("刪除後月曆不再顯示", await Eventually(async () => !(await CalDay(day22.AddDays(1)).InnerTextAsync()).Contains("E2E 訓練")));

// 換月
await page.Locator(".base-calendar-next").ClickAsync();
Check("下個月標題正確", await Eventually(async () => await page.Locator(".base-calendar-title").InnerTextAsync() == MonthTitle(thisMonth.AddMonths(1))));
Check("下個月清單無事件", await Eventually(async () => await Count() == "0"), await Count());
await page.Locator(".base-calendar-today-button").ClickAsync();
Check("按今天回到本月", await Eventually(async () => await page.Locator(".base-calendar-title").InnerTextAsync() == MonthTitle(thisMonth)));

// 底層元件展示頁的行事曆區塊
await page.GotoAsync($"{BaseUrl}/dev/components");
Check("元件展示頁有行事曆 (42 格、範例事件)", await Eventually(async () =>
    await page.Locator(".base-calendar-day").CountAsync() == 42
    && (await page.Locator(".base-calendar").InnerTextAsync()).Contains("教育訓練")));


Console.WriteLine("[9] 選單與登出");
await page.GetByRole(AriaRole.Link, new() { Name = "首頁" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/");
Check("首頁顯示今日收件看板", await Eventually(async () => (await page.Locator(".sys-main").InnerTextAsync()).Contains("今日收件")));
Check("選單反白目前頁面", await Eventually(async () => await page.Locator(".tree-leaf a.active").InnerTextAsync() == "首頁"));
await page.GetByRole(AriaRole.Button, new() { Name = "登出" }).ClickAsync();
await page.WaitForURLAsync($"{BaseUrl}/Account/Login");
Check("登出後回到登入頁", page.Url == $"{BaseUrl}/Account/Login");
await page.GotoAsync($"{BaseUrl}/users");
Check("登出後無法進入 /users", page.Url.Contains("/Account/Login"), page.Url);

Console.WriteLine("[10] 沒有角色的使用者、一般使用者看不到開發資訊");
async Task LoginUser1Async()
{
    await page.Locator("input[autocomplete=username]").FillAsync("user1");
    await page.Locator("input[type=password]").FillAsync("admin123");
    await page.GetByRole(AriaRole.Button, new() { Name = "登入(L)" }).ClickAsync();
}
await LoginUser1Async();
await page.Locator(".msg-error").WaitForAsync();
Check("沒有角色的使用者不可使用使用者維護", (await page.Locator(".msg-error").InnerTextAsync()).Contains("沒有使用此功能的權限"), page.Url);
await page.GotoAsync(BaseUrl);
Check("首頁提示尚未設定角色", await Eventually(async () => (await page.Locator(".sys-main").InnerTextAsync()).Contains("尚未設定角色")));
Check("選單只有首頁", await page.Locator(".tree-leaf").CountAsync() == 1);
// 設為系統管理員後重新登入：帳號不是 admin，仍看不到開發資訊
Sql("INSERT INTO USER_ROLE (USER_ID, ROLE_CODE) SELECT UserId, 'Admin' FROM Users WHERE Username = 'user1'");
await page.GetByRole(AriaRole.Button, new() { Name = "登出" }).ClickAsync();
await page.GotoAsync($"{BaseUrl}/users");
await LoginUser1Async();
await page.WaitForURLAsync($"{BaseUrl}/users");
await Field("帳號").WaitForAsync();
await page.WaitForTimeoutAsync(800);
Check("user1：查詢欄位不顯示資料庫欄位", await page.Locator(".base-field-dbinfo").CountAsync() == 0);
Check("user1：麵包屑不顯示程式檔名", await page.Locator(".sys-page-file").CountAsync() == 0);
Check("user1：清單是預設順序 (欄位設定依帳號各自記住)", await Eventually(async () => (await HeaderTitles())[0] == "帳號") && await SavedGrid("users:user1") is null,
    string.Join(",", await HeaderTitles()));
await page.GotoAsync($"{BaseUrl}/demo/calendar");
await CalDay(day20).ClickAsync();
var userDlg = Dialog();
await userDlg.Locator("fluent-button").First.WaitForAsync();
await page.WaitForTimeoutAsync(800);
Check("user1：對話框不顯示資料庫欄位與程式檔名",
    await userDlg.Locator(".base-field-dbinfo").CountAsync() == 0 && await userDlg.Locator(".base-dev-file").CountAsync() == 0);
await Button("取消(N)", userDlg).ClickAsync();

Console.WriteLine("[11] 沒有權限");
await page.GotoAsync($"{BaseUrl}/Account/AccessDenied");
Check("沒有權限頁面顯示訊息，不導回登入頁", page.Url.EndsWith("/Account/AccessDenied")
    && (await page.Locator(".msg-error").InnerTextAsync()).Contains("沒有使用此功能的權限"), page.Url);

Console.WriteLine($"== 通過 {pass}，失敗 {fail} ==");
return fail == 0 ? 0 : 1;

// 民國年日期 (與 BaseDateFormat.ToRoc 相同格式)
static string BaseRoc(DateTime date) =>
    $"{new System.Globalization.TaiwanCalendar().GetYear(date):000}/{date:MM/dd}";
