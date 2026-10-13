using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using BaseComponents;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Cms;

namespace BlazorUserManagement.Services
{
    /// <summary>
    /// 開發資訊服務：admin 登入時，畫面欄位標籤下方顯示對應的資料庫欄位，麵包屑與對話框顯示程式檔名
    /// (實作底層的 IBaseFieldInfoProvider；一般使用者看不到任何開發資訊)
    /// </summary>
    public class DevInfoService : IBaseFieldInfoProvider
    {
        /// <summary>可看到開發資訊的帳號</summary>
        public const string AdminUsername = "admin";

        private readonly AuthenticationStateProvider _authenticationStateProvider;
        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
        private Task<bool>? _enabled;

        // 解析結果快取 (型別 + 屬性 → 欄位)，欄位對應在執行期間不會變動
        private static readonly ConcurrentDictionary<(Type, string), BaseDbColumnInfo?> ColumnCache = new();

        public DevInfoService(AuthenticationStateProvider authenticationStateProvider, IDbContextFactory<ApplicationDbContext> contextFactory)
        {
            _authenticationStateProvider = authenticationStateProvider;
            _contextFactory = contextFactory;
        }

        /// <summary>登入帳號為 admin (不分大小寫) 時顯示；同一連線只判斷一次</summary>
        public Task<bool> IsEnabledAsync() => _enabled ??= CheckEnabledAsync();

        private async Task<bool> CheckEnabledAsync()
        {
            var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
            return state.User.Identity?.IsAuthenticated == true
                && string.Equals(state.User.Identity.Name, AdminUsername, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 繫結的屬性 → 資料庫欄位，依序判斷：
        /// 1. [CmsColumn] (存在 CMSData 的表單)  2. [BaseDbColumn] (查詢條件、編輯用的類別)  3. EF 資料表實體的屬性
        /// </summary>
        public BaseDbColumnInfo? DescribeColumn(LambdaExpression valueExpression)
        {
            if (BaseFieldInfoRules.GetProperty(valueExpression) is not { } target)
            {
                return null;
            }

            var (modelType, property) = target;
            return ColumnCache.GetOrAdd((modelType, property.Name), _ => Resolve(modelType, property));
        }

        private BaseDbColumnInfo? Resolve(Type modelType, PropertyInfo property)
        {
            if (property.GetCustomAttribute<CmsColumnAttribute>() is { } cms)
            {
                return new BaseDbColumnInfo("CMSData", cms.Column);
            }

            if (property.GetCustomAttribute<BaseDbColumnAttribute>() is { } db)
            {
                return new BaseDbColumnInfo(db.Table, db.Column);
            }

            using var context = _contextFactory.CreateDbContext();
            var entityType = context.Model.FindEntityType(modelType);
            var column = entityType?.FindProperty(property.Name)?.GetColumnName();
            return entityType?.GetTableName() is { } table && column is not null
                ? new BaseDbColumnInfo(table, column)
                : null;
        }

        /// <summary>
        /// 元件型別 → 程式檔名：BlazorUserManagement.Components.Pages.Demo.CalendarDemo → Components/Pages/Demo/CalendarDemo.razor
        /// (Razor 元件的命名空間與資料夾相同)
        /// </summary>
        public string? DescribeComponent(Type componentType)
        {
            if (componentType.FullName is not { } fullName)
            {
                return null;
            }

            var root = componentType.Assembly.GetName().Name + ".";
            var path = fullName.StartsWith(root, StringComparison.Ordinal) ? fullName[root.Length..] : fullName;
            return path.Replace('.', '/') + ".razor";
        }
    }
}
