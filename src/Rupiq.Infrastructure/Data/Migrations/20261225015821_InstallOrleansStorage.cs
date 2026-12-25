using Microsoft.EntityFrameworkCore.Migrations;

namespace Rupiq.Infrastructure.Data.Migrations;

public partial class InstallOrleansStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Orleans uses unqualified names. Keep its objects and runtime search path isolated.
        migrationBuilder.Sql("CREATE SCHEMA orleans;");
        migrationBuilder.Sql("SET LOCAL search_path TO orleans;");
        migrationBuilder.Sql(ReadScript("PostgreSQL-Main.sql"));
        migrationBuilder.Sql(ReadScript("PostgreSQL-Persistence.sql"));
        migrationBuilder.Sql("SET LOCAL search_path TO DEFAULT;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP FUNCTION orleans.writetostorage(integer, bigint, bigint, integer, varchar, varchar, varchar, integer, bytea);
            DROP TABLE orleans.orleansstorage;
            DROP TABLE orleans.orleansquery;
            DROP SCHEMA orleans;
            """);
    }

    private static string ReadScript(string file)
    {
        using var stream = typeof(InstallOrleansStorage).Assembly.GetManifestResourceStream($"Orleans.10.4.2.{file}")
            ?? throw new InvalidOperationException($"Missing Orleans SQL script {file}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
