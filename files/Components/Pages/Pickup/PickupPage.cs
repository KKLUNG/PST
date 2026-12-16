using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using BaseComponents;
using BlazorUserManagement.Services.Pickup;

namespace BlazorUserManagement.Components.Pages.Pickup
{
    /// <summary>
    /// 到府收件畫面的共同基底：取得操作者，並統一顯示業務規則錯誤
    /// 子類別以 LoadAsync 取代 OnInitializedAsync (此時 Actor 已可使用)
    /// </summary>
    public abstract class PickupPage : ComponentBase
    {
        [CascadingParameter] protected Task<AuthenticationState> AuthenticationState { get; set; } = default!;

        [Inject] protected PickupService Pickups { get; set; } = default!;

        [Inject] protected OfficeService Offices { get; set; } = default!;

        [Inject] protected BaseDialogService Dialogs { get; set; } = default!;

        [Inject] protected BaseNotifier Notifier { get; set; } = default!;

        protected PickupActor Actor { get; private set; } = default!;

        /// <summary>清單的欄位順序與欄寬依帳號記在瀏覽器</summary>
        protected string? GridKey(string name) => Actor is null ? null : $"{name}:{Actor.UserId}";

        /// <summary>讀取資料中</summary>
        protected bool Loading { get; private set; }

        protected sealed override async Task OnInitializedAsync()
        {
            Actor = PickupActor.From((await AuthenticationState).User);
            await ReloadAsync();
        }

        /// <summary>讀取畫面資料</summary>
        protected abstract Task LoadAsync();

        /// <summary>重新讀取畫面資料</summary>
        protected async Task ReloadAsync()
        {
            Loading = true;
            try
            {
                await TryAsync(LoadAsync);
            }
            finally
            {
                Loading = false;
            }
        }

        /// <summary>執行作業；不符合規定時顯示訊息並回傳 false</summary>
        protected async Task<bool> TryAsync(Func<Task> action)
        {
            try
            {
                await action();
                return true;
            }
            catch (InvalidOperationException ex)
            {
                Notifier.Error(ex.Message);
                return false;
            }
        }

        /// <summary>開啟預約明細 (派工紀錄與狀態歷程)</summary>
        protected Task ShowDetailAsync(PickupRow row) =>
            Dialogs.ShowFormAsync<PickupDetailDialog, PickupDetailArgs>($"預約明細 {row.PickupNo}", new PickupDetailArgs(row.PickupId), "900px");
    }
}
