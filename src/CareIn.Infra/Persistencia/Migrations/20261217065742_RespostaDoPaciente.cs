using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class RespostaDoPaciente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "canal",
                table: "consultas_eventos",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValueSql: "'recepcao'");

            migrationBuilder.CreateTable(
                name: "links_remarcacao",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    consulta_id = table.Column<long>(type: "bigint", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expira_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    usado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_links_remarcacao", x => x.id);
                    table.ForeignKey(
                        name: "fk_links_remarcacao_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "respostas_paciente",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    mensagem_id = table.Column<long>(type: "bigint", nullable: false),
                    conversa_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    intencao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    tratado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_respostas_paciente", x => x.id);
                    table.CheckConstraint("ck_respostas_paciente_estado", "estado IN ('pendente', 'tratada', 'ambigua', 'sem_consulta')");
                    table.CheckConstraint("ck_respostas_paciente_intencao", "intencao IS NULL OR intencao IN ('confirmar', 'cancelar', 'remarcar', 'ambigua')");
                    table.ForeignKey(
                        name: "fk_respostas_paciente_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_respostas_paciente_conversa",
                        columns: x => new { x.conversa_id, x.clinica_id },
                        principalTable: "conversas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_respostas_paciente_mensagem",
                        columns: x => new { x.mensagem_id, x.clinica_id },
                        principalTable: "mensagens",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_eventos_canal",
                table: "consultas_eventos",
                sql: "canal IN ('recepcao', 'portal', 'whatsapp')");

            migrationBuilder.CreateIndex(
                name: "uq_links_remarcacao_token",
                table: "links_remarcacao",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_respostas_paciente_fila",
                table: "respostas_paciente",
                column: "id",
                filter: "estado = 'pendente'");

            migrationBuilder.CreateIndex(
                name: "uq_respostas_paciente_mensagem",
                table: "respostas_paciente",
                column: "mensagem_id",
                unique: true);
        
            // O que o portal já marcou (sem usuário, primeira linha do histórico) é do canal portal.
            migrationBuilder.Sql("""
                UPDATE consultas_eventos e SET canal = 'portal'
                FROM consultas c
                WHERE c.id = e.consulta_id AND c.clinica_id = e.clinica_id
                  AND c.canal = 'portal' AND e.usuario_id IS NULL AND e.de IS NULL
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "links_remarcacao");

            migrationBuilder.DropTable(
                name: "respostas_paciente");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_eventos_canal",
                table: "consultas_eventos");

            migrationBuilder.DropColumn(
                name: "canal",
                table: "consultas_eventos");
        }
    }
}
