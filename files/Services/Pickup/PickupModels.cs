using System.ComponentModel.DataAnnotations;
using BaseComponents;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>預約登記、修改表單</summary>
    public class PickupForm : IValidatableObject
    {
        [Required(ErrorMessage = "聯絡人不可為空")]
        [StringLength(50)]
        [BaseDbColumn("PICKUP_REQUEST", "CONTACT_NAME")]
        public string? ContactName { get; set; }

        [Required(ErrorMessage = "手機不可為空")]
        [BaseMobile]
        [BaseDbColumn("PICKUP_REQUEST", "MOBILE")]
        public string? Mobile { get; set; }

        [BaseTelephone]
        [BaseDbColumn("PICKUP_REQUEST", "TEL")]
        public string? Tel { get; set; }

        [Required(ErrorMessage = "請選擇縣市")]
        [BaseDbColumn("PICKUP_REQUEST", "COUNTY")]
        public string? County { get; set; }

        [Required(ErrorMessage = "請選擇鄉鎮市區")]
        [BaseDbColumn("PICKUP_REQUEST", "DISTRICT")]
        public string? District { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "ZIP_CODE")]
        public string? ZipCode { get; set; }

        [Required(ErrorMessage = "地址不可為空")]
        [StringLength(200)]
        [BaseDbColumn("PICKUP_REQUEST", "ADDRESS_DETAIL")]
        public string? AddressDetail { get; set; }

        [Required(ErrorMessage = "收件日期不可為空")]
        [BaseDbColumn("PICKUP_REQUEST", "PICKUP_DATE")]
        public DateTime? PickupDate { get; set; }

        [Required(ErrorMessage = "請選擇時段")]
        [BaseDbColumn("PICKUP_REQUEST", "SLOT_ID")]
        public int? SlotId { get; set; }

        [StringLength(200)]
        [BaseDbColumn("PICKUP_REQUEST", "REMARK")]
        public string? Remark { get; set; }

        public List<PickupItemForm> Items { get; set; } = [new()];

        /// <summary>修改時帶入讀取當時的版本；新增時為空</summary>
        public byte[] RowVersion { get; set; } = [];

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (Items.Count == 0)
            {
                yield return new ValidationResult("至少要有一項郵件", [nameof(Items)]);
            }

            for (var i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                var errors = new List<string>();
                if (string.IsNullOrEmpty(item.MailType)) errors.Add("請選擇郵件種類");
                if (item.Quantity is not > 0) errors.Add("件數至少 1 件");
                if (item.EstUnitWeightKg is <= 0) errors.Add("單件重量須大於 0");
                if (item.EstUnitWeightKg > PickupRules.MaxUnitWeightKg) errors.Add($"單件重量不可超過 {PickupRules.MaxUnitWeightKg:0} 公斤");
                if (errors.Count > 0)
                {
                    yield return new ValidationResult($"郵件第 {i + 1} 項：{string.Join("、", errors)}", [nameof(Items)]);
                }
            }
        }
    }

    /// <summary>郵件明細表單</summary>
    public class PickupItemForm
    {
        [BaseDbColumn("PICKUP_ITEM", "MAIL_TYPE")]
        public string? MailType { get; set; }

        [BaseDbColumn("PICKUP_ITEM", "QUANTITY")]
        public int? Quantity { get; set; } = 1;

        [BaseDbColumn("PICKUP_ITEM", "EST_UNIT_WEIGHT_KG")]
        public decimal? EstUnitWeightKg { get; set; }
    }

    /// <summary>EZPost 匯入的一筆預約</summary>
    public record EzPostRow(int LineNo, string ExternalNo, PickupForm Form);

    /// <summary>預約查詢條件 (空白時不篩選)</summary>
    public class PickupQuery
    {
        /// <summary>預約編號或 EZPost 編號 (部分符合)</summary>
        [BaseDbColumn("PICKUP_REQUEST", "PICKUP_NO")]
        public string? No { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "MOBILE")]
        public string? Mobile { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "CONTACT_NAME")]
        public string? ContactName { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "STATUS")]
        public string? Status { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "PICKUP_DATE")]
        public DateTime? DateFrom { get; set; }

        [BaseDbColumn("PICKUP_REQUEST", "PICKUP_DATE")]
        public DateTime? DateTo { get; set; }
    }

    /// <summary>清單的一列 (一筆預約與其最近一次派工)</summary>
    public class PickupRow
    {
        public long PickupId { get; init; }
        public string PickupNo { get; init; } = string.Empty;
        public string Source { get; init; } = string.Empty;
        public string? ExternalNo { get; init; }
        public int OfficeId { get; init; }
        public string OfficeName { get; init; } = string.Empty;
        public string ContactName { get; init; } = string.Empty;
        public string Mobile { get; init; } = string.Empty;
        public string? Tel { get; init; }
        public string County { get; init; } = string.Empty;
        public string District { get; init; } = string.Empty;
        public string ZipCode { get; init; } = string.Empty;
        public string AddressDetail { get; init; } = string.Empty;
        public DateTime PickupDate { get; init; }
        public int SlotId { get; init; }
        public string SlotName { get; init; } = string.Empty;
        public int SlotOrder { get; init; }
        public string Status { get; init; } = string.Empty;
        public string? Remark { get; init; }
        public string? CancelReason { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public IReadOnlyList<PickupRowItem> Items { get; init; } = [];

        // 最近一次派工；待派工且未曾派工時為空
        public int? CourierId { get; init; }
        public string? CourierName { get; init; }
        public DateTime? PrintedAt { get; init; }
        public string? Result { get; init; }
        public DateTime? ResultAt { get; init; }
        public string? ResultRemark { get; init; }

        /// <summary>系統建議的收件人員 (只有派工畫面會填入)</summary>
        public int? SuggestedCourierId { get; set; }

        public string Address => BaseAddress.Format(County, District, AddressDetail);
        public string StatusName => PickupStatus.NameOf(Status);
        public int TotalQuantity => Items.Sum(i => i.Quantity);

        /// <summary>郵件摘要，例如「包裹 3 件、便利箱 2 件」</summary>
        public string ItemSummary => string.Join("、", Items.Select(i => $"{i.MailTypeName} {i.Quantity} 件"));

        /// <summary>派工中且清單已列印：改派、改期、取消時要通知收件人員</summary>
        public bool NeedsCourierNotice => Status == PickupStatus.Assigned && PrintedAt is not null;
    }

    public record PickupRowItem(int LineNo, string MailType, string MailTypeName, int Quantity, decimal? EstUnitWeightKg, int? ActualQuantity, decimal? ActualWeightKg);

    /// <summary>預約明細：含派工紀錄與狀態歷程</summary>
    public record PickupDetail(PickupRow Row, string CreatedByName, DateTime CreatedAt, IReadOnlyList<PickupAssignmentRow> Assignments, IReadOnlyList<PickupLogRow> Logs);

    public record PickupAssignmentRow(DateTime AssignedAt, string CourierName, string? SuggestedName, string AssignedByName, DateTime PickupDate, string SlotName, DateTime? PrintedAt, string? Result, DateTime? ResultAt, string? ResultRemark);

    public record PickupLogRow(DateTime ChangedAt, string? FromStatus, string ToStatus, string? Reason, string ChangedByName);

    /// <summary>派工：一筆預約派給一位收件人員</summary>
    public record AssignInput(long PickupId, byte[] RowVersion, int CourierId, int? SuggestedCourierId);

    /// <summary>登錄一筆收件結果</summary>
    public record ResultInput(long PickupId, byte[] RowVersion, string Result, DateTime ResultAt, string? Remark, IReadOnlyList<ResultItemInput> Items)
    {
        /// <summary>依預約件數登錄收件成功 (整批登錄用)</summary>
        public static ResultInput SuccessAsBooked(PickupRow row, DateTime resultAt) =>
            new(row.PickupId, row.RowVersion, PickupResult.Collected, resultAt, null, row.Items.Select(i => new ResultItemInput(i.LineNo, i.Quantity, null)).ToList());
    }

    public record ResultItemInput(int LineNo, int? ActualQuantity, decimal? ActualWeightKg);

    /// <summary>派工畫面的資料</summary>
    public record DispatchBoard(IReadOnlyList<PickupRow> Rows, IReadOnlyList<CourierLoad> Couriers);

    /// <summary>收件人員當日工作量：各時段已派筆數與件數</summary>
    public record CourierLoad(int CourierId, string Name, int OfficeId, string OfficeName, IReadOnlyDictionary<int, SlotLoad> Slots)
    {
        public int TotalRequests => Slots.Values.Sum(s => s.Requests);
        public int TotalQuantity => Slots.Values.Sum(s => s.Quantity);
    }

    public record SlotLoad(int Requests, int Quantity);

    public record CourierOption(int CourierId, string Name, int OfficeId, string OfficeName);

    /// <summary>某日某狀態的筆數 (行事曆、首頁)</summary>
    public record DayStatusCount(DateTime Date, string Status, int Requests, int Quantity);

    /// <summary>首頁看板</summary>
    public record PickupDashboard(
        IReadOnlyDictionary<string, int> Today,
        int OverduePending,
        int FailedToHandle,
        int UnrecordedResults,
        IReadOnlyList<DateTime> Days,
        IReadOnlyList<DayStatusCount> Counts);
}
