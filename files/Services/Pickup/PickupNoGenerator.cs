using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>產生預約編號：P + 西元年月日 + 6 位流水號</summary>
    public interface IPickupNoGenerator
    {
        Task<string> NextAsync(ApplicationDbContext context, DateTime now);
    }

    /// <summary>
    /// 以資料庫的 SEQ_PICKUP_NO 取號，避免多人同時登記時取到相同號碼 (不會每天歸零，可能跳號)
    /// </summary>
    public class PickupNoGenerator : IPickupNoGenerator
    {
        public async Task<string> NextAsync(ApplicationDbContext context, DateTime now)
        {
            // NEXT VALUE FOR 不可放在子查詢中，所以直接取回清單，不再組合其他查詢
            var values = await context.Database
                .SqlQueryRaw<long>("SELECT NEXT VALUE FOR [dbo].[SEQ_PICKUP_NO] AS [Value]")
                .ToListAsync();
            return Format(now, values[0]);
        }

        public static string Format(DateTime now, long sequence) => $"P{now:yyyyMMdd}{sequence:D6}";
    }
}
