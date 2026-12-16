<#
.SYNOPSIS
    由官方公開資料產生 CreatePickupOffices.sql (行政區、郵局、轄區、假日)

.DESCRIPTION
    只有官方資料更新時才需要執行；平常建立資料庫不需要執行本腳本。
    產生後請以版本控制比對差異，由人員確認再提交。

    資料來源：
      投遞郵局 (政府資料開放平臺 8392，政府資料開放授權條款第 1 版，中華郵政股份有限公司)
        https://www.post.gov.tw/post/internet/Templates/getOpenDataFile.jsp?vkey=44EC16AA-42FB-405A-BFD8-58AC054AB82B
      縣市鄉鎮中英對照檔 (中華郵政)
        https://www.post.gov.tw/post/download/County_h_10906.xml
      政府行政機關辦公日曆表 (政府資料開放平臺 14718，行政院人事行政總處)

    規則說明見 docs/03-郵局與轄區資料.md

.EXAMPLE
    .\GeneratePickupOffices.ps1 -OfficeCsv offices.csv -CountyXml county.xml -CalendarCsv cal115.csv, cal116.csv
#>
param(
    [Parameter(Mandatory)][string]$OfficeCsv,
    [Parameter(Mandatory)][string]$CountyXml,
    [Parameter(Mandatory)][string[]]$CalendarCsv,
    [string]$Output = (Join-Path $PSScriptRoot "CreatePickupOffices.sql")
)

$ErrorActionPreference = "Stop"
$utf8 = [Text.Encoding]::UTF8

function Read-Utf8Csv([string]$path) { [IO.File]::ReadAllText((Resolve-Path $path).Path, $utf8).TrimStart([char]0xFEFF) | ConvertFrom-Csv }
# 全形轉半形
function Get-Half([string]$text) { $text.Normalize([Text.NormalizationForm]::FormKC).Trim() }
function Get-Quoted([string]$text) { "N'" + $text.Replace("'", "''") + "'" }

# 局號前 3 碼 → 責任局 (由局號與所在縣市推論，待郵局確認)；責任局代碼取第一組
$centers = @(
    @("100", "臺北郵局", @("100")), @("200", "基隆郵局", @("200")), @("220", "板橋郵局", @("220")), @("241", "三重郵局", @("241")),
    @("330", "桃園郵局", @("320", "330")), @("300", "新竹郵局", @("300")), @("360", "苗栗郵局", @("360")), @("400", "臺中郵局", @("400", "420")),
    @("500", "彰化郵局", @("500")), @("540", "南投郵局", @("540")), @("640", "雲林郵局", @("640")), @("600", "嘉義郵局", @("600")),
    @("704", "臺南郵局", @("704", "730")), @("800", "高雄郵局", @("800", "830")), @("900", "屏東郵局", @("900")), @("260", "宜蘭郵局", @("260")),
    @("970", "花蓮郵局", @("970")), @("950", "臺東郵局", @("950")), @("880", "澎湖郵局", @("880"))
)
$centerOf = @{}
foreach ($center in $centers) { foreach ($prefix in $center[2]) { $centerOf[$prefix] = $center[0] } }

# 1. 行政區 (排除沒有投遞單位的島嶼：釣魚臺 290、東沙 817、南沙 819)
$excluded = "290", "817", "819"
$districts = @()
$xml = New-Object System.Xml.XmlDocument
$xml.Load((Resolve-Path $CountyXml).Path)
foreach ($node in $xml.DocumentElement.ChildNodes) {
    if ($node.NodeType -ne "Element") { continue }
    $zip = $node.ChildNodes[0].InnerText.Trim()
    $name = $node.ChildNodes[1].InnerText.Trim()
    if ($excluded -contains $zip) { continue }
    $districts += [pscustomobject]@{ Zip = $zip; County = $name.Substring(0, 3); District = $name.Substring(3) }
}
if (@($districts | Group-Object County, District | Where-Object Count -gt 1).Count) { throw "行政區重複" }

