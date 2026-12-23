using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace PortalSantaCasa.Server.Migrations
{
    /// <inheritdoc />
    public partial class GroupSipatElections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ElectionId",
                table: "sipat_voters",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ElectionId",
                table: "sipat_candidates",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "sipat_elections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    Title = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndsAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sipat_elections", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            // Existing votes predate scheduled elections. Preserve them in a closed legacy edition.
            migrationBuilder.Sql("""
                INSERT INTO sipat_elections (Id, Title, StartsAtUtc, EndsAtUtc)
                SELECT 1, 'SIPAT - votação anterior', UTC_TIMESTAMP(6) - INTERVAL 1 DAY, UTC_TIMESTAMP(6)
                WHERE EXISTS (SELECT 1 FROM sipat_candidates) OR EXISTS (SELECT 1 FROM sipat_voters);
                """);
            migrationBuilder.Sql("UPDATE sipat_candidates SET ElectionId = 1 WHERE ElectionId = 0;");
            migrationBuilder.Sql("UPDATE sipat_voters SET ElectionId = 1 WHERE ElectionId = 0;");

            // The MySQL migration generator omits standalone primary-key changes.
            migrationBuilder.Sql("ALTER TABLE sipat_voters DROP PRIMARY KEY, ADD PRIMARY KEY (ElectionId, Chapa);");

            migrationBuilder.CreateIndex(
                name: "IX_sipat_candidates_ElectionId",
                table: "sipat_candidates",
                column: "ElectionId");

            migrationBuilder.CreateIndex(
                name: "IX_sipat_elections_StartsAtUtc",
                table: "sipat_elections",
                column: "StartsAtUtc");

            migrationBuilder.AddForeignKey(
                name: "FK_sipat_candidates_sipat_elections_ElectionId",
                table: "sipat_candidates",
                column: "ElectionId",
                principalTable: "sipat_elections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_sipat_voters_sipat_elections_ElectionId",
                table: "sipat_voters",
                column: "ElectionId",
                principalTable: "sipat_elections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_sipat_candidates_sipat_elections_ElectionId",
                table: "sipat_candidates");

            migrationBuilder.DropForeignKey(
                name: "FK_sipat_voters_sipat_elections_ElectionId",
                table: "sipat_voters");

            migrationBuilder.Sql("ALTER TABLE sipat_voters DROP PRIMARY KEY, ADD PRIMARY KEY (Chapa);");

            migrationBuilder.DropTable(
                name: "sipat_elections");

            migrationBuilder.DropIndex(
                name: "IX_sipat_candidates_ElectionId",
                table: "sipat_candidates");

            migrationBuilder.DropColumn(
                name: "ElectionId",
                table: "sipat_voters");

            migrationBuilder.DropColumn(
                name: "ElectionId",
                table: "sipat_candidates");

        }
    }
}
