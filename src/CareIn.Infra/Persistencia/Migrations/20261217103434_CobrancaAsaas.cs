using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class CobrancaAsaas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "vence_em",
                table: "cobrancas",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "assinatura_no_gateway",
                table: "assinaturas_clinica",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "cliente_no_gateway",
                table: "assinaturas_clinica",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "documento_cobranca",
                table: "assinaturas_clinica",
                type: "character varying(14)",
                maxLength: 14,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "valor_contratado_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "uq_assinaturas_clinica_gateway",
                table: "assinaturas_clinica",
                column: "assinatura_no_gateway",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_assinaturas_clinica_documento",
                table: "assinaturas_clinica",
                sql: "documento_cobranca ~ '^([0-9]{11}|[0-9]{14})$'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "uq_assinaturas_clinica_gateway",
                table: "assinaturas_clinica");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assinaturas_clinica_documento",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "vence_em",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "assinatura_no_gateway",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "cliente_no_gateway",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "documento_cobranca",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "valor_contratado_centavos",
                table: "assinaturas_clinica");
        }
    }
}
