using Microsoft.EntityFrameworkCore;
using Rupiq.Infrastructure.Data;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Host.UseOrleans(silo => silo.UseLocalhostClustering());
builder.Services.AddDbContext<RupiqDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("rupiq"), pg => pg.UseVector()));

var app = builder.Build();
app.MapHealthChecks("/health");
app.MapExpenses();
app.Run();
