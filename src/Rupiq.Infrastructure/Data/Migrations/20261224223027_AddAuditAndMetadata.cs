using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditAndMetadata : Migration
    {
        private static readonly string[] Tables = ["users", "expenses", "categories", "bills"];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE FUNCTION rupiq_stamp_update() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    NEW.created_at := OLD.created_at;
                    NEW.created_by := OLD.created_by;
                    NEW.updated_at := statement_timestamp();
                    NEW.updated_by := coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system');
                    RETURN NEW;
                END;
                $$;
                """);

            foreach (var table in Tables)
            {
                migrationBuilder.AddColumn<DateTimeOffset>(
                    name: "created_at",
                    table: table,
                    type: "timestamp with time zone",
                    nullable: false,
                    defaultValueSql: "statement_timestamp()");

                migrationBuilder.AddColumn<string>(
                    name: "created_by",
                    table: table,
                    type: "text",
                    nullable: false,
                    defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')");

                migrationBuilder.AddColumn<JsonElement>(
                    name: "metadata",
                    table: table,
                    type: "jsonb",
                    nullable: true);

                migrationBuilder.AddColumn<DateTimeOffset>(
                    name: "updated_at",
                    table: table,
                    type: "timestamp with time zone",
                    nullable: false,
                    defaultValueSql: "statement_timestamp()");

                migrationBuilder.AddColumn<string>(
                    name: "updated_by",
                    table: table,
                    type: "text",
                    nullable: false,
                    defaultValueSql: "coalesce(nullif(current_setting('rupiq.actor', true), ''), 'system')");

                migrationBuilder.Sql($"""
                    CREATE TRIGGER stamp_update BEFORE UPDATE ON {table}
                    FOR EACH ROW EXECUTE FUNCTION rupiq_stamp_update();
                    """);
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in Tables)
            {
                migrationBuilder.Sql($"DROP TRIGGER stamp_update ON {table};");
                foreach (var column in new[] { "created_at", "created_by", "updated_at", "updated_by", "metadata" })
                    migrationBuilder.DropColumn(name: column, table: table);
            }
            migrationBuilder.Sql("DROP FUNCTION rupiq_stamp_update();");
        }
    }
}
