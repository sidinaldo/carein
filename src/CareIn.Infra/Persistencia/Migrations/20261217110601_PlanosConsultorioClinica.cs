using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PlanosConsultorioClinica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "preco_anual_parcela_centavos",
                table: "planos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "preco_profissional_adicional_centavos",
                table: "planos",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "profissionais_incluidos",
                table: "planos",
                type: "integer",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "planos",
                keyColumn: "id",
                keyValue: 1L,
                columns: new[] { "preco_anual_parcela_centavos", "preco_profissional_adicional_centavos", "profissionais_incluidos" },
                values: new object[] { null, null, null });

            migrationBuilder.AddCheckConstraint(
                name: "ck_planos_adicional",
                table: "planos",
                sql: "(preco_profissional_adicional_centavos is null or (preco_profissional_adicional_centavos > 0 and profissionais_incluidos is not null)) and (profissionais_incluidos is null or profissionais_incluidos >= 1)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_planos_anual",
                table: "planos",
                sql: "preco_anual_parcela_centavos is null or (not gratuito and preco_anual_parcela_centavos > 0)");

            // Catálogo corrigido pelo Muse a pedido do Sidinaldo (2026-12-17 11:03). Os planos "ate-*" da
            // migration anterior viram Consultório e Clínica (mesmo id: quem já estava neles continua).
            migrationBuilder.Sql("""
                update planos set codigo = 'consultorio', nome = 'Consultório',
                       descricao = 'Até 2 profissionais, 1 número de WhatsApp. Anual: 12x de R$ 127.',
                       preco_mensal_centavos = 14900, whatsapp_oficial = false, limite_conexoes = 1,
                       limite_profissionais = 2, profissionais_incluidos = 2, preco_profissional_adicional_centavos = null,
                       preco_anual_parcela_centavos = 12700, atualizado_em = now()
                 where codigo = 'ate-2-profissionais';
                update planos set codigo = 'clinica', nome = 'Clínica',
                       descricao = '5 profissionais incluídos (+R$ 29 por profissional adicional), até 3 números de WhatsApp e WhatsApp oficial. Anual: 12x de R$ 212.',
                       preco_mensal_centavos = 24900, whatsapp_oficial = true, limite_conexoes = 3,
                       limite_profissionais = null, profissionais_incluidos = 5, preco_profissional_adicional_centavos = 2900,
                       preco_anual_parcela_centavos = 21200, atualizado_em = now()
                 where codigo = 'ate-5-profissionais';
                insert into planos (codigo, nome, descricao, gratuito, preco_mensal_centavos, whatsapp_oficial, limite_conexoes,
                                    limite_profissionais, profissionais_incluidos, preco_profissional_adicional_centavos,
                                    preco_anual_parcela_centavos, ativo)
                values ('consultorio', 'Consultório', 'Até 2 profissionais, 1 número de WhatsApp. Anual: 12x de R$ 127.',
                        false, 14900, false, 1, 2, 2, null, 12700, true),
                       ('clinica', 'Clínica', '5 profissionais incluídos (+R$ 29 por profissional adicional), até 3 números de WhatsApp e WhatsApp oficial. Anual: 12x de R$ 212.',
                        false, 24900, true, 3, null, 5, 2900, 21200, true)
                on conflict (codigo) do nothing;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                update planos set codigo = 'ate-2-profissionais', nome = 'Até 2 profissionais', descricao = 'Mensal, até 2 profissionais ativos.',
                       whatsapp_oficial = false, limite_conexoes = 5, limite_profissionais = 2 where codigo = 'consultorio';
                update planos set codigo = 'ate-5-profissionais', nome = 'Até 5 profissionais', descricao = 'Mensal, até 5 profissionais ativos.',
                       whatsapp_oficial = false, limite_conexoes = 5, limite_profissionais = 5 where codigo = 'clinica';
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_planos_adicional",
                table: "planos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_planos_anual",
                table: "planos");

            migrationBuilder.DropColumn(
                name: "preco_anual_parcela_centavos",
                table: "planos");

            migrationBuilder.DropColumn(
                name: "preco_profissional_adicional_centavos",
                table: "planos");

            migrationBuilder.DropColumn(
                name: "profissionais_incluidos",
                table: "planos");
        }
    }
}
