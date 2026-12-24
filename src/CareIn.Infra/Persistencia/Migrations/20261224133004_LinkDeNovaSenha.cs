using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class LinkDeNovaSenha : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "links_nova_senha",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    criado_por = table.Column<long>(type: "bigint", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    criado_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    criado_navegador = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    expira_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    usado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    usado_ip = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    usado_navegador = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    cancelado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_links_nova_senha", x => x.id);
                    table.CheckConstraint("ck_links_nova_senha_fim", "usado_em IS NULL OR cancelado_em IS NULL");
                    table.ForeignKey(
                        name: "fk_links_nova_senha_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_links_nova_senha_criado_por",
                        columns: x => new { x.criado_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_links_nova_senha_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_links_nova_senha_clinica_criado",
                table: "links_nova_senha",
                columns: new[] { "clinica_id", "criado_em" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "uq_links_nova_senha_pendente",
                table: "links_nova_senha",
                column: "usuario_id",
                unique: true,
                filter: "usado_em IS NULL AND cancelado_em IS NULL");

            migrationBuilder.CreateIndex(
                name: "uq_links_nova_senha_token",
                table: "links_nova_senha",
                column: "token_hash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "links_nova_senha");
        }
    }
}
