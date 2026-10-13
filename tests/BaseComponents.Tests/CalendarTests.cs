using Bunit;

namespace BaseComponents.Tests;

/// <summary>
/// 行事曆規則 (BaseCalendar)
/// </summary>
public class BaseCalendarRulesTests
{
    [Fact]
    public void 月曆格子從該月1日所在週的週日開始共42天()
    {
        var grid = BaseCalendarRules.GetMonthGrid(new DateTime(2026, 10, 13));

        Assert.Equal(42, grid.Count);
        Assert.Equal(new DateTime(2026, 9, 27), grid[0]);     // 2026/10/01 為週四
        Assert.Equal(DayOfWeek.Sunday, grid[0].DayOfWeek);
        Assert.Equal(new DateTime(2026, 11, 7), grid[^1]);
    }

    [Fact]
    public void 月曆格子_1日為週日時從1日開始_跨年正確()
    {
        // 2026/11/01 為週日
        Assert.Equal(new DateTime(2026, 11, 1), BaseCalendarRules.GetMonthGrid(new DateTime(2026, 11, 20))[0]);

        // 2027/01/01 為週五：從 2026/12/27 開始
        var grid = BaseCalendarRules.GetMonthGrid(new DateTime(2027, 1, 1));
        Assert.Equal(new DateTime(2026, 12, 27), grid[0]);
        Assert.Contains(new DateTime(2027, 1, 31), grid);
    }

    [Theory]
    [InlineData(true, "115 年 10 月")]
    [InlineData(false, "2026 年 10 月")]
    public void 月份標題_民國與西元(bool roc, string expected)
    {
        Assert.Equal(expected, BaseCalendarRules.FormatMonthTitle(new DateTime(2026, 10, 1), roc));
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(11, true)]
    [InlineData(12, true)]
    [InlineData(13, false)]
    public void 多日事件起訖之間每天都算(int day, bool expected)
    {
        var e = new BaseCalendarEvent(1, "訓練", new DateTime(2026, 10, 10, 9, 0, 0), new DateTime(2026, 10, 12));

        Assert.Equal(expected, BaseCalendarRules.OccursOn(e, new DateTime(2026, 10, day, 15, 0, 0)));
    }

    [Fact]
    public void 迄日未設定或早於起日視為單日事件()
    {
        var single = new BaseCalendarEvent(1, "會議", new DateTime(2026, 10, 10));
        var reversed = new BaseCalendarEvent(2, "錯誤", new DateTime(2026, 10, 10), new DateTime(2026, 10, 5));

        Assert.True(BaseCalendarRules.OccursOn(single, new DateTime(2026, 10, 10)));
        Assert.False(BaseCalendarRules.OccursOn(single, new DateTime(2026, 10, 11)));
        Assert.True(BaseCalendarRules.OccursOn(reversed, new DateTime(2026, 10, 10)));
        Assert.False(BaseCalendarRules.OccursOn(reversed, new DateTime(2026, 10, 6)));
    }

    [Fact]
    public void 當天事件依開始時間與標題排序()
    {
        var events = new[]
        {
            new BaseCalendarEvent(1, "B 會議", new DateTime(2026, 10, 10, 14, 0, 0)),
            new BaseCalendarEvent(2, "跨日", new DateTime(2026, 10, 8), new DateTime(2026, 10, 10)),
            new BaseCalendarEvent(3, "A 會議", new DateTime(2026, 10, 10, 14, 0, 0)),
            new BaseCalendarEvent(4, "其他日", new DateTime(2026, 10, 11)),
        };

        var result = BaseCalendarRules.EventsOn(events, new DateTime(2026, 10, 10));

        Assert.Equal(new object?[] { 2, 3, 1 }, result.Select(x => x.Key));
        Assert.Empty(BaseCalendarRules.EventsOn(null, new DateTime(2026, 10, 10)));
    }

    [Theory]
    [InlineData(10, true)]    // 週六
    [InlineData(11, true)]    // 週日
    [InlineData(12, false)]   // 週一
    public void 預設假日為週六日(int day, bool expected)
    {
        Assert.Equal(expected, BaseCalendarRules.IsWeekend(new DateTime(2026, 10, day)));
    }
}

/// <summary>
/// 行事曆元件 (BaseCalendar)
/// </summary>
public class BaseCalendarTests : ComponentTestBase
{
    private static readonly DateTime October = new(2026, 10, 1);

    private IRenderedComponent<BaseCalendar> RenderCalendar(Action<ComponentParameterCollectionBuilder<BaseCalendar>>? extra = null) =>
        Render<BaseCalendar>(p =>
        {
            p.Add(x => x.Month, October).Add(x => x.Today, new DateTime(2026, 10, 13));
            extra?.Invoke(p);
        });

    private static AngleSharp.Dom.IElement Day(IRenderedComponent<BaseCalendar> cut, string date) =>
        cut.Find($".base-calendar-day[data-date='{date}']");

    [Fact]
    public void 顯示民國年標題與42格()
    {
        var cut = RenderCalendar();

        Assert.Equal("115 年 10 月", cut.Find(".base-calendar-title").TextContent);
        Assert.Equal(42, cut.FindAll(".base-calendar-day").Count);
        Assert.Equal(7, cut.FindAll(".base-calendar-weekday").Count);
        Assert.Equal("2026-09-27", cut.FindAll(".base-calendar-day")[0].GetAttribute("data-date"));
    }

