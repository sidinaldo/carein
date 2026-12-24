using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class SessaoUnicaEHistoricoDeAcessos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "sessoes_acesso",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    versao = table.Column<int>(type: "integer", nullable: false),
                    inicio_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expira_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    navegador = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    encerrada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    motivo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sessoes_acesso", x => x.id);
                    table.CheckConstraint("ck_sessoes_acesso_fim", "(encerrada_em IS NULL) = (motivo IS NULL)");
                    table.CheckConstraint("ck_sessoes_acesso_motivo", "motivo IN ('outro_login', 'saiu', 'senha_trocada', 'acesso_alterado', 'expirou')");
                    table.ForeignKey(
                        name: "fk_sessoes_acesso_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sessoes_acesso_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sessoes_acesso_clinica_inicio",
                table: "sessoes_acesso",
                columns: new[] { "clinica_id", "inicio_em" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "uq_sessoes_acesso_aberta",
                table: "sessoes_acesso",
                column: "usuario_id",
                unique: true,
                filter: "encerrada_em IS NULL");

            migrationBuilder.CreateIndex(
                name: "uq_sessoes_acesso_usuario_versao",
                table: "sessoes_acesso",
                columns: new[] { "usuario_id", "versao" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "sessoes_acesso");
        }
    }
}
