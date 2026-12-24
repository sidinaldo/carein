using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ImportacaoDeAgenda : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "importacao_agenda_id",
                table: "pacientes",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "importacao_agenda_id",
                table: "consultas",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "importacoes_agenda",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    fonte = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    consultas = table.Column<int>(type: "integer", nullable: false),
                    pacientes = table.Column<int>(type: "integer", nullable: false),
                    criado_por = table.Column<long>(type: "bigint", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    liberada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    liberada_por = table.Column<long>(type: "bigint", nullable: true),
                    desfeita_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    desfeita_por = table.Column<long>(type: "bigint", nullable: true),
                    apagadas = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_importacoes_agenda", x => x.id);
                    table.UniqueConstraint("uq_importacoes_agenda_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_importacoes_agenda_desfeita", "(desfeita_em IS NULL) = (desfeita_por IS NULL) AND (desfeita_em IS NULL) = (apagadas IS NULL)");
                    table.CheckConstraint("ck_importacoes_agenda_liberada", "(liberada_em IS NULL) = (liberada_por IS NULL)");
                    table.ForeignKey(
                        name: "fk_importacoes_agenda_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_importacoes_agenda_criado_por",
                        columns: x => new { x.criado_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_importacoes_agenda_desfeita_por",
                        columns: x => new { x.desfeita_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_importacoes_agenda_liberada_por",
                        columns: x => new { x.liberada_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pacientes_importacao_agenda",
                table: "pacientes",
                columns: new[] { "clinica_id", "importacao_agenda_id" },
                filter: "importacao_agenda_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_consultas_importacao_agenda",
                table: "consultas",
                columns: new[] { "clinica_id", "importacao_agenda_id" },
                filter: "importacao_agenda_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_importacoes_agenda_clinica",
                table: "importacoes_agenda",
                column: "clinica_id");

            migrationBuilder.AddForeignKey(
                name: "fk_consultas_importacao_agenda",
                table: "consultas",
                columns: new[] { "importacao_agenda_id", "clinica_id" },
                principalTable: "importacoes_agenda",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_pacientes_importacao_agenda",
                table: "pacientes",
                columns: new[] { "importacao_agenda_id", "clinica_id" },
                principalTable: "importacoes_agenda",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_consultas_importacao_agenda",
                table: "consultas");

            migrationBuilder.DropForeignKey(
                name: "fk_pacientes_importacao_agenda",
                table: "pacientes");

            migrationBuilder.DropTable(
                name: "importacoes_agenda");

            migrationBuilder.DropIndex(
                name: "ix_pacientes_importacao_agenda",
                table: "pacientes");

            migrationBuilder.DropIndex(
                name: "ix_consultas_importacao_agenda",
                table: "consultas");

            migrationBuilder.DropColumn(
                name: "importacao_agenda_id",
                table: "pacientes");

            migrationBuilder.DropColumn(
                name: "importacao_agenda_id",
                table: "consultas");
        }
    }
}
