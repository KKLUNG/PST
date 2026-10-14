using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.FluentUI.AspNetCore.Components;

namespace BaseComponents.Tests;

/// <summary>
/// 資料清單 (BaseDataGrid)：拖拉調整欄位順序、欄寬、以 localStorage 記住設定、重設
/// </summary>
public class BaseDataGridTests : ComponentTestBase
{
    private sealed record Person(string Id, string Name, int Age);

    private static readonly List<Person> People = [new("u1", "王小明", 30), new("u2", "李大華", 25)];

    private BunitJSModuleInterop module = default!;

    public BaseDataGridTests()
    {
        module = JSInterop.SetupModule("./_content/BaseComponents/base-data-grid.js");
        module.Mode = JSRuntimeMode.Loose;
    }

    private static RenderFragment Columns(bool movableActions = false) => b =>
    {
        b.OpenComponent<BaseGridColumn>(0);
        b.AddAttribute(1, nameof(BaseGridColumn.Key), "Id");
        b.AddAttribute(2, nameof(BaseGridColumn.Width), "100px");
        b.AddAttribute(3, nameof(BaseGridColumn.ChildContent), (RenderFragment)(c =>
        {
            c.OpenComponent<PropertyColumn<Person, string>>(0);
            c.AddAttribute(1, "Property", (System.Linq.Expressions.Expression<Func<Person, string>>)(p => p.Id));
            c.AddAttribute(2, "Title", "帳號");
            c.CloseComponent();
        }));
        b.CloseComponent();

        b.OpenComponent<BaseGridColumn>(10);
        b.AddAttribute(11, nameof(BaseGridColumn.Key), "Name");
        b.AddAttribute(12, nameof(BaseGridColumn.ChildContent), (RenderFragment)(c =>
        {
            c.OpenComponent<PropertyColumn<Person, string>>(0);
            c.AddAttribute(1, "Property", (System.Linq.Expressions.Expression<Func<Person, string>>)(p => p.Name));
            c.AddAttribute(2, "Title", "姓名");
            c.CloseComponent();
        }));
        b.CloseComponent();

        b.OpenComponent<BaseGridColumn>(20);
        b.AddAttribute(21, nameof(BaseGridColumn.Key), "Age");
        b.AddAttribute(22, nameof(BaseGridColumn.Width), "80px");
        b.AddAttribute(23, nameof(BaseGridColumn.ChildContent), (RenderFragment)(c =>
        {
            c.OpenComponent<PropertyColumn<Person, int>>(0);
            c.AddAttribute(1, "Property", (System.Linq.Expressions.Expression<Func<Person, int>>)(p => p.Age));
            c.AddAttribute(2, "Title", "年齡");
            c.CloseComponent();
        }));
        b.CloseComponent();

        b.OpenComponent<BaseGridColumn>(30);
        b.AddAttribute(31, nameof(BaseGridColumn.Key), "actions");
        b.AddAttribute(32, nameof(BaseGridColumn.Movable), movableActions);
        b.AddAttribute(33, nameof(BaseGridColumn.ChildContent), (RenderFragment)(c =>
        {
            c.OpenComponent<TemplateColumn<Person>>(0);
            c.AddAttribute(1, "Title", "操作");
            c.AddAttribute(2, "ChildContent", (RenderFragment<Person>)(p => t => t.AddContent(0, "編輯 " + p.Id)));
            c.CloseComponent();
        }));
        b.CloseComponent();
    };

    private IRenderedComponent<BaseDataGrid<Person>> RenderGrid(string? stateKey = "people") =>
        Render<BaseDataGrid<Person>>(p => p
            .Add(x => x.Items, People)
            .Add(x => x.StateKey, stateKey)
            .Add(x => x.Columns, Columns()));

    private static List<string> Headers(IRenderedComponent<BaseDataGrid<Person>> cut) =>
        cut.FindAll("th").Select(th => th.TextContent.Trim()).Where(t => t.Length > 0).ToList();

    private static List<string> FirstRow(IRenderedComponent<BaseDataGrid<Person>> cut) =>
        cut.FindAll("tr").Skip(1).First().QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToList();

    private static string? Template(IRenderedComponent<BaseDataGrid<Person>> cut) =>
        cut.FindComponent<FluentDataGrid<Person>>().Instance.GridTemplateColumns;

    [Fact]
    public void 預設依宣告順序_欄寬依各欄設定()
    {
        var cut = RenderGrid();

        cut.WaitForAssertion(() => Assert.Equal(["帳號", "姓名", "年齡", "操作"], Headers(cut)));
        Assert.Equal(["u1", "王小明", "30", "編輯 u1"], FirstRow(cut));
        Assert.Equal("100px 1fr 80px 1fr", Template(cut));
        // 欄寬由 base-data-grid.js 調整 (相鄰欄跟著縮放、右邊界不動)，不使用 Fluent UI 內建的調整
        Assert.False(cut.FindComponent<FluentDataGrid<Person>>().Instance.ResizableColumns);
        Assert.Empty(cut.FindAll(".base-grid-reset"));
    }

