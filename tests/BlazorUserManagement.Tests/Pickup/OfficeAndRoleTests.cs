using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;
using BlazorUserManagement.Services.Pickup;
using static BlazorUserManagement.Tests.Pickup.PickupTestData;

namespace BlazorUserManagement.Tests.Pickup;

/// <summary>郵局、轄區、責任區、時段、假日</summary>
public class OfficeServiceTests
{
    private readonly PickupTestData data = new();

    [Fact]
    public async Task 樹狀清單包含責任局與單位()
    {
        var tree = await data.Offices.GetTreeAsync();
        Assert.Equal(["臺北郵局", "基隆郵局"], tree.Select(n => n.Office.OfficeName));
        Assert.Equal(2, tree[0].Units.Count);
    }

    [Fact]
    public async Task 調整轄區_換單位時移除原單位人員的責任區()
    {
        await data.Offices.SetAreaOfficeAsync(Admin, "臺北市", "文山區", Shilin);

        Assert.Equal(Shilin, (await data.Offices.FindByAreaAsync("臺北市", "文山區"))!.OfficeId);
        await using var context = data.Factory.CreateDbContext();
        Assert.False(await context.CourierAreas.AnyAsync(a => a.District == "文山區"));
    }

    [Fact]
    public async Task 轄區不可直接由責任局負責() =>
        Assert.Contains("責任局底下的單位", await ErrorAsync(() => data.Offices.SetAreaOfficeAsync(Admin, "臺北市", "文山區", TaipeiCenter)));

    [Fact]
    public async Task 責任區人員必須屬於負責單位() =>
        Assert.Contains("負責單位", await ErrorAsync(() => data.Offices.SaveCourierAreasAsync(Admin, "臺北市", "文山區", new Dictionary<int, int> { [ShilinCourier.UserId] = 1 })));

    [Fact]
    public async Task 局號不可重複() =>
        Assert.Contains("已存在", await ErrorAsync(() => data.Offices.SaveOfficeAsync(Admin, new OfficeForm { ParentOfficeId = TaipeiCenter, OfficeCode = "100603", OfficeName = "重複" })));

    [Fact]
    public async Task 單位必須掛在責任局底下() =>
        Assert.Contains("責任局", await ErrorAsync(() => data.Offices.SaveOfficeAsync(Admin, new OfficeForm { ParentOfficeId = Muzha, OfficeCode = "999", OfficeName = "第三層" })));

    [Fact]
    public async Task 假日可新增與刪除()
    {
        await data.Offices.SaveHolidayAsync(Admin, new HolidayForm { HolidayDate = Tomorrow, HolidayName = "颱風停班" });
        Assert.False((await data.Offices.GetCalendarAsync()).IsWorkday(Tomorrow));
        await data.Offices.DeleteHolidayAsync(Admin, Tomorrow);
        Assert.True((await data.Offices.GetCalendarAsync()).IsWorkday(Tomorrow));
    }

    [Fact]
    public async Task 只有系統管理員可以維護()
    {
        foreach (var action in new Func<Task>[]
        {
            () => data.Offices.SetAreaOfficeAsync(Dispatcher, "臺北市", "文山區", Shilin),
            () => data.Offices.SaveCourierAreasAsync(Dispatcher, "臺北市", "文山區", new Dictionary<int, int>()),
            () => data.Offices.SaveOfficeAsync(Dispatcher, new OfficeForm { OfficeCode = "1", OfficeName = "x" }),
            () => data.Offices.SaveHolidayAsync(Dispatcher, new HolidayForm { HolidayDate = Tomorrow, HolidayName = "x" }),
            () => data.Offices.DeleteHolidayAsync(Dispatcher, Tomorrow),
        })
        {
            Assert.Contains("只有系統管理員", await ErrorAsync(action));
        }
    }

    internal static async Task<string> ErrorAsync(Func<Task> action) => (await Assert.ThrowsAsync<InvalidOperationException>(action)).Message;
}

/// <summary>使用者的所屬單位與角色</summary>
public class UserRoleTests
{
    private readonly PickupTestData data = new();

    [Theory]
    [InlineData(null, AppRoles.Courier, "必須設定所屬單位")]
    [InlineData(TaipeiCenter, AppRoles.Courier, "不可直接掛在責任局")]
    [InlineData(999, AppRoles.Clerk, "找不到指定的所屬單位")]
    [InlineData(Muzha, "Boss", "角色代碼不正確")]
    public async Task 不符合規定的設定(int? officeId, string role, string message) =>
        Assert.Contains(message, await OfficeServiceTests.ErrorAsync(() => UpdateAsync(NoRole, officeId, role)));

    [Fact]
    public async Task 設定後可依單位與角色查詢並產生登入資訊()
    {
        await UpdateAsync(NoRole, TaipeiCenter, AppRoles.Dispatcher);
        var user = Assert.Single(await Users.QueryUsersAsync(new UserQuery { OfficeName = "臺北", RoleCode = AppRoles.Dispatcher }), u => u.UserId == NoRole.UserId);

        var claims = PickupActor.CreateClaims(user).Append(new Claim(ClaimTypes.NameIdentifier, user.UserId.ToString()));
        var actor = PickupActor.From(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
        Assert.Equal((TaipeiCenter, true, false), (actor.OfficeId!.Value, actor.IsDispatcher, actor.IsClerk));
    }

    [Fact]
    public async Task 收件人員換單位時移除原責任區()
    {
        await UpdateAsync(Courier1, Shilin, AppRoles.Courier);
        await using var context = data.Factory.CreateDbContext();
        Assert.False(await context.CourierAreas.AnyAsync(a => a.UserId == Courier1.UserId));
    }

    [Fact]
    public async Task 最後一位系統管理員不可移除()
    {
        Assert.Contains("最後一位", await OfficeServiceTests.ErrorAsync(() => UpdateAsync(Admin, null)));
        Assert.Contains("最後一位", await OfficeServiceTests.ErrorAsync(() => Users.DeleteUserAsync(Admin.UserId)));
    }

    [Fact]
    public async Task 有預約或派工紀錄的使用者不可刪除()
    {
        await data.CreateInStatusAsync(PickupStatus.Assigned);
        Assert.Contains("請改為停用", await OfficeServiceTests.ErrorAsync(() => Users.DeleteUserAsync(Courier1.UserId)));
    }

    private Services.UserService Users => TestServices.CreateUserService(data.Factory);

    private Task UpdateAsync(PickupActor user, int? officeId, params string[] roles) => Users.UpdateUserAsync(user.UserId, new UserCreateEditRequest
    {
        Username = $"u{user.UserId}",
        Email = $"u{user.UserId}@example.com",
        FullName = user.Name,
        IsActive = true,
        OfficeId = officeId,
        Roles = [.. roles],
    });
}
