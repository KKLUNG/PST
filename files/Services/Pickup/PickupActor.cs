using System.Security.Claims;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services.Pickup
{
    /// <summary>
    /// 操作者：由登入資訊產生，以參數傳給服務，服務本身不讀取登入狀態 (規則才容易測試)
    /// </summary>
    public sealed record PickupActor(int UserId, string Name, int? OfficeId, IReadOnlySet<string> Roles)
    {
        /// <summary>登入資訊中存放所屬單位的項目</summary>
        public const string OfficeIdClaim = "OfficeId";
        public const string OfficeNameClaim = "OfficeName";

        public bool IsAdmin => Roles.Contains(AppRoles.Admin);

        /// <summary>可執行受理作業 (系統管理員可執行所有作業)</summary>
        public bool IsClerk => IsAdmin || Roles.Contains(AppRoles.Clerk);

        public bool IsDispatcher => IsAdmin || Roles.Contains(AppRoles.Dispatcher);

        public bool IsCourier => Roles.Contains(AppRoles.Courier);

        public static PickupActor From(ClaimsPrincipal user) => new(
            int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("尚未登入")),
            user.FindFirstValue("FullName") is { Length: > 0 } fullName ? fullName : user.Identity?.Name ?? string.Empty,
            int.TryParse(user.FindFirstValue(OfficeIdClaim), out var officeId) ? officeId : null,
            user.FindAll(ClaimTypes.Role).Select(c => c.Value).ToHashSet());

        /// <summary>登入時寫入的角色與所屬單位</summary>
        public static IEnumerable<Claim> CreateClaims(UserDto user)
        {
            foreach (var role in user.Roles)
            {
                yield return new Claim(ClaimTypes.Role, role);
            }

            if (user.OfficeId is { } officeId)
            {
                yield return new Claim(OfficeIdClaim, officeId.ToString());
                yield return new Claim(OfficeNameClaim, user.OfficeName ?? string.Empty);
            }
        }
    }
}
