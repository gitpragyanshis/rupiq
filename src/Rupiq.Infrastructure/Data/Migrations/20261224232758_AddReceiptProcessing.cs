using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReceiptProcessing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "bill_date",
                table: "bills",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "content_type",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "document_type",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "file_name",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "file_size",
                table: "bills",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "handwritten",
                table: "bills",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "job_id",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "language",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "merchant",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "notice",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "poll_count",
                table: "bills",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "bills",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "total_minor",
                table: "bills",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_bills_stage_updated_at",
                table: "bills",
                columns: new[] { "stage", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ix_bills_user_id_content_hash",
                table: "bills",
                columns: new[] { "user_id", "content_hash" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_bills_stage_updated_at",
                table: "bills");

            migrationBuilder.DropIndex(
                name: "ix_bills_user_id_content_hash",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "bill_date",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "category",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "content_type",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "document_type",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "file_name",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "file_size",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "handwritten",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "job_id",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "language",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "merchant",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "notice",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "poll_count",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "source",
                table: "bills");

            migrationBuilder.DropColumn(
                name: "total_minor",
                table: "bills");
        }
    }
}
