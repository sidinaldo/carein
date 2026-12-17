using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class Inicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clinicas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    slug = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    fuso_horario = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false, defaultValue: "America/Fortaleza"),
                    ativa = table.Column<bool>(type: "boolean", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clinicas", x => x.id);
                    table.CheckConstraint("ck_clinicas_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                });

            migrationBuilder.CreateTable(
                name: "usuarios",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    senha_hash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    papel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    falhas_login = table.Column<short>(type: "smallint", nullable: false),
                    bloqueado_ate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    versao_sessao = table.Column<int>(type: "integer", nullable: false),
                    ultimo_acesso_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usuarios", x => x.id);
                    table.UniqueConstraint("uq_usuarios_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_usuarios_email_minusculo", "email = lower(email)");
                    table.CheckConstraint("ck_usuarios_papel", "papel IN ('dono', 'medico', 'recepcionista')");
                    table.ForeignKey(
                        name: "fk_usuarios_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "eventos_acesso",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: true),
                    acao = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    alvo = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    quando = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eventos_acesso", x => x.id);
                    table.ForeignKey(
                        name: "fk_eventos_acesso_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_eventos_acesso_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "uq_clinicas_slug",
                table: "clinicas",
                column: "slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_eventos_acesso_clinica_quando",
                table: "eventos_acesso",
                columns: new[] { "clinica_id", "quando" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_usuarios_clinica",
                table: "usuarios",
                column: "clinica_id");

            migrationBuilder.CreateIndex(
                name: "uq_usuarios_email",
                table: "usuarios",
                column: "email",
                unique: true);

            // ⚠️ A TRILHA SÓ RECEBE INSERT, GARANTIDO PELO BANCO. O DbContext já recusa alterar ou
            // apagar um evento; este gatilho fecha o caminho que passa por fora dele (SQL cru,
            // ExecuteUpdate, psql). Retenção/expurgo futuro é migration própria, que troca o gatilho
            // de forma explícita e revisada.
            migrationBuilder.Sql(@"
CREATE FUNCTION eventos_acesso_somente_insercao() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'eventos_acesso: a trilha de acesso so recebe insercoes';
END;
$$;

CREATE TRIGGER tg_eventos_acesso_somente_insercao
    BEFORE UPDATE OR DELETE ON eventos_acesso
    FOR EACH ROW EXECUTE FUNCTION eventos_acesso_somente_insercao();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS tg_eventos_acesso_somente_insercao ON eventos_acesso;
DROP FUNCTION IF EXISTS eventos_acesso_somente_insercao();");

            migrationBuilder.DropTable(
                name: "eventos_acesso");

            migrationBuilder.DropTable(
                name: "usuarios");

            migrationBuilder.DropTable(
                name: "clinicas");
        }
    }
}
