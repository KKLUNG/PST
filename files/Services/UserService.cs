using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Services
{
    /// <summary>
    /// 使用者服務 - 處理使用者的 CRUD 操作
    /// </summary>
    public class UserService
    {
        private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
        private readonly ILogger<UserService> _logger;
        private readonly AuthService _authService;

        public UserService(
            IDbContextFactory<ApplicationDbContext> contextFactory,
            ILogger<UserService> logger,
            AuthService authService)
        {
            _contextFactory = contextFactory;
            _logger = logger;
            _authService = authService;
        }

        /// <summary>
        /// 取得所有使用者
        /// </summary>
        public async Task<List<UserDto>> GetAllUsersAsync()
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var users = await context.Users
                    .Include(u => u.Roles)
                    .Include(u => u.Office)
                    .OrderByDescending(u => u.CreatedDate)
                    .ToListAsync();

                return users.Select(MapToUserDto).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError($"取得使用者清單失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 取得單一使用者
        /// </summary>
        public async Task<UserDto> GetUserByIdAsync(int userId)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var user = await context.Users
                    .Include(u => u.Roles)
                    .Include(u => u.Office)
                    .FirstOrDefaultAsync(u => u.UserId == userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                return MapToUserDto(user);
            }
            catch (Exception ex)
            {
                _logger.LogError($"取得使用者 {userId} 失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 新增使用者
        /// </summary>
        public async Task<UserDto> CreateUserAsync(UserCreateEditRequest request)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                // 檢查使用者名稱是否已存在
                if (await context.Users.AnyAsync(u => u.Username == request.Username))
                {
                    throw new InvalidOperationException($"使用者名稱 '{request.Username}' 已存在");
                }

                // 檢查電子郵件是否已存在
                if (await context.Users.AnyAsync(u => u.Email == request.Email))
                {
                    throw new InvalidOperationException($"電子郵件 '{request.Email}' 已被使用");
                }

                // 驗證密碼
                if (string.IsNullOrWhiteSpace(request.Password))
                {
                    throw new InvalidOperationException("新增使用者時必須設定密碼");
                }

                var user = new User
                {
                    Username = request.Username.Trim(),
                    Email = request.Email.Trim(),
                    FullName = request.FullName?.Trim(),
                    PasswordHash = _authService.HashPassword(request.Password),
                    IsActive = request.IsActive,
                    CreatedDate = DateTime.Now
                };

                await ApplyOfficeAndRolesAsync(context, user, request);

                context.Users.Add(user);
                await context.SaveChangesAsync();

                _logger.LogInformation($"新增使用者 '{user.Username}' 成功 (ID: {user.UserId})");

                return MapToUserDto(user);
            }
            catch (Exception ex)
            {
                _logger.LogError($"新增使用者失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 編輯使用者
        /// </summary>
        public async Task<UserDto> UpdateUserAsync(int userId, UserCreateEditRequest request)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var user = await context.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.UserId == userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                // 檢查使用者名稱是否被其他使用者使用
                if (user.Username != request.Username &&
                    await context.Users.AnyAsync(u => u.Username == request.Username))
                {
                    throw new InvalidOperationException($"使用者名稱 '{request.Username}' 已被他人使用");
                }

                // 檢查電子郵件是否被其他使用者使用
                if (user.Email != request.Email &&
                    await context.Users.AnyAsync(u => u.Email == request.Email))
                {
                    throw new InvalidOperationException($"電子郵件 '{request.Email}' 已被他人使用");
                }

                if (user.Roles.Any(r => r.RoleCode == AppRoles.Admin) && !(request.IsActive && request.Roles.Contains(AppRoles.Admin)))
                {
                    await EnsureOtherAdminAsync(context, userId);
                }

                // 更新基本資訊
                user.Username = request.Username.Trim();
                user.Email = request.Email.Trim();
                user.FullName = request.FullName?.Trim();
                user.IsActive = request.IsActive;

                // 如果提供新密碼，則更新
                if (!string.IsNullOrWhiteSpace(request.Password))
                {
                    user.PasswordHash = _authService.HashPassword(request.Password);
                }

                await ApplyOfficeAndRolesAsync(context, user, request);
                user.UpdatedDate = DateTime.Now;

                await context.SaveChangesAsync();

                _logger.LogInformation($"編輯使用者 '{user.Username}' (ID: {userId}) 成功");

                return MapToUserDto(user);
            }
            catch (Exception ex)
            {
                _logger.LogError($"編輯使用者 {userId} 失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 刪除使用者
        /// </summary>
        public async Task DeleteUserAsync(int userId)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var user = await context.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.UserId == userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                // 預約與派工紀錄要保留操作人員，有紀錄的使用者只能停用
                if (await context.PickupRequests.AnyAsync(r => r.CreatedBy == userId) ||
                    await context.PickupAssignments.AnyAsync(a => a.CourierId == userId || a.AssignedBy == userId || a.SuggestedCourierId == userId) ||
                    await context.PickupStatusLogs.AnyAsync(l => l.ChangedBy == userId))
                {
                    throw new InvalidOperationException("此使用者已有預約或派工紀錄，請改為停用");
                }

                if (user.Roles.Any(r => r.RoleCode == AppRoles.Admin))
                {
                    await EnsureOtherAdminAsync(context, userId);
                }

                context.UserRoles.RemoveRange(user.Roles);
                context.CourierAreas.RemoveRange(await context.CourierAreas.Where(a => a.UserId == userId).ToListAsync());
                context.Users.Remove(user);
                await context.SaveChangesAsync();

                _logger.LogInformation($"刪除使用者 '{user.Username}' (ID: {userId}) 成功");
            }
            catch (Exception ex)
            {
                _logger.LogError($"刪除使用者 {userId} 失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 停用使用者 (軟刪除)
        /// </summary>
        public async Task DeactivateUserAsync(int userId)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var user = await context.Users.Include(u => u.Roles).FirstOrDefaultAsync(u => u.UserId == userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                if (user.Roles.Any(r => r.RoleCode == AppRoles.Admin))
                {
                    await EnsureOtherAdminAsync(context, userId);
                }

                user.IsActive = false;
                user.UpdatedDate = DateTime.Now;

                await context.SaveChangesAsync();

                _logger.LogInformation($"停用使用者 '{user.Username}' (ID: {userId}) 成功");
            }
            catch (Exception ex)
            {
                _logger.LogError($"停用使用者 {userId} 失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 啟用使用者
        /// </summary>
        public async Task ActivateUserAsync(int userId)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var user = await context.Users.FindAsync(userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                user.IsActive = true;
                user.UpdatedDate = DateTime.Now;

                context.Users.Update(user);
                await context.SaveChangesAsync();

                _logger.LogInformation($"啟用使用者 '{user.Username}' (ID: {userId}) 成功");
            }
            catch (Exception ex)
            {
                _logger.LogError($"啟用使用者 {userId} 失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 變更密碼
        /// </summary>
        public async Task ChangePasswordAsync(int userId, string newPassword)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
                {
                    throw new InvalidOperationException("新密碼必須至少6個字元");
                }

                var user = await context.Users.FindAsync(userId);
                if (user == null)
                {
                    throw new InvalidOperationException($"使用者ID {userId} 不存在");
                }

                user.PasswordHash = _authService.HashPassword(newPassword);
                user.UpdatedDate = DateTime.Now;

                context.Users.Update(user);
                await context.SaveChangesAsync();

                _logger.LogInformation($"使用者 '{user.Username}' (ID: {userId}) 密碼變更成功");
            }
            catch (Exception ex)
            {
                _logger.LogError($"變更使用者 {userId} 密碼失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 搜尋使用者
        /// </summary>
        public async Task<List<UserDto>> SearchUsersAsync(string searchTerm)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var users = await context.Users
                    .Include(u => u.Roles)
                    .Include(u => u.Office)
                    .Where(u => u.Username.Contains(searchTerm) ||
                                u.Email.Contains(searchTerm) ||
                                u.FullName.Contains(searchTerm))
                    .OrderByDescending(u => u.CreatedDate)
                    .ToListAsync();

                return users.Select(MapToUserDto).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError($"搜尋使用者失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 依條件查詢使用者 (條件為空時不篩選)
        /// </summary>
        public async Task<List<UserDto>> QueryUsersAsync(UserQuery query)
        {
            try
            {
                await using var context = await _contextFactory.CreateDbContextAsync();
                var users = context.Users.AsNoTracking().Include(u => u.Roles).Include(u => u.Office).AsQueryable();

                if (!string.IsNullOrWhiteSpace(query.Username))
                {
                    users = users.Where(u => u.Username.Contains(query.Username.Trim()));
                }

                if (!string.IsNullOrWhiteSpace(query.Email))
                {
                    users = users.Where(u => u.Email.Contains(query.Email.Trim()));
                }

                if (!string.IsNullOrWhiteSpace(query.FullName))
                {
                    users = users.Where(u => u.FullName != null && u.FullName.Contains(query.FullName.Trim()));
                }

                if (query.IsActive.HasValue)
                {
                    users = users.Where(u => u.IsActive == query.IsActive.Value);
                }

                if (!string.IsNullOrWhiteSpace(query.OfficeName))
                {
                    users = users.Where(u => u.Office != null && u.Office.OfficeName.Contains(query.OfficeName.Trim()));
                }

                if (!string.IsNullOrWhiteSpace(query.RoleCode))
                {
                    users = users.Where(u => u.Roles.Any(r => r.RoleCode == query.RoleCode));
                }

                var result = await users
                    .OrderBy(u => u.UserId)
                    .ToListAsync();

                return result.Select(MapToUserDto).ToList();
            }
            catch (Exception ex)
            {
                _logger.LogError($"查詢使用者失敗: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// 檢查並寫入所屬單位與角色；收件人員換單位或取消收件角色時，一併移除不再適用的責任區
        /// </summary>
        private static async Task ApplyOfficeAndRolesAsync(ApplicationDbContext context, User user, UserCreateEditRequest request)
        {
            var roles = request.Roles.Distinct().ToList();
            if (roles.Any(code => AppRoles.All.All(r => r.Code != code)))
            {
                throw new InvalidOperationException("角色代碼不正確");
            }

            var office = request.OfficeId is { } officeId ? await context.PostOffices.FindAsync(officeId) : null;
            if (request.OfficeId is not null && office is null)
            {
                throw new InvalidOperationException("找不到指定的所屬單位");
            }

            if (office is null && roles.Any(code => code != AppRoles.Admin))
            {
                throw new InvalidOperationException("受理、派工、收件人員必須設定所屬單位");
            }

            if (office is { IsCenter: true } && roles.Contains(AppRoles.Courier))
            {
                throw new InvalidOperationException("收件人員必須屬於責任局底下的單位，不可直接掛在責任局");
            }

            user.OfficeId = request.OfficeId;
            user.Roles.RemoveAll(r => !roles.Contains(r.RoleCode));
            user.Roles.AddRange(roles.Where(code => user.Roles.All(r => r.RoleCode != code)).Select(code => new UserRole { RoleCode = code }).ToList());

            if (user.UserId != 0)
            {
                var keepAreas = roles.Contains(AppRoles.Courier);
                var removed = await context.CourierAreas
                    .Where(a => a.UserId == user.UserId)
                    .Where(a => !keepAreas || !context.OfficeAreas.Any(o => o.County == a.County && o.District == a.District && o.OfficeId == request.OfficeId))
                    .ToListAsync();
                context.CourierAreas.RemoveRange(removed);
            }
        }

        /// <summary>
        /// 至少要保留一位啟用中的系統管理員，否則沒有人能維護使用者
        /// </summary>
        private static async Task EnsureOtherAdminAsync(ApplicationDbContext context, int userId)
        {
            if (!await context.Users.AnyAsync(u => u.UserId != userId && u.IsActive && u.Roles.Any(r => r.RoleCode == AppRoles.Admin)))
            {
                throw new InvalidOperationException("這是最後一位啟用中的系統管理員，不可停用、刪除或取消其角色");
            }
        }

        /// <summary>
        /// 將 User 轉換為 UserDto
        /// </summary>
        private static UserDto MapToUserDto(User user) => UserDto.From(user);
    }
}
