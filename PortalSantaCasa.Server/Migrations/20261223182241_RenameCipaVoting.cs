using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PortalSantaCasa.Server.Migrations
{
    public partial class RenameCipaVoting : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE sipat_elections
                SET Title = REGEXP_REPLACE(Title, 'sipat', 'CIPA', 1, 0, 'i')
                WHERE LOWER(Title) LIKE '%sipat%';
                """);

            // MySQL renames the three tables together and updates their foreign key references.
            migrationBuilder.Sql("""
                RENAME TABLE sipat_elections TO cipa_elections,
                             sipat_candidates TO cipa_candidates,
                             sipat_voters TO cipa_voters;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep the corrected election titles, including titles created after the migration.
            migrationBuilder.Sql("""
                RENAME TABLE cipa_elections TO sipat_elections,
                             cipa_candidates TO sipat_candidates,
                             cipa_voters TO sipat_voters;
                """);
        }
    }
}
