using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ProfissionaisEspecialidadesTipos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "especialidades",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ativa = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    nome_chave = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true, computedColumnSql: "lower(nome)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_especialidades", x => x.id);
                    table.UniqueConstraint("uq_especialidades_id_clinica", x => new { x.id, x.clinica_id });
                    table.ForeignKey(
                        name: "fk_especialidades_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "profissionais",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    registro = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    duracao_padrao_minutos = table.Column<int>(type: "integer", nullable: false),
                    cor = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    usuario_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    nome_chave = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true, computedColumnSql: "lower(nome)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profissionais", x => x.id);
                    table.UniqueConstraint("uq_profissionais_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_profissionais_cor", "cor ~ '^#[0-9a-f]{6}$'");
                    table.CheckConstraint("ck_profissionais_duracao", "duracao_padrao_minutos between 5 and 480 AND duracao_padrao_minutos % 5 = 0");
                    table.ForeignKey(
                        name: "fk_profissionais_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_profissionais_usuario",
                        columns: x => new { x.usuario_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tipos_consulta",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    duracao_minutos = table.Column<int>(type: "integer", nullable: false),
                    preco_referencia = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    ativo = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    nome_chave = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true, computedColumnSql: "lower(nome)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tipos_consulta", x => x.id);
                    table.UniqueConstraint("uq_tipos_consulta_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_tipos_consulta_duracao", "duracao_minutos between 5 and 480 AND duracao_minutos % 5 = 0");
                    table.CheckConstraint("ck_tipos_consulta_preco", "preco_referencia IS NULL OR preco_referencia >= 0");
                    table.ForeignKey(
                        name: "fk_tipos_consulta_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "profissionais_especialidades",
                columns: table => new
                {
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    especialidade_id = table.Column<long>(type: "bigint", nullable: false),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profissionais_especialidades", x => new { x.profissional_id, x.especialidade_id });
                    table.ForeignKey(
                        name: "fk_profissionais_especialidades_especialidade",
                        columns: x => new { x.especialidade_id, x.clinica_id },
                        principalTable: "especialidades",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_profissionais_especialidades_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "uq_especialidades_nome",
                table: "especialidades",
                columns: new[] { "clinica_id", "nome_chave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_profissionais_nome",
                table: "profissionais",
                columns: new[] { "clinica_id", "nome_chave" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_profissionais_usuario",
                table: "profissionais",
                column: "usuario_id",
                unique: true,
                filter: "usuario_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_profissionais_especialidades_especialidade",
                table: "profissionais_especialidades",
                column: "especialidade_id");

            migrationBuilder.CreateIndex(
                name: "uq_tipos_consulta_nome",
                table: "tipos_consulta",
                columns: new[] { "clinica_id", "nome_chave" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "profissionais_especialidades");

            migrationBuilder.DropTable(
                name: "tipos_consulta");

            migrationBuilder.DropTable(
                name: "especialidades");

            migrationBuilder.DropTable(
                name: "profissionais");
        }
    }
}
