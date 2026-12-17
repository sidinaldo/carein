using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PortalPublico : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas");

            migrationBuilder.AddColumn<string>(
                name: "canal",
                table: "consultas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "recepcao");

            migrationBuilder.AddColumn<bool>(
                name: "portal_ativo",
                table: "clinicas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "portal_dias_a_frente",
                table: "clinicas",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<bool>(
                name: "portal_exige_aprovacao",
                table: "clinicas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos",
                sql: "de IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos",
                sql: "para IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas",
                sql: "canal IN ('recepcao', 'portal')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas",
                sql: "estado IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_clinicas_portal_dias",
                table: "clinicas",
                sql: "portal_dias_a_frente between 1 and 120");

            // O pedido do portal (`solicitada`) SEGURA o horário: entra na garantia anti-duplo.
            migrationBuilder.Sql("""
                ALTER TABLE consultas DROP CONSTRAINT ex_consultas_sem_sobreposicao;
                ALTER TABLE consultas ADD CONSTRAINT ex_consultas_sem_sobreposicao
                EXCLUDE USING gist (profissional_id WITH =, tstzrange(inicio, fim, '[)') WITH &&)
                WHERE (NOT encaixe AND estado IN ('agendada', 'confirmada', 'faltou', 'atendida', 'solicitada'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE consultas DROP CONSTRAINT ex_consultas_sem_sobreposicao;
                ALTER TABLE consultas ADD CONSTRAINT ex_consultas_sem_sobreposicao
                EXCLUDE USING gist (profissional_id WITH =, tstzrange(inicio, fim, '[)') WITH &&)
                WHERE (NOT encaixe AND estado IN ('agendada', 'confirmada', 'faltou', 'atendida'));
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_clinicas_portal_dias",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "canal",
                table: "consultas");

            migrationBuilder.DropColumn(
                name: "portal_ativo",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "portal_dias_a_frente",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "portal_exige_aprovacao",
                table: "clinicas");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos",
                sql: "de IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos",
                sql: "para IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas",
                sql: "estado IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");
        }
    }
}
