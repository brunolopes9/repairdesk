using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepairDesk.DAL.Migrations
{
    /// <inheritdoc />
    public partial class Sprint710BateriaOfertaLoja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BateriaNova",
                table: "ProdutosLoja",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "BateriaSaudePct",
                table: "ProdutosLoja",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Oferta",
                table: "ProdutosLoja",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BateriaNova",
                table: "ProdutosLoja");

            migrationBuilder.DropColumn(
                name: "BateriaSaudePct",
                table: "ProdutosLoja");

            migrationBuilder.DropColumn(
                name: "Oferta",
                table: "ProdutosLoja");
        }
    }
}
