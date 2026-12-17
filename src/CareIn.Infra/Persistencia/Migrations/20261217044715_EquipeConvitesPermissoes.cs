using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class EquipeConvitesPermissoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "senha_hash",
                table: "usuarios",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200);

            migrationBuilder.AddColumn<DateTime>(
                name: "convite_expira_em",
                table: "usuarios",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "convite_hash",
                table: "usuarios",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "email_contato",
                table: "clinicas",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "endereco",
                table: "clinicas",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "telefone",
                table: "clinicas",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "usuarios_permissoes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    usuario_id = table.Column<long>(type: "bigint", nullable: false),
                    permissao = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    concedida = table.Column<bool>(type: "boolean", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    criado_por = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usuarios_permissoes", x => x.id);
                    table.CheckConstraint("ck_usuarios_permissoes_permissao", "permissao IN ('configurar_clinica', 'gerenciar_equipe', 'ver_trilha', 'gerenciar_conexoes', 'gerenciar_modelos', 'atender_conversas', 'gerenciar_cadastros', 'gerenciar_grade', 'ver_agenda', 'agendar', 'forcar_encaixe', 'ver_pacientes', 'gerenciar_pacientes')");
                    table.ForeignKey(
                        name: "fk_usuarios_permissoes_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_usuarios_permissoes_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "uq_usuarios_convite",
                table: "usuarios",
                column: "convite_hash",
                unique: true,
                filter: "convite_hash IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_usuarios_senha_ou_convite",
                table: "usuarios",
                sql: "senha_hash IS NOT NULL OR (convite_hash IS NOT NULL AND convite_expira_em IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "uq_usuarios_permissoes",
                table: "usuarios_permissoes",
                columns: new[] { "usuario_id", "permissao" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "usuarios_permissoes");

            migrationBuilder.DropIndex(
                name: "uq_usuarios_convite",
                table: "usuarios");

            migrationBuilder.DropCheckConstraint(
                name: "ck_usuarios_senha_ou_convite",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "convite_expira_em",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "convite_hash",
                table: "usuarios");

            migrationBuilder.DropColumn(
                name: "email_contato",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "endereco",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "telefone",
                table: "clinicas");

            migrationBuilder.AlterColumn<string>(
                name: "senha_hash",
                table: "usuarios",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);
        }
    }
}
