using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data.Configurations;

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.Property(e => e.Currency).HasMaxLength(3);
        builder.ToTable(t => t.HasCheckConstraint("ck_expenses_positive_amount", "amount_minor > 0"));
        builder.HasIndex(e => new { e.UserId, e.SpentOn });
        builder.HasOne<User>().WithMany().HasForeignKey(e => e.UserId);
        builder.HasOne<Category>().WithMany().HasForeignKey(e => e.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
        // Manual entries have no bill. Linked bills must belong to the same user.
        builder.HasOne<Bill>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.BillId })
            .HasPrincipalKey(b => new { b.UserId, b.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
