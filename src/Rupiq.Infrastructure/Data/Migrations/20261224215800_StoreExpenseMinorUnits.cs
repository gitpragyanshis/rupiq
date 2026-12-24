using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class StoreExpenseMinorUnits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // PostgreSQL updates the positive-amount check when its column is renamed.
            migrationBuilder.Sql("""
                ALTER TABLE expenses ALTER COLUMN amount TYPE bigint USING (amount * 100)::bigint;
                ALTER TABLE expenses RENAME COLUMN amount TO amount_minor;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE expenses ALTER COLUMN amount_minor TYPE numeric(18,2) USING amount_minor / 100.0;
                ALTER TABLE expenses RENAME COLUMN amount_minor TO amount;
                """);
        }
    }
}
