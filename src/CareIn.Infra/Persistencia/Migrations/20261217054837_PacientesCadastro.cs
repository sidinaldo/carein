using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class PacientesCadastro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.AddColumn<bool>(
                name: "ativo",
                table: "pacientes",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "atualizado_em",
                table: "pacientes",
                type: "timestamp with time zone",
                nullable: false,
                defaultValueSql: "now()");

            migrationBuilder.AddColumn<string>(
                name: "cpf",
                table: "pacientes",
                type: "character varying(11)",
                maxLength: 11,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "data_nascimento",
                table: "pacientes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "email",
                table: "pacientes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "observacao",
                table: "pacientes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "nome_chave",
                table: "pacientes",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true,
                computedColumnSql: "lower(nome)",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "ix_pacientes_nome",
                table: "pacientes",
                columns: new[] { "clinica_id", "nome_chave" });

            migrationBuilder.CreateIndex(
                name: "uq_pacientes_cpf",
                table: "pacientes",
                columns: new[] { "clinica_id", "cpf" },
                unique: true,
                filter: "cpf IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "uq_pacientes_telefone_nome",
                table: "pacientes",
                columns: new[] { "clinica_id", "telefone", "nome_chave" },
                unique: true,
                filter: "telefone IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pacientes_cpf",
                table: "pacientes",
                sql: "cpf IS NULL OR cpf ~ '^[0-9]{11}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pacientes_email",
                table: "pacientes",
                sql: "email IS NULL OR email = lower(email)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_pacientes_nome",
                table: "pacientes");

            migrationBuilder.DropIndex(
                name: "uq_pacientes_cpf",
                table: "pacientes");

            migrationBuilder.DropIndex(
                name: "uq_pacientes_telefone_nome",
                table: "pacientes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pacientes_cpf",
                table: "pacientes");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pacientes_email",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "nome_chave",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "ativo",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "atualizado_em",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "cpf",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "data_nascimento",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "email",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "observacao",
                table: "pacientes");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:unaccent", ",,");
        }
    }
}
