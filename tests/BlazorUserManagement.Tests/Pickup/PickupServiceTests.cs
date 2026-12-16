using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data.Pickup;
using BlazorUserManagement.Services.Pickup;
using static BlazorUserManagement.Tests.Pickup.PickupTestData;

namespace BlazorUserManagement.Tests.Pickup;

public class PickupServiceTests
{
    private readonly PickupTestData data = new();

    // ========== 登記、修改 ==========

    [Fact]
    public async Task 登記_由地址決定單位與郵遞區號並寫入歷程()
    {
        var row = await data.CreateAsync(Form("新北市", "石碇區"));

        Assert.Equal(("P20261216000001", PickupStatus.Pending, Muzha, "223"), (row.PickupNo, row.Status, row.OfficeId, row.ZipCode));
        Assert.Equal("包裹 3 件", row.ItemSummary);
        var log = Assert.Single((await data.Pickups.GetDetailAsync(Admin, row.PickupId)).Logs);
        Assert.Equal((null, PickupStatus.Pending, "系統管理員"), (log.FromStatus, log.ToStatus, log.ChangedByName));
    }

    [Fact]
    public Task 登記_沒有負責單位的地區() => FailsAsync("沒有負責單位", () => data.CreateAsync(Form("連江縣", "東引鄉")));

    [Fact]
    public Task 登記_停用的時段() => FailsAsync("時段不存在或已停用", () => data.CreateAsync(With(f => f.SlotId = DisabledSlot)));

    [Fact]
    public Task 登記_不受理的郵件種類() => FailsAsync("郵件種類不提供", () => data.CreateAsync(With(f => f.Items[0].MailType = "99")));

    [Fact]
    public Task 登記_當天() => FailsAsync("最早為次日", () => data.CreateAsync(With(f => f.PickupDate = Today)));

    [Fact]
    public async Task 登記_負責單位已停用()
    {
        await using (var context = data.Factory.CreateDbContext())
        {
            (await context.PostOffices.FindAsync(Muzha))!.IsActive = false;
            await context.SaveChangesAsync();
        }
        await FailsAsync("已停用", () => data.CreateAsync());
    }

    [Fact]
    public void 表單檢查_件數與重量()
    {
        var form = With(f => f.Items = [new() { MailType = "1", Quantity = 0 }, new() { MailType = "1", Quantity = 1, EstUnitWeightKg = 20.1m }]);
        var messages = ValidationHelper.Validate(form).Select(e => e.Message).ToList();
        Assert.Contains(messages, m => m.Contains("第 1 項") && m.Contains("至少 1 件"));
        Assert.Contains(messages, m => m.Contains("第 2 項") && m.Contains("不可超過 20 公斤"));
        Assert.Empty(ValidationHelper.Validate(Form()));
    }

    [Fact]
    public async Task 修改_地址變更時重新判斷單位_郵件明細同步增減()
    {
        var row = await data.CreateAsync(With(f => f.Items.Add(new PickupItemForm { MailType = "2", Quantity = 5 })));
        await data.Pickups.UpdateAsync(Admin, row.PickupId, With(f =>
        {
            f.District = "士林區";
            f.Items = [new PickupItemForm { MailType = "2", Quantity = 9 }];
        }));

        var updated = await data.RowAsync(row.PickupNo);
        Assert.Equal((Shilin, "111", "便利箱 9 件"), (updated.OfficeId, updated.ZipCode, updated.ItemSummary));
    }

    [Fact]
    public async Task 修改_收件當天仍可修改其他欄位_但不可改成當天()
    {
        var row = await data.CreateAsync();
        data.Time.Now = Tomorrow.AddHours(8);

        await data.Pickups.UpdateAsync(Clerk, row.PickupId, With(f => f.Remark = "改電話"));
        Assert.Equal("改電話", (await data.RowAsync(row.PickupNo)).Remark);

        data.Time.Now = Tomorrow.AddDays(1).AddHours(8);
        await FailsAsync("最早為次日", () => data.Pickups.UpdateAsync(Clerk, row.PickupId, With(f => f.PickupDate = Tomorrow.AddDays(1))));
    }

