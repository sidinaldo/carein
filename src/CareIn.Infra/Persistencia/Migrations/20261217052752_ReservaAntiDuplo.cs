using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ReservaAntiDuplo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateTable(
                name: "pacientes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    telefone = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pacientes", x => x.id);
                    table.UniqueConstraint("uq_pacientes_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_pacientes_telefone", "telefone IS NULL OR telefone ~ '^55[0-9]{10,11}$'");
                    table.ForeignKey(
                        name: "fk_pacientes_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "consultas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    paciente_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    inicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fim = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    encaixe = table.Column<bool>(type: "boolean", nullable: false),
                    observacao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    origem_id = table.Column<long>(type: "bigint", nullable: true),
                    retorno_de_id = table.Column<long>(type: "bigint", nullable: true),
                    retorno_ate = table.Column<DateOnly>(type: "date", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    criado_por = table.Column<long>(type: "bigint", nullable: true),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consultas", x => x.id);
                    table.UniqueConstraint("uq_consultas_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_consultas_estado", "estado IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");
                    table.CheckConstraint("ck_consultas_origem", "origem_id IS NULL OR origem_id <> id");
                    table.CheckConstraint("ck_consultas_periodo", "inicio < fim");
                    table.ForeignKey(
                        name: "fk_consultas_origem",
                        columns: x => new { x.origem_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultas_paciente",
                        columns: x => new { x.paciente_id, x.clinica_id },
                        principalTable: "pacientes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultas_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultas_retorno_de",
                        columns: x => new { x.retorno_de_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_consultas_tipo",
                        columns: x => new { x.tipo_consulta_id, x.clinica_id },
                        principalTable: "tipos_consulta",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "consultas_eventos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    consulta_id = table.Column<long>(type: "bigint", nullable: false),
                    de = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    para = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    usuario_id = table.Column<long>(type: "bigint", nullable: true),
                    quando = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consultas_eventos", x => x.id);
                    table.CheckConstraint("ck_consultas_eventos_de", "de IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");
                    table.CheckConstraint("ck_consultas_eventos_para", "para IN ('agendada', 'confirmada', 'cancelada', 'remarcada', 'faltou', 'atendida')");
                    table.ForeignKey(
                        name: "fk_consultas_eventos_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_consultas_clinica_inicio",
                table: "consultas",
                columns: new[] { "clinica_id", "inicio" });

            migrationBuilder.CreateIndex(
                name: "ix_consultas_paciente",
                table: "consultas",
                column: "paciente_id");

            migrationBuilder.CreateIndex(
                name: "ix_consultas_profissional_inicio",
                table: "consultas",
                columns: new[] { "profissional_id", "inicio" });

            migrationBuilder.CreateIndex(
                name: "uq_consultas_origem",
                table: "consultas",
                column: "origem_id",
                unique: true,
                filter: "origem_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_consultas_eventos_consulta",
                table: "consultas_eventos",
                column: "consulta_id");

            migrationBuilder.CreateIndex(
                name: "ix_pacientes_telefone",
                table: "pacientes",
                columns: new[] { "clinica_id", "telefone" });

            // ⚠️ A GARANTIA ANTI-DUPLO: o EF não modela exclusion constraint. Mesmo profissional, intervalos
            // sobrepostos, os dois ocupando a agenda e nenhum encaixe forçado = o banco recusa (23P01).
            migrationBuilder.Sql("""
                ALTER TABLE consultas ADD CONSTRAINT ex_consultas_sem_sobreposicao
                EXCLUDE USING gist (profissional_id WITH =, tstzrange(inicio, fim, '[)') WITH &&)
                WHERE (NOT encaixe AND estado IN ('agendada', 'confirmada', 'faltou', 'atendida'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE consultas DROP CONSTRAINT IF EXISTS ex_consultas_sem_sobreposicao;");

            migrationBuilder.DropTable(
                name: "consultas_eventos");

            migrationBuilder.DropTable(
                name: "consultas");

            migrationBuilder.DropTable(
                name: "pacientes");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");
        }
    }
}
