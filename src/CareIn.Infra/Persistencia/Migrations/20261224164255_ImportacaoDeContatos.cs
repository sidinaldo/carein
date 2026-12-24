using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ImportacaoDeContatos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_consentimentos_mensagem_acao",
                table: "consentimentos_mensagem");

            migrationBuilder.AddColumn<string>(
                name: "autorizacao_lembrete",
                table: "pacientes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "autorizado");

            migrationBuilder.AddColumn<long>(
                name: "importacao_id",
                table: "pacientes",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "importacoes_contatos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    origem = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    origem_detalhe = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    fonte = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    regra = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    criados = table.Column<int>(type: "integer", nullable: false),
                    criado_por = table.Column<long>(type: "bigint", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    desfeita_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    desfeita_por = table.Column<long>(type: "bigint", nullable: true),
                    apagados = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_importacoes_contatos", x => x.id);
                    table.UniqueConstraint("uq_importacoes_contatos_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_importacoes_contatos_desfeita", "(desfeita_em IS NULL) = (desfeita_por IS NULL) AND (desfeita_em IS NULL) = (apagados IS NULL)");
                    table.CheckConstraint("ck_importacoes_contatos_origem", "origem IN ('cadastro_da_clinica', 'sistema_anterior', 'agenda_do_celular', 'outra')");
                    table.CheckConstraint("ck_importacoes_contatos_origem_detalhe", "origem <> 'outra' OR origem_detalhe IS NOT NULL");
                    table.CheckConstraint("ck_importacoes_contatos_regra", "regra IN ('todos', 'marcados', 'ninguem')");
                    table.ForeignKey(
                        name: "fk_importacoes_contatos_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_importacoes_contatos_criado_por",
                        columns: x => new { x.criado_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_importacoes_contatos_desfeita_por",
                        columns: x => new { x.desfeita_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pacientes_importacao",
                table: "pacientes",
                columns: new[] { "clinica_id", "importacao_id" },
                filter: "importacao_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pacientes_autorizacao_lembrete",
                table: "pacientes",
                sql: "autorizacao_lembrete IN ('autorizado', 'sem_autorizacao', 'recusado')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consentimentos_mensagem_acao",
                table: "consentimentos_mensagem",
                sql: "acao IN ('nao_quer_mensagem', 'voltou_a_receber', 'autorizou')");

            migrationBuilder.CreateIndex(
                name: "ix_importacoes_contatos_clinica",
                table: "importacoes_contatos",
                column: "clinica_id");

            migrationBuilder.AddForeignKey(
                name: "fk_pacientes_importacao",
                table: "pacientes",
                columns: new[] { "importacao_id", "clinica_id" },
                principalTable: "importacoes_contatos",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_pacientes_importacao",
                table: "pacientes");

            migrationBuilder.DropTable(
                name: "importacoes_contatos");

            migrationBuilder.DropIndex(
                name: "ix_pacientes_importacao",
                table: "pacientes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pacientes_autorizacao_lembrete",
                table: "pacientes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consentimentos_mensagem_acao",
                table: "consentimentos_mensagem");

            migrationBuilder.DropColumn(
                name: "autorizacao_lembrete",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "importacao_id",
                table: "pacientes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consentimentos_mensagem_acao",
                table: "consentimentos_mensagem",
                sql: "acao IN ('nao_quer_mensagem', 'voltou_a_receber')");
        }
    }
}
