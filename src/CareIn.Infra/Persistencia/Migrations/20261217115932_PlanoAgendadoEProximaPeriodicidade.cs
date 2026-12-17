using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PlanoAgendadoEProximaPeriodicidade : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "plano_agendado_em",
                table: "assinaturas_clinica",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "plano_agendado_id",
                table: "assinaturas_clinica",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "proxima_periodicidade",
                table: "assinaturas_clinica",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // Troca para o mensal já agendada antes desta coluna existir.
            migrationBuilder.Sql("update assinaturas_clinica set proxima_periodicidade = 'mensal' where proxima_assinatura_no_gateway is not null");

            migrationBuilder.AddCheckConstraint(
                name: "ck_assinaturas_clinica_agendado",
                table: "assinaturas_clinica",
                sql: "(plano_agendado_id is null) = (plano_agendado_em is null)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_assinaturas_clinica_proxima_periodicidade",
                table: "assinaturas_clinica",
                sql: "proxima_periodicidade is null or proxima_periodicidade IN ('mensal', 'anual_12x', 'anual_a_vista')");

            migrationBuilder.AddForeignKey(
                name: "fk_assinaturas_clinica_plano_agendado",
                table: "assinaturas_clinica",
                column: "plano_agendado_id",
                principalTable: "planos",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_assinaturas_clinica_plano_agendado",
                table: "assinaturas_clinica");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assinaturas_clinica_agendado",
                table: "assinaturas_clinica");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assinaturas_clinica_proxima_periodicidade",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "plano_agendado_em",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "plano_agendado_id",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "proxima_periodicidade",
                table: "assinaturas_clinica");
        }
    }
}
