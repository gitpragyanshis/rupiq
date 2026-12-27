using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class SmartBuyCoupons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "coupons",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email_id = table.Column<Guid>(type: "uuid", nullable: false),
                    merchant = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    code = table.Column<string>(type: "text", nullable: false),
                    percent = table.Column<int>(type: "integer", nullable: false),
                    minimum_minor = table.Column<long>(type: "bigint", nullable: false),
                    cap_minor = table.Column<long>(type: "bigint", nullable: false),
                    expires = table.Column<DateOnly>(type: "date", nullable: false),
                    redeemed = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    created_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    updated_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    metadata = table.Column<JsonElement>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_coupons", x => x.id);
                    table.ForeignKey(
                        name: "fk_coupons_inbox_emails_user_id_email_id",
                        columns: x => new { x.user_id, x.email_id },
                        principalTable: "inbox_emails",
                        principalColumns: new[] { "user_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_coupons_user_id_email_id",
                table: "coupons",
                columns: new[] { "user_id", "email_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_coupons_user_id_merchant_code",
                table: "coupons",
                columns: new[] { "user_id", "merchant", "code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "coupons");
        }
    }
}
