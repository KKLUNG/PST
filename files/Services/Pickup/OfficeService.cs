using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using BaseComponents;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>責任局與底下的單位 (樹狀清單用)</summary>
    public record OfficeNode(PostOffice Office, int AreaCount, int CourierCount, IReadOnlyList<OfficeNode> Units);

    /// <summary>單位負責的行政區與收件人員 (依順位)</summary>
    public record OfficeAreaRow(string County, string District, string ZipCode, IReadOnlyList<(int UserId, string Name, int Priority)> Couriers);

    /// <summary>行政區與目前的負責單位</summary>
    public record AreaOwner(string County, string District, string ZipCode, int? OfficeId, string? OfficeName);

    /// <summary>郵局資料表單</summary>
    public class OfficeForm
    {
        public int OfficeId { get; set; }

        /// <summary>所屬責任局；責任局本身為空</summary>
        [BaseDbColumn("POST_OFFICE", "PARENT_OFFICE_ID")]
        public int? ParentOfficeId { get; set; }

        [Required(ErrorMessage = "局號不可為空")]
        [RegularExpression("^[0-9]{3,10}$", ErrorMessage = "局號須為 3 至 10 位數字")]
        [BaseDbColumn("POST_OFFICE", "OFFICE_CODE")]
        public string? OfficeCode { get; set; }

        [Required(ErrorMessage = "名稱不可為空")]
        [StringLength(50)]
        [BaseDbColumn("POST_OFFICE", "OFFICE_NAME")]
        public string? OfficeName { get; set; }

        [StringLength(30)]
        [BaseDbColumn("POST_OFFICE", "TEL")]
        public string? Tel { get; set; }

        [StringLength(200)]
        [BaseDbColumn("POST_OFFICE", "ADDRESS")]
        public string? Address { get; set; }

        [BaseDbColumn("POST_OFFICE", "IS_ACTIVE")]
        public bool IsActive { get; set; } = true;
    }

    /// <summary>收件時段表單</summary>
    public class SlotForm : IValidatableObject
    {
        private const string TimePattern = "^([01][0-9]|2[0-3]):[0-5][0-9]$";

        public int SlotId { get; set; }

        [Required(ErrorMessage = "名稱不可為空")]
        [StringLength(20)]
        [BaseDbColumn("PICKUP_TIME_SLOT", "SLOT_NAME")]
        public string? SlotName { get; set; }

        [Required(ErrorMessage = "開始時間不可為空")]
        [RegularExpression(TimePattern, ErrorMessage = "開始時間格式應為 HH:mm")]
        [BaseDbColumn("PICKUP_TIME_SLOT", "START_TIME")]
        public string? StartTime { get; set; }

        [Required(ErrorMessage = "結束時間不可為空")]
        [RegularExpression(TimePattern, ErrorMessage = "結束時間格式應為 HH:mm")]
        [BaseDbColumn("PICKUP_TIME_SLOT", "END_TIME")]
        public string? EndTime { get; set; }

        [BaseDbColumn("PICKUP_TIME_SLOT", "SORT_ORDER")]
        public int? SortOrder { get; set; }

        [BaseDbColumn("PICKUP_TIME_SLOT", "IS_ACTIVE")]
        public bool IsActive { get; set; } = true;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (string.CompareOrdinal(EndTime, StartTime) <= 0)
            {
                yield return new ValidationResult("結束時間須晚於開始時間", [nameof(EndTime)]);
            }
        }
    }

    /// <summary>假日表單</summary>
    public class HolidayForm
    {
        [Required(ErrorMessage = "日期不可為空")]
        [BaseDbColumn("HOLIDAY", "HOLIDAY_DATE")]
        public DateTime? HolidayDate { get; set; }

        [Required(ErrorMessage = "名稱不可為空")]
        [StringLength(50)]
        [BaseDbColumn("HOLIDAY", "HOLIDAY_NAME")]
        public string? HolidayName { get; set; }

        [BaseDbColumn("HOLIDAY", "IS_WORKDAY")]
        public bool IsWorkday { get; set; }
    }

    /// <summary>
    /// 基本資料：郵局、轄區、責任區、收件時段、假日。修改限系統管理員
    /// 不符合規定時擲出 InvalidOperationException，訊息可直接顯示給使用者
    /// </summary>
    public class OfficeService
    {
        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

        public OfficeService(IDbContextFactory<ApplicationDbContext> contextFactory)
        {
            _contextFactory = contextFactory;
        }

        // ========== 郵局 ==========

        /// <summary>所有責任局與底下的單位</summary>
        public async Task<List<OfficeNode>> GetTreeAsync()
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var offices = await context.PostOffices.AsNoTracking().OrderBy(o => o.OfficeCode).ToListAsync();
            var areas = await context.OfficeAreas.GroupBy(a => a.OfficeId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);
            var couriers = await context.Users
                .Where(u => u.IsActive && u.OfficeId != null && u.Roles.Any(r => r.RoleCode == AppRoles.Courier))
                .GroupBy(u => u.OfficeId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

            var units = offices.Where(o => !o.IsCenter)
                .Select(o => new OfficeNode(o, areas.GetValueOrDefault(o.OfficeId), couriers.GetValueOrDefault(o.OfficeId), []))
                .ToLookup(n => n.Office.ParentOfficeId!.Value);
            return offices.Where(o => o.IsCenter)
                .Select(o => new OfficeNode(o, units[o.OfficeId].Sum(u => u.AreaCount), units[o.OfficeId].Sum(u => u.CourierCount), units[o.OfficeId].ToList()))
                .ToList();
        }

        /// <summary>所屬單位選項：責任局在前，底下的單位接在後面</summary>
        public async Task<List<BaseOption<int?>>> GetOfficeOptionsAsync()
        {
            return (await GetTreeAsync())
                .SelectMany(center => center.Units
                    .Select(unit => new BaseOption<int?>(unit.Office.OfficeId, $"　{unit.Office.OfficeCode} {unit.Office.OfficeName}"))
                    .Prepend(new BaseOption<int?>(center.Office.OfficeId, $"{center.Office.OfficeName}（責任局）")))
                .ToList();
        }

        /// <summary>看得到的收投單位 (派工畫面的單位選項)</summary>
        public async Task<List<PostOffice>> GetUnitsAsync(PickupActor actor)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var units = context.PostOffices.AsNoTracking().Where(o => o.ParentOfficeId != null);
            if (!actor.IsAdmin)
            {
                var officeId = actor.OfficeId ?? 0;
                units = units.Where(o => o.OfficeId == officeId || o.ParentOfficeId == officeId);
            }
            return await units.OrderBy(o => o.OfficeCode).ToListAsync();
        }

        /// <summary>行政區的負責單位；沒有時回傳 null</summary>
        public async Task<PostOffice?> FindByAreaAsync(string? county, string? district)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await context.OfficeAreas.AsNoTracking()
                .Where(a => a.County == county && a.District == district)
                .Select(a => a.Office)
                .FirstOrDefaultAsync();
        }

        public async Task SaveOfficeAsync(PickupActor actor, OfficeForm form)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            if (await context.PostOffices.AnyAsync(o => o.OfficeCode == form.OfficeCode && o.OfficeId != form.OfficeId))
            {
                throw new InvalidOperationException($"局號 {form.OfficeCode} 已存在");
            }

            PostOffice office;
            if (form.OfficeId == 0)
            {
                // 只有兩層：新增的單位必須掛在責任局底下。責任局由資料腳本建立，不在畫面新增
                var parent = form.ParentOfficeId is { } parentId ? await context.PostOffices.FindAsync(parentId) : null;
                if (parent is not { IsCenter: true })
                {
                    throw new InvalidOperationException("單位必須掛在責任局底下");
                }

                office = new PostOffice { ParentOfficeId = parent.OfficeId };
                context.PostOffices.Add(office);
            }
            else
            {
                office = await context.PostOffices.FindAsync(form.OfficeId) ?? throw new InvalidOperationException("找不到指定的郵局");
            }

            office.OfficeCode = form.OfficeCode!.Trim();
            office.OfficeName = form.OfficeName!.Trim();
            office.Tel = Clean(form.Tel);
            office.Address = Clean(form.Address);
            office.IsActive = form.IsActive;
            await context.SaveChangesAsync();
        }

        // ========== 轄區、責任區 ==========

        /// <summary>單位負責的行政區與收件人員</summary>
        public async Task<List<OfficeAreaRow>> GetAreasAsync(int officeId)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var areas = await (
                from a in context.OfficeAreas
                join z in context.AddressAreas on new { a.County, a.District } equals new { z.County, z.District }
                where a.OfficeId == officeId
                orderby z.SortOrder
                select new { a.County, a.District, z.ZipCode }).ToListAsync();
            var couriers = await (
                from c in context.CourierAreas
                join a in context.OfficeAreas on new { c.County, c.District } equals new { a.County, a.District }
                join u in context.Users on c.UserId equals u.UserId
                where a.OfficeId == officeId
                select new { c.County, c.District, c.UserId, Name = u.FullName ?? u.Username, u.IsActive, c.Priority }).ToListAsync();

            return areas.Select(a => new OfficeAreaRow(a.County, a.District, a.ZipCode, couriers
                .Where(c => c.County == a.County && c.District == a.District)
                .OrderBy(c => c.Priority).ThenBy(c => c.UserId)
                .Select(c => (c.UserId, c.IsActive ? c.Name : $"{c.Name}（停用）", c.Priority)).ToList())).ToList();
        }

        /// <summary>所有行政區與目前的負責單位 (調整轄區用)</summary>
        public async Task<List<AreaOwner>> GetAllAreasAsync()
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var owners = await context.OfficeAreas.AsNoTracking().Include(a => a.Office).ToDictionaryAsync(a => (a.County, a.District));
            var areas = await context.AddressAreas.AsNoTracking().OrderBy(a => a.SortOrder).ToListAsync();
            return areas.Select(a =>
            {
                var owner = owners.GetValueOrDefault((a.County, a.District));
                return new AreaOwner(a.County, a.District, a.ZipCode, owner?.OfficeId, owner?.Office?.OfficeName);
            }).ToList();
        }

        /// <summary>
        /// 指定行政區的負責單位；officeId 為 null 時停止提供到府收件
        /// 原單位收件人員在該區的責任區會一併移除。已登記的預約仍由原單位處理
        /// </summary>
        public async Task SetAreaOfficeAsync(PickupActor actor, string county, string district, int? officeId)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            var area = await context.OfficeAreas.FindAsync(county, district);
            if (area?.OfficeId == officeId)
            {
                return;
            }

            if (officeId is not null && await context.PostOffices.FindAsync(officeId) is not { IsCenter: false })
            {
                throw new InvalidOperationException("負責單位必須是責任局底下的單位");
            }

            context.CourierAreas.RemoveRange(await context.CourierAreas.Where(c => c.County == county && c.District == district).ToListAsync());
            if (officeId is null)
            {
                context.OfficeAreas.Remove(area!);
            }
            else if (area is null)
            {
                context.OfficeAreas.Add(new OfficeArea { County = county, District = district, OfficeId = officeId.Value });
            }
            else
            {
                area.OfficeId = officeId.Value;
            }
            await context.SaveChangesAsync();
        }

        /// <summary>單位的收件人員 (啟用中)</summary>
        public async Task<List<CourierOption>> GetOfficeCouriersAsync(int officeId)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await context.Users
                .Where(u => u.IsActive && u.OfficeId == officeId && u.Roles.Any(r => r.RoleCode == AppRoles.Courier))
                .OrderBy(u => u.UserId)
                .Select(u => new CourierOption(u.UserId, u.FullName ?? u.Username, officeId, u.Office!.OfficeName))
                .ToListAsync();
        }

        /// <summary>設定行政區的收件人員與順位 (取代原本的設定)</summary>
        public async Task SaveCourierAreasAsync(PickupActor actor, string county, string district, IReadOnlyDictionary<int, int> priorities)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            var area = await context.OfficeAreas.FindAsync(county, district) ?? throw new InvalidOperationException($"{county}{district}沒有負責單位");

            var valid = await context.Users
                .Where(u => u.OfficeId == area.OfficeId && u.Roles.Any(r => r.RoleCode == AppRoles.Courier))
                .Select(u => u.UserId)
                .ToListAsync();
            if (priorities.Keys.Except(valid).Any())
            {
                throw new InvalidOperationException("收件人員必須屬於該行政區的負責單位");
            }

            var existing = await context.CourierAreas.Where(c => c.County == county && c.District == district).ToListAsync();
            context.CourierAreas.RemoveRange(existing.Where(c => !priorities.ContainsKey(c.UserId)));
            foreach (var (userId, priority) in priorities)
            {
                var item = existing.FirstOrDefault(c => c.UserId == userId);
                if (item is null)
                {
                    context.CourierAreas.Add(new CourierArea { UserId = userId, County = county, District = district, Priority = priority });
                }
                else
                {
                    item.Priority = priority;
                }
            }
            await context.SaveChangesAsync();
        }

        // ========== 收件時段、假日 ==========

        public async Task<List<PickupTimeSlot>> GetSlotsAsync(bool activeOnly = true)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await context.PickupTimeSlots.AsNoTracking()
                .Where(s => !activeOnly || s.IsActive)
                .OrderBy(s => s.SortOrder).ThenBy(s => s.SlotId)
                .ToListAsync();
        }

        /// <summary>時段選項，例如「上午 09:00-12:00」</summary>
        public async Task<List<BaseOption<int?>>> GetSlotOptionsAsync() =>
            (await GetSlotsAsync()).Select(s => new BaseOption<int?>(s.SlotId, $"{s.SlotName} {s.StartTime:HH:mm}-{s.EndTime:HH:mm}")).ToList();

        public async Task SaveSlotAsync(PickupActor actor, SlotForm form)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            var slot = form.SlotId == 0 ? new PickupTimeSlot() : await context.PickupTimeSlots.FindAsync(form.SlotId) ?? throw new InvalidOperationException("找不到指定的時段");
            var name = form.SlotName!.Trim();
            if (await context.PickupTimeSlots.AnyAsync(s => s.SlotName == name && s.SlotId != form.SlotId))
            {
                throw new InvalidOperationException($"時段「{name}」已存在");
            }

            slot.SlotName = name;
            slot.StartTime = TimeOnly.ParseExact(form.StartTime!, "HH:mm");
            slot.EndTime = TimeOnly.ParseExact(form.EndTime!, "HH:mm");
            slot.SortOrder = form.SortOrder ?? 0;
            slot.IsActive = form.IsActive;
            if (form.SlotId == 0)
            {
                context.PickupTimeSlots.Add(slot);
            }
            await context.SaveChangesAsync();
        }

        public async Task<WorkCalendar> GetCalendarAsync()
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return new WorkCalendar(await context.Holidays.AsNoTracking().ToListAsync());
        }

        public async Task<List<Holiday>> GetHolidaysAsync(int year)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var start = new DateTime(year, 1, 1);
            var end = start.AddYears(1);
            return await context.Holidays.AsNoTracking().Where(h => h.HolidayDate >= start && h.HolidayDate < end).OrderBy(h => h.HolidayDate).ToListAsync();
        }

        /// <summary>新增或修改假日 (同一天只有一筆)</summary>
        public async Task SaveHolidayAsync(PickupActor actor, HolidayForm form)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            var date = form.HolidayDate!.Value.Date;
            var holiday = await context.Holidays.FindAsync(date);
            if (holiday is null)
            {
                holiday = new Holiday { HolidayDate = date };
                context.Holidays.Add(holiday);
            }
            holiday.HolidayName = form.HolidayName!.Trim();
            holiday.IsWorkday = form.IsWorkday;
            await context.SaveChangesAsync();
        }

        public async Task DeleteHolidayAsync(PickupActor actor, DateTime date)
        {
            RequireAdmin(actor);
            await using var context = await _contextFactory.CreateDbContextAsync();
            if (await context.Holidays.FindAsync(date.Date) is { } holiday)
            {
                context.Holidays.Remove(holiday);
                await context.SaveChangesAsync();
            }
        }

        private static void RequireAdmin(PickupActor actor)
        {
            if (!actor.IsAdmin)
            {
                throw new InvalidOperationException("只有系統管理員可以維護基本資料");
            }
        }

        private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
