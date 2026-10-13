using System.ComponentModel.DataAnnotations;
using BlazorUserManagement.Data.Cms;
using BlazorUserManagement.Models;

namespace BlazorUserManagement.Tests;

/// <summary>
/// 行事曆範例的事件表單 (CMSData 對應、轉成行事曆事件、必填驗證)
/// </summary>
public class CalendarEventFormTests
{
    [Fact]
    public void 對應設定正確()
    {
        var map = CmsMapper.GetMap<CalendarEventForm>();

        Assert.Equal(4, map.Count);   // SX01、DA01-DA02、SH01
        Assert.Contains(map, f => f.Property.Name == nameof(CalendarEventForm.Title) && f.ColumnName == "SX01");
        Assert.Contains(map, f => f.Property.Name == nameof(CalendarEventForm.StartDate) && f.ColumnName == "DA01");
        Assert.Contains(map, f => f.Property.Name == nameof(CalendarEventForm.EndDate) && f.ColumnName == "DA02");
    }

    [Fact]
    public void 存入讀出不變()
    {
        var form = new CalendarEventForm
        {
            Title = "教育訓練",
            StartDate = new DateTime(2026, 10, 8), EndDate = new DateTime(2026, 10, 9), Remark = "地點：3 樓會議室",
        };
        var entity = new CmsData();

        CmsMapper.Apply(form, entity);
        var loaded = CmsMapper.ToModel<CalendarEventForm>(entity);

        foreach (var field in CmsMapper.GetMap<CalendarEventForm>())
        {
            Assert.Equal(field.Property.GetValue(form), field.Property.GetValue(loaded));
        }
    }

    [Fact]
    public void 轉成行事曆事件_使用預設顏色_說明含備註()
    {
        var pkey = Guid.NewGuid();
        var form = new CalendarEventForm { Title = "休假", StartDate = new DateTime(2026, 10, 8), Remark = "特休" };

        var e = form.ToCalendarEvent(pkey);

        Assert.Equal(pkey, e.Key);
        Assert.Equal("休假", e.Title);
        Assert.Equal(new DateTime(2026, 10, 8), e.Start);
        Assert.Null(e.End);
        Assert.Null(e.Color);
        Assert.Equal("休假\n特休", e.Tooltip);
    }

    [Fact]
    public void 標題_起日必填()
    {
        var form = new CalendarEventForm();
        var results = new List<ValidationResult>();

        var ok = Validator.TryValidateObject(form, new ValidationContext(form), results, true);

        Assert.False(ok);
        Assert.Contains(results, r => r.ErrorMessage == "請輸入標題");
        Assert.Contains(results, r => r.ErrorMessage == "請選擇起日");
    }
}
