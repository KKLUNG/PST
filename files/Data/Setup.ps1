<#
.SYNOPSIS
    建立或更新系統資料庫 (一般使用者用：雙擊「建立資料庫.cmd」即可)

.DESCRIPTION
    自動讀取 files\appsettings.json 的連線字串 (ConnectionStrings:DefaultConnection)，
    伺服器、資料庫名稱、帳號密碼都由設定檔決定，不需要修改任何名稱。
    找不到 appsettings.json 時使用本機 LocalDB 的 BlazorUserManagement。

    選項：
      1. 建立或更新 (建議)：資料表不存在才建立、資料不存在才新增，不會刪除任何資料
      2. 刪除後重建：資料庫的資料會全部消失，需輸入資料庫名稱確認

    需求：sqlcmd (SQL Server 命令列工具)

.EXAMPLE
    .\Setup.ps1                       # 互動選單
    .\Setup.ps1 -Mode Update          # 不詢問，直接建立或更新
    .\Setup.ps1 -ConfigPath D:\app\appsettings.json
#>
param(
    # 設定檔位置 (預設 files\appsettings.json)
    [string]$ConfigPath = (Join-Path $PSScriptRoot "..\appsettings.json"),
    # 執行方式：空白 = 顯示選單；Update = 建立或更新；Reset = 刪除後重建 (仍需輸入資料庫名稱確認)
    [ValidateSet("", "Update", "Reset")]
    [string]$Mode = "",
    # 結束時不等待按鍵 (由其他程式呼叫時使用)
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Pause-End([int]$code) {
    if (-not $NoPause) {
        Write-Host ""
        Read-Host "按 Enter 結束" | Out-Null
    }
    exit $code
}

Write-Host "==========================================" -ForegroundColor Cyan
Write-Host "  建立系統資料庫" -ForegroundColor Cyan
Write-Host "==========================================" -ForegroundColor Cyan

# 1. 檢查 sqlcmd
if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) {
    Write-Host "找不到 sqlcmd，請先安裝 SQL Server 命令列工具 (SQL Server Management Studio 或 sqlcmd 皆可)。" -ForegroundColor Red
    Pause-End 1
}

# 2. 讀取連線字串
$server = "(localdb)\MSSQLLocalDB"
$database = "BlazorUserManagement"
$user = ""
$password = ""
$source = "預設值 (找不到 appsettings.json)"

$configFull = [IO.Path]::GetFullPath($ConfigPath)
if (Test-Path $configFull) {
    try {
        $config = Get-Content $configFull -Raw -Encoding UTF8 | ConvertFrom-Json
        $connectionString = $config.ConnectionStrings.DefaultConnection
        if ([string]::IsNullOrWhiteSpace($connectionString)) { throw "沒有 ConnectionStrings:DefaultConnection" }
        $builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder $connectionString
        $server = $builder.DataSource
        $database = $builder.InitialCatalog
        if (-not $builder.IntegratedSecurity) {
            $user = $builder.UserID
            $password = $builder.Password
        }
        $source = $configFull
    }
    catch {
        Write-Host "設定檔讀取失敗：$($_.Exception.Message)" -ForegroundColor Red
        Write-Host "請確認 $configFull 的 ConnectionStrings:DefaultConnection 是否正確。" -ForegroundColor Red
        Pause-End 1
    }
}

if ([string]::IsNullOrWhiteSpace($database)) {
    Write-Host "連線字串沒有指定資料庫名稱 (Database=...)。" -ForegroundColor Red
    Pause-End 1
}
if ($user -like "YOUR_*" -or $password -like "YOUR_*") {
    Write-Host "appsettings.json 的帳號密碼還是範本內容 (YOUR_USER_ID / YOUR_PASSWORD)，請先填入實際帳號密碼。" -ForegroundColor Red
    Pause-End 1
}

Write-Host ""
Write-Host "設定來源：$source"
Write-Host "伺服器　：$server"
Write-Host "資料庫　：$database"
Write-Host "登入方式：$(if ($user) { "SQL 帳號 $user" } else { "Windows 驗證" })"
Write-Host ""

# 3. 選擇執行方式
if (-not $Mode) {
    Write-Host "請選擇："
    Write-Host "  1. 建立或更新 (建議；不會刪除任何資料)"
    Write-Host "  2. 刪除後重建 (資料會全部消失)"
    Write-Host "  Q. 離開"
    switch ((Read-Host "輸入選項").Trim().ToUpperInvariant()) {
        "1" { $Mode = "Update" }
        "2" { $Mode = "Reset" }
        default { Write-Host "已取消。"; Pause-End 0 }
    }
}

$reset = $Mode -eq "Reset"
if ($reset) {
    Write-Host ""
    Write-Host "注意：資料庫 $database (伺服器 $server) 的資料會全部刪除且無法復原！" -ForegroundColor Yellow
    if ((Read-Host "確定要刪除後重建，請輸入資料庫名稱 $database").Trim() -cne $database) {
        Write-Host "輸入不符，已取消。"
        Pause-End 0
    }
}

# 4. 執行 RunAll.ps1
Write-Host ""
try {
    $arguments = @{ Server = $server; Database = $database }
    if ($user) { $arguments.User = $user; $arguments.Password = $password }
    if ($reset) { $arguments.Reset = $true }
    & (Join-Path $PSScriptRoot "RunAll.ps1") @arguments
    Write-Host ""
    Write-Host "完成：資料庫 $database 已$(if ($reset) { "重建" } else { "建立或更新" })。" -ForegroundColor Green
    Write-Host "測試帳號：admin / admin123、user1 / admin123"
    Pause-End 0
}
catch {
    Write-Host ""
    Write-Host "失敗：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host "請確認伺服器可以連線、帳號有建立資料庫的權限。"
    Pause-End 1
}
