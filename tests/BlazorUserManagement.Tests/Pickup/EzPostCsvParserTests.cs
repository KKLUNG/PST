using System.Text;
using BlazorUserManagement.Services.Pickup;

namespace BlazorUserManagement.Tests.Pickup;

public class EzPostCsvParserTests
{
    private static readonly Dictionary<string, int> Slots = new() { ["上午"] = 1, ["下午"] = 2 };
    private static readonly Dictionary<string, string> MailTypes = new() { ["包裹"] = "1", ["便利箱"] = "2" };

    [Fact]
    public void 正確的資料()
    {
        var (rows, errors) = Parse("EZ1,115/12/17,下午,王小明,0900-000001,02-29390000#12,台北市,文山區,測試路1號,包裹,2,3.5,先來電");

        Assert.Empty(errors);
        var row = Assert.Single(rows);
        Assert.Equal((2, "EZ1"), (row.LineNo, row.ExternalNo));
        Assert.Equal((new DateTime(2026, 12, 17), 2, "臺北市", "先來電"), (row.Form.PickupDate!.Value, row.Form.SlotId!.Value, row.Form.County, row.Form.Remark));
        var item = Assert.Single(row.Form.Items);
        Assert.Equal(("1", 2, 3.5m), (item.MailType, item.Quantity!.Value, item.EstUnitWeightKg!.Value));
    }

    [Theory]
    [InlineData(",115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,,", "EZPost 編號須為 1 至 30 字")]
    [InlineData("EZ1,2026/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,,", "收件日期格式")]
    [InlineData("EZ1,115/12/17,晚上,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,,", "時段應為上午、下午")]
    [InlineData("EZ1,115/12/17,上午,,0900-000001,,臺北市,文山區,測試路1號,包裹,2,,", "聯絡人不可為空")]
    [InlineData("EZ1,115/12/17,上午,王小明,0900,,臺北市,文山區,測試路1號,包裹,2,,", "手機號碼格式")]
    [InlineData("EZ1,115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,快捷,2,,", "郵件種類應為包裹、便利箱")]
    [InlineData("EZ1,115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,0,,", "件數須為 1 以上的整數")]
    [InlineData("EZ1,115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,abc,", "單件重量格式不正確")]
    [InlineData("EZ1,115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,20.5,", "不可超過 20 公斤")]
    [InlineData("EZ1,115/12/17,上午", "應為 13 欄，實際 3 欄")]
    public void 錯誤的資料(string line, string message)
    {
        var (_, errors) = Parse(line);
        Assert.StartsWith("第 2 列：", Assert.Single(errors));
        Assert.Contains(message, errors[0]);
    }

    [Fact]
    public void 同一列的錯誤一次列出且不重複()
    {
        var (_, errors) = Parse("EZ1,115/12/17,晚上,王小明,0900,,臺北市,文山區,測試路1號,包裹,0,,");
        var error = Assert.Single(errors);
        Assert.Contains("時段應為", error);
        Assert.Contains("件數須為", error);
        Assert.Contains("手機號碼格式", error);
        Assert.DoesNotContain("請選擇時段", error);
        Assert.DoesNotContain("郵件第 1 項", error);
    }

    [Fact]
    public void 檔案內編號重複()
    {
        const string line = "EZ1,115/12/17,上午,王小明,0900-000001,,臺北市,文山區,測試路1號,包裹,2,,";
        var (_, errors) = Parse(line, line);
        Assert.Contains("與第 2 列重複", Assert.Single(errors));
    }

    [Fact]
    public void 只有標題() => Assert.Contains("沒有資料列", Assert.Single(Parse().Errors));

    [Fact]
    public void 標題不符()
    {
        var (rows, errors) = EzPostCsvParser.Parse(Encoding.UTF8.GetBytes("a,b,c\r\n1,2,3"), Slots, MailTypes);
        Assert.Empty(rows);
        Assert.NotEmpty(errors);
    }

    private static (List<EzPostRow> Rows, List<string> Errors) Parse(params string[] lines)
    {
        var (rows, errors) = EzPostCsvParser.Parse(Encoding.UTF8.GetBytes(string.Join("\r\n", [EzPostCsvParser.Header, .. lines])), Slots, MailTypes);
        return (rows.ToList(), errors.ToList());
    }
}