# 2. 投遞單位：以國內包裹的投遞範圍為準
$units = @{}
$candidates = @{}
foreach ($row in (Read-Utf8Csv $OfficeCsv)) {
    if ($row.'投遞郵件種類' -ne "國內包裹") { continue }
    $code = $row.'郵務局號'
    $tel = Get-Half $row.'查詢檯電話'
    $parts = $tel -split "-"
    if ($parts.Count -eq 3) { $tel = "$($parts[0])-$($parts[1])#$($parts[2])" }   # 第三段為分機
    $units[$code] = [pscustomobject]@{
        Code    = $code
        Name    = ($row.'作業局名' -replace "\(.*\)$", "")
        Tel     = $tel
        Address = $row.'縣市' + $row.'鄉鎮市區' + (Get-Half $row.'地址')
        Zip     = $row.'郵遞區號'.Substring(0, 3)
    }
    if (-not $centerOf.ContainsKey($code.Substring(0, 3))) { throw "局號 $code 沒有對應的責任局" }
    foreach ($zip in ((Get-Half $row.'投遞範圍') -split "[,、\s]+" | Where-Object { $_ })) {
        $candidates[$zip] = @(@($candidates[$zip]) + $code | Where-Object { $_ } | Sort-Object -Unique)
    }
}

# 3. 每區選一個負責單位：位於區內 → 非投遞站 → 局號較小
function Select-Unit([string]$zip) {
    $codes = @($candidates[$zip])
    if ($codes.Count -le 1) { return $codes[0] }
    $local = @($codes | Where-Object { $units[$_].Zip -eq $zip })
    if ($local.Count -eq 0) { $local = $codes }
    $main = @($local | Where-Object { $units[$_].Name -notmatch "投遞站" })
    if ($main.Count -eq 0) { $main = $local }
    return @($main | Sort-Object)[0]
}
$areas = @()
foreach ($district in $districts) {
    $code = Select-Unit $district.Zip
    if ($code) { $areas += [pscustomobject]@{ County = $district.County; District = $district.District; Code = $code } }
}
$usedUnits = @($areas.Code | Sort-Object -Unique | ForEach-Object { $units[$_] })

# 4. 假日：平日放假、假日補班
$holidays = @()
foreach ($path in $CalendarCsv) {
    foreach ($row in (Read-Utf8Csv $path)) {
        $values = @($row.psobject.Properties.Value)
        $weekend = $values[1] -in "六", "日"
        $off = $values[2] -ne "0"
        if ($weekend -ne $off) {
            $name = if ($values[3]) { $values[3] } elseif ($off) { "放假" } else { "補行上班" }
            $holidays += [pscustomobject]@{ Date = $values[0]; Name = $name; Workday = [int](-not $off) }
        }
    }
}

# 5. 輸出 (一個 INSERT 最多 1000 列，目前各段都在範圍內)
$sql = New-Object System.Text.StringBuilder
function Add-Line([string]$text = "") { [void]$sql.Append($text).Append("`r`n") }
function Add-Values([string[]]$rows) { for ($i = 0; $i -lt $rows.Count; $i++) { Add-Line ("    " + $rows[$i] + $(if ($i -lt $rows.Count - 1) { "," })) } }

