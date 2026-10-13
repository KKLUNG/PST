using System.ComponentModel.DataAnnotations;
using BaseComponents;
using BlazorUserManagement.Data.Cms;

namespace BlazorUserManagement.Models
{
    /// <summary>
    /// 行事曆範例畫面的事件 (儲存到 CMSData)
    /// 起訖日期檢查由畫面上的 BaseDateRange 負責，存檔前再以 BaseDateRangeRules 確認
    /// </summary>
    public class CalendarEventForm
    {
        /// <summary>CMSData 中的畫面名稱</summary>
        public const string CmsPageName = "CalendarEvents";

        [Required(ErrorMessage = "請輸入標題")]
        [StringLength(50, ErrorMessage = "標題最多 50 個字元")]
        [CmsColumn("SX01")]
        public string? Title { get; set; }

        [Required(ErrorMessage = "請選擇起日")]
        [CmsColumn("DA01")]
        public DateTime? StartDate { get; set; }

        /// <summary>迄日；未輸入表示單日事件</summary>
        [CmsColumn("DA02")]
        public DateTime? EndDate { get; set; }

        [StringLength(200, ErrorMessage = "備註最多 200 個字元")]
        [CmsColumn("SH01")]
        public string? Remark { get; set; }

        /// <summary>
        /// 轉成行事曆元件顯示的事件 (Key 為 CMSData 主鍵)
        /// 顏色使用元件預設；需要分類上色時由各系統自行指定 Color
        /// </summary>
        public BaseCalendarEvent ToCalendarEvent(Guid pkey) => new(
            pkey,
            Title ?? string.Empty,
            StartDate ?? DateTime.MinValue,
            EndDate,
            Tooltip: string.IsNullOrWhiteSpace(Remark) ? Title : $"{Title}\n{Remark}");
    }
}
