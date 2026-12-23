using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PrecoContratado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "adicional_anual_contratado_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "adicional_mensal_contratado_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "incluidos_contratados",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "parcela_anual_contratada_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "preco_mensal_contratado_centavos",
                table: "assinaturas_clinica",
                type: "integer",
                nullable: true);

            // Quem já tem assinatura no gateway fica com os preços do plano de hoje como contratados.
            migrationBuilder.Sql("""
                update assinaturas_clinica a
                   set preco_mensal_contratado_centavos = p.preco_mensal_centavos,
                       incluidos_contratados = p.profissionais_incluidos,
                       adicional_mensal_contratado_centavos = p.preco_profissional_adicional_centavos,
                       parcela_anual_contratada_centavos = p.preco_anual_parcela_centavos,
                       adicional_anual_contratado_centavos = p.preco_anual_profissional_adicional_centavos
                  from planos p
                 where p.id = a.plano_id and a.assinatura_no_gateway is not null;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "adicional_anual_contratado_centavos",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "adicional_mensal_contratado_centavos",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "incluidos_contratados",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "parcela_anual_contratada_centavos",
                table: "assinaturas_clinica");

            migrationBuilder.DropColumn(
                name: "preco_mensal_contratado_centavos",
                table: "assinaturas_clinica");
        }
    }
}
