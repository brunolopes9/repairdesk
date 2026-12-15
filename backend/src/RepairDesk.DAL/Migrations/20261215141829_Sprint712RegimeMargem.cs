using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepairDesk.DAL.Migrations
{
    /// <inheritdoc />
    public partial class Sprint712RegimeMargem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RegimeMargem",
                table: "VendaItems",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Imei",
                table: "ComprasLinhas",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RegimeMargem",
                table: "ComprasDocumentos",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RegimeMargem",
                table: "VendaItems");

            migrationBuilder.DropColumn(
                name: "Imei",
                table: "ComprasLinhas");

            migrationBuilder.DropColumn(
                name: "RegimeMargem",
                table: "ComprasDocumentos");
        }
    }
}
