using Microsoft.Extensions.Logging.Abstractions;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;
using BlazorUserManagement.Services.Pickup;

namespace BlazorUserManagement.Tests.Pickup;

/// <summary>固定時間，可在測試中調整</summary>
public sealed class FixedTimeProvider(DateTime now) : TimeProvider
{
    public DateTime Now { get; set; } = now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
}

/// <summary>記憶體資料庫沒有 SEQUENCE，改用計數器</summary>
public sealed class CounterPickupNoGenerator : IPickupNoGenerator
{
    private long _value;

    public Task<string> NextAsync(ApplicationDbContext context, DateTime now) =>
        Task.FromResult(PickupNoGenerator.Format(now, ++_value));
}

/// <summary>
/// 測試資料：臺北責任局 (木柵、士林) 與基隆責任局 (基隆)；今天是 2026/12/16 (三) 10:00，12/25 (五) 放假
/// </summary>
public sealed class PickupTestData
{
    public const int TaipeiCenter = 1, KeelungCenter = 2, Muzha = 11, Shilin = 12, Keelung = 21;
    public const int Morning = 1, Afternoon = 2, DisabledSlot = 9;

    public static readonly DateTime Today = new(2026, 12, 16);
    public static readonly DateTime Tomorrow = Today.AddDays(1);

    public static readonly PickupActor Admin = new(1, "系統管理員", null, new HashSet<string> { AppRoles.Admin });
    public static readonly PickupActor Clerk = new(2, "陳受理", Muzha, new HashSet<string> { AppRoles.Clerk });
    public static readonly PickupActor Dispatcher = new(3, "林派工", Muzha, new HashSet<string> { AppRoles.Dispatcher });
    public static readonly PickupActor CenterDispatcher = new(4, "周督導", TaipeiCenter, new HashSet<string> { AppRoles.Dispatcher });
    public static readonly PickupActor KeelungDispatcher = new(5, "基隆派工", Keelung, new HashSet<string> { AppRoles.Dispatcher });
    public static readonly PickupActor Courier1 = new(6, "張收件", Muzha, new HashSet<string> { AppRoles.Courier });
    public static readonly PickupActor Courier2 = new(7, "黃收件", Muzha, new HashSet<string> { AppRoles.Courier });
    public static readonly PickupActor ShilinCourier = new(8, "士林收件", Shilin, new HashSet<string> { AppRoles.Courier });
    public static readonly PickupActor KeelungClerk = new(9, "基隆受理", Keelung, new HashSet<string> { AppRoles.Clerk });
    public static readonly PickupActor NoRole = new(10, "沒有角色", Muzha, new HashSet<string>());

    public TestDbContextFactory Factory { get; } = new();
    public FixedTimeProvider Time { get; } = new(Today.AddHours(10));
    public PickupService Pickups { get; }
    public OfficeService Offices { get; }

