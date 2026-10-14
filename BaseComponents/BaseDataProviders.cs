namespace BaseComponents
{
    /// <summary>
    /// 參數檔資料來源 (供 BaseParameterSelect 使用)
    /// 底層元件不直接存取資料庫，由各系統實作此介面並註冊到 DI，
    /// 例如：builder.Services.AddScoped&lt;IBaseParameterProvider, CommonDataService&gt;();
    /// </summary>
    public interface IBaseParameterProvider
    {
        /// <summary>
        /// 取得參數群組的選項 (已排序、不含已刪除)
        /// </summary>
        /// <param name="setItem">參數群組代碼，例如 "UNIT"</param>
        /// <returns>選項清單：Value 為代碼、Text 為名稱</returns>
        Task<IReadOnlyList<BaseOption<string>>> GetOptionsAsync(string setItem);
    }

    /// <summary>
    /// 地址資料來源 (供 BaseAddress 使用)
    /// </summary>
    public interface IBaseAddressProvider
    {
        /// <summary>取得縣市清單</summary>
        Task<IReadOnlyList<string>> GetCountiesAsync();

        /// <summary>取得縣市下的鄉鎮市區與郵遞區號</summary>
        Task<IReadOnlyList<BaseAddressArea>> GetDistrictsAsync(string county);
    }

    /// <summary>
    /// 鄉鎮市區
    /// </summary>
    /// <param name="District">鄉鎮市區名稱</param>
    /// <param name="ZipCode">郵遞區號 (3 碼)</param>
    public record BaseAddressArea(string District, string ZipCode);

    /// <summary>
    /// 上傳的檔案
    /// </summary>
    /// <param name="Name">檔名 (含副檔名)</param>
    /// <param name="Size">大小 (bytes)</param>
    /// <param name="Content">檔案內容</param>
    public record BaseUploadFile(string Name, long Size, byte[] Content);

    /// <summary>
    /// 上傳處理結果
    /// </summary>
    /// <param name="Success">是否成功</param>
    /// <param name="Messages">結果訊息 (逐行顯示)</param>
    public record BaseUploadResult(bool Success, IReadOnlyList<string> Messages)
    {
        public static BaseUploadResult Ok(params string[] messages) => new(true, messages);

        public static BaseUploadResult Fail(params string[] messages) => new(false, messages);
    }

    /// <summary>
    /// 開發資訊來源 (供 BaseField、BaseFormDialog 使用)：特定使用者 (例如 admin) 在畫面上看到欄位對應的資料庫欄位與程式檔名
    /// 底層元件不認識資料庫，由各系統實作此介面並註冊到 DI；未註冊時不顯示任何開發資訊
    /// </summary>
    public interface IBaseFieldInfoProvider
    {
        /// <summary>目前使用者是否顯示開發資訊</summary>
        Task<bool> IsEnabledAsync();

        /// <summary>
        /// 欄位繫結的屬性 (例如 () =&gt; model.Title) 對應的資料庫欄位；未對應資料庫時回傳 null
        /// </summary>
        BaseDbColumnInfo? DescribeColumn(System.Linq.Expressions.LambdaExpression valueExpression);

        /// <summary>元件 (頁面、對話框) 的程式檔名，例如 Components/Pages/Demo/CalendarDemo.razor</summary>
        string? DescribeComponent(Type componentType);
    }

    /// <summary>
    /// 資料庫欄位
    /// </summary>
    /// <param name="Table">資料表</param>
    /// <param name="Column">欄位</param>
    /// <param name="Note">附註，例如「相反」(畫面上的「啟用」對應資料庫的「停用」欄位時)；null 表示沒有</param>
    public record BaseDbColumnInfo(string Table, string Column, string? Note = null)
    {
        /// <summary>顯示文字：欄位，有附註時加在後面，例如「IsDisabled（相反）」</summary>
        public string ColumnText => Note is null ? Column : $"{Column}（{Note}）";
    }

    /// <summary>
    /// 標註屬性對應的資料庫欄位 (給不是資料表實體的表單、查詢條件類別使用，供 admin 顯示欄位對照)
    /// 用法：[BaseDbColumn("Users", "Username")] public string? Username { get; set; }
    ///       [BaseDbColumn("Users", "IsDisabled", Note = "相反")] public bool IsActive { get; set; }
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class BaseDbColumnAttribute(string table, string column) : Attribute
    {
        public string Table { get; } = table;

        public string Column { get; } = column;

        /// <summary>附註 (例如「相反」)，顯示在欄位後面</summary>
        public string? Note { get; set; }
    }

    /// <summary>
    /// 行事曆事件 (BaseCalendar 顯示用)
    /// </summary>
    /// <param name="Key">識別值，點事件時用來找回原資料 (例如資料表主鍵)</param>
    /// <param name="Title">標題 (顯示在日期格內)</param>
    /// <param name="Start">開始日期</param>
    /// <param name="End">結束日期；null 表示單日事件</param>
    /// <param name="Color">色塊顏色 (CSS 色碼)；null 使用預設綠色</param>
    /// <param name="Tooltip">滑鼠停留時的說明；null 顯示標題</param>
    public record BaseCalendarEvent(
        object? Key,
        string Title,
        DateTime Start,
        DateTime? End = null,
        string? Color = null,
        string? Tooltip = null);
}
