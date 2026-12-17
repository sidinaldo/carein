using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class SalaDeEspera : Migration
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

            migrationBuilder.AddColumn<DateTime>(
                name: "chamado_em",
                table: "consultas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "chegou_em",
                table: "consultas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos",
                sql: "de IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada', 'aguardando', 'em_atendimento')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos",
                sql: "para IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada', 'aguardando', 'em_atendimento')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas",
                sql: "estado IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada', 'aguardando', 'em_atendimento')");

            // Quem chegou e quem está sendo atendido seguem SEGURANDO o horário na garantia anti-duplo.
            migrationBuilder.Sql("""
                ALTER TABLE consultas DROP CONSTRAINT ex_consultas_sem_sobreposicao;
                ALTER TABLE consultas ADD CONSTRAINT ex_consultas_sem_sobreposicao
                EXCLUDE USING gist (profissional_id WITH =, tstzrange(inicio, fim, '[)') WITH &&)
                WHERE (NOT encaixe AND estado IN ('agendada', 'confirmada', 'faltou', 'atendida', 'solicitada', 'aguardando', 'em_atendimento'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE consultas DROP CONSTRAINT ex_consultas_sem_sobreposicao;
                ALTER TABLE consultas ADD CONSTRAINT ex_consultas_sem_sobreposicao
                EXCLUDE USING gist (profissional_id WITH =, tstzrange(inicio, fim, '[)') WITH &&)
                WHERE (NOT encaixe AND estado IN ('agendada', 'confirmada', 'faltou', 'atendida', 'solicitada'));
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas");

            migrationBuilder.DropColumn(
                name: "chamado_em",
                table: "consultas");

            migrationBuilder.DropColumn(
                name: "chegou_em",
                table: "consultas");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_de",
                table: "consultas_eventos",
                sql: "de IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_para",
                table: "consultas_eventos",
                sql: "para IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_estado",
                table: "consultas",
                sql: "estado IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida', 'solicitada')");
        }
    }
}
