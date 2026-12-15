using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepairDesk.DAL.Migrations
{
    /// <inheritdoc />
    public partial class Sprint713MoradaFaturacao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FaturacaoCodigoPostal",
                table: "EncomendasLoja",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FaturacaoLocalidade",
                table: "EncomendasLoja",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FaturacaoMorada",
                table: "EncomendasLoja",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FaturacaoNome",
                table: "EncomendasLoja",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FaturacaoCodigoPostal",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "FaturacaoLocalidade",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "FaturacaoMorada",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "FaturacaoNome",
                table: "EncomendasLoja");
        }
    }
}
