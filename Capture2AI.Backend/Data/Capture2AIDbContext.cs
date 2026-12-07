using Microsoft.EntityFrameworkCore;

namespace Capture2AI.Backend.Data;

/// <summary>
/// EF Core コンテキスト。旧 Python(Alembic) が作成した既存テーブル <c>users</c> / <c>app_config</c> に
/// 列名厳守でマップする（マイグレーションは作らない＝本番の既存スキーマをそのまま使う）。
/// dev/新規 DB のみ起動時 <c>EnsureCreated()</c> で生成する。
/// </summary>
public sealed class Capture2AIDbContext(DbContextOptions<Capture2AIDbContext> options) : DbContext(options)
{
    public DbSet<UserRow> Users => Set<UserRow>();
    public DbSet<AppConfigRow> AppConfig => Set<AppConfigRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<UserRow>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.GoogleSub).HasColumnName("google_sub").HasMaxLength(255).IsRequired();
            e.Property(x => x.Sub).HasColumnName("sub").HasMaxLength(64).IsRequired();
            e.Property(x => x.Email).HasColumnName("email").HasMaxLength(320);
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(255);
            e.Property(x => x.IsAdmin).HasColumnName("is_admin").IsRequired().HasDefaultValue(false);
            e.Property(x => x.CreatedAt).HasColumnName("created_at").IsRequired();
            e.Property(x => x.LastLoginAt).HasColumnName("last_login_at");
            e.HasIndex(x => x.GoogleSub).IsUnique();
            e.HasIndex(x => x.Sub).IsUnique();
            e.HasIndex(x => x.Email);
        });

        b.Entity<AppConfigRow>(e =>
        {
            e.ToTable("app_config");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedOnAdd();
            e.Property(x => x.Key).HasColumnName("key").HasMaxLength(255).IsRequired();
            e.Property(x => x.Value).HasColumnName("value");
            e.Property(x => x.IsEncrypted).HasColumnName("is_encrypted").IsRequired().HasDefaultValue(false);
            e.HasIndex(x => x.Key).IsUnique();
        });
    }
}
