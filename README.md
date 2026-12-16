# 到府收件預約派工系統

郵局的到府收件預約派工系統（試作版），以 **.NET 8 Blazor** 與共用底層元件庫 `BaseComponents` 製作。需求多為推測，待郵局確認的項目見 [架構分析第 8 節](docs/01-架構分析.md#8-待確認事項)。

| 資料夾 | 內容 | 說明文件 |
|--------|------|----------|
| `BaseComponents/` | 共用底層元件庫（文字方框、下拉選單、數字千分位、民國年日期、起訖日期、手機、電話、地址、檔案上傳、查詢區、清單、表單對話框…） | [BaseComponents/README.md](BaseComponents/README.md) |
| `files/` | 到府收件預約派工系統；另保留底層元件的範例畫面 | [files/README.md](files/README.md) |
| `tests/` | 單元測試、瀏覽器端對端測試 | 見下方「測試」 |
| `docs/` | 到府收件預約派工系統的設計文件 | [架構分析](docs/01-架構分析.md)、[資料庫分析](docs/02-資料庫分析.md)、[郵局與轄區資料](docs/03-郵局與轄區資料.md) |
| `PST.sln` | 方案檔（以 Visual Studio 開啟） | |

## 分支

`main` 只放共用底層，作為每個專案的起點；各專案在自己的分支開發。

| 分支 | 內容 |
|---|---|
| `main` | 共用底層與範例系統。底層沒有更新時不變動 |
| `pickup` | 到府收件預約派工系統 |
| `razor-pages` | 舊的 Razor Pages 版本 |

- 修改 `BaseComponents/` 或 `tests/BaseComponents.Tests/` 時，先提交到 `main`，再把 `main` 合併到專案分支。
- 專案的程式、資料表、文件，以及對 `files/` 的調整，只放在專案分支。
- 只能從 `main` 合併到專案分支，不可反向合併。
- 開始其他專案時，從 `main` 建立新分支。

## 試跑

使用本機 LocalDB 的 `PST_Pickup` 資料庫，**不會使用 `appsettings.json` 的連線**。

1. 建立試跑資料庫（可重複執行；加上 `-Reset` 會刪除重建，回到最初的資料）：

   ```powershell
   .\files\Data\RunAll.ps1 -Database PST_Pickup -Demo
   ```

2. 以 Visual Studio 開啟 `PST.sln`，啟動設定檔選「到府收件（本機試跑）」後按 F5，網址為 http://localhost:61480
3. 用下列帳號登入，密碼都是 `admin123`：

| 帳號 | 角色 | 所屬單位 | 可試的功能 |
|---|---|---|---|
| `clerk1` | 受理人員 | 木柵郵局郵務股 | 登記、修改、取消、EZPost 匯入 |
| `disp1` | 派工人員 | 木柵郵局郵務股 | 派工、改派、改期、列印清單、行事曆 |
| `cour1`、`cour2`、`cour3` | 收件人員 | 木柵郵局郵務股 | 查看自己的清單、登錄結果 |
| `taipei1` | 派工人員 | 臺北郵局（責任局） | 查看底下所有單位的預約 |
| `admin` | 系統管理員 | | 以上全部，加上郵局轄區、時段假日、使用者 |

試跑資料以建立當天為「今天」。隔天以後要重新試跑，請加上 `-Reset` 重建。

建議順序：`clerk1` 登記 → `disp1` 派工並列印 → `cour1` 登錄結果 → `disp1` 改期未收成的預約。

試跑資料的人名、電話、地址都是虛構的；郵局名稱與轄區來自中華郵政公開資料。

## 連線到自己的資料庫

1. 設定連線字串：複製 `files/appsettings.sample.json` 為 `appsettings.json` 並填入帳號密碼
2. 建立資料庫：雙擊 `files/Data/建立資料庫.cmd`，選「1. 建立或更新」（不會刪除任何資料）。本系統需要新的資料表與欄位，**既有資料庫也要先執行這一步，否則無法登入**
3. 以 Visual Studio 開啟 `PST.sln`，將 `BlazorUserManagement` 設為啟動專案後按 F5
4. 以 `admin` / `admin123` 登入

詳細步驟見 [files/README.md](files/README.md)。

## 測試

修改程式後執行測試，確認沒有「改 A 錯 B」。

| 測試 | 內容 | 執行方式 | 需求 |
|------|------|----------|------|
| 單元測試 | 元件與規則（數字格式、民國年、日期區間、電話、上傳、快速鍵…）、表單驗證、服務層、CSV 匯入、預約的狀態轉換與權限範圍 | `dotnet test PST.sln` | 無（使用記憶體資料庫） |
| 瀏覽器端對端測試 | 以 Edge 實際操作所有畫面（登入、查詢、新增、編輯、刪除、清單拖拉欄寬與順序、元件展示、寄件登記、匯入、沒有權限），以及各角色的到府收件流程，並查詢資料庫確認結果 | `.\tests\run-e2e.ps1` | SQL Server LocalDB、sqlcmd、Edge |

- **單元測試**：幾秒內完成，每次修改都可以執行；推送到 GitHub 時也會自動執行（`.github/workflows/unit-tests.yml`）。
- **瀏覽器端對端測試**：約 2 分鐘（只測到府收件流程可加上 `-PickupOnly`），會刪除重建 **LocalDB** 中的測試專用資料庫 `BlazorUserManagement_E2E`（不影響 `BlazorUserManagement` 與遠端資料庫），建議在大改版或發布前執行。截圖存於 `%TEMP%\pst-e2e-shots`。
- 執行測試前請先停止 Visual Studio 中執行的系統，避免檔案被鎖定而無法建置。
