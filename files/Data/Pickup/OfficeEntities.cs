using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace BlazorUserManagement.Data.Pickup
{
    /// <summary>
    /// 郵局：責任局 (ParentOfficeId 為空) 與底下的收投單位
    /// </summary>
    [Table("POST_OFFICE")]
    public class PostOffice
    {
        [Key]
        [Column("OFFICE_ID")]
        public int OfficeId { get; set; }

        /// <summary>所屬責任局；責任局本身為空</summary>
        [Column("PARENT_OFFICE_ID")]
        public int? ParentOfficeId { get; set; }

        [Column("OFFICE_CODE")]
        [Unicode(false)]
        [StringLength(10)]
        public string OfficeCode { get; set; } = string.Empty;

        [Column("OFFICE_NAME")]
        [Required(ErrorMessage = "名稱不可為空")]
        [StringLength(50)]
        public string OfficeName { get; set; } = string.Empty;

        [Column("TEL")]
        [Unicode(false)]
        [StringLength(30)]
        public string? Tel { get; set; }

        [Column("ADDRESS")]
        [StringLength(200)]
        public string? Address { get; set; }

        /// <summary>停用後不可再受理新預約</summary>
        [Column("IS_ACTIVE")]
        public bool IsActive { get; set; } = true;

        [ForeignKey(nameof(ParentOfficeId))]
        public PostOffice? Parent { get; set; }

        /// <summary>是否為責任局 (只管理，不收件)</summary>
        [NotMapped]
        public bool IsCenter => ParentOfficeId is null;
    }

    /// <summary>
    /// 使用者角色，代碼見 <see cref="AppRoles"/>
    /// </summary>
    [Table("USER_ROLE")]
    public class UserRole
    {
        [Column("USER_ID")]
        public int UserId { get; set; }

        [Column("ROLE_CODE")]
        [Unicode(false)]
        [StringLength(20)]
        public string RoleCode { get; set; } = string.Empty;
    }

    /// <summary>
    /// 郵局轄區：一個行政區只由一個單位負責
    /// </summary>
    [Table("OFFICE_AREA")]
    public class OfficeArea
    {
        [Column("COUNTY")]
        [StringLength(10)]
        public string County { get; set; } = string.Empty;

        [Column("DISTRICT")]
        [StringLength(10)]
        public string District { get; set; } = string.Empty;

        [Column("OFFICE_ID")]
        public int OfficeId { get; set; }

        [ForeignKey(nameof(OfficeId))]
        public PostOffice? Office { get; set; }
    }

    /// <summary>
    /// 收件人員責任區 (派工建議的依據)
    /// </summary>
    [Table("COURIER_AREA")]
    public class CourierArea
    {
        [Column("USER_ID")]
        public int UserId { get; set; }

        [Column("COUNTY")]
        [StringLength(10)]
        public string County { get; set; } = string.Empty;

        [Column("DISTRICT")]
        [StringLength(10)]
        public string District { get; set; } = string.Empty;

        /// <summary>順位，數字小者優先</summary>
        [Column("PRIORITY")]
        public int Priority { get; set; } = 1;
    }

    /// <summary>
    /// 收件時段
    /// </summary>
    [Table("PICKUP_TIME_SLOT")]
    public class PickupTimeSlot
    {
        [Key]
        [Column("SLOT_ID")]
        public int SlotId { get; set; }

        [Column("SLOT_NAME")]
        [StringLength(20)]
        public string SlotName { get; set; } = string.Empty;

        [Column("START_TIME")]
        public TimeOnly StartTime { get; set; }

        [Column("END_TIME")]
        public TimeOnly EndTime { get; set; }

        [Column("SORT_ORDER")]
        public int SortOrder { get; set; }

        [Column("IS_ACTIVE")]
        public bool IsActive { get; set; } = true;
    }

    /// <summary>
    /// 假日：只存例外日期 (平日放假、假日補班)
    /// </summary>
    [Table("HOLIDAY")]
    public class Holiday
    {
        [Key]
        [Column("HOLIDAY_DATE", TypeName = "date")]
        public DateTime HolidayDate { get; set; }

        [Column("HOLIDAY_NAME")]
        [StringLength(50)]
        public string HolidayName { get; set; } = string.Empty;

        /// <summary>true 為補行上班日</summary>
        [Column("IS_WORKDAY")]
        public bool IsWorkday { get; set; }
    }
}