    // ========== 狀態：每個操作在每個狀態下是否允許 ==========

    [Theory]
    [InlineData(PickupStatus.Pending, "修改 派工 取消")]
    [InlineData(PickupStatus.Assigned, "改派 改期 登錄 取消")]
    [InlineData(PickupStatus.Failed, "改期 取消")]
    [InlineData(PickupStatus.Collected, "")]
    [InlineData(PickupStatus.Cancelled, "")]
    public async Task 各狀態允許的操作(string status, string allowed)
    {
        var operations = new Dictionary<string, Func<PickupTestData, PickupRow, Task>>
        {
            ["修改"] = (d, r) => d.Pickups.UpdateAsync(Admin, r.PickupId, Form()),
            ["派工"] = (d, r) => d.AssignAsync(r, Courier2),
            ["改派"] = (d, r) => d.Pickups.ReassignAsync(Admin, r.PickupId, r.RowVersion, Courier2.UserId, null),
            ["改期"] = (d, r) => d.Pickups.RescheduleAsync(Admin, r.PickupId, r.RowVersion, new DateTime(2026, 12, 18), Afternoon, null),
            ["登錄"] = (d, r) => RecordAsync(d, r),
            ["取消"] = (d, r) => d.Pickups.CancelAsync(Admin, r.PickupId, r.RowVersion, "測試"),
        };

        foreach (var (name, operation) in operations)
        {
            var fresh = new PickupTestData();
            var row = await fresh.CreateInStatusAsync(status);
            var error = await Record.ExceptionAsync(() => operation(fresh, row));

            if (allowed.Split(' ').Contains(name))
            {
                Assert.True(error is null, $"{status} 應可{name}：{error?.Message}");
            }
            else
            {
                Assert.True(error is InvalidOperationException, $"{status} 應不可{name}");
                Assert.Equal(status, (await fresh.RowAsync(row.PickupNo)).Status);
            }
        }

        static Task RecordAsync(PickupTestData d, PickupRow r)
        {
            d.Time.Now = Tomorrow.AddHours(18);
            return d.Pickups.RecordResultsAsync(Admin, [ResultInput.SuccessAsBooked(r, Tomorrow.AddHours(10))]);
        }
    }

    // ========== 派工、改派、改期 ==========

    [Fact]
    public async Task 派工_任一筆不符合時全部不派()
    {
        var first = await data.CreateAsync();
        var second = await data.CreateAsync(Form("臺北市", "士林區"));
        // 第 2 筆屬於士林，不可派給木柵的人
        await FailsAsync("不屬於此預約的負責單位", () => data.Pickups.AssignAsync(Admin,
        [
            new AssignInput(first.PickupId, [], Courier1.UserId, null),
            new AssignInput(second.PickupId, [], Courier1.UserId, null),
        ]));
        Assert.Equal(PickupStatus.Pending, (await data.RowAsync(first.PickupNo)).Status);
    }

    [Fact]
    public async Task 派工_不是收件人員()
    {
        var row = await data.CreateAsync();
        await FailsAsync("不是收件人員", () => data.AssignAsync(row, Clerk));
    }

    [Fact]
    public async Task 派工_日期已過須先改日期()
    {
        var row = await data.CreateAsync();
        data.Time.Now = Tomorrow.AddDays(1);
        await FailsAsync("收件日期已過", () => data.AssignAsync(row, Courier1));
    }

    [Fact]
    public async Task 派工畫面_建議人選與工作量()
    {
        await data.CreateInStatusAsync(PickupStatus.Assigned);
        var pending = await data.CreateAsync();

        var board = await data.Pickups.GetDispatchBoardAsync(Dispatcher, Tomorrow, PickupStatus.Pending);

        Assert.Equal(pending.PickupNo, Assert.Single(board.Rows).PickupNo);
        // 張收件已有 1 筆，建議黃收件
        Assert.Equal(Courier2.UserId, board.Rows[0].SuggestedCourierId);
        var load = board.Couriers.Single(c => c.CourierId == Courier1.UserId);
        Assert.Equal((1, 3), (load.TotalRequests, load.TotalQuantity));
        Assert.DoesNotContain(board.Couriers, c => c.CourierId == ShilinCourier.UserId);
    }

