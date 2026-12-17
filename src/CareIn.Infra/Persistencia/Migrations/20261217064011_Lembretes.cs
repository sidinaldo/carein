using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class Lembretes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "configuracoes_lembretes",
                columns: table => new
                {
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    vespera_ativo = table.Column<bool>(type: "boolean", nullable: false),
                    duas_horas_ativo = table.Column<bool>(type: "boolean", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: true),
                    modelo_vespera_id = table.Column<long>(type: "bigint", nullable: true),
                    modelo_duas_horas_id = table.Column<long>(type: "bigint", nullable: true),
                    janela_inicio = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    janela_fim = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_configuracoes_lembretes", x => x.clinica_id);
                    table.CheckConstraint("ck_configuracoes_lembretes_janela", "janela_inicio < janela_fim");
                    table.ForeignKey(
                        name: "fk_configuracoes_lembretes_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_configuracoes_lembretes_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_configuracoes_lembretes_modelo_duas_horas",
                        columns: x => new { x.modelo_duas_horas_id, x.clinica_id },
                        principalTable: "modelos_mensagem",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_configuracoes_lembretes_modelo_vespera",
                        columns: x => new { x.modelo_vespera_id, x.clinica_id },
                        principalTable: "modelos_mensagem",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lembretes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    consulta_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    agendado_para = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    proxima_tentativa_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    tentativas = table.Column<int>(type: "integer", nullable: false),
                    mensagem_id = table.Column<long>(type: "bigint", nullable: true),
                    motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lembretes", x => x.id);
                    table.CheckConstraint("ck_lembretes_estado", "estado IN ('pendente', 'enviando', 'enviado', 'descartado', 'falhou', 'incerto')");
                    table.CheckConstraint("ck_lembretes_tentativas", "tentativas >= 0");
                    table.CheckConstraint("ck_lembretes_tipo", "tipo IN ('d1', 'h2')");
                    table.ForeignKey(
                        name: "fk_lembretes_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lembretes_mensagem",
                        columns: x => new { x.mensagem_id, x.clinica_id },
                        principalTable: "mensagens",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_lembretes_fila",
                table: "lembretes",
                column: "proxima_tentativa_em",
                filter: "estado = 'pendente'");

            migrationBuilder.CreateIndex(
                name: "uq_lembretes_consulta_tipo",
                table: "lembretes",
                columns: new[] { "consulta_id", "tipo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "configuracoes_lembretes");

            migrationBuilder.DropTable(
                name: "lembretes");
        }
    }
}
