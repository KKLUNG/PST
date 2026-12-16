using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using BaseComponents;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>
    /// 到府收件預約：登記、派工、改派、改期、列印、登錄結果、取消
    /// 狀態只能由本服務變更，並在同一次交易中寫入狀態歷程。查詢見 PickupService.Queries.cs
    /// 不符合規定時擲出 InvalidOperationException，訊息可直接顯示給使用者
    /// </summary>
    public partial class PickupService
    {
        private const string ConflictMessage = "資料已被其他人更新，請重新查詢後再處理";
        private const string NotFoundMessage = "找不到預約，或沒有處理此預約的權限";

        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
        private readonly IPickupNoGenerator _noGenerator;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<PickupService> _logger;

        public PickupService(
            IDbContextFactory<ApplicationDbContext> contextFactory,
            IPickupNoGenerator noGenerator,
            TimeProvider timeProvider,
            ILogger<PickupService> logger)
        {
            _contextFactory = contextFactory;
            _noGenerator = noGenerator;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        /// <summary>目前時間 (精確到秒，與資料表的 DATETIME2(0) 一致)</summary>
        public DateTime Now
        {
            get
            {
                var now = _timeProvider.GetLocalNow().DateTime;
                return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            }
        }

        public DateTime Today => Now.Date;

        // ========== 登記、修改、匯入 ==========

        /// <summary>登記預約，回傳預約編號</summary>
        public async Task<string> CreateAsync(PickupActor actor, PickupForm form)
        {
            Require(actor.IsClerk, "登記預約");
            var pickupNo = string.Empty;

            await WriteAsync(async context =>
            {
                var calendar = await LoadCalendarAsync(context);
                if (PickupRules.CheckBookingDate(form.PickupDate!.Value, Today, calendar) is { } dateError)
                {
                    throw new InvalidOperationException(dateError);
                }

                var request = new PickupRequest();
                await ApplyFormAsync(context, request, form);
                await AddRequestAsync(context, actor, request, "登記");
                await context.SaveChangesAsync();
                pickupNo = request.PickupNo;
            });

            _logger.LogInformation("登記預約 {PickupNo}", pickupNo);
            return pickupNo;
        }

        /// <summary>修改待派工的預約；地址變更時重新判斷負責單位</summary>
        public Task UpdateAsync(PickupActor actor, long pickupId, PickupForm form)
        {
            Require(actor.IsClerk, "修改預約");

            return WriteAsync(async context =>
            {
                var request = await LoadAsync(context, InClerkScope(context.PickupRequests.Include(r => r.Items), actor), pickupId, form.RowVersion);
                if (request.Status != PickupStatus.Pending)
                {
                    throw new InvalidOperationException($"預約 {request.PickupNo} 為「{PickupStatus.NameOf(request.Status)}」，只有待派工的預約可以修改");
                }

                // 沒有改日期時不重新檢查，否則收件當天就無法修改電話等資料
                if (form.PickupDate!.Value.Date != request.PickupDate.Date &&
                    PickupRules.CheckBookingDate(form.PickupDate.Value, Today, await LoadCalendarAsync(context)) is { } dateError)
                {
                    throw new InvalidOperationException(dateError);
                }

                await ApplyFormAsync(context, request, form);
                AddLog(context, actor, request, request.Status, request.Status, "修改預約內容");
                await context.SaveChangesAsync();
            });
        }

        /// <summary>
        /// 匯入 EZPost 預約：先檢查全部資料，任一列有誤時整批不匯入
        /// </summary>
        /// <returns>錯誤清單；空白表示全部匯入成功</returns>
        public async Task<IReadOnlyList<string>> ImportAsync(PickupActor actor, IReadOnlyList<EzPostRow> rows, string fileName)
        {
            Require(actor.IsClerk, "匯入預約");
            var errors = new List<string>();

            await WriteAsync(async context =>
            {
                errors.Clear();
                var externalNos = rows.Select(r => r.ExternalNo).ToList();
                var existing = (await context.PickupRequests
                    .Where(r => r.ExternalNo != null && externalNos.Contains(r.ExternalNo))
                    .Select(r => r.ExternalNo!)
                    .ToListAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var row in rows)
                {
                    if (existing.Contains(row.ExternalNo))
                    {
                        errors.Add($"第 {row.LineNo} 列：EZPost 編號 {row.ExternalNo} 已匯入過");
                        continue;
                    }

                    // 匯入的預約已由 EZPost 受理，只檢查日期不早於今天，不套用登記的預約期限
                    if (row.Form.PickupDate!.Value.Date < Today)
                    {
                        errors.Add($"第 {row.LineNo} 列：收件日期不可早於今天");
                        continue;
                    }

                    var request = new PickupRequest { Source = PickupSource.EzPost, ExternalNo = row.ExternalNo };
                    try
                    {
                        await ApplyFormAsync(context, request, row.Form);
                    }
                    catch (InvalidOperationException ex)
                    {
                        errors.Add($"第 {row.LineNo} 列：{ex.Message}");
                        continue;
                    }

                    if (errors.Count == 0)
                    {
                        await AddRequestAsync(context, actor, request, $"匯入 {fileName}");
                    }
                }

                if (errors.Count == 0)
                {
                    await context.SaveChangesAsync();
                }
            });

            if (errors.Count == 0)
            {
                _logger.LogInformation("匯入 EZPost 預約 {Count} 筆", rows.Count);
            }
            return errors;
        }

        // ========== 派工、改派、改期 ==========

        /// <summary>派工：可一次處理多筆，任一筆不符合規定時全部不派</summary>
        public Task AssignAsync(PickupActor actor, IReadOnlyList<AssignInput> inputs)
        {
            Require(actor.IsDispatcher, "派工");

            return WriteAsync(async context =>
            {
                var couriers = await LoadCouriersAsync(context, inputs.Select(i => i.CourierId));
                foreach (var input in inputs)
                {
                    var request = await LoadAsync(context, InOffice(context.PickupRequests, actor), input.PickupId, input.RowVersion);
                    if (request.Status != PickupStatus.Pending)
                    {
                        throw new InvalidOperationException($"預約 {request.PickupNo} 為「{PickupStatus.NameOf(request.Status)}」，不可派工");
                    }

                    if (request.PickupDate.Date < Today)
                    {
                        throw new InvalidOperationException($"預約 {request.PickupNo} 的收件日期已過，請先由受理人員修改日期");
                    }

                    var courier = CheckCourier(couriers, input.CourierId, request);
                    AddAssignment(context, actor, request, courier, input.SuggestedCourierId);
                    ChangeStatus(context, actor, request, PickupStatus.Assigned, $"派工給 {courier.FullName}");
                }

                await context.SaveChangesAsync();
            });
        }

        /// <summary>改派：結束原派工並新增一筆</summary>
        public Task ReassignAsync(PickupActor actor, long pickupId, byte[] rowVersion, int courierId, string? reason)
        {
            Require(actor.IsDispatcher, "改派");

            return WriteAsync(async context =>
            {
                var request = await LoadAsync(context, InOffice(context.PickupRequests.Include(r => r.Assignments), actor), pickupId, rowVersion);
                var current = RequireAssigned(request, "改派");
                if (current.CourierId == courierId)
                {
                    throw new InvalidOperationException("新的收件人員與目前相同");
                }

                var couriers = await LoadCouriersAsync(context, [courierId, current.CourierId]);
                var courier = CheckCourier(couriers, courierId, request);
                var previous = couriers.GetValueOrDefault(current.CourierId)?.FullName;

                EndAssignment(current, PickupResult.Reassigned, Now, reason);
                ChangeStatus(context, actor, request, PickupStatus.Assigned, WithReason($"由 {previous} 改派給 {courier.FullName}", reason));
                // 必須先存檔結束舊的派工，再新增新的派工，否則會違反「同一預約最多一筆有效派工」的唯一索引
                await context.SaveChangesAsync();

                AddAssignment(context, actor, request, courier, null);
                await context.SaveChangesAsync();
            });
        }

        /// <summary>改期：已派工或未收成的預約退回待派工</summary>
        public Task RescheduleAsync(PickupActor actor, long pickupId, byte[] rowVersion, DateTime date, int slotId, string? reason)
        {
            Require(actor.IsDispatcher, "改期");

            return WriteAsync(async context =>
            {
                var request = await LoadAsync(context, InOffice(context.PickupRequests.Include(r => r.Assignments), actor), pickupId, rowVersion);
                if (request.Status is not (PickupStatus.Assigned or PickupStatus.Failed))
                {
                    throw new InvalidOperationException($"預約 {request.PickupNo} 為「{PickupStatus.NameOf(request.Status)}」，不可改期");
                }

                if (PickupRules.CheckRescheduleDate(date, Today, await LoadCalendarAsync(context)) is { } dateError)
                {
                    throw new InvalidOperationException(dateError);
                }

                await CheckSlotAsync(context, slotId);

                if (request.Assignments.FirstOrDefault(a => a.IsCurrent) is { } current)
                {
                    EndAssignment(current, PickupResult.Rescheduled, Now, reason);
                }

                var oldDate = request.PickupDate;
                request.PickupDate = date.Date;
                request.SlotId = slotId;
                ChangeStatus(context, actor, request, PickupStatus.Pending,
                    WithReason($"由 {BaseDateFormat.ToRoc(oldDate)} 改期至 {BaseDateFormat.ToRoc(date)}", reason));
                await context.SaveChangesAsync();
            });
        }

        // ========== 列印、結果、取消 ==========

        /// <summary>記錄收件清單的列印時間 (不寫入狀態歷程)</summary>
        public Task MarkPrintedAsync(PickupActor actor, IReadOnlyCollection<long> pickupIds)
        {
            Require(actor.IsDispatcher || actor.IsCourier, "列印收件清單");

            return WriteAsync(async context =>
            {
                var requests = await InAssignmentScope(context.PickupRequests.Include(r => r.Assignments), actor)
                    .Where(r => pickupIds.Contains(r.PickupId) && r.Status == PickupStatus.Assigned)
                    .ToListAsync();
                foreach (var assignment in requests.SelectMany(r => r.Assignments).Where(a => a.IsCurrent))
                {
                    assignment.PrintedAt = Now;
                }
                await context.SaveChangesAsync();
            });
        }

        /// <summary>登錄收件結果：可一次處理多筆，任一筆不符合規定時全部不登錄</summary>
        public Task RecordResultsAsync(PickupActor actor, IReadOnlyList<ResultInput> inputs)
        {
            Require(actor.IsDispatcher || actor.IsCourier, "登錄收件結果");

            return WriteAsync(async context =>
            {
                foreach (var input in inputs)
                {
                    var request = await LoadAsync(
                        context,
                        InAssignmentScope(context.PickupRequests.Include(r => r.Assignments).Include(r => r.Items), actor),
                        input.PickupId,
                        input.RowVersion);
                    var current = RequireAssigned(request, "登錄結果");

                    if (PickupRules.CheckResultTime(input.ResultAt, request.PickupDate, Now) is { } timeError)
                    {
                        throw new InvalidOperationException($"預約 {request.PickupNo}：{timeError}");
                    }

                    if (input.Result == PickupResult.Collected)
                    {
                        ApplyActualItems(request, input.Items);
                        current.Result = PickupResult.Collected;
                        current.ResultAt = input.ResultAt;
                        current.ResultRemark = Clean(input.Remark);
                        ChangeStatus(context, actor, request, PickupStatus.Collected, WithReason(PickupResult.NameOf(input.Result), input.Remark));
                    }
                    else if (PickupResult.FailureCodes.Contains(input.Result))
                    {
                        if (input.Result == PickupResult.Other && string.IsNullOrWhiteSpace(input.Remark))
                        {
                            throw new InvalidOperationException($"預約 {request.PickupNo}：選擇「{PickupResult.NameOf(PickupResult.Other)}」時須填寫說明");
                        }

                        EndAssignment(current, input.Result, input.ResultAt, input.Remark);
                        ChangeStatus(context, actor, request, PickupStatus.Failed, WithReason(PickupResult.NameOf(input.Result), input.Remark));
                    }
                    else
                    {
                        throw new InvalidOperationException($"預約 {request.PickupNo}：請選擇收件結果");
                    }
                }

                await context.SaveChangesAsync();
            });
        }

        /// <summary>取消預約 (預約只能取消，不能刪除)</summary>
        public Task CancelAsync(PickupActor actor, long pickupId, byte[] rowVersion, string? reason)
        {
            Require(actor.IsClerk, "取消預約");
            if (string.IsNullOrWhiteSpace(reason))
            {
                throw new InvalidOperationException("請填寫取消原因");
            }

            return WriteAsync(async context =>
            {
                var request = await LoadAsync(context, InClerkScope(context.PickupRequests.Include(r => r.Assignments), actor), pickupId, rowVersion);
                if (!PickupRules.CanChange(request.Status, PickupStatus.Cancelled))
                {
                    throw new InvalidOperationException($"預約 {request.PickupNo} 為「{PickupStatus.NameOf(request.Status)}」，不可取消");
                }

                if (request.Assignments.FirstOrDefault(a => a.IsCurrent) is { } current)
                {
                    EndAssignment(current, PickupResult.Cancelled, Now, reason);
                }

                request.CancelReason = reason.Trim();
                ChangeStatus(context, actor, request, PickupStatus.Cancelled, reason.Trim());
                await context.SaveChangesAsync();
            });
        }

        // ========== 共用 ==========

        private static void Require(bool allowed, string action)
        {
            if (!allowed)
            {
                throw new InvalidOperationException($"沒有{action}的權限");
            }
        }

        /// <summary>
        /// 在交易中執行寫入。Program.cs 啟用了連線失敗重試，自行開啟交易時必須透過 ExecutionStrategy，且每次重試使用新的 DbContext
        /// </summary>
        private async Task WriteAsync(Func<ApplicationDbContext, Task> work)
        {
            try
            {
                await using var strategyContext = await _contextFactory.CreateDbContextAsync();
                await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    await using var context = await _contextFactory.CreateDbContextAsync();
                    await using var transaction = await context.Database.BeginTransactionAsync();
                    await work(context);
                    await transaction.CommitAsync();
                });
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new InvalidOperationException(ConflictMessage);
            }
            // 2601、2627：違反唯一索引。兩人同時處理同一筆，或同時匯入相同的 EZPost 編號
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 } sql)
            {
                throw new InvalidOperationException(sql.Message.Contains("UX_PICKUP_REQUEST_EXTERNAL_NO")
                    ? "有 EZPost 編號已由其他人匯入，整批未匯入，請重新上傳"
                    : ConflictMessage);
            }
        }

        private static async Task<PickupRequest> LoadAsync(ApplicationDbContext context, IQueryable<PickupRequest> scope, long pickupId, byte[] rowVersion)
        {
            var request = await scope.FirstOrDefaultAsync(r => r.PickupId == pickupId) ?? throw new InvalidOperationException(NotFoundMessage);
            // 以畫面讀取當時的版本比對，其他人在這之間改過就會發現
            context.Entry(request).Property(r => r.RowVersion).OriginalValue = rowVersion;
            return request;
        }

        /// <summary>變更狀態的唯一入口：檢查轉換規則、更新時間、寫入歷程</summary>
        private void ChangeStatus(ApplicationDbContext context, PickupActor actor, PickupRequest request, string to, string reason)
        {
            if (!PickupRules.CanChange(request.Status, to))
            {
                throw new InvalidOperationException($"預約 {request.PickupNo} 不可由「{PickupStatus.NameOf(request.Status)}」改為「{PickupStatus.NameOf(to)}」");
            }

            var from = request.Status;
            request.Status = to;
            AddLog(context, actor, request, from, to, reason);
        }

        private void AddLog(ApplicationDbContext context, PickupActor actor, PickupRequest request, string? from, string to, string reason)
        {
            request.StatusLogs.Add(new PickupStatusLog
            {
                FromStatus = from,
                ToStatus = to,
                Reason = reason.Length <= 200 ? reason : reason[..200],
                ChangedBy = actor.UserId,
                ChangedAt = Now,
            });

            if (from is not null)
            {
                request.UpdatedAt = Now;
                // 同一秒內連續修改時時間相同，仍要強制更新主檔，ROW_VERSION 才會檢查並改變
                context.Entry(request).Property(r => r.UpdatedAt).IsModified = true;
            }
        }

        private async Task AddRequestAsync(ApplicationDbContext context, PickupActor actor, PickupRequest request, string reason)
        {
            var now = Now;
            request.PickupNo = await _noGenerator.NextAsync(context, now);
            request.Status = PickupStatus.Pending;
            request.CreatedBy = actor.UserId;
            request.CreatedAt = now;
            context.PickupRequests.Add(request);
            AddLog(context, actor, request, null, PickupStatus.Pending, reason);
        }

        /// <summary>將表單寫入預約：檢查時段、郵件種類，並由地址決定負責單位</summary>
        private static async Task ApplyFormAsync(ApplicationDbContext context, PickupRequest request, PickupForm form)
        {
            var area = await context.OfficeAreas.Include(a => a.Office).AsNoTracking()
                .FirstOrDefaultAsync(a => a.County == form.County && a.District == form.District);
            if (area?.Office is null)
            {
                throw new InvalidOperationException($"{form.County}{form.District}沒有負責單位，不提供到府收件");
            }

            if (!area.Office.IsActive)
            {
                throw new InvalidOperationException($"{form.County}{form.District}的負責單位「{area.Office.OfficeName}」已停用，不可受理");
            }

            if (request.SlotId != form.SlotId)
            {
                await CheckSlotAsync(context, form.SlotId!.Value);
            }

            var mailTypes = await context.Parameters.AsNoTracking()
                .Where(p => p.SetItem == PickupRules.MailTypeSetItem && !p.IsDeleted)
                .Select(p => p.SetType)
                .ToListAsync();
            if (form.Items.Any(i => !mailTypes.Contains(i.MailType!) && request.Items.All(old => old.MailType != i.MailType)))
            {
                throw new InvalidOperationException("郵件種類不提供到府收件");
            }

            request.OfficeId = area.OfficeId;
            request.ContactName = form.ContactName!.Trim();
            request.Mobile = form.Mobile!;
            request.Tel = Clean(form.Tel);
            request.County = area.County;
            request.District = area.District;
            request.ZipCode = await context.AddressAreas.Where(a => a.County == area.County && a.District == area.District).Select(a => a.ZipCode).FirstAsync();
            request.AddressDetail = form.AddressDetail!.Trim();
            request.PickupDate = form.PickupDate!.Value.Date;
            request.SlotId = form.SlotId!.Value;
            request.Remark = Clean(form.Remark);

            // 依項次更新，多的刪除、少的新增
            for (var i = 0; i < form.Items.Count; i++)
            {
                var item = request.Items.FirstOrDefault(x => x.LineNo == i + 1);
                if (item is null)
                {
                    item = new PickupItem { LineNo = i + 1 };
                    request.Items.Add(item);
                }

                item.MailType = form.Items[i].MailType!;
                item.Quantity = form.Items[i].Quantity!.Value;
                item.EstUnitWeightKg = form.Items[i].EstUnitWeightKg;
            }
            request.Items.RemoveAll(x => x.LineNo > form.Items.Count);
        }

        private static async Task CheckSlotAsync(ApplicationDbContext context, int slotId)
        {
            if (!await context.PickupTimeSlots.AnyAsync(s => s.SlotId == slotId && s.IsActive))
            {
                throw new InvalidOperationException("收件時段不存在或已停用");
            }
        }

        private static async Task<WorkCalendar> LoadCalendarAsync(ApplicationDbContext context) =>
            new(await context.Holidays.AsNoTracking().ToListAsync());

        private static async Task<Dictionary<int, User>> LoadCouriersAsync(ApplicationDbContext context, IEnumerable<int> ids)
        {
            var wanted = ids.Distinct().ToList();
            return await context.Users.AsNoTracking().Include(u => u.Roles).Where(u => wanted.Contains(u.UserId)).ToDictionaryAsync(u => u.UserId);
        }

        private static User CheckCourier(IReadOnlyDictionary<int, User> couriers, int courierId, PickupRequest request)
        {
            if (!couriers.TryGetValue(courierId, out var courier) || !courier.IsActive || courier.Roles.All(r => r.RoleCode != AppRoles.Courier))
            {
                throw new InvalidOperationException($"預約 {request.PickupNo}：指定的人員已停用或不是收件人員");
            }

            return courier.OfficeId == request.OfficeId
                ? courier
                : throw new InvalidOperationException($"預約 {request.PickupNo}：{courier.FullName} 不屬於此預約的負責單位");
        }

        private static PickupAssignment RequireAssigned(PickupRequest request, string action)
        {
            if (request.Status != PickupStatus.Assigned)
            {
                throw new InvalidOperationException($"預約 {request.PickupNo} 為「{PickupStatus.NameOf(request.Status)}」，不可{action}");
            }

            return request.Assignments.Single(a => a.IsCurrent);
        }

        private void AddAssignment(ApplicationDbContext context, PickupActor actor, PickupRequest request, User courier, int? suggestedCourierId)
        {
            context.PickupAssignments.Add(new PickupAssignment
            {
                PickupId = request.PickupId,
                CourierId = courier.UserId,
                SuggestedCourierId = suggestedCourierId,
                PickupDate = request.PickupDate,
                SlotId = request.SlotId,
                AssignedBy = actor.UserId,
                AssignedAt = Now,
            });
        }

        private static void EndAssignment(PickupAssignment assignment, string result, DateTime at, string? remark)
        {
            assignment.IsCurrent = false;
            assignment.Result = result;
            assignment.ResultAt = at;
            assignment.ResultRemark = Clean(remark);
        }

        private static void ApplyActualItems(PickupRequest request, IReadOnlyList<ResultItemInput> inputs)
        {
            foreach (var item in request.Items)
            {
                var input = inputs.FirstOrDefault(i => i.LineNo == item.LineNo);
                if (input is null || input.ActualQuantity is null or < 0)
                {
                    throw new InvalidOperationException($"預約 {request.PickupNo}：請填寫每一項的實收件數");
                }

                if (input.ActualWeightKg is < 0)
                {
                    throw new InvalidOperationException($"預約 {request.PickupNo}：實收重量不可小於 0");
                }

                item.ActualQuantity = input.ActualQuantity;
                item.ActualWeightKg = input.ActualWeightKg;
            }

            if (request.Items.Sum(i => i.ActualQuantity) <= 0)
            {
                throw new InvalidOperationException($"預約 {request.PickupNo}：實收件數合計為 0，請改登錄未收成");
            }
        }

        private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static string WithReason(string text, string? reason) => Clean(reason) is { } value ? $"{text}：{value}" : text;
    }
}
