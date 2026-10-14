using System.Linq.Expressions;
using Bunit;
using Microsoft.Extensions.DependencyInjection;

namespace BaseComponents.Tests;

/// <summary>
/// 欄位開發資訊規則 (BaseFieldInfoRules)
/// </summary>
public class BaseFieldInfoRulesTests
{
    private class Model
    {
        public string? Title { get; set; }
        public DateTime? Start { get; set; }
        public bool Active { get; set; }
        public int Qty { get; set; }
    }

    [Fact]
    public void 取得繫結的屬性與去重識別字()
    {
        var model = new Model();
        Expression<Func<string?>> title = () => model.Title;

        var result = BaseFieldInfoRules.GetProperty(title);

        Assert.Equal(typeof(Model), result?.ModelType);
        Assert.Equal(nameof(Model.Title), result?.Property.Name);
        Assert.Equal($"{typeof(Model).FullName}.Title", BaseFieldInfoRules.GetKey(title));
    }

    [Fact]
    public void 數值型別經轉型的運算式也能取得屬性()
    {
        var model = new Model();
        Expression<Func<int?>> qty = () => model.Qty;   // 編譯器會包一層 Convert

        Assert.Equal(nameof(Model.Qty), BaseFieldInfoRules.GetProperty(qty)?.Property.Name);
    }

    [Fact]
    public void 不是屬性時回傳null()
    {
        Expression<Func<string?>> constant = () => "abc";

        Assert.Null(BaseFieldInfoRules.GetProperty(constant));
        Assert.Null(BaseFieldInfoRules.GetKey(constant));
    }

    [Fact]
    public void 顯示文字_欄位附註加在欄位後面()
    {
        Assert.Equal("CMSUser：IsClosed（相反）、UserId",
            BaseFieldInfoRules.Format([new("CMSUser", "IsClosed", "相反"), new("CMSUser", "UserId")]));
        Assert.Equal("IsClosed", new BaseDbColumnInfo("CMSUser", "IsClosed").ColumnText);
    }

    [Fact]
    public void 顯示文字_同表合併_不同表分隔_未對應另列()
    {
        Assert.Equal("CMSData：DA01、DA02",
            BaseFieldInfoRules.Format([new("CMSData", "DA01"), new("CMSData", "DA02")]));
        Assert.Equal("Users：Username；CMSData：SX01",
            BaseFieldInfoRules.Format([new("Users", "Username"), new("CMSData", "SX01")]));
        Assert.Equal("CMSData：SX01；未對應資料庫",
            BaseFieldInfoRules.Format([new("CMSData", "SX01"), null]));
        Assert.Equal(BaseFieldInfoRules.NotMapped, BaseFieldInfoRules.Format([null]));
    }
}

/// <summary>
/// BaseField 開發資訊：啟用時標籤下方顯示資料庫欄位
/// </summary>
public class BaseFieldInfoTests : ComponentTestBase
{
    public class Model
    {
        public string? Title { get; set; }
        public DateTime? Start { get; set; }
        public DateTime? End { get; set; }
        public string? County { get; set; }
        public string? District { get; set; }
        public string? Zip { get; set; }
        public string? Detail { get; set; }
        public string? Password { get; set; }
        public bool Active { get; set; }
        public decimal? Amount { get; set; }
    }

    /// <summary>假的開發資訊來源：屬性名稱即欄位名稱，Password 視為未對應</summary>
    private class FakeInfoProvider(bool enabled) : IBaseFieldInfoProvider
    {
        public Task<bool> IsEnabledAsync() => Task.FromResult(enabled);

        public BaseDbColumnInfo? DescribeColumn(LambdaExpression valueExpression) =>
            BaseFieldInfoRules.GetProperty(valueExpression)?.Property.Name is { } name && name != nameof(Model.Password)
                ? new BaseDbColumnInfo("T", name)
                : null;

        public string? DescribeComponent(Type componentType) => componentType.Name + ".razor";
    }

    private class FakeAddressProvider : IBaseAddressProvider
    {
        public Task<IReadOnlyList<string>> GetCountiesAsync() => Task.FromResult<IReadOnlyList<string>>(["臺北市"]);

        public Task<IReadOnlyList<BaseAddressArea>> GetDistrictsAsync(string county) =>
            Task.FromResult<IReadOnlyList<BaseAddressArea>>([new("中正區", "100")]);
    }

    private readonly Model model = new();

    private void UseProvider(bool enabled) => Services.AddSingleton<IBaseFieldInfoProvider>(new FakeInfoProvider(enabled));

    private IRenderedComponent<BaseField> RenderTextField(Expression<Func<string?>> expression) =>
        Render<BaseField>(p => p
            .Add(x => x.Label, "標題")
            .AddChildContent<BaseTextBox>(c => c.Add(x => x.ValueExpression, expression)));