    [Fact]
    public void 西元標題()
    {
        var cut = RenderCalendar(p => p.Add(x => x.Roc, false));

        Assert.Equal("2026 年 10 月", cut.Find(".base-calendar-title").TextContent);
    }

    [Fact]
    public void 上下月與今天按鈕回傳月份()
    {
        var months = new List<DateTime?>();
        var cut = Render<BaseCalendar>(p => p
            .Add(x => x.Month, new DateTime(2026, 12, 1))
            .Add(x => x.Today, new DateTime(2026, 10, 13))
            .Add(x => x.MonthChanged, m => months.Add(m)));

        cut.Find(".base-calendar-next").Click();
        cut.Find(".base-calendar-prev").Click();
        cut.Find(".base-calendar-today-button").Click();

        Assert.Equal(new DateTime?[] { new(2027, 1, 1), new(2026, 11, 1), new(2026, 10, 1) }, months);
    }

    [Fact]
    public void 未繫結月份時元件自行切換()
    {
        var cut = Render<BaseCalendar>(p => p.Add(x => x.Today, new DateTime(2026, 10, 13)));

        cut.Find(".base-calendar-next").Click();

        Assert.Equal("115 年 11 月", cut.Find(".base-calendar-title").TextContent);
    }

    [Fact]
    public void 事件顯示在正確日期_超過上限顯示筆數()
    {
        var events = new List<BaseCalendarEvent>
        {
            new(1, "訓練", new DateTime(2026, 10, 8), new DateTime(2026, 10, 9), "#e08e0b"),
            new(2, "甲", new DateTime(2026, 10, 15)),
            new(3, "乙", new DateTime(2026, 10, 15)),
            new(4, "丙", new DateTime(2026, 10, 15)),
            new(5, "丁", new DateTime(2026, 10, 15)),
        };
        var cut = RenderCalendar(p => p.Add(x => x.Events, events).Add(x => x.MaxEventsPerDay, 2));

        Assert.Contains("訓練", Day(cut, "2026-10-08").TextContent);
        Assert.Contains("訓練", Day(cut, "2026-10-09").TextContent);
        Assert.DoesNotContain("訓練", Day(cut, "2026-10-10").TextContent);
        Assert.Contains("#e08e0b", Day(cut, "2026-10-08").QuerySelector(".base-calendar-event")!.GetAttribute("style"));

        var day15 = Day(cut, "2026-10-15");
        Assert.Equal(2, day15.QuerySelectorAll(".base-calendar-event").Length);
        Assert.Equal("+2 筆", day15.QuerySelector(".base-calendar-more")!.TextContent);
    }

    [Fact]
    public void 點日期觸發OnDateClick與選取日_點事件只觸發OnEventClick()
    {
        DateTime? clickedDate = null;
        DateTime? selected = null;
        BaseCalendarEvent? clickedEvent = null;
        var events = new List<BaseCalendarEvent> { new("k1", "會議", new DateTime(2026, 10, 20)) };
        var cut = RenderCalendar(p => p
            .Add(x => x.Events, events)
            .Add(x => x.OnDateClick, d => clickedDate = d)
            .Add(x => x.SelectedDateChanged, d => selected = d)
            .Add(x => x.OnEventClick, e => clickedEvent = e));

        Day(cut, "2026-10-20").QuerySelector(".base-calendar-event")!.Click();
        Assert.Equal("k1", clickedEvent?.Key);
        Assert.Null(clickedDate);

        Day(cut, "2026-10-21").Click();
        Assert.Equal(new DateTime(2026, 10, 21), clickedDate);
        Assert.Equal(new DateTime(2026, 10, 21), selected);
    }

    [Fact]
    public void 今天_選取日_假日_非本月樣式()
    {
        var cut = RenderCalendar(p => p
            .Add(x => x.SelectedDate, new DateTime(2026, 10, 20))
            .Add(x => x.IsHoliday, d => d == new DateTime(2026, 10, 10) || d.DayOfWeek == DayOfWeek.Sunday));

        Assert.Contains("base-calendar-today", Day(cut, "2026-10-13").ClassName);
        Assert.Contains("base-calendar-selected", Day(cut, "2026-10-20").ClassName);
        Assert.Contains("base-calendar-holiday", Day(cut, "2026-10-10").ClassName);
        Assert.Contains("base-calendar-holiday", Day(cut, "2026-10-11").ClassName);
        Assert.DoesNotContain("base-calendar-holiday", Day(cut, "2026-10-17").ClassName);   // 週六，但自訂規則不算
        Assert.Contains("base-calendar-other-month", Day(cut, "2026-09-30").ClassName);
        Assert.DoesNotContain("base-calendar-other-month", Day(cut, "2026-10-01").ClassName);
    }

    [Fact]
    public void 日期按鈕有完整日期與事件數說明()
    {
        var events = new List<BaseCalendarEvent> { new(1, "會議", new DateTime(2026, 10, 20)) };
        var cut = RenderCalendar(p => p.Add(x => x.Events, events));

        Assert.Equal("115/10/20，1 筆事件", Day(cut, "2026-10-20").QuerySelector("button")!.GetAttribute("aria-label"));
        Assert.Equal("115/10/21", Day(cut, "2026-10-21").QuerySelector("button")!.GetAttribute("aria-label"));
    }
}
