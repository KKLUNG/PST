namespace BlazorUserManagement.Components.Pages.Demo
{
    /// <summary>
    /// 行事曆事件對話框的參數
    /// </summary>
    /// <param name="PKey">要編輯的事件 (CMSData 主鍵)，null 表示新增</param>
    /// <param name="Date">新增時預帶的起日</param>
    public record CalendarEventArgs(Guid? PKey, DateTime? Date = null);
}
