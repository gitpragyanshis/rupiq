using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class GuestInbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "guest_expires_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "inbox_batches",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "ak_expenses_user_id_id",
                table: "expenses",
                columns: new[] { "user_id", "id" });

            migrationBuilder.CreateTable(
                name: "inbox_emails",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sender = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    received = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    note = table.Column<string>(type: "text", nullable: true),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    created_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    updated_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    metadata = table.Column<JsonElement>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_inbox_emails", x => x.id);
                    table.UniqueConstraint("ak_inbox_emails_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "fk_inbox_emails_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "transaction_sources",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    email_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expense_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reference = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    merchant = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    amount_minor = table.Column<long>(type: "bigint", nullable: false),
                    spent_on = table.Column<DateOnly>(type: "date", nullable: false),
                    linked = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    created_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                    updated_by = table.Column<string>(type: "text", nullable: false, defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')"),
                    metadata = table.Column<JsonElement>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transaction_sources", x => x.id);
                    table.ForeignKey(
                        name: "fk_transaction_sources_expenses_user_id_expense_id",
                        columns: x => new { x.user_id, x.expense_id },
                        principalTable: "expenses",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "fk_transaction_sources_inbox_emails_user_id_email_id",
                        columns: x => new { x.user_id, x.email_id },
                        principalTable: "inbox_emails",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "fk_transaction_sources_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_guest_expires_at",
                table: "users",
                column: "guest_expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_inbox_emails_user_id_status",
                table: "inbox_emails",
                columns: new[] { "user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_sources_user_id_bill_id",
                table: "transaction_sources",
                columns: new[] { "user_id", "bill_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_sources_user_id_email_id",
                table: "transaction_sources",
                columns: new[] { "user_id", "email_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_sources_user_id_expense_id",
                table: "transaction_sources",
                columns: new[] { "user_id", "expense_id" });

            migrationBuilder.CreateIndex(
                name: "ix_transaction_sources_user_id_reference",
                table: "transaction_sources",
                columns: new[] { "user_id", "reference" });
            migrationBuilder.Sql("""
                CREATE TRIGGER stamp_update BEFORE UPDATE ON inbox_emails
                FOR EACH ROW EXECUTE FUNCTION rupiq_stamp_update();
                CREATE TRIGGER stamp_update BEFORE UPDATE ON transaction_sources
                FOR EACH ROW EXECUTE FUNCTION rupiq_stamp_update();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "transaction_sources");

            migrationBuilder.DropTable(
                name: "inbox_emails");

            migrationBuilder.DropIndex(
                name: "ix_users_guest_expires_at",
                table: "users");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_expenses_user_id_id",
                table: "expenses");

            migrationBuilder.DropColumn(
                name: "guest_expires_at",
                table: "users");

            migrationBuilder.DropColumn(
                name: "inbox_batches",
                table: "users");
        }
    }
}
