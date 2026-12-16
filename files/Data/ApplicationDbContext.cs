using Microsoft.EntityFrameworkCore;
using BlazorUserManagement.Data.Pickup;

namespace BlazorUserManagement.Data
{
    /// <summary>
    /// 應用程式資料庫上下文
    /// </summary>
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        /// <summary>
        /// 使用者資料集
        /// </summary>
        public DbSet<User> Users { get; set; }

        /// <summary>
        /// 參數檔
        /// </summary>
        public DbSet<Parameter> Parameters { get; set; }

        /// <summary>
        /// 地址行政區與郵遞區號
        /// </summary>
        public DbSet<AddressArea> AddressAreas { get; set; }

        /// <summary>
        /// 測試資料暫存表
        /// </summary>
        public DbSet<Cms.CmsData> CmsData { get; set; }

        // ---------- 到府收件預約派工 (由 CreatePickupTables.sql 建立) ----------
        public DbSet<PostOffice> PostOffices { get; set; }
        public DbSet<UserRole> UserRoles { get; set; }
        public DbSet<OfficeArea> OfficeAreas { get; set; }
        public DbSet<CourierArea> CourierAreas { get; set; }
        public DbSet<PickupTimeSlot> PickupTimeSlots { get; set; }
        public DbSet<Holiday> Holidays { get; set; }
        public DbSet<PickupRequest> PickupRequests { get; set; }
        public DbSet<PickupItem> PickupItems { get; set; }
        public DbSet<PickupAssignment> PickupAssignments { get; set; }
        public DbSet<PickupStatusLog> PickupStatusLogs { get; set; }

        /// <summary>
        /// 設定模型約定
        /// </summary>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // 共用資料表的複合主鍵
            modelBuilder.Entity<Parameter>().HasKey(p => new { p.SetItem, p.SetType });
            modelBuilder.Entity<AddressArea>().HasKey(a => new { a.County, a.District });

            ConfigurePickup(modelBuilder);

            // 使用者實體配置
            modelBuilder.Entity<User>(entity =>
            {
                // 主鍵
                entity.HasKey(e => e.UserId);

                // 唯一索引
                entity.HasIndex(e => e.Username).IsUnique();
                entity.HasIndex(e => e.Email).IsUnique();

                // 欄位配置
                entity.Property(e => e.Username)
                    .IsRequired()
                    .HasMaxLength(50);

                entity.Property(e => e.Email)
                    .IsRequired()
                    .HasMaxLength(100);

                entity.Property(e => e.PasswordHash)
                    .IsRequired()
                    .HasMaxLength(255);

                entity.Property(e => e.FullName)
                    .HasMaxLength(100);

                // 注意：IsActive、CreatedDate 不設定 HasDefaultValue。
                // bool 欄位若設定資料庫預設值 true，EF Core 在值為 false 時不會送出該欄位，
                // 導致「新增停用的使用者」存進資料庫後變成啟用。
                // 預設值已由 C# 屬性初始值與 CreateDatabase.sql 的 DEFAULT 處理。
            });

            // 預設資料由 CreateDatabase.sql 建立（本專案不使用 EF Migrations，HasData 不會生效）
        }

        /// <summary>
        /// 到府收件預約派工：複合主鍵與關聯 (欄位名稱以實體的 [Column] 標註)
        /// </summary>
        private static void ConfigurePickup(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<UserRole>().HasKey(r => new { r.UserId, r.RoleCode });
            modelBuilder.Entity<User>().HasMany(u => u.Roles).WithOne().HasForeignKey(r => r.UserId);
            modelBuilder.Entity<OfficeArea>().HasKey(a => new { a.County, a.District });
            modelBuilder.Entity<CourierArea>().HasKey(a => new { a.UserId, a.County, a.District });
            modelBuilder.Entity<PickupItem>().HasKey(i => new { i.PickupId, i.LineNo });
            modelBuilder.Entity<PickupRequest>(entity =>
            {
                entity.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.PickupId);
                entity.HasMany(r => r.Assignments).WithOne().HasForeignKey(a => a.PickupId);
                entity.HasMany(r => r.StatusLogs).WithOne().HasForeignKey(l => l.PickupId);
            });
        }
    }
}
