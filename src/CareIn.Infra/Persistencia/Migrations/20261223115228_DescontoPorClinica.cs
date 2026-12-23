using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class DescontoPorClinica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "desconto_centavos",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "desconto_id",
                table: "cobrancas",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "desconto_meses",
                table: "cobrancas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "descontos_da_clinica",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    percentual = table.Column<int>(type: "integer", nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false),
                    restantes = table.Column<int>(type: "integer", nullable: false),
                    motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    encerrado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_descontos_da_clinica", x => x.id);
                    table.UniqueConstraint("AK_descontos_da_clinica_id_clinica_id", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_descontos_da_clinica_percentual", "percentual between 1 and 90");
                    table.CheckConstraint("ck_descontos_da_clinica_restantes", "restantes between 0 and total");
                    table.CheckConstraint("ck_descontos_da_clinica_total", "total between 1 and 24");
                    table.ForeignKey(
                        name: "fk_descontos_da_clinica_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_cobrancas_desconto",
                table: "cobrancas",
                sql: "(desconto_id is null and desconto_centavos = 0 and desconto_meses = 0) or (desconto_id is not null and desconto_centavos >= 0 and desconto_meses between 1 and 12)");

            migrationBuilder.CreateIndex(
                name: "uq_descontos_da_clinica_em_vigor",
                table: "descontos_da_clinica",
                column: "clinica_id",
                unique: true,
                filter: "encerrado_em is null");

            migrationBuilder.AddForeignKey(
                name: "fk_cobrancas_desconto",
                table: "cobrancas",
                columns: new[] { "desconto_id", "clinica_id" },
                principalTable: "descontos_da_clinica",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_cobrancas_desconto",
                table: "cobrancas");

            migrationBuilder.DropTable(
                name: "descontos_da_clinica");

            migrationBuilder.DropCheckConstraint(
                name: "ck_cobrancas_desconto",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "desconto_centavos",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "desconto_id",
                table: "cobrancas");

            migrationBuilder.DropColumn(
                name: "desconto_meses",
                table: "cobrancas");
        }
    }
}
