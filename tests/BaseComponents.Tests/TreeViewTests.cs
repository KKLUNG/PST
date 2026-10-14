using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace BaseComponents.Tests;

/// <summary>
/// 樹狀清單 (BaseTreeView)
/// </summary>
public class BaseTreeViewTests : ComponentTestBase
{
    private sealed record Node(int Id, string Title, List<Node> Children)
    {
        public Node(int id, string title, params Node[] children) : this(id, title, children.ToList())
        {
        }
    }

    // 系統管理 (使用者維護、郵件作業 (寄件登記)) / 首頁
    private static readonly List<Node> Tree =
    [
        new(1, "系統管理", new Node(2, "使用者維護"), new Node(3, "郵件作業", new Node(4, "寄件登記"))),
        new(5, "說明"),
    ];

    private IRenderedComponent<BaseTreeView<Node>> RenderTreeView(Action<ComponentParameterCollectionBuilder<BaseTreeView<Node>>>? extra = null) =>
        Render<BaseTreeView<Node>>(p =>
        {
            p.Add(x => x.Items, Tree)
             .Add(x => x.ChildrenSelector, n => n.Children)
             .Add(x => x.KeySelector, n => n.Id)
             .Add(x => x.TextSelector, n => n.Title);
            extra?.Invoke(p);
        });

    private static List<string> Labels(IRenderedComponent<BaseTreeView<Node>> cut) =>
        cut.FindAll(".base-tree-label").Select(b => b.TextContent.Trim()).ToList();

    private static AngleSharp.Dom.IElement Label(IRenderedComponent<BaseTreeView<Node>> cut, string title) =>
        cut.FindAll(".base-tree-label").Single(b => b.TextContent.Trim() == title);

    [Fact]
    public void 預設全部展開_依層級顯示()
    {
        var cut = RenderTreeView();

        Assert.Equal(["系統管理", "使用者維護", "郵件作業", "寄件登記", "說明"], Labels(cut));
        Assert.Equal(["1", "2", "2", "3", "1"], cut.FindAll("[role=treeitem]").Select(li => li.GetAttribute("aria-level")));
        Assert.Equal("true", cut.FindAll("[role=treeitem]")[0].GetAttribute("aria-expanded"));
        Assert.Null(cut.FindAll("[role=treeitem]")[1].GetAttribute("aria-expanded"));
    }

    [Fact]
    public void 點選項目觸發選取並反白()
    {
        Node? selected = null;
        var cut = RenderTreeView(p => p.Add(x => x.SelectedItemChanged, (Node? n) => selected = n));

        Label(cut, "郵件作業").Click();

        Assert.Equal(3, selected?.Id);
        cut.Render(p => p.Add(x => x.SelectedItem, selected));
        var item = cut.Find(".base-tree-selected");
        Assert.Equal("true", item.GetAttribute("aria-selected"));
        Assert.Equal("郵件作業", item.QuerySelector(".base-tree-label")!.TextContent.Trim());
    }

    [Fact]
    public void 收合後不顯示下層_再點一次展開()
    {
        var cut = RenderTreeView();
        var toggle = cut.FindAll(".base-tree-toggle")[0];

        toggle.Click();
        Assert.Equal(["系統管理", "說明"], Labels(cut));
        Assert.Equal("false", cut.FindAll("[role=treeitem]")[0].GetAttribute("aria-expanded"));

        cut.FindAll(".base-tree-toggle")[0].Click();
        Assert.Equal(5, Labels(cut).Count);
    }

    [Fact]
    public void 全部收合與全部展開()
    {
        var cut = RenderTreeView();

        cut.InvokeAsync(() => cut.Instance.CollapseAll());
        Assert.Equal(["系統管理", "說明"], Labels(cut));

        cut.InvokeAsync(() => cut.Instance.ExpandAll());
        Assert.Equal(5, Labels(cut).Count);
    }

    [Fact]
    public void 外部指定選取時展開其上層()
    {
        var cut = RenderTreeView();
        cut.InvokeAsync(() => cut.Instance.CollapseAll());

        cut.Render(p => p.Add(x => x.SelectedItem, Tree[0].Children[1].Children[0]));

        Assert.Contains("寄件登記", Labels(cut));
        Assert.Equal("0", Label(cut, "寄件登記").GetAttribute("tabindex"));
    }

    [Fact]
    public void 鍵盤上下移動_左右收合展開()
    {
        var cut = RenderTreeView();
        string Focused() => cut.FindAll(".base-tree-label").Single(b => b.GetAttribute("tabindex") == "0").TextContent.Trim();

        Assert.Equal("系統管理", Focused());
        Label(cut, "系統管理").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.Equal("使用者維護", Focused());
        Label(cut, "使用者維護").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });   // 沒有下層：到上層
        Assert.Equal("系統管理", Focused());
        Label(cut, "系統管理").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });     // 收合
        Assert.Equal(["系統管理", "說明"], Labels(cut));
        Label(cut, "系統管理").KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        Assert.Equal("說明", Focused());
        Label(cut, "說明").KeyDown(new KeyboardEventArgs { Key = "Home" });
        Label(cut, "系統管理").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });    // 展開
        Assert.Equal(5, Labels(cut).Count);
        Label(cut, "系統管理").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });    // 已展開：到第一個下層
        Assert.Equal("使用者維護", Focused());
        Label(cut, "使用者維護").KeyDown(new KeyboardEventArgs { Key = "End" });
        Assert.Equal("說明", Focused());
    }

    [Fact]
    public void 自訂項目內容與空白文字()
    {
        var cut = RenderTreeView(p => p.Add(x => x.ItemTemplate, n => b => b.AddMarkupContent(0, $"<em>{n.Title}</em>")));
        Assert.Equal("系統管理", cut.Find(".base-tree-label em").TextContent);

        var empty = Render<BaseTreeView<Node>>(p => p.Add(x => x.Items, []).Add(x => x.EmptyText, "沒有選單"));
        Assert.Equal("沒有選單", empty.Find(".base-tree-empty").TextContent);
    }

    [Fact]
    public void 資料循環時同一項目只顯示一次()
    {
        var a = new Node(1, "A");
        var b = new Node(2, "B", a);
        a.Children.Add(b);

        var cut = Render<BaseTreeView<Node>>(p => p
            .Add(x => x.Items, [a])
            .Add(x => x.ChildrenSelector, n => n.Children)
            .Add(x => x.KeySelector, n => n.Id)
            .Add(x => x.TextSelector, n => n.Title));

        Assert.Equal(["A", "B"], Labels(cut));
    }
}
