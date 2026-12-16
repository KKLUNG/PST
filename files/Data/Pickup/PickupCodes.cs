namespace BlazorUserManagement.Data.Pickup
{
    /// <summary>
    /// 角色代碼 (USER_ROLE.ROLE_CODE)
    /// </summary>
    public static class AppRoles
    {
        /// <summary>系統管理員：維護基本資料，也可執行所有作業</summary>
        public const string Admin = "Admin";
        /// <summary>受理人員：登記、修改、取消、匯入預約</summary>
        public const string Clerk = "Clerk";
        /// <summary>派工人員：派工、改派、改期、列印清單、登錄結果</summary>
        public const string Dispatcher = "Dispatcher";
        /// <summary>收件人員：列印自己的清單、登錄自己的結果</summary>
        public const string Courier = "Courier";

        // 頁面 [Authorize(Roles = ...)] 使用的組合
        public const string ClerkPages = Admin + "," + Clerk;
        public const string DispatcherPages = Admin + "," + Dispatcher;
        public const string CourierPages = Admin + "," + Dispatcher + "," + Courier;

        public static readonly IReadOnlyList<(string Code, string Name)> All =
        [
            (Admin, "系統管理員"),
            (Clerk, "受理人員"),
            (Dispatcher, "派工人員"),
            (Courier, "收件人員"),
        ];

        public static string NameOf(string code) => All.FirstOrDefault(r => r.Code == code).Name ?? code;
    }

    /// <summary>預約來源 (PICKUP_REQUEST.SOURCE)</summary>
    public static class PickupSource
    {
        public const string Staff = "Staff";
        public const string EzPost = "EZPost";

        public static string NameOf(string code) => code == EzPost ? "EZPost" : "人員登記";
    }

    /// <summary>預約狀態 (PICKUP_REQUEST.STATUS)</summary>
    public static class PickupStatus
    {
        public const string Pending = "Pending";
        public const string Assigned = "Assigned";
        public const string Collected = "Collected";
        public const string Failed = "Failed";
        public const string Cancelled = "Cancelled";

        public static readonly IReadOnlyList<(string Code, string Name)> All =
        [
            (Pending, "待派工"),
            (Assigned, "已派工"),
            (Collected, "已收件"),
            (Failed, "未收成"),
            (Cancelled, "已取消"),
        ];

        public static string NameOf(string? code) => All.FirstOrDefault(s => s.Code == code).Name ?? code ?? string.Empty;
    }

    /// <summary>派工結果 (PICKUP_ASSIGNMENT.RESULT)</summary>
    public static class PickupResult
    {
        public const string Collected = "Collected";
        public const string NotHome = "NotHome";
        public const string Refused = "Refused";
        public const string Other = "Other";
        public const string Reassigned = "Reassigned";
        public const string Rescheduled = "Rescheduled";
        public const string Cancelled = "Cancelled";

        private static readonly IReadOnlyList<(string Code, string Name)> Names =
        [
            (Collected, "收件成功"),
            (NotHome, "無人在家"),
            (Refused, "客戶拒絕"),
            (Other, "其他原因"),
            (Reassigned, "已改派他人"),
            (Rescheduled, "已改期"),
            (Cancelled, "已取消"),
        ];

        /// <summary>由收件人員登錄的未收成原因</summary>
        public static readonly IReadOnlyList<string> FailureCodes = [NotHome, Refused, Other];

        public static string NameOf(string? code) => Names.FirstOrDefault(r => r.Code == code).Name ?? code ?? string.Empty;
    }
}
