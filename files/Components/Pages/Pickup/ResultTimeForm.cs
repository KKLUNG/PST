using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BaseComponents;

namespace BlazorUserManagement.Components.Pages.Pickup
{
    /// <summary>收件時間：日期與時分分開輸入</summary>
    public class ResultTimeForm
    {
        [Required(ErrorMessage = "日期不可為空")]
        [BaseDbColumn("PICKUP_ASSIGNMENT", "RESULT_AT")]
        public DateTime? Date { get; set; }

        [Required(ErrorMessage = "時間不可為空")]
        [RegularExpression("^([01][0-9]|2[0-3]):[0-5][0-9]$", ErrorMessage = "時間格式應為 HH:mm，例如 14:30")]
        [BaseDbColumn("PICKUP_ASSIGNMENT", "RESULT_AT")]
        public string? Time { get; set; }

        public DateTime GetResultAt() => Date!.Value.Date + TimeOnly.ParseExact(Time!, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan();

        public void SetTime(DateTime value)
        {
            Date = value.Date;
            Time = value.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
