using Microsoft.EntityFrameworkCore;

namespace Rupiq.Infrastructure.Data;

public sealed class RupiqDbContext(DbContextOptions<RupiqDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.HasPostgresExtension("vector");
}