    [Fact]
    public void 啟用時標籤下方顯示資料庫欄位()
    {
        UseProvider(true);

        var cut = RenderTextField(() => model.Title);

        cut.WaitForAssertion(() => Assert.Equal("T：Title", cut.Find(".base-field-label .base-field-dbinfo").TextContent));
    }

    [Fact]
    public void 未啟用時不顯示()
    {
        UseProvider(false);

        var cut = RenderTextField(() => model.Title);

        Assert.Empty(cut.FindAll(".base-field-dbinfo"));
        Assert.Contains("標題", cut.Find(".base-field-label").TextContent);
    }

    [Fact]
    public void 指定DbInfo時取代自動判斷_只在啟用時顯示()
    {
        UseProvider(true);

        var cut = Render<BaseField>(p => p
            .Add(x => x.Label, "名稱")
            .Add(x => x.DbInfo, "CMSData：SX01 · TXT")
            .AddChildContent<BaseTextBox>(c => c.Add(x => x.ValueExpression, () => model.Title)));

        cut.WaitForAssertion(() => Assert.Equal("CMSData：SX01 · TXT", cut.Find(".base-field-dbinfo").TextContent));
    }

    [Fact]
    public void 指定DbInfo但未啟用時不顯示()
    {
        UseProvider(false);

        var cut = Render<BaseField>(p => p.Add(x => x.Label, "名稱").Add(x => x.DbInfo, "CMSData：SX01"));

        Assert.Empty(cut.FindAll(".base-field-dbinfo"));
    }

    [Fact]
    public void 系統未註冊開發資訊來源時不顯示()
    {
        var cut = RenderTextField(() => model.Title);

        Assert.Empty(cut.FindAll(".base-field-dbinfo"));
    }

    [Fact]
    public void 未對應資料庫的欄位顯示提示()
    {
        UseProvider(true);

        var cut = RenderTextField(() => model.Password);

        cut.WaitForAssertion(() => Assert.Equal(BaseFieldInfoRules.NotMapped, cut.Find(".base-field-dbinfo").TextContent));
    }

    [Fact]
    public void 起訖日期顯示兩個欄位()
    {
        UseProvider(true);

        var cut = Render<BaseField>(p => p
            .Add(x => x.Label, "日期")
            .AddChildContent<BaseDateRange>(c => c
                .Add(x => x.StartValueExpression, () => model.Start)
                .Add(x => x.EndValueExpression, () => model.End)));

        cut.WaitForAssertion(() => Assert.Equal("T：Start、End", cut.Find(".base-field-dbinfo").TextContent));
    }

    [Fact]
    public void 地址顯示縣市_區_郵遞區號_地址四個欄位()
    {
        UseProvider(true);
        Services.AddSingleton<IBaseAddressProvider, FakeAddressProvider>();

        var cut = Render<BaseField>(p => p
            .Add(x => x.Label, "地址")
            .AddChildContent<BaseAddress>(c => c
                .Add(x => x.CountyExpression, () => model.County)
                .Add(x => x.DistrictExpression, () => model.District)
                .Add(x => x.ZipCodeExpression, () => model.Zip)
                .Add(x => x.DetailExpression, () => model.Detail)));

        cut.WaitForAssertion(() => Assert.Equal("T：County、District、Zip、Detail", cut.Find(".base-field-dbinfo").TextContent));
    }

    [Fact]
    public void 核取方塊與數字欄位也會登記_同欄位不重複()
    {
        UseProvider(true);

        var cut = Render<BaseField>(p => p
            .Add(x => x.Label, "多欄")
            .AddChildContent(b =>
            {
                b.OpenComponent<BaseCheckBox>(0);
                b.AddAttribute(1, nameof(BaseCheckBox.ValueExpression), (Expression<Func<bool>>)(() => model.Active));
                b.CloseComponent();
                b.OpenComponent<BaseNumeric<decimal?>>(2);
                b.AddAttribute(3, nameof(BaseNumeric<decimal?>.ValueExpression), (Expression<Func<decimal?>>)(() => model.Amount));
                b.CloseComponent();
                b.OpenComponent<BaseTextBox>(4);
                b.AddAttribute(5, nameof(BaseTextBox.ValueExpression), (Expression<Func<string?>>)(() => model.Title));
                b.CloseComponent();
                b.OpenComponent<BaseTextBox>(6);
                b.AddAttribute(7, nameof(BaseTextBox.ValueExpression), (Expression<Func<string?>>)(() => model.Title));
                b.CloseComponent();
            }));

        cut.WaitForAssertion(() => Assert.Equal("T：Active、Amount、Title", cut.Find(".base-field-dbinfo").TextContent));
    }
}
