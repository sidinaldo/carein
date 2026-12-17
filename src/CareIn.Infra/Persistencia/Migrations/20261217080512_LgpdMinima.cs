using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class LgpdMinima : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "encarregado_contato",
                table: "clinicas",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "encarregado_nome",
                table: "clinicas",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "consentimentos_mensagem",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    telefone_chave = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                    acao = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    usuario_id = table.Column<long>(type: "bigint", nullable: true),
                    quando = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consentimentos_mensagem", x => x.id);
                    table.CheckConstraint("ck_consentimentos_mensagem_acao", "acao IN ('nao_quer_mensagem', 'voltou_a_receber')");
                    table.ForeignKey(
                        name: "fk_consentimentos_mensagem_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "documentos_legais",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    versao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    titulo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    conteudo = table.Column<string>(type: "text", nullable: false),
                    publicado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documentos_legais", x => x.id);
                    table.CheckConstraint("ck_documentos_legais_tipo", "tipo IN ('termos_uso', 'politica_privacidade', 'contrato_operador', 'registro_operacoes')");
                });

            migrationBuilder.CreateTable(
                name: "solicitacoes_titular",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    paciente_id = table.Column<long>(type: "bigint", nullable: true),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    contato = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    detalhe = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    resposta = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    recebida_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    prazo_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    concluida_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    registrada_por = table.Column<long>(type: "bigint", nullable: true),
                    concluida_por = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_solicitacoes_titular", x => x.id);
                    table.CheckConstraint("ck_solicitacoes_titular_estado", "estado IN ('aberta', 'atendida', 'recusada')");
                    table.CheckConstraint("ck_solicitacoes_titular_tipo", "tipo IN ('acesso', 'correcao', 'exclusao', 'oposicao', 'informacao')");
                    table.ForeignKey(
                        name: "fk_solicitacoes_titular_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_solicitacoes_titular_paciente",
                        columns: x => new { x.paciente_id, x.clinica_id },
                        principalTable: "pacientes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "aceites_legais",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    documento_id = table.Column<long>(type: "bigint", nullable: false),
                    aceito_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_aceites_legais", x => x.id);
                    table.ForeignKey(
                        name: "fk_aceites_legais_documento",
                        column: x => x.documento_id,
                        principalTable: "documentos_legais",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_aceites_legais_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_aceites_legais_clinica",
                table: "aceites_legais",
                column: "clinica_id");

            migrationBuilder.CreateIndex(
                name: "uq_aceites_legais_usuario_documento",
                table: "aceites_legais",
                columns: new[] { "usuario_id", "documento_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_consentimentos_mensagem_telefone",
                table: "consentimentos_mensagem",
                columns: new[] { "clinica_id", "telefone_chave" });

            migrationBuilder.CreateIndex(
                name: "uq_documentos_legais_versao",
                table: "documentos_legais",
                columns: new[] { "tipo", "versao" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_solicitacoes_titular_estado",
                table: "solicitacoes_titular",
                columns: new[] { "clinica_id", "estado" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "aceites_legais");

            migrationBuilder.DropTable(
                name: "consentimentos_mensagem");

            migrationBuilder.DropTable(
                name: "solicitacoes_titular");

            migrationBuilder.DropTable(
                name: "documentos_legais");

            migrationBuilder.DropColumn(
                name: "encarregado_contato",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "encarregado_nome",
                table: "clinicas");
        }
    }
}
