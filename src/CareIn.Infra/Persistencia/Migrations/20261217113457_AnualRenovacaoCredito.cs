using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class AnualRenovacaoCredito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_valor",
                table: "cobrancas");

            migrationBuilder.AddColumn<int>(
                name: "adicional_mensal_centavos",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "base_mensal_centavos",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "credito_aplicado_centavos",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "credito_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "proxima_assinatura_no_gateway",
                table: "assinaturas_clinica",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "proximo_valor_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "renovacao_cancelada",
                table: "assinaturas_clinica",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas",
                sql: "tipo IN ('mensalidade', 'parcela_anual', 'anuidade', 'adicional_anual', 'acerto_desconto', 'credito_adicional', 'diferenca_plano')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_valor",
                table: "cobrancas",
                sql: "valor_centavos > 0 or (valor_centavos = 0 and situacao = 'paga')");

            migrationBuilder.CreateIndex(
                name: "uq_assinaturas_clinica_proxima",
                table: "assinaturas_clinica",
                column: "proxima_assinatura_no_gateway",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_assinaturas_clinica_credito",
                table: "assinaturas_clinica",
                sql: "credito_centavos >= 0");

            // Cobranças que já existiam: o preço cheio (mensal) do plano delas, para o acerto do anual.
            migrationBuilder.Sql("""
                update cobrancas c set base_mensal_centavos = coalesce(p.preco_mensal_centavos, 0),
                                       adicional_mensal_centavos = coalesce(p.preco_profissional_adicional_centavos, 0)
                  from planos p where p.id = c.plano_id and c.base_mensal_centavos = 0
                   and c.tipo in ('mensalidade', 'parcela_anual', 'anuidade');
                update cobrancas c set adicional_mensal_centavos = coalesce(p.preco_profissional_adicional_centavos, 0)
                  from planos p where p.id = c.plano_id and c.tipo = 'adicional_anual';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_valor",
                table: "cobrancas");

            migrationBuilder.DropIndex(
                name: "uq_assinaturas_clinica_proxima",
                table: "assinaturas_clinica");

            migrationBuilder.DropCheckConstraint(
                name: "ck_assinaturas_clinica_credito",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "adicional_mensal_centavos",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "base_mensal_centavos",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "credito_aplicado_centavos",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "credito_centavos",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "proxima_assinatura_no_gateway",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "proximo_valor_centavos",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "renovacao_cancelada",
                table: "assinaturas_clinica");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_tipo",
                table: "cobrancas",
                sql: "tipo IN ('mensalidade', 'parcela_anual', 'anuidade', 'adicional_anual', 'acerto_desconto')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_valor",
                table: "cobrancas",
                sql: "valor_centavos > 0");
        }
    }
}
