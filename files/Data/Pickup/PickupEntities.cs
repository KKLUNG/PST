using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace BlazorUserManagement.Data.Pickup
{
    /// <summary>
    /// 收件預約
    /// </summary>
    [Table("PICKUP_REQUEST")]
    public class PickupRequest
    {
        [Key]
        [Column("PICKUP_ID")]
        public long PickupId { get; set; }

        [Column("PICKUP_NO")]
        [Unicode(false)]
        [StringLength(20)]
        public string PickupNo { get; set; } = string.Empty;

        /// <summary>來源，代碼見 <see cref="PickupSource"/></summary>
        [Column("SOURCE")]
        [Unicode(false)]
        [StringLength(10)]
        public string Source { get; set; } = PickupSource.Staff;

        /// <summary>EZPost 的預約編號；只有匯入的預約才有</summary>
        [Column("EXTERNAL_NO")]
        [Unicode(false)]
        [StringLength(30)]
        public string? ExternalNo { get; set; }

        /// <summary>負責單位：登記時依地址帶出並保存，日後調整轄區不影響舊案</summary>
        [Column("OFFICE_ID")]
        public int OfficeId { get; set; }

        [Column("CONTACT_NAME")]
        [StringLength(50)]
        public string ContactName { get; set; } = string.Empty;

        [Column("MOBILE")]
        [Unicode(false)]
        [StringLength(20)]
        public string Mobile { get; set; } = string.Empty;

        [Column("TEL")]
        [Unicode(false)]
        [StringLength(30)]
        public string? Tel { get; set; }

        [Column("COUNTY")]
        [StringLength(10)]
        public string County { get; set; } = string.Empty;

        [Column("DISTRICT")]
        [StringLength(10)]
        public string District { get; set; } = string.Empty;

        [Column("ZIP_CODE")]
        [Unicode(false)]
        [StringLength(3)]
        public string ZipCode { get; set; } = string.Empty;

        [Column("ADDRESS_DETAIL")]
        [StringLength(200)]
        public string AddressDetail { get; set; } = string.Empty;

        [Column("PICKUP_DATE", TypeName = "date")]
        public DateTime PickupDate { get; set; }

        [Column("SLOT_ID")]
        public int SlotId { get; set; }

        /// <summary>狀態，代碼見 <see cref="PickupStatus"/>；只能由 PickupService 變更</summary>
        [Column("STATUS")]
        [Unicode(false)]
        [StringLength(10)]
        public string Status { get; set; } = PickupStatus.Pending;

        [Column("REMARK")]
        [StringLength(200)]
        public string? Remark { get; set; }

        [Column("CANCEL_REASON")]
        [StringLength(200)]
        public string? CancelReason { get; set; }

        /// <summary>登記人員，或執行匯入的人員</summary>
        [Column("CREATED_BY")]
        public int CreatedBy { get; set; }

        [Column("CREATED_AT", TypeName = "datetime2(0)")]
        public DateTime CreatedAt { get; set; }

        [Column("UPDATED_AT", TypeName = "datetime2(0)")]
        public DateTime? UpdatedAt { get; set; }

        /// <summary>防止同時修改互相覆蓋</summary>
        [Column("ROW_VERSION")]
        [Timestamp]
        public byte[] RowVersion { get; set; } = [];

        [ForeignKey(nameof(OfficeId))]
        public PostOffice? Office { get; set; }

        [ForeignKey(nameof(SlotId))]
        public PickupTimeSlot? Slot { get; set; }

        public List<PickupItem> Items { get; set; } = [];

        public List<PickupAssignment> Assignments { get; set; } = [];

        public List<PickupStatusLog> StatusLogs { get; set; } = [];
    }

    /// <summary>
    /// 預約郵件明細
    /// </summary>
    [Table("PICKUP_ITEM")]
    public class PickupItem
    {
        [Column("PICKUP_ID")]
        public long PickupId { get; set; }

        /// <summary>項次，從 1 開始</summary>
        [Column("LINE_NO")]
        public int LineNo { get; set; }

        /// <summary>郵件種類：參數檔 PICKUP_MAIL_TYPE 的代碼</summary>
        [Column("MAIL_TYPE")]
        [StringLength(30)]
        public string MailType { get; set; } = string.Empty;

        [Column("QUANTITY")]
        public int Quantity { get; set; }

        /// <summary>單件預估重量 (公斤)</summary>
        [Column("EST_UNIT_WEIGHT_KG")]
        [Precision(6, 3)]
        public decimal? EstUnitWeightKg { get; set; }

        [Column("ACTUAL_QUANTITY")]
        public int? ActualQuantity { get; set; }

        /// <summary>該項次的實收總重量 (公斤)</summary>
        [Column("ACTUAL_WEIGHT_KG")]
        [Precision(8, 3)]
        public decimal? ActualWeightKg { get; set; }
    }

    /// <summary>
    /// 派工紀錄：一列是一次派工，改派或改期後重新派工時新增一列
    /// </summary>
    [Table("PICKUP_ASSIGNMENT")]
    public class PickupAssignment
    {
        [Key]
        [Column("ASSIGNMENT_ID")]
        public long AssignmentId { get; set; }

        [Column("PICKUP_ID")]
        public long PickupId { get; set; }

        [Column("COURIER_ID")]
        public int CourierId { get; set; }

        /// <summary>派工當時系統建議的人選，供日後比對</summary>
        [Column("SUGGESTED_COURIER_ID")]
        public int? SuggestedCourierId { get; set; }

        /// <summary>派工當時的收件日期，改期後仍保留原訂日期</summary>
        [Column("PICKUP_DATE", TypeName = "date")]
        public DateTime PickupDate { get; set; }

        [Column("SLOT_ID")]
        public int SlotId { get; set; }

        [Column("ASSIGNED_BY")]
        public int AssignedBy { get; set; }

        [Column("ASSIGNED_AT", TypeName = "datetime2(0)")]
        public DateTime AssignedAt { get; set; }

        /// <summary>是否為目前有效的派工；同一預約最多一筆</summary>
        [Column("IS_CURRENT")]
        public bool IsCurrent { get; set; } = true;

        /// <summary>最近一次列印收件清單的時間；有值時，改派、改期、取消要通知收件人員</summary>
        [Column("PRINTED_AT", TypeName = "datetime2(0)")]
        public DateTime? PrintedAt { get; set; }

        /// <summary>結果，代碼見 <see cref="PickupResult"/>；進行中為空</summary>
        [Column("RESULT")]
        [Unicode(false)]
        [StringLength(20)]
        public string? Result { get; set; }

        /// <summary>結果實際發生的時間，可早於登錄時間</summary>
        [Column("RESULT_AT", TypeName = "datetime2(0)")]
        public DateTime? ResultAt { get; set; }

        [Column("RESULT_REMARK")]
        [StringLength(200)]
        public string? ResultRemark { get; set; }

        [ForeignKey(nameof(CourierId))]
        public User? Courier { get; set; }
    }

    /// <summary>
    /// 狀態歷程：只新增不修改
    /// </summary>
    [Table("PICKUP_STATUS_LOG")]
    public class PickupStatusLog
    {
        [Key]
        [Column("LOG_ID")]
        public long LogId { get; set; }

        [Column("PICKUP_ID")]
        public long PickupId { get; set; }

        /// <summary>原狀態，建立預約時為空</summary>
        [Column("FROM_STATUS")]
        [Unicode(false)]
        [StringLength(10)]
        public string? FromStatus { get; set; }

        [Column("TO_STATUS")]
        [Unicode(false)]
        [StringLength(10)]
        public string ToStatus { get; set; } = string.Empty;

        [Column("REASON")]
        [StringLength(200)]
        public string? Reason { get; set; }

        [Column("CHANGED_BY")]
        public int ChangedBy { get; set; }

        [Column("CHANGED_AT", TypeName = "datetime2(0)")]
        public DateTime ChangedAt { get; set; }
    }
}
