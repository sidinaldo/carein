using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PedidosDePlano : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "visivel_na_venda",
                table: "planos",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "pedidos_de_plano",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    plano_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    observacao = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    resposta = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    resolvido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pedidos_de_plano", x => x.id);
                    table.CheckConstraint("ck_pedidos_de_plano_resolvido", "(situacao = 'pendente') = (resolvido_em is null)");
                    table.CheckConstraint("ck_pedidos_de_plano_situacao", "situacao IN ('pendente', 'atendido', 'recusado', 'cancelado')");
                    table.ForeignKey(
                        name: "fk_pedidos_de_plano_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_de_plano_plano",
                        column: x => x.plano_id,
                        principalTable: "planos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pedidos_de_plano_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                table: "planos",
                keyColumn: "id",
                keyValue: 1L,
                column: "visivel_na_venda",
                value: true);

            migrationBuilder.CreateIndex(
                name: "ix_pedidos_de_plano_clinica",
                table: "pedidos_de_plano",
                columns: new[] { "clinica_id", "criado_em" });

            migrationBuilder.CreateIndex(
                name: "uq_pedidos_de_plano_pendente",
                table: "pedidos_de_plano",
                column: "clinica_id",
                unique: true,
                filter: "situacao = 'pendente'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pedidos_de_plano");

            migrationBuilder.DropColumn(
                name: "visivel_na_venda",
                table: "planos");
        }
    }
}
