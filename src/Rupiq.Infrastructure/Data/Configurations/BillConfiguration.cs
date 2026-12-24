using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data.Configurations;

internal sealed class BillConfiguration : IEntityTypeConfiguration<Bill>
{
    public void Configure(EntityTypeBuilder<Bill> builder)
    {
        builder.HasOne<User>().WithMany().HasForeignKey(b => b.UserId);
        builder.Property(b => b.Stage).HasConversion<string>().IsConcurrencyToken();
        builder.HasIndex(b => new { b.UserId, b.ContentHash }).IsUnique();
        builder.HasIndex(b => new { b.Stage, b.UpdatedAt });
        builder.HasIndex(b => new { b.UserId, b.BlobName }).IsUnique();
    }
}
