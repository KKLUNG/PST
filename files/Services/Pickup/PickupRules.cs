using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>
    /// 工作日判斷：週一至週五為工作日，假日檔只記錄例外 (平日放假、假日補班)
    /// </summary>
    public sealed class WorkCalendar
    {
        private readonly Dictionary<DateTime, Holiday> _exceptions;

        public WorkCalendar(IEnumerable<Holiday> holidays)
        {
            _exceptions = holidays.ToDictionary(h => h.HolidayDate.Date);
        }

        public bool IsWorkday(DateTime date) =>
            _exceptions.TryGetValue(date.Date, out var holiday)
                ? holiday.IsWorkday
                : date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

        /// <summary>假日名稱；一般週末與工作日為 null</summary>
        public string? NameOf(DateTime date) =>
            _exceptions.TryGetValue(date.Date, out var holiday) ? holiday.HolidayName : null;

        /// <summary>指定日期之後 (不含當天) 的第 count 個工作日</summary>
        public DateTime NextWorkday(DateTime date, int count = 1)
        {
            var result = date.Date;
            while (count > 0)
            {
                result = result.AddDays(1);
                if (IsWorkday(result))
                {
                    count--;
                }
            }
            return result;
        }
    }

    /// <summary>
    /// 到府收件的業務規定 (不讀寫資料庫)；依據見 docs/01-架構分析.md 第 3 節
    /// </summary>
    public static class PickupRules
    {
        /// <summary>單件重量上限 (公斤)</summary>
        public const decimal MaxUnitWeightKg = 20m;

        /// <summary>可預約未來幾個工作日 (次日至後日)</summary>
        public const int BookingWorkdays = 2;

        /// <summary>郵件種類的參數群組</summary>
        public const string MailTypeSetItem = "PICKUP_MAIL_TYPE";

        private static readonly Dictionary<string, string[]> Transitions = new()
        {
            [PickupStatus.Pending] = [PickupStatus.Assigned, PickupStatus.Cancelled],
            // 已派工 → 已派工 為改派
            [PickupStatus.Assigned] = [PickupStatus.Assigned, PickupStatus.Collected, PickupStatus.Failed, PickupStatus.Pending, PickupStatus.Cancelled],
            [PickupStatus.Failed] = [PickupStatus.Pending, PickupStatus.Cancelled],
            [PickupStatus.Collected] = [],
            [PickupStatus.Cancelled] = [],
        };

        public static bool CanChange(string from, string to) =>
            Transitions.TryGetValue(from, out var targets) && targets.Contains(to);

        /// <summary>登記時的收件日期檢查；null 表示符合規定</summary>
        public static string? CheckBookingDate(DateTime date, DateTime today, WorkCalendar calendar)
        {
            if (date.Date <= today.Date)
            {
                return "收件日期最早為次日";
            }

            if (!calendar.IsWorkday(date))
            {
                return DescribeHoliday(date, calendar);
            }

            var last = calendar.NextWorkday(today, BookingWorkdays);
            return date.Date > last ? $"只可預約 {BookingWorkdays} 個工作日內的日期（最晚 {BaseComponents.BaseDateFormat.ToRoc(last)}）" : null;
        }

        /// <summary>改期的日期檢查：工作日且不早於今天</summary>
        public static string? CheckRescheduleDate(DateTime date, DateTime today, WorkCalendar calendar)
        {
            if (date.Date < today.Date)
            {
                return "新的收件日期不可早於今天";
            }

            return calendar.IsWorkday(date) ? null : DescribeHoliday(date, calendar);
        }

        /// <summary>結果時間檢查：不可晚於現在，也不可早於收件日期</summary>
        public static string? CheckResultTime(DateTime resultAt, DateTime pickupDate, DateTime now)
        {
            if (pickupDate.Date > now.Date)
            {
                return "收件日期還沒到，不可登錄結果";
            }

            if (resultAt > now)
            {
                return "收件時間不可晚於現在";
            }

            return resultAt.Date < pickupDate.Date ? "收件時間不可早於收件日期" : null;
        }

        private static string DescribeHoliday(DateTime date, WorkCalendar calendar) =>
            $"{BaseComponents.BaseDateFormat.ToRoc(date)} 為假日{(calendar.NameOf(date) is { } name ? $"（{name}）" : string.Empty)}，不提供到府收件";

        /// <summary>
        /// 建議收件人員：依收件日逐筆分配，已派筆數少者優先，相同時依責任區順位
        /// </summary>
        /// <param name="requests">待派工的預約 (依處理順序)</param>
        /// <param name="areas">責任區 (只含啟用中、具收件角色、屬於負責單位的人員)</param>
        /// <param name="loads">各人各日目前已派筆數</param>
        /// <returns>預約編號 → 建議人選；沒有適合人選的預約不在結果中</returns>
        public static Dictionary<long, int> SuggestCouriers(
            IEnumerable<(long PickupId, string County, string District, DateTime Date)> requests,
            IReadOnlyCollection<CourierArea> areas,
            IReadOnlyDictionary<(int CourierId, DateTime Date), int> loads)
        {
            // 前面建議的預約也計入筆數，整批依建議派工時才會平均
            var counts = new Dictionary<(int, DateTime), int>(loads);
            var result = new Dictionary<long, int>();

            foreach (var request in requests)
            {
                var best = areas
                    .Where(a => a.County == request.County && a.District == request.District)
                    .OrderBy(a => counts.GetValueOrDefault((a.UserId, request.Date.Date)))
                    .ThenBy(a => a.Priority)
                    .ThenBy(a => a.UserId)
                    .FirstOrDefault();
                if (best is null)
                {
                    continue;
                }

                var key = (best.UserId, request.Date.Date);
                counts[key] = counts.GetValueOrDefault(key) + 1;
                result[request.PickupId] = best.UserId;
            }

            return result;
        }
    }
}
