using BlazorUserManagement.Data.Pickup;
using BlazorUserManagement.Services.Pickup;

// 到府收件各對話框的參數 (由 BaseDialogService.ShowFormAsync 傳入)
namespace BlazorUserManagement.Components.Pages.Pickup
{
    /// <param name="Row">要修改的預約，null 表示新增</param>
    public record PickupEditArgs(PickupRow? Row);

    public record PickupDetailArgs(long PickupId);

    public record PickupRowArgs(PickupRow Row);

    /// <param name="Rows">要整批登錄收件成功的預約</param>
    public record BatchResultArgs(IReadOnlyList<PickupRow> Rows);

    /// <param name="Office">要修改的郵局；新增單位時 OfficeId 為 0、ParentOfficeId 為責任局</param>
    /// <param name="ParentName">所屬責任局名稱，責任局本身為 null</param>
    public record OfficeEditArgs(PostOffice Office, string? ParentName);

    public record AreaAddArgs(PostOffice Office);

    public record CourierAreaArgs(PostOffice Office, OfficeAreaRow Area);

    /// <param name="Slot">要修改的時段，null 表示新增</param>
    public record SlotEditArgs(PickupTimeSlot? Slot);

    /// <param name="Holiday">要修改的假日，null 表示新增</param>
    public record HolidayEditArgs(Holiday? Holiday);
}
