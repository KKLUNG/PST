using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    // 查詢與資料範圍
    public partial class PickupService
    {
        /// <summary>查詢畫面最多顯示的筆數</summary>
        public const int MaxSearchRows = 500;

        // ========== 資料範圍 ==========

        /// <summary>所屬單位；掛在責任局的人包含底下所有單位</summary>
        private static IQueryable<PickupRequest> InOffice(IQueryable<PickupRequest> query, PickupActor actor)
        {
            if (actor.IsAdmin)
            {
                return query;
            }

            // 沒有所屬單位時以 0 比對，不會有符合的單位
            var officeId = actor.OfficeId ?? 0;
            return query.Where(r => r.OfficeId == officeId || r.Office!.ParentOfficeId == officeId);
        }

        /// <summary>受理人員：所屬單位，加上自己登記或匯入的預約</summary>
        private static IQueryable<PickupRequest> InClerkScope(IQueryable<PickupRequest> query, PickupActor actor)
        {
            if (actor.IsAdmin)
            {
                return query;
            }

            var officeId = actor.OfficeId ?? 0;
            return query.Where(r => r.OfficeId == officeId || r.Office!.ParentOfficeId == officeId || r.CreatedBy == actor.UserId);
        }

        /// <summary>收件清單與結果登錄：派工人員看所屬單位，收件人員只看派給自己的</summary>
        private static IQueryable<PickupRequest> InAssignmentScope(IQueryable<PickupRequest> query, PickupActor actor)
        {
            if (actor.IsDispatcher)
            {
                return InOffice(query, actor);
            }

            return query.Where(r => r.Assignments.Any(a => a.CourierId == actor.UserId &&
                (a.IsCurrent || a.Result == PickupResult.NotHome || a.Result == PickupResult.Refused || a.Result == PickupResult.Other)));
        }

        /// <summary>依角色決定看得到的預約 (首頁、行事曆、明細)</summary>
        private static IQueryable<PickupRequest> InScope(IQueryable<PickupRequest> query, PickupActor actor)
        {
            if (actor.IsClerk)
            {
                return InClerkScope(query, actor);
            }

            return actor.IsDispatcher || actor.IsCourier ? InAssignmentScope(query, actor) : query.Where(r => false);
        }

        // ========== 查詢 ==========

        /// <summary>預約管理的查詢，最多 MaxSearchRows 筆 (收件日期新的在前)</summary>
        public async Task<List<PickupRow>> SearchAsync(PickupActor actor, PickupQuery query)
        {
            Require(actor.IsClerk, "查詢預約");
            await using var context = await _contextFactory.CreateDbContextAsync();
            var requests = InClerkScope(context.PickupRequests, actor);

            if (Clean(query.No) is { } no)
            {
                requests = requests.Where(r => r.PickupNo.Contains(no) || (r.ExternalNo != null && r.ExternalNo.Contains(no)));
            }

            if (Clean(query.Mobile) is { } mobile)
            {
                requests = requests.Where(r => r.Mobile == mobile);
            }

            if (Clean(query.ContactName) is { } contactName)
            {
                requests = requests.Where(r => r.ContactName.Contains(contactName));
            }

            if (!string.IsNullOrEmpty(query.Status))
            {
                requests = requests.Where(r => r.Status == query.Status);
            }

            if (query.DateFrom is { } from)
            {
                requests = requests.Where(r => r.PickupDate >= from.Date);
            }

            if (query.DateTo is { } to)
            {
                requests = requests.Where(r => r.PickupDate <= to.Date);
            }

            return await ToRowsAsync(context, requests.OrderByDescending(r => r.PickupDate).ThenByDescending(r => r.PickupId).Take(MaxSearchRows));
        }

        /// <summary>單筆明細：含派工紀錄與狀態歷程</summary>
        public async Task<PickupDetail> GetDetailAsync(PickupActor actor, long pickupId)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var row = (await ToRowsAsync(context, InScope(context.PickupRequests, actor).Where(r => r.PickupId == pickupId))).FirstOrDefault()
                ?? throw new InvalidOperationException(NotFoundMessage);
            var created = await context.PickupRequests.Where(r => r.PickupId == pickupId).Select(r => new { r.CreatedBy, r.CreatedAt }).FirstAsync();
            var assignments = await context.PickupAssignments.AsNoTracking().Where(a => a.PickupId == pickupId).OrderBy(a => a.AssignmentId).ToListAsync();
            var logs = await context.PickupStatusLogs.AsNoTracking().Where(l => l.PickupId == pickupId).OrderBy(l => l.LogId).ToListAsync();
            var slots = await context.PickupTimeSlots.AsNoTracking().ToDictionaryAsync(s => s.SlotId, s => s.SlotName);

            var userIds = assignments.SelectMany(a => new[] { a.CourierId, a.AssignedBy, a.SuggestedCourierId ?? 0 })
                .Concat(logs.Select(l => l.ChangedBy)).Append(created.CreatedBy).Distinct().ToList();
            var names = await context.Users.Where(u => userIds.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId, u => u.FullName ?? u.Username);
            string NameOf(int id) => names.GetValueOrDefault(id, "（不明）");

            return new PickupDetail(
                row,
                NameOf(created.CreatedBy),
                created.CreatedAt,
                assignments.Select(a => new PickupAssignmentRow(
                    a.AssignedAt, NameOf(a.CourierId), a.SuggestedCourierId is { } id ? NameOf(id) : null, NameOf(a.AssignedBy),
                    a.PickupDate, slots.GetValueOrDefault(a.SlotId, string.Empty), a.PrintedAt, a.Result, a.ResultAt, a.ResultRemark)).ToList(),
                logs.Select(l => new PickupLogRow(l.ChangedAt, l.FromStatus, l.ToStatus, l.Reason, NameOf(l.ChangedBy))).ToList());
        }

        /// <summary>
        /// 派工畫面：指定日期的預約、建議人選與各收件人員工作量。未收成的預約不分日期，因為都需要處理
        /// </summary>
        public async Task<DispatchBoard> GetDispatchBoardAsync(PickupActor actor, DateTime date, string status, int? officeId = null)
        {
            Require(actor.IsDispatcher, "派工");
            await using var context = await _contextFactory.CreateDbContextAsync();

            var requests = InOffice(context.PickupRequests, actor).Where(r => r.Status == status);
            if (officeId is not null)
            {
                requests = requests.Where(r => r.OfficeId == officeId);
            }
            if (status != PickupStatus.Failed)
            {
                requests = requests.Where(r => r.PickupDate == date.Date);
            }

            var rows = await ToRowsAsync(context, requests.OrderBy(r => r.PickupDate).ThenBy(r => r.Slot!.SortOrder).ThenBy(r => r.ZipCode).ThenBy(r => r.PickupId));

            var couriers = (await LoadCourierOptionsAsync(context, actor)).Where(c => officeId is null || c.OfficeId == officeId).ToList();
            var courierIds = couriers.Select(c => c.CourierId).ToList();
            var loads = await context.PickupAssignments
                .Where(a => a.IsCurrent && a.PickupDate == date.Date && courierIds.Contains(a.CourierId))
                .Select(a => new { a.CourierId, a.SlotId, Quantity = context.PickupItems.Where(i => i.PickupId == a.PickupId).Sum(i => i.Quantity) })
                .ToListAsync();

            if (status == PickupStatus.Pending)
            {
                var officeOf = couriers.ToDictionary(c => c.CourierId, c => c.OfficeId);
                var areas = await context.CourierAreas.AsNoTracking().Where(a => courierIds.Contains(a.UserId)).ToListAsync();
                var counts = loads.GroupBy(l => (l.CourierId, date.Date)).ToDictionary(g => g.Key, g => g.Count());

                // 各單位分開計算：預約保存的負責單位可能與目前轄區不同，只能派給該單位的人
                foreach (var group in rows.GroupBy(r => r.OfficeId))
                {
                    var suggestions = PickupRules.SuggestCouriers(
                        group.Select(r => (r.PickupId, r.County, r.District, r.PickupDate)),
                        areas.Where(a => officeOf[a.UserId] == group.Key).ToList(),
                        counts);
                    foreach (var row in group)
                    {
                        row.SuggestedCourierId = suggestions.TryGetValue(row.PickupId, out var id) ? id : null;
                    }
                }
            }

            return new DispatchBoard(rows, couriers.Select(c => new CourierLoad(
                c.CourierId, c.Name, c.OfficeId, c.OfficeName,
                loads.Where(l => l.CourierId == c.CourierId).GroupBy(l => l.SlotId).ToDictionary(g => g.Key, g => new SlotLoad(g.Count(), g.Sum(l => l.Quantity))))).ToList());
        }

        /// <summary>各日期的待派工筆數 (派工畫面用來切換日期)</summary>
        public async Task<List<(DateTime Date, int Count)>> GetPendingDatesAsync(PickupActor actor)
        {
            Require(actor.IsDispatcher, "派工");
            await using var context = await _contextFactory.CreateDbContextAsync();
            var dates = await InOffice(context.PickupRequests, actor)
                .Where(r => r.Status == PickupStatus.Pending)
                .GroupBy(r => r.PickupDate)
                .Select(g => new { Date = g.Key, Count = g.Count() })
                .OrderBy(g => g.Date)
                .ToListAsync();
            return dates.Select(d => (d.Date, d.Count)).ToList();
        }

        /// <summary>收件清單：指定日期派工中的預約，依人員、時段、行政區、地址排序</summary>
        public async Task<List<PickupRow>> GetPickupListAsync(PickupActor actor, DateTime date, int? courierId)
        {
            Require(actor.IsDispatcher || actor.IsCourier, "查詢收件清單");
            await using var context = await _contextFactory.CreateDbContextAsync();
            var requests = InAssignmentScope(context.PickupRequests, actor).Where(r => r.Status == PickupStatus.Assigned && r.PickupDate == date.Date);
            if (CourierFilter(actor, courierId) is { } id)
            {
                requests = requests.Where(r => r.Assignments.Any(a => a.IsCurrent && a.CourierId == id));
            }

            return InVisitOrder(await ToRowsAsync(context, requests));
        }

        /// <summary>結果登錄：期間內已派工、已收件、未收成的預約</summary>
        public async Task<List<PickupRow>> GetResultRowsAsync(PickupActor actor, DateTime from, DateTime to, int? courierId, bool onlyUnrecorded)
        {
            Require(actor.IsDispatcher || actor.IsCourier, "登錄收件結果");
            await using var context = await _contextFactory.CreateDbContextAsync();
            var requests = InAssignmentScope(context.PickupRequests, actor).Where(r => r.PickupDate >= from.Date && r.PickupDate <= to.Date);
            requests = onlyUnrecorded
                ? requests.Where(r => r.Status == PickupStatus.Assigned)
                : requests.Where(r => r.Status == PickupStatus.Assigned || r.Status == PickupStatus.Collected || r.Status == PickupStatus.Failed);

            var rows = await ToRowsAsync(context, requests);
            return InVisitOrder(CourierFilter(actor, courierId) is { } id ? rows.Where(r => r.CourierId == id) : rows);
        }

        /// <summary>期間內每日每種狀態的筆數</summary>
        public async Task<List<DayStatusCount>> GetDayCountsAsync(PickupActor actor, DateTime from, DateTime to)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await CountByDayAsync(InScope(context.PickupRequests, actor).Where(r => r.PickupDate >= from.Date && r.PickupDate <= to.Date));
        }

        /// <summary>指定日期的所有預約 (行事曆點選日期後的明細)</summary>
        public async Task<List<PickupRow>> GetDayRowsAsync(PickupActor actor, DateTime date)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await ToRowsAsync(context, InScope(context.PickupRequests, actor)
                .Where(r => r.PickupDate == date.Date)
                .OrderBy(r => r.Slot!.SortOrder).ThenBy(r => r.ZipCode).ThenBy(r => r.PickupId));
        }

        /// <summary>首頁看板</summary>
        public async Task<PickupDashboard> GetDashboardAsync(PickupActor actor)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            var today = Today;
            var scope = InScope(context.PickupRequests, actor);
            var calendar = await LoadCalendarAsync(context);

            // 今天 (含假日) 加上之後 4 個工作日
            var days = new List<DateTime> { today };
            while (days.Count < 5)
            {
                days.Add(calendar.NextWorkday(days[^1]));
            }

            var last = days[^1];
            var counts = await CountByDayAsync(scope.Where(r => r.PickupDate >= today && r.PickupDate <= last));
            return new PickupDashboard(
                counts.Where(c => c.Date == today).ToDictionary(c => c.Status, c => c.Requests),
                await scope.CountAsync(r => r.Status == PickupStatus.Pending && r.PickupDate < today),
                await scope.CountAsync(r => r.Status == PickupStatus.Failed),
                await scope.CountAsync(r => r.Status == PickupStatus.Assigned && r.PickupDate < today),
                days,
                counts);
        }

        /// <summary>看得到的收件人員 (下拉選單用)；收件人員只看得到自己</summary>
        public async Task<List<CourierOption>> GetCouriersAsync(PickupActor actor)
        {
            await using var context = await _contextFactory.CreateDbContextAsync();
            return await LoadCourierOptionsAsync(context, actor);
        }

        // ========== 共用 ==========

        private static List<PickupRow> InVisitOrder(IEnumerable<PickupRow> rows) => rows
            .OrderBy(r => r.PickupDate)
            .ThenBy(r => r.CourierId)
            .ThenBy(r => r.SlotOrder)
            .ThenBy(r => r.ZipCode)
            .ThenBy(r => r.AddressDetail, StringComparer.Ordinal)
            .ToList();

        private static async Task<List<DayStatusCount>> CountByDayAsync(IQueryable<PickupRequest> requests)
        {
            var rows = await requests.Select(r => new { r.PickupDate, r.Status, Quantity = r.Items.Sum(i => i.Quantity) }).ToListAsync();
            return rows.GroupBy(r => (r.PickupDate, r.Status))
                .Select(g => new DayStatusCount(g.Key.PickupDate, g.Key.Status, g.Count(), g.Sum(r => r.Quantity)))
                .ToList();
        }

        /// <summary>只有收件角色的人固定查自己；派工人員依選擇</summary>
        private static int? CourierFilter(PickupActor actor, int? courierId) => actor.IsDispatcher ? courierId : actor.UserId;

        private static async Task<List<CourierOption>> LoadCourierOptionsAsync(ApplicationDbContext context, PickupActor actor)
        {
            var users = context.Users.Where(u => u.IsActive && u.OfficeId != null && u.Roles.Any(r => r.RoleCode == AppRoles.Courier));
            if (!actor.IsDispatcher)
            {
                users = users.Where(u => u.UserId == actor.UserId);
            }
            else if (!actor.IsAdmin)
            {
                var officeId = actor.OfficeId ?? 0;
                users = users.Where(u => u.OfficeId == officeId || u.Office!.ParentOfficeId == officeId);
            }

            return await users
                .OrderBy(u => u.Office!.OfficeCode).ThenBy(u => u.UserId)
                .Select(u => new CourierOption(u.UserId, u.FullName ?? u.Username, u.OfficeId!.Value, u.Office!.OfficeName))
                .ToListAsync();
        }

        private static async Task<List<PickupRow>> ToRowsAsync(ApplicationDbContext context, IQueryable<PickupRequest> query)
        {
            var mailTypes = await context.Parameters.AsNoTracking()
                .Where(p => p.SetItem == PickupRules.MailTypeSetItem)
                .ToDictionaryAsync(p => p.SetType, p => p.SetValue);

            var requests = await query
                .Include(r => r.Office)
                .Include(r => r.Slot)
                .Include(r => r.Items)
                .Include(r => r.Assignments).ThenInclude(a => a.Courier)
                .AsNoTracking()
                .ToListAsync();

            return requests.Select(r =>
            {
                // 進行中或最近一次的派工 (例如未收成)；改期後待派工的預約不顯示舊的派工
                var assignment = r.Status == PickupStatus.Pending ? null : r.Assignments.OrderByDescending(a => a.AssignmentId).FirstOrDefault();
                return new PickupRow
                {
                    PickupId = r.PickupId,
                    PickupNo = r.PickupNo,
                    Source = r.Source,
                    ExternalNo = r.ExternalNo,
                    OfficeId = r.OfficeId,
                    OfficeName = r.Office?.OfficeName ?? string.Empty,
                    ContactName = r.ContactName,
                    Mobile = r.Mobile,
                    Tel = r.Tel,
                    County = r.County,
                    District = r.District,
                    ZipCode = r.ZipCode,
                    AddressDetail = r.AddressDetail,
                    PickupDate = r.PickupDate,
                    SlotId = r.SlotId,
                    SlotName = r.Slot?.SlotName ?? string.Empty,
                    SlotOrder = r.Slot?.SortOrder ?? 0,
                    Status = r.Status,
                    Remark = r.Remark,
                    CancelReason = r.CancelReason,
                    RowVersion = r.RowVersion,
                    Items = r.Items.OrderBy(i => i.LineNo)
                        .Select(i => new PickupRowItem(i.LineNo, i.MailType, mailTypes.GetValueOrDefault(i.MailType, i.MailType), i.Quantity, i.EstUnitWeightKg, i.ActualQuantity, i.ActualWeightKg))
                        .ToList(),
                    CourierId = assignment?.CourierId,
                    CourierName = assignment?.Courier?.FullName,
                    PrintedAt = assignment?.PrintedAt,
                    Result = assignment?.Result,
                    ResultAt = assignment?.ResultAt,
                    ResultRemark = assignment?.ResultRemark,
                };
            }).ToList();
        }
    }
}
