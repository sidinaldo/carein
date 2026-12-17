using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class EnvioEMidias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "descartada_em",
                table: "mensagens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "enviada_em",
                table: "mensagens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "enviada_por",
                table: "mensagens",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "envio_iniciado_em",
                table: "mensagens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "modelo_id",
                table: "mensagens",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origem",
                table: "mensagens",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "tentativas",
                table: "mensagens",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "uq_mensagens_id_clinica",
                table: "mensagens",
                columns: new[] { "id", "clinica_id" });

            migrationBuilder.CreateTable(
                name: "midias",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    mensagem_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    mime = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    tamanho_bytes = table.Column<long>(type: "bigint", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    chave = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    tentativas = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    proxima_tentativa_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    erro = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    baixada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    expira_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    apagada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_midias", x => x.id);
                    table.CheckConstraint("ck_midias_baixada", "estado <> 'baixada' OR (chave IS NOT NULL AND expira_em IS NOT NULL AND sha256 IS NOT NULL)");
                    table.CheckConstraint("ck_midias_estado", "estado IN ('pendente', 'baixada', 'recusada', 'falhou', 'apagada')");
                    table.CheckConstraint("ck_midias_tamanho", "tamanho_bytes IS NULL OR tamanho_bytes > 0");
                    table.CheckConstraint("ck_midias_tentativas", "tentativas >= 0");
                    table.ForeignKey(
                        name: "fk_midias_mensagem",
                        columns: x => new { x.mensagem_id, x.clinica_id },
                        principalTable: "mensagens",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_mensagens_origem",
                table: "mensagens",
                sql: "origem IS NULL OR origem IN ('manual', 'automatica')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_mensagens_origem_saida",
                table: "mensagens",
                sql: "origem IS NULL OR direcao = 'saida'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_mensagens_tentativas",
                table: "mensagens",
                sql: "tentativas >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_midias_fila",
                table: "midias",
                columns: new[] { "estado", "proxima_tentativa_em" },
                filter: "estado = 'pendente'");

            migrationBuilder.CreateIndex(
                name: "ix_midias_retencao",
                table: "midias",
                column: "expira_em",
                filter: "estado = 'baixada'");

            migrationBuilder.CreateIndex(
                name: "uq_midias_mensagem",
                table: "midias",
                column: "mensagem_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_mensagens_enviada_por",
                table: "mensagens",
                columns: new[] { "enviada_por", "clinica_id" },
                principalTable: "usuarios",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_mensagens_modelo",
                table: "mensagens",
                columns: new[] { "modelo_id", "clinica_id" },
                principalTable: "modelos_mensagem",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_mensagens_enviada_por",
                table: "mensagens");

            migrationBuilder.DropForeignKey(
                name: "fk_mensagens_modelo",
                table: "mensagens");

            migrationBuilder.DropTable(
                name: "midias");

            migrationBuilder.DropUniqueConstraint(
                name: "uq_mensagens_id_clinica",
                table: "mensagens");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mensagens_origem",
                table: "mensagens");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mensagens_origem_saida",
                table: "mensagens");

            migrationBuilder.DropCheckConstraint(
                name: "ck_mensagens_tentativas",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "descartada_em",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "enviada_em",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "enviada_por",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "envio_iniciado_em",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "modelo_id",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "origem",
                table: "mensagens");

            migrationBuilder.DropColumn(
                name: "tentativas",
                table: "mensagens");
        }
    }
}
