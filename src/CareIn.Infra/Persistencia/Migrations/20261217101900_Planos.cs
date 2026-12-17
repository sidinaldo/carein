using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class Planos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "limite_conexoes",
                table: "clinicas",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 5);

            // O teto passa a vir do plano: quem estava no padrão (5) fica sem ajuste; o resto foi
            // ajuste do operador e continua valendo.
            migrationBuilder.Sql("update clinicas set limite_conexoes = null where limite_conexoes = 5;");

            migrationBuilder.CreateTable(
                name: "planos",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    codigo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    nome = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    descricao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    gratuito = table.Column<bool>(type: "boolean", nullable: false),
                    preco_mensal_centavos = table.Column<int>(type: "integer", nullable: true),
                    whatsapp_oficial = table.Column<bool>(type: "boolean", nullable: false),
                    limite_conexoes = table.Column<int>(type: "integer", nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_planos", x => x.id);
                    table.CheckConstraint("ck_planos_codigo", "codigo ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                    table.CheckConstraint("ck_planos_limite_conexoes", "limite_conexoes between 1 and 50");
                    table.CheckConstraint("ck_planos_preco", "(gratuito and preco_mensal_centavos is null) or (not gratuito and (preco_mensal_centavos is null or preco_mensal_centavos > 0))");
                });

            migrationBuilder.CreateTable(
                name: "assinaturas_clinica",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    plano_id = table.Column<long>(type: "bigint", nullable: false),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    piloto_ate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    pago_ate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_assinaturas_clinica", x => x.id);
                    table.UniqueConstraint("uq_assinaturas_clinica_id_clinica", x => new { x.id, x.clinica_id });
                    table.CheckConstraint("ck_assinaturas_clinica_situacao", "situacao IN ('piloto', 'ativa', 'cancelada')");
                    table.ForeignKey(
                        name: "fk_assinaturas_clinica_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_assinaturas_clinica_plano",
                        column: x => x.plano_id,
                        principalTable: "planos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "cobrancas",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    clinica_id = table.Column<long>(type: "bigint", nullable: false),
                    assinatura_id = table.Column<long>(type: "bigint", nullable: false),
                    plano_id = table.Column<long>(type: "bigint", nullable: false),
                    valor_centavos = table.Column<int>(type: "integer", nullable: false),
                    referencia = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    situacao = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    id_no_gateway = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    url_pagamento = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    criada_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    paga_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cobrancas", x => x.id);
                    table.CheckConstraint("ck_cobrancas_paga", "(situacao = 'paga') = (paga_em is not null)");
                    table.CheckConstraint("ck_cobrancas_situacao", "situacao IN ('pendente', 'paga', 'cancelada')");
                    table.CheckConstraint("ck_cobrancas_valor", "valor_centavos > 0");
                    table.ForeignKey(
                        name: "fk_cobrancas_assinatura",
                        columns: x => new { x.assinatura_id, x.clinica_id },
                        principalTable: "assinaturas_clinica",
                        principalColumns: new[] { "id", "clinica_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cobrancas_clinica",
                        column: x => x.clinica_id,
                        principalTable: "clinicas",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_cobrancas_plano",
                        column: x => x.plano_id,
                        principalTable: "planos",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "planos",
                columns: new[] { "id", "ativo", "atualizado_em", "codigo", "criado_em", "descricao", "gratuito", "limite_conexoes", "nome", "preco_mensal_centavos", "whatsapp_oficial" },
                values: new object[] { 1L, true, new DateTime(2026, 12, 17, 0, 0, 0, 0, DateTimeKind.Utc), "piloto", new DateTime(2026, 12, 17, 0, 0, 0, 0, DateTimeKind.Utc), "Piloto gratuito, em troca de medida e depoimento.", true, 5, "Piloto", null, false });

            // A semente usa id explícito: a sequência anda para o próximo plano não colidir.
            migrationBuilder.Sql("select setval(pg_get_serial_sequence('planos', 'id'), (select max(id) from planos));");

            // Toda clínica que já existe entra no piloto, sem prazo (o operador define).
            migrationBuilder.Sql(@"insert into assinaturas_clinica (clinica_id, plano_id, situacao, criado_em, atualizado_em)
select c.id, 1, 'piloto', now(), now() from clinicas c
where not exists (select 1 from assinaturas_clinica a where a.clinica_id = c.id);");

            migrationBuilder.CreateIndex(
                name: "ix_assinaturas_clinica_plano",
                table: "assinaturas_clinica",
                column: "plano_id");

            migrationBuilder.CreateIndex(
                name: "uq_assinaturas_clinica_clinica",
                table: "assinaturas_clinica",
                column: "clinica_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_cobrancas_clinica",
                table: "cobrancas",
                columns: new[] { "clinica_id", "criada_em" });

            migrationBuilder.CreateIndex(
                name: "uq_cobrancas_referencia",
                table: "cobrancas",
                column: "referencia",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "uq_planos_codigo",
                table: "planos",
                column: "codigo",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cobrancas");

            migrationBuilder.DropTable(
                name: "assinaturas_clinica");

            migrationBuilder.DropTable(
                name: "planos");

            migrationBuilder.Sql("update clinicas set limite_conexoes = 5 where limite_conexoes is null;");

            migrationBuilder.AlterColumn<int>(
                name: "limite_conexoes",
                table: "clinicas",
                type: "integer",
                nullable: false,
                defaultValue: 5,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
