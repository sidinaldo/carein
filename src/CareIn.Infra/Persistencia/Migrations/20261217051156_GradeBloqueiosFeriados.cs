using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class GradeBloqueiosFeriados : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bloqueios",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    inicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fim = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    recorrencia = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    recorrente_ate = table.Column<DateOnly>(type: "date", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    criado_por = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bloqueios", x => x.id);
                    table.CheckConstraint("ck_bloqueios_periodo", "inicio < fim");
                    table.CheckConstraint("ck_bloqueios_recorrencia", "recorrencia IN ('nenhuma', 'semanal', 'anual')");
                    table.CheckConstraint("ck_bloqueios_recorrencia_duracao", "recorrencia = 'nenhuma' OR (recorrencia = 'semanal' AND fim - inicio <= interval '7 days') OR (recorrencia = 'anual' AND fim - inicio <= interval '365 days')");
                    table.CheckConstraint("ck_bloqueios_recorrente_ate", "recorrente_ate IS NULL OR recorrencia <> 'nenhuma'");
                    table.CheckConstraint("ck_bloqueios_tipo", "tipo IN ('ferias', 'congresso', 'sala', 'outro')");
                    table.ForeignKey(
                        name: "fk_bloqueios_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_bloqueios_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "excecoes_grade",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    data = table.Column<DateOnly>(type: "date", nullable: false),
                    motivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excecoes_grade", x => x.id);
                    table.UniqueConstraint("uq_excecoes_grade_id_clinica", x => new { x.id, x.clinica_id });
                    table.ForeignKey(
                        name: "fk_excecoes_grade_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "feriados",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    data = table.Column<DateOnly>(type: "date", nullable: false),
                    nome = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feriados", x => x.id);
                    table.ForeignKey(
                        name: "fk_feriados_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "grade_turnos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    dia_semana = table.Column<short>(type: "smallint", nullable: false),
                    inicio = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    fim = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_grade_turnos", x => x.id);
                    table.CheckConstraint("ck_grade_turnos_dia", "dia_semana between 0 and 6");
                    table.CheckConstraint("ck_grade_turnos_horario", "inicio < fim AND extract(minute from inicio)::int % 5 = 0 AND extract(minute from fim)::int % 5 = 0 AND extract(second from inicio) = 0 AND extract(second from fim) = 0");
                    table.ForeignKey(
                        name: "fk_grade_turnos_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "excecoes_grade_turnos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    excecao_id = table.Column<long>(type: "bigint", nullable: false),
                    inicio = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    fim = table.Column<TimeOnly>(type: "time without time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_excecoes_grade_turnos", x => x.id);
                    table.CheckConstraint("ck_excecoes_grade_turnos_horario", "inicio < fim AND extract(minute from inicio)::int % 5 = 0 AND extract(minute from fim)::int % 5 = 0 AND extract(second from inicio) = 0 AND extract(second from fim) = 0");
                    table.ForeignKey(
                        name: "fk_excecoes_grade_turnos_excecao",
                        columns: x => new { x.excecao_id, x.clinica_id },
                        principalTable: "excecoes_grade",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_bloqueios_clinica_inicio",
                table: "bloqueios",
                columns: new[] { "clinica_id", "inicio" });

            migrationBuilder.CreateIndex(
                name: "uq_excecoes_grade_dia",
                table: "excecoes_grade",
                columns: new[] { "profissional_id", "data" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_excecoes_grade_turnos_excecao",
                table: "excecoes_grade_turnos",
                column: "excecao_id");

            migrationBuilder.CreateIndex(
                name: "uq_feriados_dia",
                table: "feriados",
                columns: new[] { "clinica_id", "data" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_grade_turnos_profissional_dia",
                table: "grade_turnos",
                columns: new[] { "profissional_id", "dia_semana" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bloqueios");

            migrationBuilder.DropTable(
                name: "excecoes_grade_turnos");

            migrationBuilder.DropTable(
                name: "feriados");

            migrationBuilder.DropTable(
                name: "grade_turnos");

            migrationBuilder.DropTable(
                name: "excecoes_grade");
        }
    }
}
