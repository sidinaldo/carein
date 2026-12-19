using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class GradePorEspecialidadeESala : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "sala",
                table: "profissionais",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "especialidade_id",
                table: "grade_turnos",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sala",
                table: "grade_turnos",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddForeignKey(
                name: "fk_grade_turnos_especialidade_do_profissional",
                table: "grade_turnos",
                columns: new[] { "profissional_id", "especialidade_id" },
                principalTable: "profissionais_especialidades",
                principalColumns: new[] { "profissional_id", "especialidade_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_grade_turnos_especialidade_do_profissional",
                table: "grade_turnos");

            migrationBuilder.DropColumn(
                name: "sala",
                table: "profissionais");

            migrationBuilder.DropColumn(
                name: "especialidade_id",
                table: "grade_turnos");

            migrationBuilder.DropColumn(
                name: "sala",
                table: "grade_turnos");
        }
    }
}
