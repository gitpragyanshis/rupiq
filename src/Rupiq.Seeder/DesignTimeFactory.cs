using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Rupiq.Infrastructure.Data;

namespace Rupiq.Seeder;

// Scaffold migrations without starting Aspire or connecting to a live database.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<RupiqDbContext>
{
    public RupiqDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RupiqDbContext>()
            .UseNpgsql(pg => pg.UseVector()).Options);
}
