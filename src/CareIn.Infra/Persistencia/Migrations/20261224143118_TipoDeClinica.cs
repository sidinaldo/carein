using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class TipoDeClinica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "areas",
                table: "clinicas",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.AddColumn<string>(
                name: "tipo",
                table: "clinicas",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_clinicas_areas",
                table: "clinicas",
                sql: "areas <@ ARRAY['consultorio_medico', 'odontologia', 'psicologia', 'fisioterapia', 'nutricao', 'estetica']::text[] AND (cardinality(areas) = 0) = (coalesce(tipo, '') <> 'multiprofissional')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_clinicas_tipo",
                table: "clinicas",
                sql: "tipo IN ('consultorio_medico', 'odontologia', 'psicologia', 'fisioterapia', 'nutricao', 'estetica', 'multiprofissional', 'outro')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_clinicas_areas",
                table: "clinicas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_clinicas_tipo",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "areas",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "tipo",
                table: "clinicas");
        }
    }
}
