using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rupiq.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class UseSnakeCase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""ALTER SEQUENCE "Categories_Id_seq" RENAME TO categories_id_seq;""");

            migrationBuilder.DropForeignKey(
                name: "FK_Bills_Users_UserId",
                table: "Bills");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_Bills_UserId_BillId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_Categories_CategoryId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_Users_UserId",
                table: "Expenses");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Users",
                table: "Users");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Expenses",
                table: "Expenses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Expenses_PositiveAmount",
                table: "Expenses");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Categories",
                table: "Categories");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Bills_UserId_Id",
                table: "Bills");

            migrationBuilder.DropPrimaryKey(
                name: "PK_Bills",
                table: "Bills");

            migrationBuilder.RenameTable(
                name: "Users",
                newName: "users");

            migrationBuilder.RenameTable(
                name: "Expenses",
                newName: "expenses");

            migrationBuilder.RenameTable(
                name: "Categories",
                newName: "categories");

            migrationBuilder.RenameTable(
                name: "Bills",
                newName: "bills");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "users",
                newName: "id");

            migrationBuilder.RenameColumn(
                name: "DisplayName",
                table: "users",
                newName: "display_name");

            migrationBuilder.RenameColumn(
                name: "Merchant",
                table: "expenses",
                newName: "merchant");

            migrationBuilder.RenameColumn(
                name: "Currency",
                table: "expenses",
                newName: "currency");

            migrationBuilder.RenameColumn(
                name: "Amount",
                table: "expenses",
                newName: "amount");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "expenses",
                newName: "id");

            migrationBuilder.RenameColumn(
                name: "UserId",
                table: "expenses",
                newName: "user_id");

            migrationBuilder.RenameColumn(
                name: "SpentOn",
                table: "expenses",
                newName: "spent_on");

            migrationBuilder.RenameColumn(
                name: "CategoryId",
                table: "expenses",
                newName: "category_id");

            migrationBuilder.RenameColumn(
                name: "BillId",
                table: "expenses",
                newName: "bill_id");

            migrationBuilder.RenameIndex(
                name: "IX_Expenses_UserId_SpentOn",
                table: "expenses",
                newName: "ix_expenses_user_id_spent_on");

            migrationBuilder.RenameIndex(
                name: "IX_Expenses_UserId_BillId",
                table: "expenses",
                newName: "ix_expenses_user_id_bill_id");

            migrationBuilder.RenameIndex(
                name: "IX_Expenses_CategoryId",
                table: "expenses",
                newName: "ix_expenses_category_id");

            migrationBuilder.RenameColumn(
                name: "Name",
                table: "categories",
                newName: "name");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "categories",
                newName: "id");

            migrationBuilder.RenameIndex(
                name: "IX_Categories_Name",
                table: "categories",
                newName: "ix_categories_name");

            migrationBuilder.RenameColumn(
                name: "Stage",
                table: "bills",
                newName: "stage");

            migrationBuilder.RenameColumn(
                name: "Id",
                table: "bills",
                newName: "id");

            migrationBuilder.RenameColumn(
                name: "UserId",
                table: "bills",
                newName: "user_id");

            migrationBuilder.RenameColumn(
                name: "BlobName",
                table: "bills",
                newName: "blob_name");

            migrationBuilder.RenameIndex(
                name: "IX_Bills_UserId_BlobName",
                table: "bills",
                newName: "ix_bills_user_id_blob_name");

            migrationBuilder.AddPrimaryKey(
                name: "pk_users",
                table: "users",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_expenses",
                table: "expenses",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_categories",
                table: "categories",
                column: "id");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_bills_user_id_id",
                table: "bills",
                columns: new[] { "user_id", "id" });

            migrationBuilder.AddPrimaryKey(
                name: "pk_bills",
                table: "bills",
                column: "id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_expenses_positive_amount",
                table: "expenses",
                sql: "amount > 0");

            migrationBuilder.AddForeignKey(
                name: "fk_bills_users_user_id",
                table: "bills",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_bills_user_id_bill_id",
                table: "expenses",
                columns: new[] { "user_id", "bill_id" },
                principalTable: "bills",
                principalColumns: new[] { "user_id", "id" });

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_categories_category_id",
                table: "expenses",
                column: "category_id",
                principalTable: "categories",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_expenses_users_user_id",
                table: "expenses",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""ALTER SEQUENCE categories_id_seq RENAME TO "Categories_Id_seq";""");

            migrationBuilder.DropForeignKey(
                name: "fk_bills_users_user_id",
                table: "bills");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_bills_user_id_bill_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_categories_category_id",
                table: "expenses");

            migrationBuilder.DropForeignKey(
                name: "fk_expenses_users_user_id",
                table: "expenses");

            migrationBuilder.DropPrimaryKey(
                name: "pk_users",
                table: "users");

            migrationBuilder.DropPrimaryKey(
                name: "pk_expenses",
                table: "expenses");

            migrationBuilder.DropCheckConstraint(
                name: "ck_expenses_positive_amount",
                table: "expenses");

            migrationBuilder.DropPrimaryKey(
                name: "pk_categories",
                table: "categories");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_bills_user_id_id",
                table: "bills");

            migrationBuilder.DropPrimaryKey(
                name: "pk_bills",
                table: "bills");

            migrationBuilder.RenameTable(
                name: "users",
                newName: "Users");

            migrationBuilder.RenameTable(
                name: "expenses",
                newName: "Expenses");

            migrationBuilder.RenameTable(
                name: "categories",
                newName: "Categories");

            migrationBuilder.RenameTable(
                name: "bills",
                newName: "Bills");

            migrationBuilder.RenameColumn(
                name: "id",
                table: "Users",
                newName: "Id");

            migrationBuilder.RenameColumn(
                name: "display_name",
                table: "Users",
                newName: "DisplayName");

            migrationBuilder.RenameColumn(
                name: "merchant",
                table: "Expenses",
                newName: "Merchant");

            migrationBuilder.RenameColumn(
                name: "currency",
                table: "Expenses",
                newName: "Currency");

            migrationBuilder.RenameColumn(
                name: "amount",
                table: "Expenses",
                newName: "Amount");

            migrationBuilder.RenameColumn(
                name: "id",
                table: "Expenses",
                newName: "Id");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "Expenses",
                newName: "UserId");

            migrationBuilder.RenameColumn(
                name: "spent_on",
                table: "Expenses",
                newName: "SpentOn");

            migrationBuilder.RenameColumn(
                name: "category_id",
                table: "Expenses",
                newName: "CategoryId");

            migrationBuilder.RenameColumn(
                name: "bill_id",
                table: "Expenses",
                newName: "BillId");

            migrationBuilder.RenameIndex(
                name: "ix_expenses_user_id_spent_on",
                table: "Expenses",
                newName: "IX_Expenses_UserId_SpentOn");

            migrationBuilder.RenameIndex(
                name: "ix_expenses_user_id_bill_id",
                table: "Expenses",
                newName: "IX_Expenses_UserId_BillId");

            migrationBuilder.RenameIndex(
                name: "ix_expenses_category_id",
                table: "Expenses",
                newName: "IX_Expenses_CategoryId");

            migrationBuilder.RenameColumn(
                name: "name",
                table: "Categories",
                newName: "Name");

            migrationBuilder.RenameColumn(
                name: "id",
                table: "Categories",
                newName: "Id");

            migrationBuilder.RenameIndex(
                name: "ix_categories_name",
                table: "Categories",
                newName: "IX_Categories_Name");

            migrationBuilder.RenameColumn(
                name: "stage",
                table: "Bills",
                newName: "Stage");

            migrationBuilder.RenameColumn(
                name: "id",
                table: "Bills",
                newName: "Id");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "Bills",
                newName: "UserId");

            migrationBuilder.RenameColumn(
                name: "blob_name",
                table: "Bills",
                newName: "BlobName");

            migrationBuilder.RenameIndex(
                name: "ix_bills_user_id_blob_name",
                table: "Bills",
                newName: "IX_Bills_UserId_BlobName");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Users",
                table: "Users",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Expenses",
                table: "Expenses",
                column: "Id");

            migrationBuilder.AddPrimaryKey(
                name: "PK_Categories",
                table: "Categories",
                column: "Id");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Bills_UserId_Id",
                table: "Bills",
                columns: new[] { "UserId", "Id" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_Bills",
                table: "Bills",
                column: "Id");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Expenses_PositiveAmount",
                table: "Expenses",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddForeignKey(
                name: "FK_Bills_Users_UserId",
                table: "Bills",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_Bills_UserId_BillId",
                table: "Expenses",
                columns: new[] { "UserId", "BillId" },
                principalTable: "Bills",
                principalColumns: new[] { "UserId", "Id" });

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_Categories_CategoryId",
                table: "Expenses",
                column: "CategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_Users_UserId",
                table: "Expenses",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
