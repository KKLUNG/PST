using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using BaseComponents;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>
    /// EZPost 線上預約匯入：解析 CSV 並逐列檢查
    /// ※ 檔案格式是假設的，尚未取得 EZPost 的實際匯出格式；取得後只需要修改本類別與範本檔
    /// </summary>
    public static class EzPostCsvParser
    {
        /// <summary>欄位順序 (第一列為標題)</summary>
        public const string Header = "EZPost編號,收件日期(民國),時段,聯絡人,手機,市話,縣市,鄉鎮市區,地址,郵件種類,件數,單件重量(公斤),備註";

        private const int ColumnCount = 13;

        /// <summary>
        /// 解析檔案內容；任一列有錯誤時 Errors 不為空 (此時不應匯入任何資料)
        /// </summary>
        /// <param name="slots">時段名稱 → 代碼</param>
        /// <param name="mailTypes">郵件種類名稱 → 代碼</param>
        public static (List<EzPostRow> Rows, List<string> Errors) Parse(
            byte[] content,
            IReadOnlyDictionary<string, int> slots,
            IReadOnlyDictionary<string, string> mailTypes)
        {
            var rows = new List<EzPostRow>();
            var errors = new List<string>();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            string text;
            try
            {
                text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content).TrimStart('﻿');
            }
            catch (DecoderFallbackException)
            {
                return (rows, ["檔案編碼不是 UTF-8，請以 UTF-8 重新存檔"]);
            }

            var lines = text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();

            // 第一列為標題，從第 2 列開始
            for (var i = 1; i < lines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    continue;
                }

                var lineNo = i + 1;
                var columns = lines[i].Split(',').Select(c => c.Trim()).ToArray();
                if (columns.Length != ColumnCount)
                {
                    errors.Add($"第 {lineNo} 列：應為 {ColumnCount} 欄，實際 {columns.Length} 欄（內容不可包含逗號）");
                    continue;
                }

                var rowErrors = new List<string>();
                // 轉換格式時已列出錯誤的欄位
                var failedMembers = new HashSet<string>();
                var externalNo = columns[0];
                if (externalNo.Length is 0 or > 30)
                {
                    rowErrors.Add("EZPost 編號須為 1 至 30 字");
                }
                else if (!seen.TryAdd(externalNo, lineNo))
                {
                    rowErrors.Add($"EZPost 編號與第 {seen[externalNo]} 列重複");
                }

                DateTime? pickupDate = null;
                if (BaseDateFormat.TryParseRoc(columns[1], out var date))
                {
                    pickupDate = date;
                }
                else
                {
                    rowErrors.Add("收件日期格式應為民國年 yyy/MM/dd");
                    failedMembers.Add(nameof(PickupForm.PickupDate));
                }

                int? slotId = null;
                if (slots.TryGetValue(columns[2], out var slot))
                {
                    slotId = slot;
                }
                else
                {
                    rowErrors.Add($"時段應為{string.Join("、", slots.Keys)}");
                    failedMembers.Add(nameof(PickupForm.SlotId));
                }

                if (!mailTypes.TryGetValue(columns[9], out var mailType))
                {
                    rowErrors.Add($"郵件種類應為{string.Join("、", mailTypes.Keys)}");
                    failedMembers.Add(nameof(PickupForm.Items));
                }

                if (!int.TryParse(columns[10], NumberStyles.None, CultureInfo.InvariantCulture, out var quantity) || quantity < 1)
                {
                    rowErrors.Add("件數須為 1 以上的整數");
                    failedMembers.Add(nameof(PickupForm.Items));
                }

                decimal? weight = null;
                if (columns[11].Length > 0)
                {
                    if (decimal.TryParse(columns[11], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                    {
                        weight = value;
                    }
                    else
                    {
                        rowErrors.Add("單件重量格式不正確");
                        failedMembers.Add(nameof(PickupForm.Items));
                    }
                }

                var form = new PickupForm
                {
                    ContactName = columns[3],
                    Mobile = columns[4],
                    Tel = columns[5].Length > 0 ? columns[5] : null,
                    // 行政區資料一律使用「臺」
                    County = columns[6].Replace('台', '臺'),
                    District = columns[7],
                    AddressDetail = columns[8],
                    PickupDate = pickupDate,
                    SlotId = slotId,
                    Remark = columns[12].Length > 0 ? columns[12] : null,
                    Items = [new PickupItemForm { MailType = mailType, Quantity = quantity, EstUnitWeightKg = weight }],
                };

                // 其餘欄位與畫面登記使用相同的檢查規則；上面已列出錯誤的欄位不重複列出
                var results = new List<ValidationResult>();
                Validator.TryValidateObject(form, new ValidationContext(form), results, validateAllProperties: true);
                rowErrors.AddRange(results
                    .Where(r => !r.MemberNames.Any(failedMembers.Contains))
                    .Select(r => r.ErrorMessage ?? "資料不正確"));

                if (rowErrors.Count > 0)
                {
                    errors.Add($"第 {lineNo} 列：{string.Join("、", rowErrors)}");
                    continue;
                }

                rows.Add(new EzPostRow(lineNo, externalNo, form));
            }

            if (rows.Count == 0 && errors.Count == 0)
            {
                errors.Add("檔案沒有資料列");
            }

            return (rows, errors);
        }
    }
}
