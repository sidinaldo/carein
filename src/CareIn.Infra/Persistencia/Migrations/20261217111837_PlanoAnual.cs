using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PlanoAnual : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "preco_anual_profissional_adicional_centavos",
                table: "planos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "adicionais",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ciclo",
                table: "cobrancas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "estornado_centavos",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "mes_do_ciclo",
                table: "cobrancas",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "meses",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "tipo",
                table: "cobrancas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "mensalidade");

            migrationBuilder.AddColumn<int>(
                name: "adicionais_contratados",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "adicionais_pagos_no_ciclo",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ciclo",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ciclo_inicio",
                table: "assinaturas_clinica",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "periodicidade",
                table: "assinaturas_clinica",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "mensal");

            migrationBuilder.UpdateData(
                table: "planos",
                keyColumn: "id",
                keyValue: 1L,
                column: "preco_anual_profissional_adicional_centavos",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "ck_planos_adicional_anual",
                table: "planos",
                sql: "preco_anual_profissional_adicional_centavos is null or (preco_anual_profissional_adicional_centavos > 0 and preco_anual_parcela_centavos is not null and profissionais_incluidos is not null)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_estorno",
                table: "cobrancas",
                sql: "estornado_centavos between 0 and valor_centavos");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_mes",
                table: "cobrancas",
                sql: "mes_do_ciclo is null or mes_do_ciclo between 1 and 12");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas",
                sql: "tipo IN ('mensalidade', 'parcela_anual', 'anuidade', 'adicional_anual', 'acerto_desconto')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_assinaturas_clinica_periodicidade",
                table: "assinaturas_clinica",
                sql: "periodicidade IN ('mensal', 'anual_12x', 'anual_a_vista')");

            // Regras do anual (Sidinaldo pelo Muse, 2026-12-17 11:13): adicional do anual R$ 25/mês.
            migrationBuilder.Sql("""
                update planos set preco_anual_profissional_adicional_centavos = 2500,
                       descricao = '5 profissionais incluídos (+R$ 29 por adicional no mensal, R$ 25 no anual), até 3 números de WhatsApp e WhatsApp oficial. Anual: 12x de R$ 212.',
                       atualizado_em = now()
                 where codigo = 'clinica';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_planos_adicional_anual",
                table: "planos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_estorno",
                table: "cobrancas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_mes",
                table: "cobrancas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assinaturas_clinica_periodicidade",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "preco_anual_profissional_adicional_centavos",
                table: "planos");

            migrationBuilder.DropColumn(
                name: "adicionais",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "ciclo",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "estornado_centavos",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "mes_do_ciclo",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "meses",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "tipo",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "adicionais_contratados",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "adicionais_pagos_no_ciclo",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "ciclo",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "ciclo_inicio",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "periodicidade",
                table: "assinaturas_clinica");
        }
    }
}