    [Fact]
    public async Task 拖拉移動欄位_表頭與內容一起移動_保存到瀏覽器()
    {
        var cut = RenderGrid();
        cut.WaitForAssertion(() => Assert.Equal(4, Headers(cut).Count));

        await cut.InvokeAsync(() => cut.Instance.MoveColumn(2, 0));     // 年齡移到最前面

        cut.WaitForAssertion(() => Assert.Equal(["年齡", "帳號", "姓名", "操作"], Headers(cut)));
        Assert.Equal(["30", "u1", "王小明", "編輯 u1"], FirstRow(cut));
        Assert.Equal("80px 100px 1fr 1fr", Template(cut));
        var saved = module.Invocations["save"].Last();
        Assert.Equal("base-grid:people", saved.Arguments[0]);
        Assert.Contains("\"Order\":[\"Age\",\"Id\",\"Name\",\"actions\"]", (string)saved.Arguments[1]!);
        Assert.Single(cut.FindAll(".base-grid-reset"));
    }

    [Fact]
    public async Task 不可移動的欄位固定在最後()
    {
        var cut = RenderGrid();
        cut.WaitForAssertion(() => Assert.Equal(4, Headers(cut).Count));

        await cut.InvokeAsync(() => cut.Instance.MoveColumn(3, 0));     // 操作不可移動
        await cut.InvokeAsync(() => cut.Instance.MoveColumn(0, 3));     // 移到操作之後 → 停在操作之前

        cut.WaitForAssertion(() => Assert.Equal(["姓名", "年齡", "帳號", "操作"], Headers(cut)));
    }

    [Fact]
    public async Task 調整欄寬後以比例排列_清單永遠填滿()
    {
        var cut = RenderGrid();
        cut.WaitForAssertion(() => Assert.Equal(4, Headers(cut).Count));

        await cut.InvokeAsync(() => cut.Instance.WidthsChanged([150, 200.4, 80, 120]));

        cut.WaitForAssertion(() => Assert.Equal("150fr 200fr 80fr 120fr", Template(cut)));
        Assert.Contains("\"Widths\":{\"Id\":150,", (string)module.Invocations["save"].Last().Arguments[1]!);
    }

    [Fact]
    public void 由瀏覽器保存的設定還原順序與欄寬_新增的欄位放在最後()
    {
        module.Setup<string?>("load", "base-grid:people")
            .SetResult("{\"Order\":[\"Name\",\"Removed\",\"Id\"],\"Widths\":{\"Name\":220}}");

        var cut = RenderGrid();

        cut.WaitForAssertion(() => Assert.Equal(["姓名", "帳號", "年齡", "操作"], Headers(cut)));
        Assert.Equal("220fr 220fr 220fr 220fr", Template(cut));    // 沒有保存寬度的欄位用平均寬度
        Assert.Single(cut.FindAll(".base-grid-reset"));
    }

    [Fact]
    public async Task 重設欄位_回到預設並清除保存的設定()
    {
        module.Setup<string?>("load", "base-grid:people").SetResult("{\"Order\":[\"Age\",\"Name\",\"Id\"]}");
        var cut = RenderGrid();
        cut.WaitForAssertion(() => Assert.Equal("年齡", Headers(cut)[0]));

        await cut.InvokeAsync(() => cut.Find(".base-grid-reset").Click());

        cut.WaitForAssertion(() => Assert.Equal(["帳號", "姓名", "年齡", "操作"], Headers(cut)));
        Assert.Equal("base-grid:people", module.Invocations["remove"].Single().Arguments[0]);
        Assert.Empty(cut.FindAll(".base-grid-reset"));
    }

    [Fact]
    public async Task 沒有StateKey時可調整但不讀寫瀏覽器()
    {
        var cut = RenderGrid(stateKey: null);
        cut.WaitForAssertion(() => Assert.Equal(4, Headers(cut).Count));

        await cut.InvokeAsync(() => cut.Instance.MoveColumn(1, 0));

        cut.WaitForAssertion(() => Assert.Equal("姓名", Headers(cut)[0]));
        Assert.Empty(module.Invocations["load"]);
        Assert.Empty(module.Invocations["save"]);
    }

    [Fact]
    public void 規則_移動與欄寬()
    {
        IReadOnlyList<BaseGridColumnInfo> declared = [new("A", "1fr", true), new("B", null, true), new("X", "90px", false)];

        Assert.Equal(["B", "A", "X"], BaseGridRules.ApplyOrder(declared, ["B", "Z"]));
        Assert.Equal(["B", "A", "X"], BaseGridRules.Move(["A", "B", "X"], declared, 0, 2));
        Assert.Equal(["A", "B", "X"], BaseGridRules.Move(["A", "B", "X"], declared, 2, 0));
        Assert.Null(BaseGridRules.Template(["A", "B"], [new("A", null, true), new("B", null, true)], null, null));
        Assert.Equal("1fr 2fr 90px", BaseGridRules.Template(["A", "B", "X"], [new("A", null, true), new("B", null, true), declared[2]], null, "1fr 2fr 3fr"));
        Assert.Equal("100fr 200fr 300fr", BaseGridRules.Template(["A", "B", "X"], declared, new Dictionary<string, double> { ["A"] = 100, ["X"] = 300.4 }, null));
    }
}
