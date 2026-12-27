using Microsoft.EntityFrameworkCore;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data;

public sealed class RupiqDbContext(DbContextOptions<RupiqDbContext> options) : DbContext(options)
{
    public DbSet<Wish> Wishes => Set<Wish>();
    public DbSet<Coupon> Coupons => Set<Coupon>();
    public DbSet<InboxEmail> InboxEmails => Set<InboxEmail>();
    public DbSet<TransactionSource> TransactionSources => Set<TransactionSource>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<Expense> Expenses => Set<Expense>();

    // Keep the actor scoped to this transaction, even on pooled connections.
    public async Task SetAuditActorAsync(string actor, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An audit actor requires an active transaction.");
        }

        await Database.ExecuteSqlInterpolatedAsync(
            $"SELECT set_config('rupiq.actor', {actor}, true)", ct);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseNpgsql(pg => pg.MigrationsHistoryTable("ef_migrations_history"))
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RupiqDbContext).Assembly);
        ConfigureAudit<Wish>(modelBuilder);
        var wish = modelBuilder.Entity<Wish>();
        wish.HasOne<User>().WithMany().HasForeignKey(w => w.UserId);
        wish.HasIndex(w => new { w.UserId, w.ProductKey }).IsUnique();
        wish.Property(w => w.Listings).HasColumnType("jsonb");
        ConfigureAudit<Coupon>(modelBuilder);
        var coupon = modelBuilder.Entity<Coupon>();
        coupon.HasOne<InboxEmail>().WithOne().HasForeignKey<Coupon>(c => new { c.UserId, c.EmailId })
            .HasPrincipalKey<InboxEmail>(m => new { m.UserId, m.Id });
        coupon.HasIndex(c => new { c.UserId, c.Merchant, c.Code }).IsUnique();
        ConfigureAudit<InboxEmail>(modelBuilder);
        ConfigureAudit<TransactionSource>(modelBuilder);
        modelBuilder.Entity<User>().HasIndex(u => u.GuestExpiresAt);
        var mail = modelBuilder.Entity<InboxEmail>();
        mail.HasOne<User>().WithMany().HasForeignKey(m => m.UserId);
        mail.HasIndex(m => new { m.UserId, m.Status });
        mail.Property(m => m.Status).IsConcurrencyToken();
        var source = modelBuilder.Entity<TransactionSource>();
        source.HasOne<User>().WithMany().HasForeignKey(s => s.UserId);
        source.HasOne<InboxEmail>().WithMany().HasForeignKey(s => new { s.UserId, s.EmailId })
            .HasPrincipalKey(m => new { m.UserId, m.Id });
        source.HasOne<Expense>().WithMany().HasForeignKey(s => new { s.UserId, s.ExpenseId })
            .HasPrincipalKey(e => new { e.UserId, e.Id });
        source.HasIndex(s => new { s.UserId, s.BillId }).IsUnique();
        source.HasIndex(s => new { s.UserId, s.Reference });
        ConfigureAudit<User>(modelBuilder);
        ConfigureAudit<Category>(modelBuilder);
        ConfigureAudit<Bill>(modelBuilder);
        ConfigureAudit<Expense>(modelBuilder);
    }

    private static void ConfigureAudit<T>(ModelBuilder modelBuilder) where T : AuditedEntity
    {
        const string actor = "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')";
        var entity = modelBuilder.Entity<T>();
        entity.Property(e => e.CreatedAt).HasDefaultValueSql("statement_timestamp()");
        entity.Property(e => e.CreatedBy).HasDefaultValueSql(actor);
        entity.Property(e => e.UpdatedAt).HasDefaultValueSql("statement_timestamp()").ValueGeneratedOnAddOrUpdate();
        entity.Property(e => e.UpdatedBy).HasDefaultValueSql(actor).ValueGeneratedOnAddOrUpdate();
        entity.Property(e => e.Metadata).HasColumnType("jsonb");
    }
}