Add-Line "-- ============================================"
Add-Line "-- 到府收件預約派工：行政區、郵局、轄區、假日"
Add-Line "-- ※ 本檔由 GeneratePickupOffices.ps1 依官方公開資料產生，請勿手動修改"
Add-Line "-- 資料來源：投遞郵局 (中華郵政股份有限公司，政府資料開放授權條款第 1 版)、縣市鄉鎮中英對照檔 (中華郵政)、"
Add-Line "--           政府行政機關辦公日曆表 (行政院人事行政總處)"
Add-Line "-- 可重複執行：只新增不存在的資料，不覆蓋已維護的郵局與轄區 (行政區的排序例外，會統一更新)"
Add-Line "-- ============================================"
Add-Line; Add-Line "USE BlazorUserManagement;"; Add-Line "GO"; Add-Line
Add-Line "-- 1. 行政區與 3 碼郵遞區號 ($($districts.Count) 區)"
Add-Line "DECLARE @area TABLE (County NVARCHAR(10), District NVARCHAR(10), ZipCode VARCHAR(3), SortOrder INT);"
Add-Line "INSERT INTO @area VALUES"
$n = 0
Add-Values @($districts | ForEach-Object { $n++; "($(Get-Quoted $_.County), $(Get-Quoted $_.District), '$($_.Zip)', $n)" })
Add-Line ";"
Add-Line "UPDATE a SET SortOrder = v.SortOrder FROM [dbo].[AddressAreas] a JOIN @area v ON v.County = a.County AND v.District = a.District WHERE a.SortOrder <> v.SortOrder;"
Add-Line "INSERT INTO [dbo].[AddressAreas] ([County], [District], [ZipCode], [SortOrder])"
Add-Line "SELECT v.County, v.District, v.ZipCode, v.SortOrder FROM @area v"
Add-Line "WHERE NOT EXISTS (SELECT 1 FROM [dbo].[AddressAreas] a WHERE a.County = v.County AND a.District = v.District);"
Add-Line "GO"; Add-Line
Add-Line "-- 2. 責任局 ($($centers.Count) 局；代碼為本系統自訂)"
Add-Line "INSERT INTO [dbo].[POST_OFFICE] ([OFFICE_CODE], [OFFICE_NAME])"
Add-Line "SELECT v.Code, v.Name FROM (VALUES"
Add-Values @($centers | ForEach-Object { "('$($_[0])', $(Get-Quoted $_[1]))" })
Add-Line ") AS v (Code, Name)"
Add-Line "WHERE NOT EXISTS (SELECT 1 FROM [dbo].[POST_OFFICE] o WHERE o.OFFICE_CODE = v.Code);"
Add-Line "GO"; Add-Line
Add-Line "-- 3. 收投單位 ($($usedUnits.Count) 個；代碼為官方局號)"
Add-Line "INSERT INTO [dbo].[POST_OFFICE] ([PARENT_OFFICE_ID], [OFFICE_CODE], [OFFICE_NAME], [TEL], [ADDRESS])"
Add-Line "SELECT p.OFFICE_ID, v.Code, v.Name, v.Tel, v.Address FROM (VALUES"
Add-Values @($usedUnits | ForEach-Object { "('$($centerOf[$_.Code.Substring(0, 3)])', '$($_.Code)', $(Get-Quoted $_.Name), '$($_.Tel)', $(Get-Quoted $_.Address))" })
Add-Line ") AS v (ParentCode, Code, Name, Tel, Address)"
Add-Line "JOIN [dbo].[POST_OFFICE] p ON p.OFFICE_CODE = v.ParentCode"
Add-Line "WHERE NOT EXISTS (SELECT 1 FROM [dbo].[POST_OFFICE] o WHERE o.OFFICE_CODE = v.Code);"
Add-Line "GO"; Add-Line
Add-Line "-- 4. 轄區 ($($areas.Count) 區)"
Add-Line "INSERT INTO [dbo].[OFFICE_AREA] ([COUNTY], [DISTRICT], [OFFICE_ID])"
Add-Line "SELECT v.County, v.District, o.OFFICE_ID FROM (VALUES"
Add-Values @($areas | ForEach-Object { "($(Get-Quoted $_.County), $(Get-Quoted $_.District), '$($_.Code)')" })
Add-Line ") AS v (County, District, Code)"
Add-Line "JOIN [dbo].[POST_OFFICE] o ON o.OFFICE_CODE = v.Code"
Add-Line "WHERE NOT EXISTS (SELECT 1 FROM [dbo].[OFFICE_AREA] a WHERE a.COUNTY = v.County AND a.DISTRICT = v.District);"
Add-Line "GO"; Add-Line
Add-Line "-- 5. 假日 ($($holidays.Count) 天)"
Add-Line "INSERT INTO [dbo].[HOLIDAY] ([HOLIDAY_DATE], [HOLIDAY_NAME], [IS_WORKDAY])"
Add-Line "SELECT v.HolidayDate, v.Name, v.IsWorkday FROM (VALUES"
Add-Values @($holidays | ForEach-Object { "('$($_.Date)', $(Get-Quoted $_.Name), $($_.Workday))" })
Add-Line ") AS v (HolidayDate, Name, IsWorkday)"
Add-Line "WHERE NOT EXISTS (SELECT 1 FROM [dbo].[HOLIDAY] h WHERE h.HOLIDAY_DATE = v.HolidayDate);"
Add-Line "GO"; Add-Line
Add-Line "PRINT N'========== 郵局與轄區資料建立完成 =========='"
Add-Line "GO"

[IO.File]::WriteAllText($Output, $sql.ToString(), (New-Object System.Text.UTF8Encoding $false))
Write-Host "行政區 $($districts.Count)、責任局 $($centers.Count)、單位 $($usedUnits.Count)、轄區 $($areas.Count)、假日 $($holidays.Count) → $Output"