    [Fact]
    public async Task 改派_保留原派工並記錄前後人員()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        await FailsAsync("與目前相同", () => data.Pickups.ReassignAsync(Dispatcher, row.PickupId, row.RowVersion, Courier1.UserId, null));
        await data.Pickups.ReassignAsync(Dispatcher, row.PickupId, row.RowVersion, Courier2.UserId, "請假");

        var detail = await data.Pickups.GetDetailAsync(Dispatcher, row.PickupId);
        Assert.Equal(("黃收件", PickupStatus.Assigned), (detail.Row.CourierName, detail.Row.Status));
        Assert.Equal(["張收件:Reassigned", "黃收件:"], detail.Assignments.OrderBy(a => a.CourierName == "黃收件").Select(a => $"{a.CourierName}:{a.Result}"));
        Assert.Contains(detail.Logs, l => l.Reason!.Contains("由 張收件 改派給 黃收件") && l.Reason.Contains("請假"));
    }

    [Fact]
    public async Task 改期_退回待派工且原派工保留原日期()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Failed);
        await data.Pickups.RescheduleAsync(Dispatcher, row.PickupId, row.RowVersion, new DateTime(2026, 12, 21), Afternoon, null);

        var detail = await data.Pickups.GetDetailAsync(Dispatcher, row.PickupId);
        Assert.Equal((PickupStatus.Pending, new DateTime(2026, 12, 21), Afternoon), (detail.Row.Status, detail.Row.PickupDate, detail.Row.SlotId));
        Assert.Equal((Tomorrow, PickupResult.NotHome), (detail.Assignments[0].PickupDate, detail.Assignments[0].Result));
    }

    [Fact]
    public async Task 改期_不可改到假日()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        await FailsAsync("假日", () => data.Pickups.RescheduleAsync(Dispatcher, row.PickupId, row.RowVersion, new DateTime(2026, 12, 25), Morning, null));
    }

    // ========== 列印、結果、取消 ==========

    [Fact]
    public async Task 列印_收件人員只能標記自己的()
    {
        var mine = await data.CreateInStatusAsync(PickupStatus.Assigned);
        var other = await data.CreateAsync();
        await data.AssignAsync(other, Courier2);

        await data.Pickups.MarkPrintedAsync(Courier1, [mine.PickupId, other.PickupId]);

        Assert.True((await data.RowAsync(mine.PickupNo)).NeedsCourierNotice);
        Assert.Null((await data.RowAsync(other.PickupNo)).PrintedAt);
    }

    [Fact]
    public async Task 登錄成功_記錄實收件數與重量()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        data.Time.Now = Tomorrow.AddHours(18);
        await data.Pickups.RecordResultsAsync(Courier1,
            [new ResultInput(row.PickupId, row.RowVersion, PickupResult.Collected, Tomorrow.AddHours(10), null, [new ResultItemInput(1, 2, 4.5m)])]);

        var updated = await data.RowAsync(row.PickupNo);
        Assert.Equal((PickupStatus.Collected, 2, 4.5m), (updated.Status, updated.Items[0].ActualQuantity!.Value, updated.Items[0].ActualWeightKg!.Value));
    }

    [Theory]
    [InlineData(PickupResult.Other, null, 10, "須填寫說明")]
    [InlineData(PickupResult.Reassigned, null, 10, "請選擇收件結果")]
    [InlineData(PickupResult.NotHome, null, 20, "不可晚於現在")]
    public async Task 登錄失敗的情況(string result, string? remark, int hour, string message)
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        data.Time.Now = Tomorrow.AddHours(18);
        await FailsAsync(message, () => data.Pickups.RecordResultsAsync(Courier1,
            [new ResultInput(row.PickupId, row.RowVersion, result, Tomorrow.AddHours(hour), remark, [])]));
    }

    [Fact]
    public async Task 登錄_收件日期還沒到()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        await FailsAsync("還沒到", () => data.Pickups.RecordResultsAsync(Courier1, [ResultInput.SuccessAsBooked(row, Today.AddHours(9))]));
    }

    [Fact]
    public async Task 取消_須填原因並結束派工()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        await FailsAsync("請填寫取消原因", () => data.Pickups.CancelAsync(Clerk, row.PickupId, row.RowVersion, " "));
        await data.Pickups.CancelAsync(Clerk, row.PickupId, row.RowVersion, "客戶來電");

        await using var context = data.Factory.CreateDbContext();
        var request = await context.PickupRequests.Include(r => r.Assignments).SingleAsync();
        Assert.Equal((PickupStatus.Cancelled, "客戶來電"), (request.Status, request.CancelReason));
        Assert.Equal((false, PickupResult.Cancelled), (request.Assignments[0].IsCurrent, request.Assignments[0].Result));
    }

    // ========== 匯入 ==========

    [Fact]
    public async Task 匯入_成功後重複匯入會被拒絕()
    {
        // 匯入可為當天
        EzPostRow[] rows = [new(2, "EZ1", With(f => f.PickupDate = Today)), new(3, "EZ2", Form("臺北市", "士林區"))];
        Assert.Empty(await data.Pickups.ImportAsync(Clerk, rows, "a.csv"));
        Assert.Equal(2, (await data.Pickups.SearchAsync(Admin, new PickupQuery { No = "EZ" })).Count);

        var errors = await data.Pickups.ImportAsync(Clerk, rows, "a.csv");
        Assert.Equal(2, errors.Count);
        Assert.Contains("第 2 列：EZPost 編號 EZ1 已匯入過", errors[0]);
    }

    [Fact]
    public async Task 匯入_任一列有誤時整批不匯入()
    {
        var errors = await data.Pickups.ImportAsync(Clerk,
        [
            new(2, "EZ1", Form()),
            new(3, "EZ2", With(f => f.PickupDate = Today.AddDays(-1))),
            new(4, "EZ3", Form("連江縣", "東引鄉")),
        ], "a.csv");

        Assert.Equal(2, errors.Count);
        Assert.Contains("第 3 列：收件日期不可早於今天", errors[0]);
        Assert.Contains("第 4 列", errors[1]);
        Assert.Empty(await data.Pickups.SearchAsync(Admin, new PickupQuery()));
    }

    // ========== 權限與資料範圍 ==========

    [Fact]
    public async Task 沒有對應角色不可操作()
    {
        var row = await data.CreateInStatusAsync(PickupStatus.Assigned);
        foreach (var actor in new[] { Dispatcher, Courier1, NoRole })
        {
            await FailsAsync("沒有登記預約的權限", () => data.Pickups.CreateAsync(actor, Form()));
            await FailsAsync("沒有取消預約的權限", () => data.Pickups.CancelAsync(actor, row.PickupId, row.RowVersion, "x"));
            await FailsAsync("沒有匯入預約的權限", () => data.Pickups.ImportAsync(actor, [], "a.csv"));
        }
        foreach (var actor in new[] { Clerk, Courier1, NoRole })
        {
            await FailsAsync("沒有派工的權限", () => data.Pickups.AssignAsync(actor, []));
            await FailsAsync("沒有改派的權限", () => data.Pickups.ReassignAsync(actor, row.PickupId, row.RowVersion, Courier2.UserId, null));
            await FailsAsync("沒有改期的權限", () => data.Pickups.RescheduleAsync(actor, row.PickupId, row.RowVersion, Tomorrow, Morning, null));
        }
        foreach (var actor in new[] { Clerk, NoRole })
        {
            await FailsAsync("沒有登錄收件結果的權限", () => data.Pickups.RecordResultsAsync(actor, []));
            await FailsAsync("沒有列印收件清單的權限", () => data.Pickups.MarkPrintedAsync(actor, []));
        }
    }

    [Fact]
    public async Task 不可處理其他單位或別人的預約()
    {
        var pending = await data.CreateAsync();
        await FailsAsync("找不到預約", () => data.AssignAsync(pending, Courier1, KeelungDispatcher));
        await FailsAsync("找不到預約", () => data.Pickups.UpdateAsync(KeelungClerk, pending.PickupId, Form()));

        var assigned = await data.CreateInStatusAsync(PickupStatus.Assigned);
        data.Time.Now = Tomorrow.AddHours(18);
        await FailsAsync("找不到預約", () => data.Pickups.RecordResultsAsync(Courier2, [ResultInput.SuccessAsBooked(assigned, Tomorrow.AddHours(10))]));
        await FailsAsync("找不到預約", () => data.Pickups.GetDetailAsync(Courier2, assigned.PickupId));
        Assert.Equal(assigned.PickupNo, (await data.Pickups.GetDetailAsync(Courier1, assigned.PickupId)).Row.PickupNo);
    }

    [Fact]
    public async Task 資料範圍_單位_責任局_管理員()
    {
        await data.CreateAsync(Form(name: "木柵客戶"));
        await data.CreateAsync(Form("臺北市", "士林區", "士林客戶"));
        await data.CreateAsync(Form("基隆市", "仁愛區", "基隆客戶"));

        Assert.Equal(["木柵客戶"], await PendingNames(Dispatcher));
        Assert.Equal(["士林客戶", "木柵客戶"], await PendingNames(CenterDispatcher));
        Assert.Equal(["基隆客戶"], await PendingNames(KeelungDispatcher));
        Assert.Equal(3, (await PendingNames(Admin)).Count);
        Assert.Empty(await data.Pickups.GetDayRowsAsync(NoRole, Tomorrow));

        async Task<List<string>> PendingNames(PickupActor actor) =>
            (await data.Pickups.GetDispatchBoardAsync(actor, Tomorrow, PickupStatus.Pending)).Rows.Select(r => r.ContactName).Order().ToList();
    }

    [Fact]
    public async Task 受理人員看得到自己替其他單位登記的預約()
    {
        await data.Pickups.CreateAsync(KeelungClerk, Form(name: "跨區客戶"));
        Assert.Equal("跨區客戶", Assert.Single(await data.Pickups.SearchAsync(KeelungClerk, new PickupQuery())).ContactName);
        Assert.Single(await data.Pickups.SearchAsync(Clerk, new PickupQuery()));
    }

    [Fact]
    public async Task 收件清單與結果登錄_收件人員只看到自己的()
    {
        var mine = await data.CreateInStatusAsync(PickupStatus.Assigned);
        var other = await data.CreateAsync();
        await data.AssignAsync(other, Courier2);

        // 指定別人的編號也只會得到自己的
        Assert.Equal(mine.PickupNo, Assert.Single(await data.Pickups.GetPickupListAsync(Courier1, Tomorrow, Courier2.UserId)).PickupNo);
        Assert.Equal(mine.PickupNo, Assert.Single(await data.Pickups.GetResultRowsAsync(Courier1, Today, Tomorrow, null, false)).PickupNo);
        Assert.Equal(2, (await data.Pickups.GetPickupListAsync(Dispatcher, Tomorrow, null)).Count);
    }

    [Fact]
    public async Task 首頁看板的筆數()
    {
        await data.CreateAsync();
        await data.CreateInStatusAsync(PickupStatus.Assigned);
        data.Time.Now = Tomorrow.AddDays(1).AddHours(9);

        var dashboard = await data.Pickups.GetDashboardAsync(Dispatcher);
        Assert.Equal((1, 1), (dashboard.OverduePending, dashboard.UnrecordedResults));
    }

    // ========== 共用 ==========

    private static PickupForm With(Action<PickupForm> change)
    {
        var form = Form();
        change(form);
        return form;
    }

    private static async Task FailsAsync(string message, Func<Task> action) =>
        Assert.Contains(message, (await Assert.ThrowsAsync<InvalidOperationException>(action)).Message);
}
