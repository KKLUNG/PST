using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using BaseComponents;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Data
{
    /// <summary>
    /// 使用者實體類別
    /// </summary>
    [Table("Users")]
    public class User
    {
        /// <summary>
        /// 使用者ID (主鍵)
        /// </summary>
        [Key]
        public int UserId { get; set; }

        /// <summary>
        /// 使用者名稱 (唯一值)
        /// </summary>
        [Required(ErrorMessage = "使用者名稱不可為空")]
        [StringLength(50, MinimumLength = 3, ErrorMessage = "使用者名稱長度必須介於3-50個字元")]
        public string Username { get; set; } = string.Empty;

        /// <summary>
        /// 電子郵件 (唯一值)
        /// </summary>
        [Required(ErrorMessage = "電子郵件不可為空")]
        [EmailAddress(ErrorMessage = "電子郵件格式不正確")]
        [StringLength(100)]
        public string Email { get; set; } = string.Empty;

        /// <summary>
        /// 密碼雜湊值 (已加密)
        /// </summary>
        [Required]
        [StringLength(255)]
        public string PasswordHash { get; set; } = string.Empty;

        /// <summary>
        /// 使用者全名
        /// </summary>
        [StringLength(100)]
        public string? FullName { get; set; }

        /// <summary>
        /// 是否啟用
        /// </summary>
        public bool IsActive { get; set; } = true;

        /// <summary>
        /// 建立日期
        /// </summary>
        public DateTime CreatedDate { get; set; } = DateTime.Now;

        /// <summary>
        /// 更新日期
        /// </summary>
        public DateTime? UpdatedDate { get; set; }

        /// <summary>
        /// 最後登入日期
        /// </summary>
        public DateTime? LastLoginDate { get; set; }

        /// <summary>
        /// 所屬責任局或單位 (系統管理員可不設定)
        /// </summary>
        [Column("OFFICE_ID")]
        public int? OfficeId { get; set; }

        [ForeignKey(nameof(OfficeId))]
        public PostOffice? Office { get; set; }

        /// <summary>
        /// 角色，代碼見 AppRoles
        /// </summary>
        public List<UserRole> Roles { get; set; } = [];
    }

    /// <summary>
    /// 使用者登入請求模型
    /// </summary>
    public class LoginRequest
    {
        [Required(ErrorMessage = "使用者名稱不可為空")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "密碼不可為空")]
        public string Password { get; set; } = string.Empty;
    }

    /// <summary>
    /// 使用者登入回應模型
    /// </summary>
    public class LoginResponse
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string? Token { get; set; }
        public UserDto? User { get; set; }
    }

    /// <summary>
    /// 使用者資料傳輸物件 (不包含敏感資訊)
    /// </summary>
    public class UserDto
    {
        public int UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? FullName { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedDate { get; set; }
        public DateTime? UpdatedDate { get; set; }
        public DateTime? LastLoginDate { get; set; }
        public int? OfficeId { get; set; }
        public string? OfficeName { get; set; }
        public IReadOnlyList<string> Roles { get; set; } = [];

        public static UserDto From(User user) => new()
        {
            UserId = user.UserId,
            Username = user.Username,
            Email = user.Email,
            FullName = user.FullName,
            IsActive = user.IsActive,
            CreatedDate = user.CreatedDate,
            UpdatedDate = user.UpdatedDate,
            LastLoginDate = user.LastLoginDate,
            OfficeId = user.OfficeId,
            OfficeName = user.Office?.OfficeName,
            // 依固定順序顯示 (系統管理員、受理、派工、收件)
            Roles = AppRoles.All.Select(r => r.Code).Where(code => user.Roles.Any(r => r.RoleCode == code)).ToList(),
        };
    }

    /// <summary>
    /// 使用者建立/編輯請求模型
    /// </summary>
    public class UserCreateEditRequest
    {
        [Required(ErrorMessage = "使用者名稱不可為空")]
        [StringLength(50, MinimumLength = 3, ErrorMessage = "使用者名稱長度必須介於3-50個字元")]
        [BaseDbColumn("Users", "Username")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "電子郵件不可為空")]
        [EmailAddress(ErrorMessage = "電子郵件格式不正確")]
        [BaseDbColumn("Users", "Email")]
        public string Email { get; set; } = string.Empty;

        [StringLength(100)]
        [BaseDbColumn("Users", "FullName")]
        public string? FullName { get; set; }

        [BaseDbColumn("Users", "IsActive")]
        public bool IsActive { get; set; } = true;

        // 新增使用者時必須設定密碼，編輯時可選 (如果要變更密碼)
        [StringLength(100, MinimumLength = 6, ErrorMessage = "密碼長度必須至少6個字元")]
        [BaseDbColumn("Users", "PasswordHash")]
        public string? Password { get; set; }

        /// <summary>所屬責任局或單位：有受理、派工、收件角色時必填</summary>
        [BaseDbColumn("Users", "OFFICE_ID")]
        public int? OfficeId { get; set; }

        /// <summary>角色代碼；沒有角色的使用者只能登入，不能使用任何作業</summary>
        public List<string> Roles { get; set; } = [];
    }

    /// <summary>
    /// 使用者查詢條件 (各欄位為空時不篩選)
    /// </summary>
    public class UserQuery
    {
        [BaseDbColumn("Users", "Username")]
        public string? Username { get; set; }

        [BaseDbColumn("Users", "Email")]
        public string? Email { get; set; }

        [BaseDbColumn("Users", "FullName")]
        public string? FullName { get; set; }

        /// <summary>
        /// 狀態：null = 全部、true = 啟用、false = 停用
        /// </summary>
        [BaseDbColumn("Users", "IsActive")]
        public bool? IsActive { get; set; }

        /// <summary>所屬責任局或單位名稱 (部分符合)</summary>
        [BaseDbColumn("POST_OFFICE", "OFFICE_NAME")]
        public string? OfficeName { get; set; }

        /// <summary>角色代碼</summary>
        [BaseDbColumn("USER_ROLE", "ROLE_CODE")]
        public string? RoleCode { get; set; }
    }
}
