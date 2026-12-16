# 到府收件預約派工系統（Blazor）

以 .NET 8 Blazor 製作，畫面全部使用共用底層元件庫 [BaseComponents](../BaseComponents/README.md) 組成。到府收件的流程、角色與畫面見 [架構分析](../docs/01-架構分析.md)，試跑方式與帳號見 [README](../README.md#試跑)。

## 功能

| 頁面 | 網址 | 說明 |
|------|------|------|
| 登入 | `/Account/Login` | 帳號密碼登入（Cookie 驗證），未登入時進入任何頁面都會導向此頁 |
| 沒有權限 | `/Account/AccessDenied` | 已登入但開啟沒有權限的功能時顯示（不導回登入頁，避免循環） |
| 首頁 | `/` | 依角色顯示今日收件筆數、待處理項目、近期預約 |
| 到府收件 | `/pickup/...` | 預約管理、EZPost 匯入、派工作業、收件行事曆、收件清單、結果登錄、郵局與轄區、時段與假日 |
| 使用者維護 | `/users` | 依帳號、電子郵件、姓名、狀態、所屬單位、角色查詢；新增、編輯（對話框）、刪除（確認視窗）。限系統管理員 |
| 寄件登記（範例畫面） | `/demo/shipment` | 使用所有底層元件的完整輸入畫面：寄件人、收件人、郵件資訊、批次匯入；儲存後顯示「登記內容確認」供核對輸入結果（資料存在 CMSData） |
| 行事曆（範例畫面） | `/demo/calendar` | 以 BaseCalendar 顯示月曆：點日期新增事件、點事件修改，下方列出本月事件可編輯、刪除（資料存在 CMSData） |
| 底層元件展示 | `/dev/components` | 所有基礎元件的外觀、用法與鍵盤操作示範；可儲存、載入、修改、刪除（資料存在 CMSData） |

規則：不可刪除或停用目前登入的帳號，也不可移除最後一位系統管理員；有預約或派工紀錄的使用者只能停用；角色或單位變更後，該使用者重新登入才會生效；編輯時密碼留空則維持原密碼；帳號建立後不可修改。

快速鍵：查詢 `Alt+Y`、重設 `Alt+C`、新增 `Alt+A`、儲存 `Alt+Y`、取消 `Alt+N`、登入 `Alt+L`。欄位中按 Enter 跳到下一欄（詳見 BaseComponents 說明）。

清單（使用者維護、寄件登記、行事曆、元件展示）可像 Excel 一樣調整：
- 拖拉表頭右側邊界調整欄寬：右邊相鄰欄跟著縮放，清單總寬固定填滿畫面（右邊界不動）。
- 拖拉表頭調整欄位順序；「操作」欄固定在最後。
- 調整結果記在瀏覽器（localStorage），重新整理後仍保留；換電腦或換瀏覽器時為預設值。
  - 使用者維護依帳號分開記住。
- 按工具列的「重設欄位」回到預設。

## 執行前需要安裝

- .NET 8 SDK
- SQL Server 2016 SP1 以上（或 LocalDB）
- `sqlcmd`（SQL Server 命令列工具，建立資料庫用；也可以改用 SQL Server Management Studio 開啟腳本執行）

## 執行步驟

### 1. 設定連線字串

`appsettings.json` 含資料庫帳號密碼，**不納入版本控制**。第一次使用時：

```powershell
Copy-Item appsettings.sample.json appsettings.json
```

再將 `appsettings.json` 中的 `YOUR_USER_ID`、`YOUR_PASSWORD` 改為實際帳號密碼。

### 2. 建立資料庫

雙擊 `Data\建立資料庫.cmd`：自動讀取 `appsettings.json` 的連線字串（伺服器、資料庫名稱、帳號密碼），依序執行 `CreateDatabase.sql`、`CreateCommonTables.sql`、`CreatePickupTables.sql`、`CreatePickupOffices.sql`。

| 選項 | 說明 |
|------|------|
| 1. 建立或更新（建議） | 資料庫、資料表不存在才建立，資料不存在才新增，**不會刪除任何資料**；已有資料庫的環境也可以執行（例如補上新增的資料表） |
| 2. 刪除後重建 | 資料庫的資料**全部消失**，需輸入資料庫名稱確認 |

- 測試帳號（admin、user1、user2）只在使用者資料表沒有任何資料時建立；正式環境刪除後，再執行「建立或更新」也不會被加回。
- 也可以用 SQL Server Management Studio 依上述順序開啟 `Data` 資料夾的四個腳本執行；資料庫名稱不是 `BlazorUserManagement` 時，請先取代腳本中的名稱。
- 不經設定檔、直接指定伺服器：

  ```powershell
  .\Data\RunAll.ps1 -Server 伺服器名稱 -Database BlazorUserManagement -User 帳號 -Password 密碼
  ```

> 共用資料表：參數檔 `Parameters`、地址 `AddressAreas`、測試資料暫存表 `CMSData`（含範例資料）。
> 行政區、郵局、轄區與假日由 `CreatePickupOffices.sql` 匯入，來源見 [郵局與轄區資料](../docs/03-郵局與轄區資料.md)。

### 3. 執行

以 Visual Studio 開啟上一層的 `PST.sln`，將 `BlazorUserManagement` 設為啟動專案後按 `F5`；或：

```powershell
dotnet run --project BlazorUserManagement.csproj
```

### 4. 登入

| 帳號 | 密碼 |
|------|------|
| admin | admin123 |
| user1 | admin123 |
| user2 | admin123 |

`admin` 為系統管理員；`user1`、`user2` 沒有角色，登入後要由 admin 設定角色才能使用功能。

> 正式環境請刪除或修改測試帳號。

## 目錄結構

```
PST/
├─ PST.sln                       方案檔（元件庫 + 本系統）
├─ BaseComponents/               共用底層元件庫（說明見其 README.md）
└─ files/                        本系統
   ├─ Components/
   │  ├─ App.razor               HTML 外框、轉譯模式設定
   │  ├─ Routes.razor            路由與登入檢查
   │  ├─ Layout/                 MainLayout（頁首、麵包屑、選單）、NavMenu、LoginLayout
   │  └─ Pages/
   │     ├─ Account/Login.razor  登入頁（靜態轉譯）；AccessDenied.razor 沒有權限
   │     ├─ Pickup/              到府收件的頁面與對話框，共用基底 PickupPage.cs
   │     ├─ Users/UserList.razor       使用者維護（查詢、清單、刪除）
   │     ├─ Users/UserEditDialog.razor 新增／編輯對話框
   │     ├─ Demo/ShipmentRegister.razor 寄件登記（範例畫面）
   │     ├─ Demo/CalendarDemo.razor  行事曆（範例畫面），事件對話框 CalendarEventDialog.razor
   │     ├─ Dev/ComponentGallery.razor 底層元件展示
   │     ├─ Home.razor           首頁
   │     └─ Error.razor          錯誤頁
   ├─ Data/                      實體、DbContext、Cms/（CMSData 存取）、Pickup/（到府收件實體）
   │                             建立資料庫.cmd（雙擊建立資料庫）、Setup.ps1、RunAll.ps1、CreateDatabase.sql、CreateCommonTables.sql（參數檔、地址、CMSData）、CreatePickup*.sql（到府收件）
   ├─ Services/                  AuthService（登入驗證）、UserService（使用者 CRUD）、CommonDataService（參數檔、地址資料，供底層元件使用）、DevInfoService（admin 開發資訊）、Pickup/（到府收件服務與規則）
   ├─ wwwroot/app.css            版面樣式（元件樣式在 BaseComponents）
   ├─ wwwroot/pickup.css、pickup.js  到府收件的樣式、列印
   ├─ Models/                    ShipmentForm（寄件登記）、ComponentDemoForm（元件展示）、CalendarEventForm（行事曆事件）
   ├─ wwwroot/templates/         匯入範本檔（users-sample.csv、shipments-sample.csv、ezpost-sample.csv）
   ├─ Program.cs                 啟動設定、服務註冊、登出端點
   └─ appsettings.sample.json    設定檔範本（不含帳密）
```

## 新增一個功能頁

1. 在 `Components/Pages/` 新增 `.razor`，加上 `@page "/網址"` 與 `@attribute [Authorize]`。
2. 用 `<SectionContent SectionName="breadcrumb">` 設定麵包屑。
3. 以 `BaseQueryPanel`、`BaseDataGrid`、`BaseFormDialog` 等底層元件組成畫面（可參考 `Users/`）。
4. 在 `Components/Layout/NavMenu.razor` 加入選單連結。

## 測試資料暫存表 CMSData

各畫面共用的測試資料表，以 `PageName` 區分是哪個畫面的資料（由 `CreateCommonTables.sql` 建立）。
目前「底層元件展示」（`ComponentGallery`）、「寄件登記」（`ShipmentRegister`）與「行事曆」（`CalendarEvents`）的資料都存在這裡。

| 欄位 | 型別 | 用途 |
|------|------|------|
| `PKey` | UNIQUEIDENTIFIER | 主鍵（循序 GUID） |
| `PageName` | NVARCHAR(256) | 畫面名稱 |
| `SH01`–`SH06` | NVARCHAR(MAX) | 長文字（備註、說明） |
| `SX01`–`SX64` | NVARCHAR(1024) | 一般文字；數字、是否也以文字存放 |
| `DE01`–`DE08` | DATETIME | 日期時間 |
| `DA01`–`DA08` | DATE | 日期（不含時間） |
| `CreateDate` | DATETIME | 建立時間 |
| `ModifiedDate` | DATETIME | 修改時間（未修改為 NULL） |

存放規則（由 `Data/Cms/CmsMapper.cs` 轉換，不受系統語系影響）：

| 資料 | 存在 SX 的格式 |
|------|----------------|
| 數字 | `1234567.89`（無千分位、小數點為「.」、去除尾端 0） |
| 是否 | `Y` / `N` |
| 日期時間 | `2026-10-13 14:05:06` |

### 新畫面使用 CMSData

1. 表單模型的屬性標註對應欄位，並定義畫面名稱：

   ```csharp
   public class MyForm
   {
       public const string CmsPageName = "MyPage";

       [CmsColumn("SX01")] public string? Name { get; set; }
       [CmsColumn("SX02")] public decimal? Amount { get; set; }
       [CmsColumn("DA01")] public DateTime? StartDate { get; set; }
       [CmsColumn("SH01")] public string? Remark { get; set; }
   }
   ```

2. 頁面注入 `CmsDataService` 存取：

   ```csharp
   var pkey = await CmsData.SaveAsync(MyForm.CmsPageName, form);          // 新增
   await CmsData.SaveAsync(MyForm.CmsPageName, form, pkey);              // 修改
   var list = await CmsData.ListAsync<MyForm>(MyForm.CmsPageName);       // 清單
   var record = await CmsData.GetAsync<MyForm>(pkey);                    // 讀取一筆
   await CmsData.DeleteAsync(pkey);                                      // 刪除
   await CmsData.AddRangeAsync(MyForm.CmsPageName, forms);               // 一次新增多筆
   ```

3. 在 `tests/BlazorUserManagement.Tests/CmsTests.cs` 的 `CmsFormMappingTests` 加上對應檢查。
   欄位名稱打錯、同一欄位對應兩個屬性、日期欄位對應到非日期屬性時，測試會失敗。

## 開發資訊（admin 帳號）

以 **admin** 帳號登入時，畫面會自動顯示開發用的對照資訊，一般使用者看不到：

| 位置 | 顯示內容 | 範例 |
|------|----------|------|
| 欄位標籤下方 | 該欄位存在資料庫的哪個欄位 | `CMSData：SX01`、`Users：Username`、`CMSData：DA01、DA02` |
| 麵包屑右側 | 目前畫面的程式檔名 | `Components/Pages/Demo/CalendarDemo.razor` |
| 對話框按鈕下方 | 對話框的程式檔名 | `Components/Pages/Demo/CalendarEventDialog.razor` |

- 欄位對應依序判斷：表單屬性的 `[CmsColumn]`（CMSData）→ `[BaseDbColumn]`（例如 `UserQuery`、`UserCreateEditRequest`）→ EF 資料表實體；都沒有時顯示「未對應資料庫」。
- 要改由其他帳號或角色判斷，修改 `Services/DevInfoService.cs` 的 `IsEnabledAsync`。

## 自訂

- **公司名稱／Logo**：`Components/Layout/MainLayout.razor` 與 `LoginLayout.razor` 中的 `公司名稱`
- **版面配色**：`wwwroot/app.css` 開頭的色彩變數；元件配色見 BaseComponents 說明

## 備註

- 登入頁採靜態伺服器端轉譯，才能在回應中寫入登入 Cookie，因此使用 Blazor 內建的 `InputText` 而非 Fluent UI 元件；其餘頁面為互動式伺服器端。
- `AuthService` 仍保留產生 JWT 的程式碼，目前登入改用 Cookie，JWT 未被使用。
- Razor Pages 版本保留於 git 的 `razor-pages` 分支。
