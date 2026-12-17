using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ConversasEMensagens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conversas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: false),
                    telefone_chave = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    telefone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    wa_id = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    lid = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    nome_perfil = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ultima_entrada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ultima_mensagem_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ultima_mensagem_direcao = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    ultima_mensagem_previa = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    nao_lidas = table.Column<int>(type: "integer", nullable: false),
                    aguardando_desde = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conversas", x => x.id);
                    table.UniqueConstraint("uq_conversas_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_conversas_chave", "telefone_chave ~ '^[0-9]{8,15}$'");
                    table.CheckConstraint("ck_conversas_nao_lidas", "nao_lidas >= 0");
                    table.CheckConstraint("ck_conversas_ultima_direcao", "ultima_mensagem_direcao IN ('entrada', 'saida')");
                    table.ForeignKey(
                        name: "fk_conversas_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mensagens",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    conversa_id = table.Column<long>(type: "bigint", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: false),
                    instance_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    direcao = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    wa_message_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    texto = table.Column<string>(type: "text", nullable: true),
                    tipo_midia = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    midia_mime = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    midia_nome = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    citada_wa_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ack = table.Column<short>(type: "smallint", nullable: true),
                    ack_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    historico = table.Column<bool>(type: "boolean", nullable: false),
                    editada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    texto_original = table.Column<string>(type: "text", nullable: true),
                    erro = table.Column<string>(type: "text", nullable: true),
                    payload_raw = table.Column<string>(type: "jsonb", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    gravada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mensagens", x => x.id);
                    table.CheckConstraint("ck_mensagens_ack", "ack IS NULL OR ack BETWEEN 0 AND 4");
                    table.CheckConstraint("ck_mensagens_direcao", "direcao IN ('entrada', 'saida')");
                    table.CheckConstraint("ck_mensagens_tipo_midia", "tipo_midia IN ('nenhum', 'imagem', 'audio', 'video', 'documento')");
                    table.ForeignKey(
                        name: "fk_mensagens_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_mensagens_conversa",
                        columns: x => new { x.conversa_id, x.clinica_id },
                        principalTable: "conversas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_conversas_recentes",
                table: "conversas",
                columns: new[] { "clinica_id", "ultima_mensagem_em" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "uq_conversas_conexao_telefone",
                table: "conversas",
                columns: new[] { "clinica_id", "conexao_id", "telefone_chave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_mensagens_conversa",
                table: "mensagens",
                columns: new[] { "clinica_id", "conversa_id", "criado_em" });

            migrationBuilder.CreateIndex(
                name: "uq_mensagens_wa_id",
                table: "mensagens",
                columns: new[] { "instance_name", "wa_message_id" },
                unique: true,
                filter: "wa_message_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mensagens");

            migrationBuilder.DropTable(
                name: "conversas");
        }
    }
}
