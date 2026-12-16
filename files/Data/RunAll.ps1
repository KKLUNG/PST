<#
.SYNOPSIS
    建立 (或更新) 系統資料庫：依序執行下列腳本

.DESCRIPTION
    CreateDatabase.sql        建立資料庫、使用者資料表 Users (測試帳號 admin / admin123)、檢視表、預存程序
    CreateCommonTables.sql    參數檔、地址、測試資料暫存表 CMSData
    CreatePickupTables.sql    到府收件預約派工的資料表、角色、時段
    CreatePickupOffices.sql   行政區、郵局、轄區、假日 (由官方公開資料產生)
    CreatePickupDemoData.sql  試跑用帳號與預約，只有加上 -Demo 才執行 (請勿用於正式環境)

    所有腳本都可重複執行 (不存在才建立、資料不存在才新增)，不會刪除既有資料。
    腳本中的資料庫名稱 BlazorUserManagement 會換成 -Database 指定的名稱後執行 (不修改原始檔)。
    需求：sqlcmd (SQL Server 命令列工具)

.EXAMPLE
    .\RunAll.ps1
    .\RunAll.ps1 -Server 192.168.1.10 -Database BlazorUserManagement -User sa -Password ****
    .\RunAll.ps1 -Database PST_Pickup -Demo                   # 建立試跑用資料庫
    .\RunAll.ps1 -Database BlazorUserManagement_E2E -Reset    # 先刪除再重建資料庫 (資料會全部消失)
#>
param(
    # SQL Server 伺服器
    [string]$Server = "(localdb)\MSSQLLocalDB",
    # 資料庫名稱
    [string]$Database = "BlazorUserManagement",
    # SQL 驗證帳號 (空白則使用 Windows 驗證)
    [string]$User = "",
    [string]$Password = "",
    # 先刪除既有資料庫再重建
    [switch]$Reset,
    # 加入試跑用帳號與預約 (請勿用於正式環境)
    [switch]$Demo
)

$ErrorActionPreference = "Stop"

if ($Database -notmatch '^[A-Za-z0-9_]+$') { throw "資料庫名稱只可使用英數字與底線：$Database" }

$auth = @(if ($User) { "-U", $User, "-P", $Password } else { "-E" })

function Invoke-Sql([string[]]$arguments, [string]$title) {
    & sqlcmd -S $Server @auth -C -I -b -f 65001 @arguments
    if ($LASTEXITCODE -ne 0) { throw "$title 執行失敗 (sqlcmd 結束代碼 $LASTEXITCODE)" }
}

if ($Reset) {
    Write-Host "== 刪除資料庫 $Database ==" -ForegroundColor Yellow
    Invoke-Sql @("-Q", "IF DB_ID(N'$Database') IS NOT NULL BEGIN ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$Database]; END") "刪除資料庫"
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("pst-db-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $names = @("CreateDatabase.sql", "CreateCommonTables.sql", "CreatePickupTables.sql", "CreatePickupOffices.sql")
    if ($Demo) { $names += "CreatePickupDemoData.sql" }
    foreach ($name in $names) {
        Write-Host "== $name ==" -ForegroundColor Cyan
        # 換成指定的資料庫名稱 (只取代完整的名稱)
        $sql = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $name), [Text.Encoding]::UTF8)
        $sql = [regex]::Replace($sql, '\bBlazorUserManagement\b', $Database)
        $script = Join-Path $work $name
        [IO.File]::WriteAllText($script, $sql, (New-Object System.Text.UTF8Encoding $false))
        Invoke-Sql @("-i", $script) $name
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host "== 資料庫 $Database 建立完成 ==" -ForegroundColor Green
