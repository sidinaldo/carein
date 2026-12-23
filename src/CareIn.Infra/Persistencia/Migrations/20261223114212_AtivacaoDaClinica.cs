using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class AtivacaoDaClinica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "demonstracao",
                table: "clinicas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_mensagens_enviadas",
                table: "mensagens",
                columns: new[] { "clinica_id", "enviada_em" },
                filter: "enviada_em IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_mensagens_enviadas",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "demonstracao",
                table: "clinicas");
        }
    }
}
