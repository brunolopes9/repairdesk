using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RepairDesk.DAL.Migrations
{
    /// <inheritdoc />
    public partial class Sprint711CodigosDesconto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DescontoCents",
                table: "EncomendasLojaLinhas",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "CodigoDesconto",
                table: "EncomendasLoja",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CodigoDescontoId",
                table: "EncomendasLoja",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DescontoCents",
                table: "EncomendasLoja",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "FaturaEnviadaEm",
                table: "EncomendasLoja",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TokenCifrado",
                table: "EncomendasLoja",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CodigosDesconto",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Codigo = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Percentagem = table.Column<bool>(type: "bit", nullable: false),
                    Valor = table.Column<long>(type: "bigint", nullable: false),
                    UtilizacoesMax = table.Column<int>(type: "int", nullable: true),
                    ValidoAte = table.Column<DateOnly>(type: "date", nullable: true),
                    MinimoCents = table.Column<long>(type: "bigint", nullable: true),
                    Ativo = table.Column<bool>(type: "bit", nullable: false),
                    Nota = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodigosDesconto", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EncomendasLoja_CodigoDescontoId",
                table: "EncomendasLoja",
                column: "CodigoDescontoId",
                filter: "[CodigoDescontoId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CodigosDesconto_TenantId_Codigo",
                table: "CodigosDesconto",
                columns: new[] { "TenantId", "Codigo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CodigosDesconto");

            migrationBuilder.DropIndex(
                name: "IX_EncomendasLoja_CodigoDescontoId",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "DescontoCents",
                table: "EncomendasLojaLinhas");

            migrationBuilder.DropColumn(
                name: "CodigoDesconto",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "CodigoDescontoId",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "DescontoCents",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "FaturaEnviadaEm",
                table: "EncomendasLoja");

            migrationBuilder.DropColumn(
                name: "TokenCifrado",
                table: "EncomendasLoja");
        }
    }
}
