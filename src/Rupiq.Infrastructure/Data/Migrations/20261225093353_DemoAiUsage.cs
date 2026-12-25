using Microsoft.EntityFrameworkCore.Migrations;

namespace Rupiq.Infrastructure.Data.Migrations;

public partial class DemoAiUsage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE demo_ai_usage (
                usage_day date PRIMARY KEY,
                minute_start timestamptz NOT NULL,
                minute_calls integer NOT NULL,
                daily_calls integer NOT NULL,
                daily_scans integer NOT NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE demo_ai_usage;");
    }
}
