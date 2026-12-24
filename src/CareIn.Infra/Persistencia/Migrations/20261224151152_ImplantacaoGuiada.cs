using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ImplantacaoGuiada : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "teste",
                table: "pacientes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "telefone_de_teste",
                table: "clinicas",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "uq_pacientes_teste",
                table: "pacientes",
                column: "clinica_id",
                unique: true,
                filter: "teste");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_pacientes_teste",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "teste",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "telefone_de_teste",
                table: "clinicas");
        }
    }
}
