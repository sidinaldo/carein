using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PlanosPagos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "limite_profissionais",
                table: "planos",
                type: "integer",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "planos",
                keyColumn: "id",
                keyValue: 1L,
                column: "limite_profissionais",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "ck_planos_limite_profissionais",
                table: "planos",
                sql: "limite_profissionais is null or limite_profissionais between 1 and 500");

            // Preço decidido pelo Sidinaldo (2026-12-17): R$ 149 até 2 profissionais, R$ 249 até 5.
            // Catálogo editável pelo operador depois; aqui só nasce (não sobrescreve se já existir).
            migrationBuilder.Sql("""
                insert into planos (codigo, nome, descricao, gratuito, preco_mensal_centavos, whatsapp_oficial,
                                    limite_conexoes, limite_profissionais, ativo)
                values ('ate-2-profissionais', 'Até 2 profissionais', 'Mensal, até 2 profissionais ativos.', false, 14900, false, 5, 2, true),
                       ('ate-5-profissionais', 'Até 5 profissionais', 'Mensal, até 5 profissionais ativos.', false, 24900, false, 5, 5, true)
                on conflict (codigo) do nothing;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Só sai o que ninguém usa (plano com clínica ou cobrança fica, pela FK).
            migrationBuilder.Sql("""
                delete from planos p where p.codigo in ('ate-2-profissionais', 'ate-5-profissionais')
                  and not exists (select 1 from assinaturas_clinica a where a.plano_id = p.id)
                  and not exists (select 1 from cobrancas c where c.plano_id = p.id);
                """);

            migrationBuilder.DropCheckConstraint(
                name: "ck_planos_limite_profissionais",
                table: "planos");

            migrationBuilder.DropColumn(
                name: "limite_profissionais",
                table: "planos");
        }
    }
}
