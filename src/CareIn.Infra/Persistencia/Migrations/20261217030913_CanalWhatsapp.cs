using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class CanalWhatsapp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conexoes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    canal = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    instance_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    via_meta = table.Column<bool>(type: "boolean", nullable: false),
                    coexistencia = table.Column<bool>(type: "boolean", nullable: false),
                    importacao_pedida_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    historico_progresso = table.Column<short>(type: "smallint", nullable: true),
                    parceiro_removido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    phone_number_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    waba_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    access_token_cifrado = table.Column<string>(type: "text", nullable: true),
                    app_secret_cifrado = table.Column<string>(type: "text", nullable: true),
                    verify_token = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    webhook_verificado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    qualidade = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    limite_envio = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    status_waba = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    sinalizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    motivo_restricao = table.Column<string>(type: "text", nullable: true),
                    qualidade_atualizada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    critico_avisado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    numero = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    numero_anterior = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    perfil_nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    perfil_foto_url = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    conectado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    desconectado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conexoes", x => x.id);
                    table.UniqueConstraint("uq_conexoes_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_conexoes_canal", "canal IN ('evolution', 'cloud_api')");
                    table.CheckConstraint("ck_conexoes_cloud_api", "(canal = 'evolution' AND NOT via_meta) OR (canal = 'cloud_api' AND phone_number_id IS NOT NULL AND waba_id IS NOT NULL AND access_token_cifrado IS NOT NULL AND (app_secret_cifrado IS NOT NULL OR via_meta))");
                    table.CheckConstraint("ck_conexoes_coexistencia", "NOT coexistencia OR (canal = 'cloud_api' AND via_meta)");
                    table.CheckConstraint("ck_conexoes_historico_progresso", "historico_progresso IS NULL OR historico_progresso BETWEEN 0 AND 100");
                    table.CheckConstraint("ck_conexoes_qualidade", "qualidade IN ('verde', 'amarelo', 'vermelho', 'desconhecida')");
                    table.CheckConstraint("ck_conexoes_status", "status IN ('nao_criada', 'conectando', 'conectado', 'desconectado', 'offline')");
                    table.CheckConstraint("ck_conexoes_status_waba", "status_waba IN ('ativa', 'restrita', 'banida', 'em_revisao')");
                    table.ForeignKey(
                        name: "fk_conexoes_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "numeros_lista_negra",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    telefone_chave = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    telefone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    incluido_por = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_numeros_lista_negra", x => x.id);
                    table.CheckConstraint("ck_numeros_lista_negra_chave", "telefone_chave ~ '^[0-9]{8,15}$'");
                    table.ForeignKey(
                        name: "fk_numeros_lista_negra_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_numeros_lista_negra_usuario",
                        columns: x => new { x.incluido_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "eventos_conexao",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    severidade = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    titulo = table.Column<string>(type: "text", nullable: false),
                    detalhe = table.Column<string>(type: "text", nullable: true),
                    payload_bruto = table.Column<string>(type: "jsonb", nullable: false),
                    lido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eventos_conexao", x => x.id);
                    table.CheckConstraint("ck_eventos_conexao_severidade", "severidade IN ('info', 'atencao', 'critico')");
                    table.CheckConstraint("ck_eventos_conexao_tipo", "tipo IN ('qualidade', 'restricao', 'revisao', 'limite', 'coexistencia')");
                    table.ForeignKey(
                        name: "fk_eventos_conexao_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "modelos_mensagem",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: false),
                    waba_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    nome = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    categoria = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    idioma = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    corpo = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    variaveis = table.Column<string[]>(type: "text[]", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo_rejeicao = table.Column<string>(type: "text", nullable: true),
                    id_meta = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    qualidade = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    qualidade_atualizada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelos_mensagem", x => x.id);
                    table.UniqueConstraint("uq_modelos_mensagem_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_modelos_mensagem_categoria", "categoria IN ('utility', 'marketing', 'authentication')");
                    table.CheckConstraint("ck_modelos_mensagem_qualidade", "qualidade IN ('verde', 'amarelo', 'vermelho', 'desconhecida')");
                    table.CheckConstraint("ck_modelos_mensagem_status", "status IN ('rascunho', 'enviado', 'aprovado', 'rejeitado')");
                    table.ForeignKey(
                        name: "fk_modelos_mensagem_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "webhooks_meta_recebidos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: false),
                    campo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    recebido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    processando_desde = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    processado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    tentativas = table.Column<short>(type: "smallint", nullable: false),
                    erro = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhooks_meta_recebidos", x => x.id);
                    table.CheckConstraint("ck_webhooks_meta_tentativas", "tentativas >= 0");
                    table.ForeignKey(
                        name: "fk_webhooks_meta_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "uq_conexoes_clinica_nome",
                table: "conexoes",
                columns: new[] { "clinica_id", "nome" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_conexoes_instance",
                table: "conexoes",
                column: "instance_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_conexoes_phone_number_id",
                table: "conexoes",
                column: "phone_number_id",
                unique: true,
                filter: "phone_number_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_conexoes_verify_token",
                table: "conexoes",
                column: "verify_token",
                unique: true,
                filter: "verify_token IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_eventos_conexao_recentes",
                table: "eventos_conexao",
                columns: new[] { "clinica_id", "conexao_id", "criado_em" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "ix_modelos_mensagem_id_meta",
                table: "modelos_mensagem",
                column: "id_meta",
                filter: "id_meta IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_modelos_mensagem_conta_nome_idioma",
                table: "modelos_mensagem",
                columns: new[] { "clinica_id", "waba_id", "nome", "idioma" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_numeros_lista_negra_clinica_chave",
                table: "numeros_lista_negra",
                columns: new[] { "clinica_id", "telefone_chave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhooks_meta_pendentes",
                table: "webhooks_meta_recebidos",
                column: "id",
                filter: "processado_em IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "eventos_conexao");

            migrationBuilder.DropTable(
                name: "modelos_mensagem");

            migrationBuilder.DropTable(
                name: "numeros_lista_negra");

            migrationBuilder.DropTable(
                name: "webhooks_meta_recebidos");

            migrationBuilder.DropTable(
                name: "conexoes");
        }
    }
}
