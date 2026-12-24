using Microsoft.EntityFrameworkCore;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data;

public sealed class RupiqDbContext(DbContextOptions<RupiqDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Bill> Bills => Set<Bill>();
    public DbSet<Expense> Expenses => Set<Expense>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        => optionsBuilder.UseNpgsql(pg => pg.MigrationsHistoryTable("ef_migrations_history"))
            .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        var categories = modelBuilder.Entity<Category>();
        categories.HasIndex(c => c.Name).IsUnique();
        categories.HasData(
            new Category { Id = 1, Name = "Groceries" },
            new Category { Id = 2, Name = "Dining" },
            new Category { Id = 3, Name = "Shopping" },
            new Category { Id = 4, Name = "Travel" },
            new Category { Id = 5, Name = "Bills" });

        var bills = modelBuilder.Entity<Bill>();
        bills.HasOne<User>().WithMany().HasForeignKey(b => b.UserId);
        bills.Property(b => b.Stage).HasConversion<string>();
        bills.HasIndex(b => new { b.UserId, b.BlobName }).IsUnique();

        var expenses = modelBuilder.Entity<Expense>();
        expenses.Property(e => e.Amount).HasPrecision(18, 2);
        expenses.Property(e => e.Currency).HasMaxLength(3);
        expenses.ToTable(t => t.HasCheckConstraint("ck_expenses_positive_amount", "amount > 0"));
        expenses.HasIndex(e => new { e.UserId, e.SpentOn });
        expenses.HasOne<User>().WithMany().HasForeignKey(e => e.UserId);
        expenses.HasOne<Category>().WithMany().HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
        // Manual entries have no bill. Linked bills must belong to the same user.
        expenses.HasOne<Bill>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.BillId })
            .HasPrincipalKey(b => new { b.UserId, b.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
