using BlazorUserManagement.Data.Pickup;
using BlazorUserManagement.Services.Pickup;
using static BlazorUserManagement.Data.Pickup.PickupStatus;

namespace BlazorUserManagement.Tests.Pickup;

public class PickupRulesTests
{
    // 2026/12/16 為星期三；12/25 (五) 放假、12/26 (六) 補班 (補班日為測試用)
    private static readonly DateTime Today = new(2026, 12, 16);
    private static readonly WorkCalendar Calendar = new(
    [
        new Holiday { HolidayDate = new DateTime(2026, 12, 25), HolidayName = "行憲紀念日" },
        new Holiday { HolidayDate = new DateTime(2026, 12, 26), HolidayName = "補行上班", IsWorkday = true },
    ]);

    [Theory]
    [InlineData("2026-12-16", true)]   // 週三
    [InlineData("2026-12-19", false)]  // 週六
    [InlineData("2026-12-20", false)]  // 週日
    [InlineData("2026-12-25", false)]  // 平日放假
    [InlineData("2026-12-26", true)]   // 週六補班
    public void 工作日判斷(string date, bool expected) => Assert.Equal(expected, Calendar.IsWorkday(DateTime.Parse(date)));

    [Theory]
    [InlineData("2026-12-16", 1, "2026-12-17")]
    [InlineData("2026-12-18", 1, "2026-12-21")]  // 跨週末
    [InlineData("2026-12-24", 1, "2026-12-26")]  // 跳過假日，補班日算工作日
    [InlineData("2026-12-24", 2, "2026-12-28")]
    public void 之後第幾個工作日(string from, int count, string expected) =>
        Assert.Equal(DateTime.Parse(expected), Calendar.NextWorkday(DateTime.Parse(from), count));

    [Theory]
    [InlineData("2026-12-15", "最早為次日")]
    [InlineData("2026-12-16", "最早為次日")]
    [InlineData("2026-12-17", null)]
    [InlineData("2026-12-18", null)]
    [InlineData("2026-12-19", "為假日")]
    [InlineData("2026-12-21", "只可預約")]
    public void 可預約次日至後日的工作日(string date, string? error) =>
        AssertMessage(error, PickupRules.CheckBookingDate(DateTime.Parse(date), Today, Calendar));

    [Fact]
    public void 假日的訊息包含名稱() =>
        Assert.Equal("115/12/25 為假日（行憲紀念日），不提供到府收件", PickupRules.CheckBookingDate(new DateTime(2026, 12, 25), new DateTime(2026, 12, 24), Calendar));

    [Theory]
    [InlineData("2026-12-15", "不可早於今天")]
    [InlineData("2026-12-16", null)]
    [InlineData("2026-12-25", "為假日")]
    [InlineData("2026-12-31", null)]  // 改期沒有預約期限
    public void 改期日期(string date, string? error) =>
        AssertMessage(error, PickupRules.CheckRescheduleDate(DateTime.Parse(date), Today, Calendar));

    [Theory]
    [InlineData("2026-12-16 11:00", "2026-12-16", null)]
    [InlineData("2026-12-16 12:01", "2026-12-16", "不可晚於現在")]
    [InlineData("2026-12-15 11:00", "2026-12-16", "不可早於收件日期")]
    [InlineData("2026-12-16 11:00", "2026-12-17", "還沒到")]
    [InlineData("2026-12-16 09:00", "2026-12-15", null)]  // 隔天才收到
    public void 結果時間(string resultAt, string pickupDate, string? error) =>
        AssertMessage(error, PickupRules.CheckResultTime(DateTime.Parse(resultAt), DateTime.Parse(pickupDate), Today.AddHours(12)));

    public static TheoryData<string, string, bool> 所有狀態轉換()
    {
        var allowed = new HashSet<(string, string)>
        {
            (Pending, Assigned), (Pending, Cancelled),
            (Assigned, Assigned), (Assigned, Collected), (Assigned, Failed), (Assigned, Pending), (Assigned, Cancelled),
            (Failed, Pending), (Failed, Cancelled),
        };
        var data = new TheoryData<string, string, bool>();
        foreach (var from in All)
        {
            foreach (var to in All)
            {
                data.Add(from.Code, to.Code, allowed.Contains((from.Code, to.Code)));
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(所有狀態轉換))]
    public void 狀態轉換(string from, string to, bool allowed) => Assert.Equal(allowed, PickupRules.CanChange(from, to));

    [Fact]
    public void 建議人選_筆數少者優先_相同時依順位()
    {
        CourierArea[] areas = [Area(1, 1), Area(2, 2)];
        var requests = Enumerable.Range(1, 4).Select(i => ((long)i, "臺北市", "文山區", Today)).ToList();

        // 1 號已有 1 筆：第 1 筆給 2 號，之後同筆數依順位輪流
        var result = PickupRules.SuggestCouriers(requests, areas, new Dictionary<(int, DateTime), int> { [(1, Today)] = 1 });

        Assert.Equal([2, 1, 2, 1], requests.Select(r => result[r.Item1]));
    }

    [Fact]
    public void 建議人選_不同日期分開計算()
    {
        var requests = new[] { (1L, "臺北市", "文山區", Today), (2L, "臺北市", "文山區", Today.AddDays(1)) };
        var result = PickupRules.SuggestCouriers(requests, [Area(1, 1), Area(2, 2)], new Dictionary<(int, DateTime), int>());
        Assert.Equal([1, 1], result.OrderBy(r => r.Key).Select(r => r.Value));
    }

    [Fact]
    public void 建議人選_沒有負責該區的人時不建議()
    {
        var result = PickupRules.SuggestCouriers([(1L, "新北市", "石碇區", Today)], [Area(1, 1)], new Dictionary<(int, DateTime), int>());
        Assert.Empty(result);
    }

    [Fact]
    public void 預約編號格式() => Assert.Equal("P20261216000023", PickupNoGenerator.Format(Today, 23));

    private static CourierArea Area(int userId, int priority) => new() { UserId = userId, County = "臺北市", District = "文山區", Priority = priority };

    private static void AssertMessage(string? expected, string? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Contains(expected, actual);
        }
    }
}
