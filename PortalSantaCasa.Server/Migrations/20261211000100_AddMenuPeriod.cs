using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PortalSantaCasa.Server.Context;

namespace PortalSantaCasa.Server.Migrations;

[DbContext(typeof(PortalSantaCasaDbContext))]
[Migration("20261211000100_AddMenuPeriod")]
public class AddMenuPeriod : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Periodo",
            table: "menus",
            type: "varchar(7)",
            maxLength: 7,
            nullable: false,
            defaultValue: "DiaTodo");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "Periodo", table: "menus");
    }
}
