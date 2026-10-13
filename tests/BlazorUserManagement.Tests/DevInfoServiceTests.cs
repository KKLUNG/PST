using System.Linq.Expressions;
using System.Security.Claims;
using BaseComponents;
using BlazorUserManagement.Components.Pages.Demo;
using BlazorUserManagement.Data;
using BlazorUserManagement.Models;
using BlazorUserManagement.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace BlazorUserManagement.Tests;

/// <summary>
/// 開發資訊服務：admin 判斷、欄位對應解析、程式檔名
/// </summary>
public class DevInfoServiceTests
{
    /// <summary>固定登入者的驗證狀態</summary>
    private sealed class FixedAuthState(string? username) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity = username is null
                ? new ClaimsIdentity()
                : new ClaimsIdentity([new Claim(ClaimTypes.Name, username)], "Test");
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
        }
    }

    /// <summary>以 SQL Server 提供者建立模型 (只讀取資料表、欄位名稱，不會連線)</summary>
    private sealed class SqlModelFactory : IDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext() => new(
            new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlServer("Server=unused;Database=unused;")
                .Options);
    }

    private static DevInfoService Create(string? username = "admin") => new(new FixedAuthState(username), new SqlModelFactory());

    private static BaseDbColumnInfo? Describe<T>(Expression<Func<T>> expression) => Create().DescribeColumn(expression);

    [Theory]
    [InlineData("admin", true)]
    [InlineData("ADMIN", true)]
    [InlineData("user1", false)]
    [InlineData(null, false)]
    public async Task 只有admin帳號啟用(string? username, bool expected)
    {
        Assert.Equal(expected, await Create(username).IsEnabledAsync());
    }

    [Fact]
    public void CMSData表單依CmsColumn對應()
    {
        var form = new CalendarEventForm();

        Assert.Equal(new BaseDbColumnInfo("CMSData", "SX01"), Describe(() => form.Title));
        Assert.Equal(new BaseDbColumnInfo("CMSData", "DA02"), Describe(() => form.EndDate));
    }

    [Fact]
    public void 編輯與查詢類別依BaseDbColumn對應()
    {
        var request = new UserCreateEditRequest();
        var query = new UserQuery();

        Assert.Equal(new BaseDbColumnInfo("Users", "PasswordHash"), Describe(() => request.Password));
        Assert.Equal(new BaseDbColumnInfo("Users", "IsActive"), Describe(() => query.IsActive));
    }

    [Fact]
    public void 資料表實體依EF設定對應()
    {
        var user = new User();
        var parameter = new Parameter();

        Assert.Equal(new BaseDbColumnInfo("Users", "Email"), Describe(() => user.Email));
        Assert.Equal(new BaseDbColumnInfo("Parameters", "SetValue"), Describe(() => parameter.SetValue));
    }

    [Fact]
    public void 未對應資料庫回傳null()
    {
        var demo = new ComponentDemoForm();

        Assert.Null(Describe(() => demo.Password));   // 密碼僅示範，不儲存
        Assert.Null(Describe(() => "常數"));
    }

    [Fact]
    public void 元件型別轉程式檔名()
    {
        var service = Create();

        Assert.Equal("Components/Pages/Demo/CalendarDemo.razor", service.DescribeComponent(typeof(CalendarDemo)));
        Assert.Equal("Components/Pages/Demo/CalendarEventDialog.razor", service.DescribeComponent(typeof(CalendarEventDialog)));
    }
}
