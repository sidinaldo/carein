using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class AntecedenciaMinima : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "antecedencia_minima_minutos",
                table: "clinicas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_clinicas_antecedencia",
                table: "clinicas",
                sql: "antecedencia_minima_minutos between 0 and 10080");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_clinicas_antecedencia",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "antecedencia_minima_minutos",
                table: "clinicas");
        }
    }
}
