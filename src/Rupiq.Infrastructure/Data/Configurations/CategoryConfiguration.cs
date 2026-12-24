using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rupiq.Core;

namespace Rupiq.Infrastructure.Data.Configurations;

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.HasIndex(c => c.Name).IsUnique();
        builder.HasData(
            new Category { Id = 1, Name = "Groceries" },
            new Category { Id = 2, Name = "Dining" },
            new Category { Id = 3, Name = "Shopping" },
            new Category { Id = 4, Name = "Travel" },
            new Category { Id = 5, Name = "Bills" });
    }
}
