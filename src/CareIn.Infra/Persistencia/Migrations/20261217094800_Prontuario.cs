using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class Prontuario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_usuarios_permissoes_permissao",
                table: "usuarios_permissoes");

            migrationBuilder.CreateTable(
                name: "chaves_prontuario",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    versao = table.Column<int>(type: "integer", nullable: false),
                    chave_embrulhada = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    criada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chaves_prontuario", x => x.id);
                    table.CheckConstraint("ck_chaves_prontuario_versao", "versao >= 1");
                    table.ForeignKey(
                        name: "fk_chaves_prontuario_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "documentos_clinicos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    paciente_id = table.Column<long>(type: "bigint", nullable: false),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    descricao = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tipo_conteudo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    tamanho = table.Column<long>(type: "bigint", nullable: false),
                    arquivo_chave = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    chave_versao = table.Column<int>(type: "integer", nullable: false),
                    hash_conteudo = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    enviado_por = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    enviado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_documentos_clinicos", x => x.id);
                    table.CheckConstraint("ck_documentos_clinicos_tipo", "tipo IN ('exame', 'atestado', 'receita', 'outro')");
                    table.ForeignKey(
                        name: "fk_documentos_clinicos_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documentos_clinicos_paciente",
                        columns: x => new { x.paciente_id, x.clinica_id },
                        principalTable: "pacientes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documentos_clinicos_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documentos_clinicos_usuario",
                        columns: x => new { x.enviado_por, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "modelos_anamnese",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    especialidade_id = table.Column<long>(type: "bigint", nullable: true),
                    campos = table.Column<string>(type: "jsonb", nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_modelos_anamnese", x => x.id);
                    table.ForeignKey(
                        name: "fk_modelos_anamnese_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_modelos_anamnese_especialidade",
                        columns: x => new { x.especialidade_id, x.clinica_id },
                        principalTable: "especialidades",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "registros_clinicos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    paciente_id = table.Column<long>(type: "bigint", nullable: false),
                    consulta_id = table.Column<long>(type: "bigint", nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    registro_origem_id = table.Column<long>(type: "bigint", nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    autor_id = table.Column<long>(type: "bigint", nullable: false),
                    profissional_id = table.Column<long>(type: "bigint", nullable: false),
                    conteudo = table.Column<string>(type: "text", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    assinado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    hash_assinatura = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_registros_clinicos", x => x.id);
                    table.UniqueConstraint("uq_registros_clinicos_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_registros_clinicos_adendo", "(tipo = 'adendo') = (registro_origem_id is not null)");
                    table.CheckConstraint("ck_registros_clinicos_assinatura", "(estado = 'assinado') = (assinado_em is not null and hash_assinatura is not null)");
                    table.CheckConstraint("ck_registros_clinicos_estado", "estado IN ('rascunho', 'assinado')");
                    table.CheckConstraint("ck_registros_clinicos_tipo", "tipo IN ('anamnese', 'evolucao', 'adendo')");
                    table.ForeignKey(
                        name: "fk_registros_clinicos_autor",
                        columns: x => new { x.autor_id, x.clinica_id },
                        principalTable: "usuarios",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_registros_clinicos_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_registros_clinicos_consulta",
                        columns: x => new { x.consulta_id, x.clinica_id },
                        principalTable: "consultas",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_registros_clinicos_origem",
                        columns: x => new { x.registro_origem_id, x.clinica_id },
                        principalTable: "registros_clinicos",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_registros_clinicos_paciente",
                        columns: x => new { x.paciente_id, x.clinica_id },
                        principalTable: "pacientes",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_registros_clinicos_profissional",
                        columns: x => new { x.profissional_id, x.clinica_id },
                        principalTable: "profissionais",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_usuarios_permissoes_permissao",
                table: "usuarios_permissoes",
                sql: "permissao IN ('configurar_clinica', 'gerenciar_equipe', 'ver_trilha', 'gerenciar_conexoes', 'gerenciar_modelos', 'atender_conversas', 'gerenciar_cadastros', 'gerenciar_grade', 'ver_agenda', 'agendar', 'forcar_encaixe', 'ver_pacientes', 'gerenciar_pacientes', 'ler_prontuario', 'escrever_prontuario')");

            migrationBuilder.CreateIndex(
                name: "uq_chaves_prontuario_versao",
                table: "chaves_prontuario",
                columns: new[] { "clinica_id", "versao" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_documentos_clinicos_paciente",
                table: "documentos_clinicos",
                columns: new[] { "clinica_id", "paciente_id" });

            migrationBuilder.CreateIndex(
                name: "ix_registros_clinicos_paciente",
                table: "registros_clinicos",
                columns: new[] { "clinica_id", "paciente_id", "criado_em" });

            // Retenção de 20 anos e assinatura que não muda: o BANCO recusa, não só o serviço.
            //   • registro assinado: nenhum UPDATE, nenhum DELETE; rascunho: só o próprio rascunho muda/sai;
            //   • documento: nunca muda, nunca sai;
            //   • chave de clínica: só se reembrulha (troca da mestra), nunca sai.
            migrationBuilder.Sql(@"
CREATE FUNCTION prontuario_recusa_registro() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.estado = 'assinado' THEN
    RAISE EXCEPTION 'registro clinico assinado nao muda nem sai (id %)', OLD.id USING ERRCODE = 'P0001';
  END IF;
  IF TG_OP = 'UPDATE' AND (NEW.clinica_id <> OLD.clinica_id OR NEW.paciente_id <> OLD.paciente_id
      OR NEW.autor_id <> OLD.autor_id OR NEW.tipo <> OLD.tipo) THEN
    RAISE EXCEPTION 'registro clinico nao troca de clinica, paciente, autor ou tipo (id %)', OLD.id USING ERRCODE = 'P0001';
  END IF;
  IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER tg_registros_clinicos_imutavel BEFORE UPDATE OR DELETE ON registros_clinicos
  FOR EACH ROW EXECUTE FUNCTION prontuario_recusa_registro();

CREATE FUNCTION prontuario_recusa_documento() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  RAISE EXCEPTION 'documento do prontuario nao muda nem sai (id %)', OLD.id USING ERRCODE = 'P0001';
END $$;
CREATE TRIGGER tg_documentos_clinicos_imutavel BEFORE UPDATE OR DELETE ON documentos_clinicos
  FOR EACH ROW EXECUTE FUNCTION prontuario_recusa_documento();

CREATE FUNCTION prontuario_recusa_chave() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP = 'DELETE' OR NEW.clinica_id <> OLD.clinica_id OR NEW.versao <> OLD.versao THEN
    RAISE EXCEPTION 'chave do prontuario so se reembrulha (id %)', OLD.id USING ERRCODE = 'P0001';
  END IF;
  RETURN NEW;
END $$;
CREATE TRIGGER tg_chaves_prontuario_imutavel BEFORE UPDATE OR DELETE ON chaves_prontuario
  FOR EACH ROW EXECUTE FUNCTION prontuario_recusa_chave();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS tg_registros_clinicos_imutavel ON registros_clinicos;
DROP TRIGGER IF EXISTS tg_documentos_clinicos_imutavel ON documentos_clinicos;
DROP TRIGGER IF EXISTS tg_chaves_prontuario_imutavel ON chaves_prontuario;
DROP FUNCTION IF EXISTS prontuario_recusa_registro();
DROP FUNCTION IF EXISTS prontuario_recusa_documento();
DROP FUNCTION IF EXISTS prontuario_recusa_chave();");
            migrationBuilder.DropTable(
                name: "chaves_prontuario");

            migrationBuilder.DropTable(
                name: "documentos_clinicos");

            migrationBuilder.DropTable(
                name: "modelos_anamnese");

            migrationBuilder.DropTable(
                name: "registros_clinicos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_usuarios_permissoes_permissao",
                table: "usuarios_permissoes");

            migrationBuilder.AddCheckConstraint(
                name: "ck_usuarios_permissoes_permissao",
                table: "usuarios_permissoes",
                sql: "permissao IN ('configurar_clinica', 'gerenciar_equipe', 'ver_trilha', 'gerenciar_conexoes', 'gerenciar_modelos', 'atender_conversas', 'gerenciar_cadastros', 'gerenciar_grade', 'ver_agenda', 'agendar', 'forcar_encaixe', 'ver_pacientes', 'gerenciar_pacientes')");
        }
    }
}