    public PickupTestData()
    {
        Pickups = new PickupService(Factory, new CounterPickupNoGenerator(), Time, NullLogger<PickupService>.Instance);
        Offices = new OfficeService(Factory);

        using var context = Factory.CreateDbContext();
        context.PostOffices.AddRange(
            new PostOffice { OfficeId = TaipeiCenter, OfficeCode = "100", OfficeName = "臺北郵局" },
            new PostOffice { OfficeId = KeelungCenter, OfficeCode = "200", OfficeName = "基隆郵局" },
            new PostOffice { OfficeId = Muzha, ParentOfficeId = TaipeiCenter, OfficeCode = "100603", OfficeName = "木柵郵局郵務股" },
            new PostOffice { OfficeId = Shilin, ParentOfficeId = TaipeiCenter, OfficeCode = "100111", OfficeName = "士林郵局郵務股" },
            new PostOffice { OfficeId = Keelung, ParentOfficeId = KeelungCenter, OfficeCode = "200001", OfficeName = "基隆郵局郵務科" });

        AddArea(context, "臺北市", "文山區", "116", Muzha);
        AddArea(context, "新北市", "石碇區", "223", Muzha);
        AddArea(context, "臺北市", "士林區", "111", Shilin);
        AddArea(context, "基隆市", "仁愛區", "200", Keelung);
        // 沒有負責單位的行政區
        context.AddressAreas.Add(new AddressArea { County = "連江縣", District = "東引鄉", ZipCode = "212" });

        foreach (var actor in new[] { Admin, Clerk, Dispatcher, CenterDispatcher, KeelungDispatcher, Courier1, Courier2, ShilinCourier, KeelungClerk, NoRole })
        {
            context.Users.Add(new User
            {
                UserId = actor.UserId,
                Username = $"u{actor.UserId}",
                Email = $"u{actor.UserId}@example.com",
                PasswordHash = "x",
                FullName = actor.Name,
                OfficeId = actor.OfficeId,
                Roles = actor.Roles.Select(r => new UserRole { RoleCode = r }).ToList(),
            });
        }

        context.CourierAreas.AddRange(
            new CourierArea { UserId = Courier1.UserId, County = "臺北市", District = "文山區", Priority = 1 },
            new CourierArea { UserId = Courier2.UserId, County = "臺北市", District = "文山區", Priority = 2 },
            new CourierArea { UserId = ShilinCourier.UserId, County = "臺北市", District = "士林區", Priority = 1 });
        context.PickupTimeSlots.AddRange(
            new PickupTimeSlot { SlotId = Morning, SlotName = "上午", StartTime = new(9, 0), EndTime = new(12, 0), SortOrder = 1 },
            new PickupTimeSlot { SlotId = Afternoon, SlotName = "下午", StartTime = new(13, 0), EndTime = new(17, 0), SortOrder = 2 },
            new PickupTimeSlot { SlotId = DisabledSlot, SlotName = "夜間", StartTime = new(18, 0), EndTime = new(20, 0), SortOrder = 9, IsActive = false });
        context.Parameters.AddRange(
            new Parameter { SetItem = PickupRules.MailTypeSetItem, SetType = "1", SetValue = "包裹", SortOrder = 1 },
            new Parameter { SetItem = PickupRules.MailTypeSetItem, SetType = "2", SetValue = "便利箱", SortOrder = 2 });
        context.Holidays.Add(new Holiday { HolidayDate = new DateTime(2026, 12, 25), HolidayName = "行憲紀念日" });
        context.SaveChanges();
    }

    private static void AddArea(ApplicationDbContext context, string county, string district, string zipCode, int officeId)
    {
        context.AddressAreas.Add(new AddressArea { County = county, District = district, ZipCode = zipCode });
        context.OfficeAreas.Add(new OfficeArea { County = county, District = district, OfficeId = officeId });
    }

    public static PickupForm Form(string county = "臺北市", string district = "文山區", string name = "王小明") => new()
    {
        ContactName = name,
        Mobile = "0900-000001",
        County = county,
        District = district,
        AddressDetail = "測試路1號",
        PickupDate = Tomorrow,
        SlotId = Morning,
        Items = [new PickupItemForm { MailType = "1", Quantity = 3, EstUnitWeightKg = 2m }],
    };

    /// <summary>登記一筆並回傳清單列</summary>
    public async Task<PickupRow> CreateAsync(PickupForm? form = null)
    {
        var no = await Pickups.CreateAsync(Admin, form ?? Form());
        return await RowAsync(no);
    }

    public async Task<PickupRow> RowAsync(string pickupNo) =>
        (await Pickups.SearchAsync(Admin, new PickupQuery { No = pickupNo })).Single();

    /// <summary>登記後推進到指定狀態；時間會前進到收件當天下午 6 點</summary>
    public async Task<PickupRow> CreateInStatusAsync(string status)
    {
        var row = await CreateAsync();
        if (status is PickupStatus.Pending)
        {
            return row;
        }

        if (status is PickupStatus.Cancelled)
        {
            await Pickups.CancelAsync(Admin, row.PickupId, row.RowVersion, "測試");
            return await RowAsync(row.PickupNo);
        }

        await AssignAsync(row, Courier1);
        if (status is PickupStatus.Assigned)
        {
            return await RowAsync(row.PickupNo);
        }

        Time.Now = Tomorrow.AddHours(18);
        await Pickups.RecordResultsAsync(Admin, [status is PickupStatus.Collected
            ? ResultInput.SuccessAsBooked(row, Tomorrow.AddHours(11))
            : new ResultInput(row.PickupId, row.RowVersion, PickupResult.NotHome, Tomorrow.AddHours(11), null, [])]);
        return await RowAsync(row.PickupNo);
    }

    public Task AssignAsync(PickupRow row, PickupActor courier, PickupActor? actor = null) =>
        Pickups.AssignAsync(actor ?? Admin, [new AssignInput(row.PickupId, row.RowVersion, courier.UserId, null)]);
}
