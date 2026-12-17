using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ListaDeEspera : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_respostas_paciente_intencao",
                table: "respostas_paciente");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas");

            migrationBuilder.AddColumn<long>(
                name: "oferta_id",
                table: "respostas_paciente",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "configuracoes_lista_espera",
                columns: table => new
                {
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    prazo_minutos = table.Column<int>(type: "integer", nullable: false),
                    conexao_id = table.Column<long>(type: "bigint", nullable: true),
                    modelo_id = table.Column<long>(type: "bigint", nullable: true),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_configuracoes_lista_espera", x => x.clinica_id);
                    table.CheckConstraint("ck_configuracoes_lista_espera_prazo", "prazo_minutos BETWEEN 10 AND 1440");
                    table.ForeignKey(
                        name: "fk_configuracoes_lista_espera_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_configuracoes_lista_espera_conexao",
                        columns: x => new { x.conexao_id, x.clinica_id },
                        principalTable: "conexoes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_configuracoes_lista_espera_modelo",
                        columns: x => new { x.modelo_id, x.clinica_id },
                        principalTable: "modelos_mensagem",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lista_espera",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    paciente_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: true),
                    especialidade_id = table.Column<long>(type: "bigint", nullable: true),
                    dias_semana = table.Column<int>(type: "integer", nullable: false),
                    turno = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    observacao = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_por = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lista_espera", x => x.id);
                    table.UniqueConstraint("uq_lista_espera_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_lista_espera_alvo", "(profissional_id IS NULL) <> (especialidade_id IS NULL)");
                    table.CheckConstraint("ck_lista_espera_dias", "dias_semana BETWEEN 0 AND 127");
                    table.CheckConstraint("ck_lista_espera_estado", "estado IN ('aguardando', 'ofertada', 'atendida', 'saiu')");
                    table.CheckConstraint("ck_lista_espera_turno", "turno IN ('qualquer', 'manha', 'tarde')");
                    table.ForeignKey(
                        name: "fk_lista_espera_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lista_espera_especialidade",
                        columns: x => new { x.especialidade_id, x.clinica_id },
                        principalTable: "especialidades",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lista_espera_paciente",
                        columns: x => new { x.paciente_id, x.clinica_id },
                        principalTable: "pacientes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lista_espera_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "vagas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    consulta_origem_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo_consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    inicio = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fim = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vagas", x => x.id);
                    table.UniqueConstraint("uq_vagas_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_vagas_estado", "estado IN ('aberta', 'preenchida', 'perdida', 'expirada')");
                    table.CheckConstraint("ck_vagas_periodo", "inicio < fim");
                    table.ForeignKey(
                        name: "fk_vagas_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vagas_consulta_origem",
                        columns: x => new { x.consulta_origem_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vagas_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_vagas_tipo_consulta",
                        columns: x => new { x.tipo_consulta_id, x.clinica_id },
                        principalTable: "tipos_consulta",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ofertas_vaga",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    vaga_id = table.Column<long>(type: "bigint", nullable: false),
                    entrada_id = table.Column<long>(type: "bigint", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    origem = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    prazo_ate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    conversa_id = table.Column<long>(type: "bigint", nullable: true),
                    mensagem_id = table.Column<long>(type: "bigint", nullable: true),
                    motivo = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    criado_por = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    respondida_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ofertas_vaga", x => x.id);
                    table.UniqueConstraint("uq_ofertas_vaga_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_ofertas_vaga_estado", "estado IN ('ofertada', 'aceita', 'recusada', 'saiu', 'expirada', 'nao_saiu', 'perdida')");
                    table.CheckConstraint("ck_ofertas_vaga_origem", "origem IN ('automatica', 'manual')");
                    table.ForeignKey(
                        name: "fk_ofertas_vaga_conversa",
                        columns: x => new { x.conversa_id, x.clinica_id },
                        principalTable: "conversas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ofertas_vaga_entrada",
                        columns: x => new { x.entrada_id, x.clinica_id },
                        principalTable: "lista_espera",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ofertas_vaga_mensagem",
                        columns: x => new { x.mensagem_id, x.clinica_id },
                        principalTable: "mensagens",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_ofertas_vaga_vaga",
                        columns: x => new { x.vaga_id, x.clinica_id },
                        principalTable: "vagas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_respostas_paciente_intencao",
                table: "respostas_paciente",
                sql: "intencao IS NULL OR intencao IN ('confirmar', 'cancelar', 'remarcar', 'ambigua', 'aceitar', 'recusar', 'sair')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas",
                sql: "canal IN ('recepcao', 'portal', 'lista')");

            migrationBuilder.CreateIndex(
                name: "ix_lista_espera_fila",
                table: "lista_espera",
                columns: new[] { "clinica_id", "criado_em" },
                filter: "estado = 'aguardando'");

            migrationBuilder.CreateIndex(
                name: "uq_lista_espera_ativa",
                table: "lista_espera",
                columns: new[] { "clinica_id", "paciente_id", "profissional_id", "especialidade_id" },
                unique: true,
                filter: "estado IN ('aguardando', 'ofertada')")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_ofertas_vaga_conversa",
                table: "ofertas_vaga",
                column: "conversa_id");

            migrationBuilder.CreateIndex(
                name: "uq_ofertas_entrada_aberta",
                table: "ofertas_vaga",
                column: "entrada_id",
                unique: true,
                filter: "estado = 'ofertada'");

            migrationBuilder.CreateIndex(
                name: "uq_ofertas_vaga_aberta",
                table: "ofertas_vaga",
                column: "vaga_id",
                unique: true,
                filter: "estado = 'ofertada'");

            migrationBuilder.CreateIndex(
                name: "ix_vagas_abertas",
                table: "vagas",
                columns: new[] { "clinica_id", "inicio" },
                filter: "estado = 'aberta'");

            migrationBuilder.CreateIndex(
                name: "uq_vagas_consulta_origem",
                table: "vagas",
                column: "consulta_origem_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_respostas_paciente_oferta",
                table: "respostas_paciente",
                columns: new[] { "oferta_id", "clinica_id" },
                principalTable: "ofertas_vaga",
                principalColumns: new[] { "id", "clinica_id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_respostas_paciente_oferta",
                table: "respostas_paciente");

            migrationBuilder.DropTable(
                name: "configuracoes_lista_espera");

            migrationBuilder.DropTable(
                name: "ofertas_vaga");

            migrationBuilder.DropTable(
                name: "lista_espera");

            migrationBuilder.DropTable(
                name: "vagas");

            migrationBuilder.DropCheckConstraint(
                name: "ck_respostas_paciente_intencao",
                table: "respostas_paciente");

            migrationBuilder.DropCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas");

            migrationBuilder.DropColumn(
                name: "oferta_id",
                table: "respostas_paciente");

            migrationBuilder.AddCheckConstraint(
                name: "ck_respostas_paciente_intencao",
                table: "respostas_paciente",
                sql: "intencao IS NULL OR intencao IN ('confirmar', 'cancelar', 'remarcar', 'ambigua')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_consultas_canal",
                table: "consultas",
                sql: "canal IN ('recepcao', 'portal')");
        }
    }
}
