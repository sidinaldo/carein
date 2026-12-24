using System.Linq.Expressions;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Seguranca;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CareIn.Infra.Persistencia;

/// <summary>===================== O BANCO DO CAREIN =====================
///
/// Enxuto de propósito: o do Nexora serviu de padrão, não foi transplantado.
///
/// O ISOLAMENTO ENTRE CLÍNICAS MORA AQUI, EM DUAS CAMADAS:
///
///   1. LEITURA — filtro global em TODA entidade que implementa `IPertenceAClinica`, aplicado por
///      convenção no `OnModelCreating`. Não há lista à mão para esquecer uma tabela.
///   2. ESCRITA — `GuardarIsolamento` antes de cada `SaveChanges`: linha nova nasce com a clínica
///      do contexto; linha de outra clínica não é alterada nem apagada; `clinica_id` não muda.
///
/// Mapeamento explícito para snake_case via HasColumnName (sem pacote de convenção): falha alto no
/// boot se divergir do banco. A fonte da verdade do schema são as MIGRATIONS deste projeto.
/// ======================================================================</summary>
public class CareInDbContext(DbContextOptions<CareInDbContext> options, IContextoClinica contexto)
    : DbContext(options)
{
    private readonly IContextoClinica _contexto = contexto;

    /// <summary>A clínica que o filtro global usa agora (0 = sem tenant = nada aparece). O EF lê
    /// esta propriedade a cada consulta (vira parâmetro), não uma vez na construção do modelo.</summary>
    public long ClinicaDoFiltro => _contexto.ClinicaId;

    public DbSet<Clinica> Clinicas => Set<Clinica>();
    public DbSet<ChaveProntuario> ChavesProntuario => Set<ChaveProntuario>();
    public DbSet<ModeloAnamnese> ModelosAnamnese => Set<ModeloAnamnese>();
    public DbSet<RegistroClinico> RegistrosClinicos => Set<RegistroClinico>();
    public DbSet<DocumentoClinico> DocumentosClinicos => Set<DocumentoClinico>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<UsuarioPermissao> PermissoesDeUsuario => Set<UsuarioPermissao>();
    public DbSet<EventoAcesso> EventosAcesso => Set<EventoAcesso>();
    public DbSet<SessaoAcesso> Sessoes => Set<SessaoAcesso>();
    public DbSet<LinkNovaSenha> LinksNovaSenha => Set<LinkNovaSenha>();

    // Canal WhatsApp (Fase 1).
    public DbSet<Conexao> Conexoes => Set<Conexao>();
    public DbSet<EventoConexao> EventosConexao => Set<EventoConexao>();
    public DbSet<ModeloMensagem> ModelosMensagem => Set<ModeloMensagem>();
    public DbSet<WebhookMetaRecebido> WebhooksMetaRecebidos => Set<WebhookMetaRecebido>();
    public DbSet<NumeroListaNegra> NumerosListaNegra => Set<NumeroListaNegra>();
    public DbSet<Conversa> Conversas => Set<Conversa>();
    public DbSet<Mensagem> Mensagens => Set<Mensagem>();
    public DbSet<ArquivoMidia> Midias => Set<ArquivoMidia>();

    // Núcleo clínico (Fase 2).
    public DbSet<Profissional> Profissionais => Set<Profissional>();
    public DbSet<Especialidade> Especialidades => Set<Especialidade>();
    public DbSet<ProfissionalEspecialidade> ProfissionaisEspecialidades => Set<ProfissionalEspecialidade>();
    public DbSet<TipoConsulta> TiposConsulta => Set<TipoConsulta>();
    public DbSet<GradeTurno> GradeTurnos => Set<GradeTurno>();
    public DbSet<ExcecaoGrade> ExcecoesGrade => Set<ExcecaoGrade>();
    public DbSet<ExcecaoGradeTurno> ExcecoesGradeTurnos => Set<ExcecaoGradeTurno>();
    public DbSet<Bloqueio> Bloqueios => Set<Bloqueio>();
    public DbSet<Feriado> Feriados => Set<Feriado>();
    public DbSet<Paciente> Pacientes => Set<Paciente>();
    public DbSet<ImportacaoContatos> ImportacoesContatos => Set<ImportacaoContatos>();
    public DbSet<ImportacaoAgenda> ImportacoesAgenda => Set<ImportacaoAgenda>();
    public DbSet<Consulta> Consultas => Set<Consulta>();
    public DbSet<ConsultaEvento> ConsultasEventos => Set<ConsultaEvento>();
    public DbSet<Lembrete> Lembretes => Set<Lembrete>();
    public DbSet<ConfiguracaoLembretes> ConfiguracoesLembretes => Set<ConfiguracaoLembretes>();
    public DbSet<RespostaPaciente> RespostasPaciente => Set<RespostaPaciente>();
    public DbSet<LinkRemarcacao> LinksRemarcacao => Set<LinkRemarcacao>();
    public DbSet<PainelTv> PaineisTv => Set<PainelTv>();
    public DbSet<DocumentoLegal> DocumentosLegais => Set<DocumentoLegal>();
    public DbSet<AceiteLegal> AceitesLegais => Set<AceiteLegal>();
    public DbSet<ConsentimentoMensagem> ConsentimentosMensagem => Set<ConsentimentoMensagem>();
    public DbSet<SolicitacaoTitular> SolicitacoesTitular => Set<SolicitacaoTitular>();
    public DbSet<EntradaListaEspera> ListaEspera => Set<EntradaListaEspera>();
    public DbSet<Vaga> Vagas => Set<Vaga>();
    public DbSet<OfertaVaga> OfertasVaga => Set<OfertaVaga>();
    public DbSet<ConfiguracaoListaEspera> ConfiguracoesListaEspera => Set<ConfiguracaoListaEspera>();
    public DbSet<Plano> Planos => Set<Plano>();
    public DbSet<AssinaturaClinica> AssinaturasClinica => Set<AssinaturaClinica>();
    public DbSet<Cobranca> Cobrancas => Set<Cobranca>();
    public DbSet<DescontoDaClinica> DescontosDaClinica => Set<DescontoDaClinica>();
    public DbSet<PedidoDePlano> PedidosDePlano => Set<PedidoDePlano>();

    protected override void ConfigureConventions(ModelConfigurationBuilder cfg)
    {
        // Como no Nexora: índice só quando uma consulta pede, declarado explicitamente. O Postgres
        // não indexa FK sozinho, e as FKs aqui são RESTRICT sem delete físico.
        cfg.Conventions.Remove(typeof(ForeignKeyIndexConvention));
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        // ==================================================================== clinicas
        mb.Entity<Clinica>(e =>
        {
            e.ToTable("clinicas", t =>
            {
                t.HasCheckConstraint("ck_clinicas_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                t.HasCheckConstraint("ck_clinicas_limite_conexoes",
                    $"limite_conexoes between 1 and {Clinica.LimiteConexoesMaximo}");
                t.HasCheckConstraint("ck_clinicas_antecedencia",
                    $"antecedencia_minima_minutos between 0 and {Clinica.AntecedenciaMaximaMinutos}");
                t.HasCheckConstraint("ck_clinicas_portal_dias",
                    $"portal_dias_a_frente between 1 and {Clinica.PortalDiasMaximo}");
                t.HasCheckConstraint("ck_clinicas_tipo", TextosClinica.Tipo.Check("tipo"));
                t.HasCheckConstraint("ck_clinicas_areas",
                    $"areas <@ ARRAY[{string.Join(", ", ModelosDeClinica.Areas.Select(a => $"'{TextosClinica.Tipo.Texto(a)}'"))}]::text[] "
                    + "AND (cardinality(areas) = 0) = (coalesce(tipo, '') <> 'multiprofissional')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property(x => x.Slug).HasColumnName("slug").IsRequired().HasMaxLength(60);
            e.Property(x => x.FusoHorario).HasColumnName("fuso_horario").IsRequired().HasMaxLength(60)
                .HasDefaultValue(Clinica.FusoPadrao);
            e.Property(x => x.Ativa).HasColumnName("ativa");
            e.Property(x => x.BloqueadaEm).HasColumnName("bloqueada_em");
            e.Property(x => x.MotivoBloqueio).HasColumnName("motivo_bloqueio").HasMaxLength(300);
            e.Property(x => x.Telefone).HasColumnName("telefone").HasMaxLength(30);
            e.Property(x => x.EmailContato).HasColumnName("email_contato").HasMaxLength(200);
            e.Property(x => x.Endereco).HasColumnName("endereco").HasMaxLength(300);
            e.Property(x => x.EncarregadoNome).HasColumnName("encarregado_nome").HasMaxLength(120);
            e.Property(x => x.EncarregadoContato).HasColumnName("encarregado_contato").HasMaxLength(200);
            e.Property(x => x.AntecedenciaMinimaMinutos).HasColumnName("antecedencia_minima_minutos").HasDefaultValue(0);
            e.Property(x => x.WhatsappOficialLiberado).HasColumnName("whatsapp_oficial_liberado");
            e.Property(x => x.LimiteConexoes).HasColumnName("limite_conexoes");
            e.Property(x => x.PortalAtivo).HasColumnName("portal_ativo").HasDefaultValue(false);
            e.Property(x => x.PortalExigeAprovacao).HasColumnName("portal_exige_aprovacao").HasDefaultValue(false);
            e.Property(x => x.PortalDiasAFrente).HasColumnName("portal_dias_a_frente")
                .HasDefaultValue(Clinica.PortalDiasPadrao);
            e.Property(x => x.TravaChamada).HasColumnName("trava_chamada").HasDefaultValue(false);
            e.Property(x => x.TelefoneDeTeste).HasColumnName("telefone_de_teste").HasMaxLength(13);
            e.Property(x => x.Demonstracao).HasColumnName("demonstracao").HasDefaultValue(false);
            e.Property(x => x.Tipo).HasColumnName("tipo").HasMaxLength(30).HasConversion(Texto(TextosClinica.Tipo));
            e.Property(x => x.Areas).HasColumnName("areas").HasColumnType("text[]").HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.HasIndex(x => x.Slug).IsUnique().HasDatabaseName("uq_clinicas_slug");

            // A clínica só enxerga a si mesma.
            e.HasQueryFilter(x => x.Id == ClinicaDoFiltro);
        });

        // ==================================================================== usuarios
        mb.Entity<Usuario>(e =>
        {
            e.ToTable("usuarios", t =>
            {
                t.HasCheckConstraint("ck_usuarios_papel", $"papel IN ({string.Join(", ", Papeis.Todos.Select(p => $"'{p}'"))})");
                // E-mail sempre minúsculo: o índice único simples basta, sem índice funcional.
                t.HasCheckConstraint("ck_usuarios_email_minusculo", "email = lower(email)");
                // Ou tem senha, ou tem convite em aberto: nunca uma conta sem caminho de entrada.
                t.HasCheckConstraint("ck_usuarios_senha_ou_convite",
                    "senha_hash IS NOT NULL OR (convite_hash IS NOT NULL AND convite_expira_em IS NOT NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property(x => x.Email).HasColumnName("email").IsRequired().HasMaxLength(200);
            e.Property(x => x.SenhaHash).HasColumnName("senha_hash").HasMaxLength(200);
            e.Property(x => x.ConviteHash).HasColumnName("convite_hash").HasMaxLength(64);
            e.Property(x => x.ConviteExpiraEm).HasColumnName("convite_expira_em");
            e.Ignore(x => x.ConvitePendente);
            // Enum como TEXTO MINÚSCULO no banco (padrão do projeto), com CHECK acima.
            e.Property(x => x.Papel).HasColumnName("papel").IsRequired().HasMaxLength(20)
                .HasConversion(v => Papeis.Texto(v), s => Papeis.DoTexto(s)!.Value);
            e.Property(x => x.Ativo).HasColumnName("ativo");
            e.Property(x => x.FalhasLogin).HasColumnName("falhas_login");
            e.Property(x => x.BloqueadoAte).HasColumnName("bloqueado_ate");
            e.Property(x => x.VersaoSessao).HasColumnName("versao_sessao");
            e.Property(x => x.UltimoAcessoEm).HasColumnName("ultimo_acesso_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");

            e.HasIndex(x => x.Email).IsUnique().HasDatabaseName("uq_usuarios_email");
            e.HasIndex(x => x.ClinicaId).HasDatabaseName("ix_usuarios_clinica");
            e.HasIndex(x => x.ConviteHash).IsUnique().HasDatabaseName("uq_usuarios_convite")
                .HasFilter("convite_hash IS NOT NULL");

            // ⚠️ CHAVE (id, clinica_id): é nela que as tabelas filhas apontam, e assim o BANCO
            // garante que um evento da clínica A não referencia uma pessoa da clínica B. Toda tabela
            // nova que aponte para usuário (ou paciente, agenda...) segue o mesmo desenho.
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_usuarios_id_clinica");

            e.HasOne(x => x.Clinica).WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_usuarios_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== usuarios_permissoes
        mb.Entity<UsuarioPermissao>(e =>
        {
            e.ToTable("usuarios_permissoes", t => t.HasCheckConstraint("ck_usuarios_permissoes_permissao",
                $"permissao IN ({string.Join(", ", Enum.GetValues<Permissao>().Select(p => $"'{Permissoes.NaApi(p)}'"))})"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Permissao).HasColumnName("permissao").IsRequired().HasMaxLength(40);
            e.Property(x => x.Concedida).HasColumnName("concedida");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.HasIndex(x => new { x.UsuarioId, x.Permissao }).IsUnique().HasDatabaseName("uq_usuarios_permissoes");

            // FK composta: a exceção da clínica A não aponta para pessoa da clínica B. Cascade: a
            // exceção não significa nada sem a pessoa.
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_usuarios_permissoes_usuario").OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_usuarios_permissoes_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== eventos_acesso
        mb.Entity<EventoAcesso>(e =>
        {
            e.ToTable("eventos_acesso");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Acao).HasColumnName("acao").IsRequired().HasMaxLength(40);
            e.Property(x => x.Alvo).HasColumnName("alvo").HasMaxLength(400);
            e.Property(x => x.Ip).HasColumnName("ip").HasMaxLength(64);
            e.Property(x => x.Quando).HasColumnName("quando").HasDefaultValueSql("now()");

            e.HasIndex(x => new { x.ClinicaId, x.Quando }).HasDatabaseName("ix_eventos_acesso_clinica_quando")
                .IsDescending(false, true);

            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_eventos_acesso_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany()
                .HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(x => new { x.Id, x.ClinicaId })
                .HasConstraintName("fk_eventos_acesso_usuario").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== sessoes_acesso
        mb.Entity<SessaoAcesso>(e =>
        {
            e.ToTable("sessoes_acesso", t =>
            {
                t.HasCheckConstraint("ck_sessoes_acesso_motivo",
                    $"motivo IN ({string.Join(", ", MotivosFimSessao.Todos.Select(m => $"'{m}'"))})");
                t.HasCheckConstraint("ck_sessoes_acesso_fim", "(encerrada_em IS NULL) = (motivo IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Versao).HasColumnName("versao");
            e.Property(x => x.InicioEm).HasColumnName("inicio_em");
            e.Property(x => x.ExpiraEm).HasColumnName("expira_em");
            e.Property(x => x.Ip).HasColumnName("ip").HasMaxLength(64);
            e.Property(x => x.Navegador).HasColumnName("navegador").HasMaxLength(80);
            e.Property(x => x.EncerradaEm).HasColumnName("encerrada_em");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(20)
                .HasConversion(v => MotivosFimSessao.Texto(v!.Value), s => MotivosFimSessao.DoTexto(s));

            e.HasIndex(x => new { x.UsuarioId, x.Versao }).IsUnique().HasDatabaseName("uq_sessoes_acesso_usuario_versao");
            // O BANCO garante uma sessão aberta por pessoa, mesmo com dois logins no mesmo instante.
            e.HasIndex(x => x.UsuarioId).IsUnique().HasDatabaseName("uq_sessoes_acesso_aberta").HasFilter("encerrada_em IS NULL");
            e.HasIndex(x => new { x.ClinicaId, x.InicioEm }).HasDatabaseName("ix_sessoes_acesso_clinica_inicio").IsDescending(false, true);

            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_sessoes_acesso_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(x => new { x.Id, x.ClinicaId })
                .HasConstraintName("fk_sessoes_acesso_usuario").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== links_nova_senha
        mb.Entity<LinkNovaSenha>(e =>
        {
            e.ToTable("links_nova_senha", t => t.HasCheckConstraint("ck_links_nova_senha_fim", "usado_em IS NULL OR cancelado_em IS NULL"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash").IsRequired().HasMaxLength(64);
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em");
            e.Property(x => x.CriadoIp).HasColumnName("criado_ip").HasMaxLength(64);
            e.Property(x => x.CriadoNavegador).HasColumnName("criado_navegador").HasMaxLength(80);
            e.Property(x => x.ExpiraEm).HasColumnName("expira_em");
            e.Property(x => x.UsadoEm).HasColumnName("usado_em");
            e.Property(x => x.UsadoIp).HasColumnName("usado_ip").HasMaxLength(64);
            e.Property(x => x.UsadoNavegador).HasColumnName("usado_navegador").HasMaxLength(80);
            e.Property(x => x.CanceladoEm).HasColumnName("cancelado_em");

            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("uq_links_nova_senha_token");
            // Um link pendente por pessoa: gerar outro cancela o anterior.
            e.HasIndex(x => x.UsuarioId).IsUnique().HasDatabaseName("uq_links_nova_senha_pendente")
                .HasFilter("usado_em IS NULL AND cancelado_em IS NULL");
            e.HasIndex(x => new { x.ClinicaId, x.CriadoEm }).HasDatabaseName("ix_links_nova_senha_clinica_criado").IsDescending(false, true);

            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_links_nova_senha_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(x => new { x.Id, x.ClinicaId })
                .HasConstraintName("fk_links_nova_senha_usuario").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.CriadoPor, x.ClinicaId })
                .HasPrincipalKey(x => new { x.Id, x.ClinicaId })
                .HasConstraintName("fk_links_nova_senha_criado_por").OnDelete(DeleteBehavior.Restrict);
        });

        MapearCanalWhatsapp(mb);

        AplicarFiltroDeClinica(mb);
    }

    /// <summary>===================== O CANAL WHATSAPP (FASE 1) =====================
    ///
    /// Copiado do Nexora com três trocas: empresa → clínica; enum do Postgres → texto minúsculo com
    /// CHECK; e TODA filha aponta para `(id, clinica_id)` da conexão, para o banco recusar referência
    /// cruzada entre clínicas (no Nexora a fila do webhook tinha FK simples).
    /// ==================================================================================</summary>
    private static void MapearCanalWhatsapp(ModelBuilder mb)
    {
        // ==================================================================== conexoes
        mb.Entity<Conexao>(e =>
        {
            e.ToTable("conexoes", t =>
            {
                t.HasCheckConstraint("ck_conexoes_canal", TextosWhatsapp.Canal.Check("canal"));
                t.HasCheckConstraint("ck_conexoes_status", TextosWhatsapp.Status.Check("status"));
                t.HasCheckConstraint("ck_conexoes_qualidade", TextosWhatsapp.Qualidade.Check("qualidade"));
                t.HasCheckConstraint("ck_conexoes_status_waba", TextosWhatsapp.StatusWaba.Check("status_waba"));

                // Conexão Cloud API sem um dos quatro campos não envia nem recebe. A trava é do banco
                // porque o canal nunca muda depois de criado: não há estado intermediário legítimo.
                // A feita pelo botão da Meta (`via_meta`) não tem app secret PRÓPRIO: a assinatura do
                // webhook dela é conferida com o segredo do app do CareIn. E só a Cloud API tem botão.
                t.HasCheckConstraint("ck_conexoes_cloud_api",
                    "(canal = 'evolution' AND NOT via_meta) OR (canal = 'cloud_api' AND phone_number_id IS NOT NULL"
                  + " AND waba_id IS NOT NULL AND access_token_cifrado IS NOT NULL"
                  + " AND (app_secret_cifrado IS NOT NULL OR via_meta))");
                // Coexistência só pelo botão da Meta: o fluxo do app não existe no modo avançado nem na Evolution.
                t.HasCheckConstraint("ck_conexoes_coexistencia",
                    "NOT coexistencia OR (canal = 'cloud_api' AND via_meta)");
                t.HasCheckConstraint("ck_conexoes_historico_progresso",
                    "historico_progresso IS NULL OR historico_progresso BETWEEN 0 AND 100");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(60);
            e.Property(x => x.InstanceName).HasColumnName("instance_name").IsRequired().HasMaxLength(100);
            e.Property(x => x.Canal).HasColumnName("canal").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Canal));
            e.Property(x => x.ViaMeta).HasColumnName("via_meta");
            e.Property(x => x.Coexistencia).HasColumnName("coexistencia");
            e.Property(x => x.ImportacaoPedidaEm).HasColumnName("importacao_pedida_em");
            e.Property(x => x.HistoricoProgresso).HasColumnName("historico_progresso");
            e.Property(x => x.ParceiroRemovidoEm).HasColumnName("parceiro_removido_em");
            e.Property(x => x.PhoneNumberId).HasColumnName("phone_number_id").HasMaxLength(64);
            e.Property(x => x.WabaId).HasColumnName("waba_id").HasMaxLength(64);
            e.Property(x => x.AccessTokenCifrado).HasColumnName("access_token_cifrado");
            e.Property(x => x.AppSecretCifrado).HasColumnName("app_secret_cifrado");
            e.Property(x => x.VerifyToken).HasColumnName("verify_token").HasMaxLength(128);
            e.Property(x => x.WebhookVerificadoEm).HasColumnName("webhook_verificado_em");
            e.Property(x => x.Qualidade).HasColumnName("qualidade").HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Qualidade));
            e.Property(x => x.LimiteEnvio).HasColumnName("limite_envio").HasMaxLength(40);
            e.Property(x => x.StatusWaba).HasColumnName("status_waba").HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.StatusWaba));
            e.Property(x => x.SinalizadoEm).HasColumnName("sinalizado_em");
            e.Property(x => x.MotivoRestricao).HasColumnName("motivo_restricao");
            e.Property(x => x.QualidadeAtualizadaEm).HasColumnName("qualidade_atualizada_em");
            e.Property(x => x.CriticoAvisadoEm).HasColumnName("critico_avisado_em");
            e.Property(x => x.Numero).HasColumnName("numero").HasMaxLength(20);
            e.Property(x => x.NumeroAnterior).HasColumnName("numero_anterior").HasMaxLength(20);
            e.Property(x => x.PerfilNome).HasColumnName("perfil_nome").HasMaxLength(120);
            e.Property(x => x.PerfilFotoUrl).HasColumnName("perfil_foto_url");
            e.Property(x => x.Status).HasColumnName("status").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Status));
            e.Property(x => x.StatusEm).HasColumnName("status_em");
            e.Property(x => x.ConferidoEm).HasColumnName("conferido_em");
            e.Property(x => x.ProblemaConferencia).HasColumnName("problema_conferencia").HasMaxLength(300);
            e.Property(x => x.ConectadoEm).HasColumnName("conectado_em");
            e.Property(x => x.DesconectadoEm).HasColumnName("desconectado_em");
            e.Property(x => x.MensagensSoLid).HasColumnName("mensagens_so_lid").HasDefaultValue(0);
            e.Property(x => x.MensagemSoLidEm).HasColumnName("mensagem_so_lid_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");

            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_conexoes_clinica").OnDelete(DeleteBehavior.Restrict);

            // A chave em que as filhas apontam: um evento ou template nunca cita o número de outra clínica.
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_conexoes_id_clinica");

            // ÚNICOS GLOBALMENTE, não por clínica: os webhooks chegam sem clínica no contexto e é por
            // eles que ela é achada. O mesmo valor em duas clínicas tornaria a clínica ambígua.
            e.HasIndex(x => x.InstanceName).IsUnique().HasDatabaseName("uq_conexoes_instance");
            e.HasIndex(x => x.PhoneNumberId).IsUnique().HasDatabaseName("uq_conexoes_phone_number_id")
                .HasFilter("phone_number_id IS NOT NULL");
            e.HasIndex(x => x.VerifyToken).IsUnique().HasDatabaseName("uq_conexoes_verify_token")
                .HasFilter("verify_token IS NOT NULL");

            // Nome único DENTRO da clínica: duas linhas "Recepção" tornam impossível saber qual é qual.
            e.HasIndex(x => new { x.ClinicaId, x.Nome }).IsUnique().HasDatabaseName("uq_conexoes_clinica_nome");
        });

        // ==================================================================== eventos_conexao
        mb.Entity<EventoConexao>(e =>
        {
            e.ToTable("eventos_conexao", t =>
            {
                t.HasCheckConstraint("ck_eventos_conexao_tipo", TextosWhatsapp.TipoEvento.Check("tipo"));
                t.HasCheckConstraint("ck_eventos_conexao_severidade", TextosWhatsapp.Severidade.Check("severidade"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.TipoEvento));
            e.Property(x => x.Severidade).HasColumnName("severidade").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Severidade));
            e.Property(x => x.Titulo).HasColumnName("titulo").IsRequired();
            e.Property(x => x.Detalhe).HasColumnName("detalhe");
            e.Property(x => x.PayloadBruto).HasColumnName("payload_bruto").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.LidoEm).HasColumnName("lido_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");

            e.HasOne<Conexao>().WithMany()
                .HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_eventos_conexao_conexao")
                .OnDelete(DeleteBehavior.Cascade);

            // A lista da tela: os mais recentes da conexão.
            e.HasIndex(x => new { x.ClinicaId, x.ConexaoId, x.CriadoEm })
                .IsDescending(false, false, true)
                .HasDatabaseName("ix_eventos_conexao_recentes");
        });

        // ==================================================================== modelos_mensagem
        mb.Entity<ModeloMensagem>(e =>
        {
            e.ToTable("modelos_mensagem", t =>
            {
                t.HasCheckConstraint("ck_modelos_mensagem_categoria", TextosWhatsapp.Categoria.Check("categoria"));
                t.HasCheckConstraint("ck_modelos_mensagem_status", TextosWhatsapp.StatusModelo.Check("status"));
                t.HasCheckConstraint("ck_modelos_mensagem_qualidade", TextosWhatsapp.Qualidade.Check("qualidade"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.WabaId).HasColumnName("waba_id").IsRequired().HasMaxLength(64);
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(512);
            e.Property(x => x.Categoria).HasColumnName("categoria").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Categoria));
            e.Property(x => x.Idioma).HasColumnName("idioma").IsRequired().HasMaxLength(10);
            e.Property(x => x.Corpo).HasColumnName("corpo").IsRequired().HasMaxLength(1024);
            e.Property(x => x.Variaveis).HasColumnName("variaveis").HasColumnType("text[]");
            e.Property(x => x.Status).HasColumnName("status").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.StatusModelo));
            e.Property(x => x.MotivoRejeicao).HasColumnName("motivo_rejeicao");
            e.Property(x => x.IdMeta).HasColumnName("id_meta").HasMaxLength(64);
            e.Property(x => x.Qualidade).HasColumnName("qualidade").HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Qualidade));
            e.Property(x => x.QualidadeAtualizadaEm).HasColumnName("qualidade_atualizada_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");

            e.HasOne(x => x.Conexao).WithMany()
                .HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_modelos_mensagem_conexao")
                .OnDelete(DeleteBehavior.Cascade);

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_modelos_mensagem_id_clinica");

            // A Meta identifica o template por nome + idioma DENTRO DA CONTA: dois iguais seriam
            // recusados por ela. Aqui a recusa vem antes, e com o nome do problema.
            e.HasIndex(x => new { x.ClinicaId, x.WabaId, x.Nome, x.Idioma }).IsUnique()
                .HasDatabaseName("uq_modelos_mensagem_conta_nome_idioma");

            // O webhook e o verificador acham o template pelo id da Meta.
            e.HasIndex(x => x.IdMeta).HasDatabaseName("ix_modelos_mensagem_id_meta")
                .HasFilter("id_meta IS NOT NULL");
        });

        // ==================================================================== webhooks_meta_recebidos
        mb.Entity<WebhookMetaRecebido>(e =>
        {
            e.ToTable("webhooks_meta_recebidos", t =>
            {
                t.HasCheckConstraint("ck_webhooks_meta_tentativas", "tentativas >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.Campo).HasColumnName("campo").IsRequired().HasMaxLength(60);
            e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.RecebidoEm).HasColumnName("recebido_em").HasDefaultValueSql("now()");
            e.Property(x => x.ProcessandoDesde).HasColumnName("processando_desde");
            e.Property(x => x.ProcessadoEm).HasColumnName("processado_em");
            e.Property(x => x.Tentativas).HasColumnName("tentativas");
            e.Property(x => x.Erro).HasColumnName("erro");

            e.HasOne<Conexao>().WithMany()
                .HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_webhooks_meta_conexao")
                .OnDelete(DeleteBehavior.Cascade);

            // O que a rodada procura: o que ainda não foi processado, na ordem de chegada.
            e.HasIndex(x => x.Id).HasDatabaseName("ix_webhooks_meta_pendentes")
                .HasFilter("processado_em IS NULL");
        });

        // ==================================================================== numeros_lista_negra
        mb.Entity<NumeroListaNegra>(e =>
        {
            e.ToTable("numeros_lista_negra", t =>
            {
                t.HasCheckConstraint("ck_numeros_lista_negra_chave", "telefone_chave ~ '^[0-9]{8,15}$'");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.TelefoneChave).HasColumnName("telefone_chave").IsRequired().HasMaxLength(20);
            e.Property(x => x.Telefone).HasColumnName("telefone").IsRequired().HasMaxLength(20);
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(200);
            e.Property(x => x.IncluidoPor).HasColumnName("incluido_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");

            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_numeros_lista_negra_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany()
                .HasForeignKey(x => new { x.IncluidoPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_numeros_lista_negra_usuario").OnDelete(DeleteBehavior.Restrict);

            // Um número, uma linha por clínica — e é por esta chave que o envio automático confere.
            e.HasIndex(x => new { x.ClinicaId, x.TelefoneChave }).IsUnique()
                .HasDatabaseName("uq_numeros_lista_negra_clinica_chave");
        });

        // ==================================================================== conversas
        mb.Entity<Conversa>(e =>
        {
            e.ToTable("conversas", t =>
            {
                t.HasCheckConstraint("ck_conversas_chave", "telefone_chave ~ '^[0-9]{8,15}$'");
                t.HasCheckConstraint("ck_conversas_nao_lidas", "nao_lidas >= 0");
                t.HasCheckConstraint("ck_conversas_ultima_direcao", TextosWhatsapp.Direcao.Check("ultima_mensagem_direcao"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.TelefoneChave).HasColumnName("telefone_chave").IsRequired().HasMaxLength(20);
            e.Property(x => x.Telefone).HasColumnName("telefone").IsRequired().HasMaxLength(20);
            e.Property(x => x.WaId).HasColumnName("wa_id").HasMaxLength(20);
            e.Property(x => x.Lid).HasColumnName("lid").HasMaxLength(40);
            e.Property(x => x.NomePerfil).HasColumnName("nome_perfil").HasMaxLength(120);
            e.Property(x => x.UltimaEntradaEm).HasColumnName("ultima_entrada_em");
            e.Property(x => x.UltimaMensagemEm).HasColumnName("ultima_mensagem_em");
            e.Property(x => x.UltimaMensagemDirecao).HasColumnName("ultima_mensagem_direcao").HasMaxLength(10)
                .HasConversion(Texto(TextosWhatsapp.Direcao));
            e.Property(x => x.UltimaMensagemPrevia).HasColumnName("ultima_mensagem_previa").HasMaxLength(200);
            e.Property(x => x.NaoLidas).HasColumnName("nao_lidas");
            e.Property(x => x.AguardandoDesde).HasColumnName("aguardando_desde");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");

            // RESTRICT: conversa é registro do atendimento; remover o número não a apaga.
            e.HasOne<Conexao>().WithMany()
                .HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_conversas_conexao")
                .OnDelete(DeleteBehavior.Restrict);

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_conversas_id_clinica");

            // Uma conversa por número do paciente em cada número da clínica — e é por aqui que a
            // mensagem recebida a acha. Corrida de duas primeiras mensagens: o índice barra a segunda.
            e.HasIndex(x => new { x.ClinicaId, x.ConexaoId, x.TelefoneChave }).IsUnique()
                .HasDatabaseName("uq_conversas_conexao_telefone");

            // A lista da recepção: as mais recentes da clínica.
            e.HasIndex(x => new { x.ClinicaId, x.UltimaMensagemEm })
                .IsDescending(false, true)
                .HasDatabaseName("ix_conversas_recentes");
        });

        // ==================================================================== mensagens
        mb.Entity<Mensagem>(e =>
        {
            e.ToTable("mensagens", t =>
            {
                t.HasCheckConstraint("ck_mensagens_direcao", TextosWhatsapp.Direcao.Check("direcao"));
                t.HasCheckConstraint("ck_mensagens_tipo_midia", TextosWhatsapp.TipoMidia.Check("tipo_midia"));
                t.HasCheckConstraint("ck_mensagens_ack", "ack IS NULL OR ack BETWEEN 0 AND 4");
                t.HasCheckConstraint("ck_mensagens_origem",
                    "origem IS NULL OR " + TextosWhatsapp.Origem.Check("origem"));
                // Só a saída do CareIn tem origem; a manual sabe quem enviou.
                t.HasCheckConstraint("ck_mensagens_origem_saida", "origem IS NULL OR direcao = 'saida'");
                t.HasCheckConstraint("ck_mensagens_tentativas", "tentativas >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConversaId).HasColumnName("conversa_id");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.InstanceName).HasColumnName("instance_name").IsRequired().HasMaxLength(100);
            e.Property(x => x.Direcao).HasColumnName("direcao").IsRequired().HasMaxLength(10)
                .HasConversion(Texto(TextosWhatsapp.Direcao));
            e.Property(x => x.WaMessageId).HasColumnName("wa_message_id").HasMaxLength(200);
            e.Property(x => x.Texto).HasColumnName("texto");
            e.Property(x => x.TipoMidia).HasColumnName("tipo_midia").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.TipoMidia));
            e.Property(x => x.MidiaMime).HasColumnName("midia_mime").HasMaxLength(120);
            e.Property(x => x.MidiaNome).HasColumnName("midia_nome").HasMaxLength(255);
            e.Property(x => x.CitadaWaId).HasColumnName("citada_wa_id").HasMaxLength(200);
            e.Property(x => x.Ack).HasColumnName("ack");
            e.Property(x => x.AckEm).HasColumnName("ack_em");
            e.Property(x => x.Historico).HasColumnName("historico");
            e.Property(x => x.EditadaEm).HasColumnName("editada_em");
            e.Property(x => x.TextoOriginal).HasColumnName("texto_original");
            e.Property(x => x.Erro).HasColumnName("erro");
            e.Property(x => x.PayloadRaw).HasColumnName("payload_raw").HasColumnType("jsonb");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em");
            e.Property(x => x.GravadaEm).HasColumnName("gravada_em").HasDefaultValueSql("now()");
            e.Property(x => x.Origem).HasColumnName("origem").HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.Origem));
            e.Property(x => x.EnviadaPor).HasColumnName("enviada_por");
            e.Property(x => x.ModeloId).HasColumnName("modelo_id");
            e.Property(x => x.EnvioIniciadoEm).HasColumnName("envio_iniciado_em");
            e.Property(x => x.EnviadaEm).HasColumnName("enviada_em");
            e.Property(x => x.Tentativas).HasColumnName("tentativas").HasDefaultValue(0);
            e.Property(x => x.DescartadaEm).HasColumnName("descartada_em");

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_mensagens_id_clinica");
            e.HasOne<Usuario>().WithMany()
                .HasForeignKey(x => new { x.EnviadaPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_mensagens_enviada_por")
                .OnDelete(DeleteBehavior.Restrict);
            // O template enviado não some: está no histórico da conversa.
            e.HasOne<ModeloMensagem>().WithMany()
                .HasForeignKey(x => new { x.ModeloId, x.ClinicaId })
                .HasPrincipalKey(m => new { m.Id, m.ClinicaId })
                .HasConstraintName("fk_mensagens_modelo")
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne<Conversa>().WithMany()
                .HasForeignKey(x => new { x.ConversaId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_mensagens_conversa")
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Conexao>().WithMany()
                .HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(c => new { c.Id, c.ClinicaId })
                .HasConstraintName("fk_mensagens_conexao")
                .OnDelete(DeleteBehavior.Restrict);

            // A DEDUPLICAÇÃO: o mesmo id do WhatsApp na mesma instância é a mesma mensagem.
            e.HasIndex(x => new { x.InstanceName, x.WaMessageId }).IsUnique()
                .HasDatabaseName("uq_mensagens_wa_id")
                .HasFilter("wa_message_id IS NOT NULL");

            // A conversa aberta, em ordem.
            e.HasIndex(x => new { x.ClinicaId, x.ConversaId, x.CriadoEm })
                .HasDatabaseName("ix_mensagens_conversa");
            // A primeira mensagem que a clínica enviou (ativação, no painel do operador).
            e.HasIndex(x => new { x.ClinicaId, x.EnviadaEm }).HasFilter("enviada_em IS NOT NULL")
                .HasDatabaseName("ix_mensagens_enviadas");
        });

        // ==================================================================== midias
        mb.Entity<ArquivoMidia>(e =>
        {
            e.ToTable("midias", t =>
            {
                t.HasCheckConstraint("ck_midias_estado", TextosWhatsapp.EstadoMidia.Check("estado"));
                t.HasCheckConstraint("ck_midias_tamanho", "tamanho_bytes IS NULL OR tamanho_bytes > 0");
                t.HasCheckConstraint("ck_midias_tentativas", "tentativas >= 0");
                // Baixada = tem arquivo, retenção e prova de integridade.
                t.HasCheckConstraint("ck_midias_baixada",
                    "estado <> 'baixada' OR (chave IS NOT NULL AND expira_em IS NOT NULL AND sha256 IS NOT NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.MensagemId).HasColumnName("mensagem_id");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosWhatsapp.EstadoMidia));
            e.Property(x => x.Mime).HasColumnName("mime").HasMaxLength(120);
            e.Property(x => x.TamanhoBytes).HasColumnName("tamanho_bytes");
            e.Property(x => x.Sha256).HasColumnName("sha256").HasMaxLength(64);
            e.Property(x => x.Chave).HasColumnName("chave").HasMaxLength(200);
            e.Property(x => x.Tentativas).HasColumnName("tentativas").HasDefaultValue(0);
            e.Property(x => x.ProximaTentativaEm).HasColumnName("proxima_tentativa_em");
            e.Property(x => x.Erro).HasColumnName("erro").HasMaxLength(500);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.BaixadaEm).HasColumnName("baixada_em");
            e.Property(x => x.ExpiraEm).HasColumnName("expira_em");
            e.Property(x => x.ApagadaEm).HasColumnName("apagada_em");

            e.HasOne<Mensagem>().WithMany()
                .HasForeignKey(x => new { x.MensagemId, x.ClinicaId })
                .HasPrincipalKey(m => new { m.Id, m.ClinicaId })
                .HasConstraintName("fk_midias_mensagem")
                .OnDelete(DeleteBehavior.Restrict);

            e.HasIndex(x => x.MensagemId).IsUnique().HasDatabaseName("uq_midias_mensagem");
            // O baixador e a limpeza leem por estado, sem clínica (rodam fora de requisição).
            e.HasIndex(x => new { x.Estado, x.ProximaTentativaEm }).HasDatabaseName("ix_midias_fila")
                .HasFilter("estado = 'pendente'");
            e.HasIndex(x => x.ExpiraEm).HasDatabaseName("ix_midias_retencao")
                .HasFilter("estado = 'baixada'");
        });

        ConfigurarNucleoClinico(mb);
        ConfigurarGrade(mb);
        ConfigurarConsultas(mb);
    }

    /// <summary>===================== NÚCLEO CLÍNICO (FASE 2) =====================
    /// Nome único por clínica SEM diferenciar maiúsculas: a coluna gerada `nome_chave = lower(nome)`
    /// carrega o índice único, e o serviço só traduz a recusa numa mensagem clara.
    /// ======================================================================</summary>
    private static void ConfigurarNucleoClinico(ModelBuilder mb)
    {
        // ==================================================================== especialidades
        mb.Entity<Especialidade>(e =>
        {
            e.ToTable("especialidades");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(80);
            e.Property<string>("NomeChave").HasColumnName("nome_chave").HasMaxLength(80)
                .HasComputedColumnSql("lower(nome)", stored: true);
            e.Property(x => x.Ativa).HasColumnName("ativa").HasDefaultValue(true);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_especialidades_id_clinica");
            e.HasIndex("ClinicaId", "NomeChave").IsUnique().HasDatabaseName("uq_especialidades_nome");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_especialidades_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== profissionais
        mb.Entity<Profissional>(e =>
        {
            e.ToTable("profissionais", t =>
            {
                t.HasCheckConstraint("ck_profissionais_duracao",
                    $"duracao_padrao_minutos between {Profissional.DuracaoMinima} and {Profissional.DuracaoMaxima} AND duracao_padrao_minutos % 5 = 0");
                t.HasCheckConstraint("ck_profissionais_cor", "cor ~ '^#[0-9a-f]{6}$'");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property<string>("NomeChave").HasColumnName("nome_chave").HasMaxLength(120)
                .HasComputedColumnSql("lower(nome)", stored: true);
            e.Property(x => x.Registro).HasColumnName("registro").HasMaxLength(40);
            e.Property(x => x.DuracaoPadraoMinutos).HasColumnName("duracao_padrao_minutos");
            e.Property(x => x.Cor).HasColumnName("cor").IsRequired().HasMaxLength(7);
            e.Property(x => x.Sala).HasColumnName("sala").HasMaxLength(Profissional.SalaMaxima);
            e.Property(x => x.Ativo).HasColumnName("ativo").HasDefaultValue(true);
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_profissionais_id_clinica");
            e.HasIndex("ClinicaId", "NomeChave").IsUnique().HasDatabaseName("uq_profissionais_nome");
            // Uma pessoa da equipe é no máximo UM profissional.
            e.HasIndex(x => x.UsuarioId).IsUnique().HasDatabaseName("uq_profissionais_usuario")
                .HasFilter("usuario_id IS NOT NULL");

            // FK composta: o login ligado é da MESMA clínica (com usuario_id nulo, nada a conferir).
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_profissionais_usuario").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_profissionais_clinica").OnDelete(DeleteBehavior.Restrict);

            e.HasMany(x => x.Especialidades).WithOne()
                .HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_profissionais_especialidades_profissional")
                .OnDelete(DeleteBehavior.Cascade);
        });

        // ==================================================================== profissionais_especialidades
        mb.Entity<ProfissionalEspecialidade>(e =>
        {
            e.ToTable("profissionais_especialidades");
            e.HasKey(x => new { x.ProfissionalId, x.EspecialidadeId });
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.EspecialidadeId).HasColumnName("especialidade_id");

            e.HasOne<Especialidade>().WithMany()
                .HasForeignKey(x => new { x.EspecialidadeId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_profissionais_especialidades_especialidade")
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.EspecialidadeId).HasDatabaseName("ix_profissionais_especialidades_especialidade");
        });

        // ==================================================================== tipos_consulta
        mb.Entity<TipoConsulta>(e =>
        {
            e.ToTable("tipos_consulta", t =>
            {
                t.HasCheckConstraint("ck_tipos_consulta_duracao",
                    $"duracao_minutos between {Profissional.DuracaoMinima} and {Profissional.DuracaoMaxima} AND duracao_minutos % 5 = 0");
                t.HasCheckConstraint("ck_tipos_consulta_preco", "preco_referencia IS NULL OR preco_referencia >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(80);
            e.Property<string>("NomeChave").HasColumnName("nome_chave").HasMaxLength(80)
                .HasComputedColumnSql("lower(nome)", stored: true);
            e.Property(x => x.DuracaoMinutos).HasColumnName("duracao_minutos");
            e.Property(x => x.PrecoReferencia).HasColumnName("preco_referencia").HasPrecision(10, 2);
            e.Property(x => x.Ativo).HasColumnName("ativo").HasDefaultValue(true);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_tipos_consulta_id_clinica");
            e.HasIndex("ClinicaId", "NomeChave").IsUnique().HasDatabaseName("uq_tipos_consulta_nome");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_tipos_consulta_clinica").OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>===================== GRADE, EXCEÇÕES, BLOQUEIOS E FERIADOS (FASE 2, BLOCO 3) =====================
    /// Turno em `time` (hora de parede no fuso da clínica), múltiplo de 5 minutos, início antes do
    /// fim. Bloqueio em instante UTC. Tudo aponta para `(id, clinica_id)` do profissional.
    /// ======================================================================</summary>
    private static void ConfigurarGrade(ModelBuilder mb)
    {
        const string turnoValido =
            "inicio < fim AND extract(minute from inicio)::int % 5 = 0 AND extract(minute from fim)::int % 5 = 0 " +
            "AND extract(second from inicio) = 0 AND extract(second from fim) = 0";

        // ==================================================================== grade_turnos
        mb.Entity<GradeTurno>(e =>
        {
            e.ToTable("grade_turnos", t =>
            {
                t.HasCheckConstraint("ck_grade_turnos_dia", "dia_semana between 0 and 6");
                t.HasCheckConstraint("ck_grade_turnos_horario", turnoValido);
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.DiaSemana).HasColumnName("dia_semana").HasColumnType("smallint");
            e.Property(x => x.Inicio).HasColumnName("inicio");
            e.Property(x => x.Fim).HasColumnName("fim");
            e.Property(x => x.EspecialidadeId).HasColumnName("especialidade_id");
            e.Property(x => x.Sala).HasColumnName("sala").HasMaxLength(Profissional.SalaMaxima);
            e.HasIndex(x => new { x.ProfissionalId, x.DiaSemana }).HasDatabaseName("ix_grade_turnos_profissional_dia");
            // A especialidade do turno precisa ser UMA DO PROFISSIONAL: a chave aponta para o vínculo
            // (profissional, especialidade), não para a especialidade solta. Tirar a especialidade do
            // profissional com turno usando-a é recusado (o serviço explica antes).
            e.HasOne<ProfissionalEspecialidade>().WithMany()
                .HasForeignKey(x => new { x.ProfissionalId, x.EspecialidadeId })
                .HasPrincipalKey(v => new { v.ProfissionalId, v.EspecialidadeId })
                .HasConstraintName("fk_grade_turnos_especialidade_do_profissional").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Profissional>().WithMany()
                .HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_grade_turnos_profissional").OnDelete(DeleteBehavior.Cascade);
        });

        // ==================================================================== excecoes_grade
        mb.Entity<ExcecaoGrade>(e =>
        {
            e.ToTable("excecoes_grade");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.Data).HasColumnName("data");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(200);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_excecoes_grade_id_clinica");
            e.HasIndex(x => new { x.ProfissionalId, x.Data }).IsUnique().HasDatabaseName("uq_excecoes_grade_dia");
            e.HasOne<Profissional>().WithMany()
                .HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_excecoes_grade_profissional").OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Turnos).WithOne()
                .HasForeignKey(x => new { x.ExcecaoId, x.ClinicaId })
                .HasPrincipalKey(x => new { x.Id, x.ClinicaId })
                .HasConstraintName("fk_excecoes_grade_turnos_excecao").OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<ExcecaoGradeTurno>(e =>
        {
            e.ToTable("excecoes_grade_turnos", t => t.HasCheckConstraint("ck_excecoes_grade_turnos_horario", turnoValido));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ExcecaoId).HasColumnName("excecao_id");
            e.Property(x => x.Inicio).HasColumnName("inicio");
            e.Property(x => x.Fim).HasColumnName("fim");
            e.HasIndex(x => x.ExcecaoId).HasDatabaseName("ix_excecoes_grade_turnos_excecao");
        });

        // ==================================================================== bloqueios
        mb.Entity<Bloqueio>(e =>
        {
            e.ToTable("bloqueios", t =>
            {
                t.HasCheckConstraint("ck_bloqueios_tipo", TextosGrade.Tipo.Check("tipo"));
                t.HasCheckConstraint("ck_bloqueios_recorrencia", TextosGrade.Recorrencia.Check("recorrencia"));
                t.HasCheckConstraint("ck_bloqueios_periodo", "inicio < fim");
                // Ocorrência maior que o próprio passo se sobreporia a si mesma.
                t.HasCheckConstraint("ck_bloqueios_recorrencia_duracao",
                    "recorrencia = 'nenhuma' OR (recorrencia = 'semanal' AND fim - inicio <= interval '7 days') " +
                    "OR (recorrencia = 'anual' AND fim - inicio <= interval '365 days')");
                t.HasCheckConstraint("ck_bloqueios_recorrente_ate", "recorrente_ate IS NULL OR recorrencia <> 'nenhuma'");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosGrade.Tipo));
            e.Property(x => x.Inicio).HasColumnName("inicio");
            e.Property(x => x.Fim).HasColumnName("fim");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(200);
            e.Property(x => x.Recorrencia).HasColumnName("recorrencia").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosGrade.Recorrencia));
            e.Property(x => x.RecorrenteAte).HasColumnName("recorrente_ate");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.HasIndex(x => new { x.ClinicaId, x.Inicio }).HasDatabaseName("ix_bloqueios_clinica_inicio");
            e.HasOne<Profissional>().WithMany()
                .HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_bloqueios_profissional").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_bloqueios_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== feriados
        mb.Entity<Feriado>(e =>
        {
            e.ToTable("feriados");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Data).HasColumnName("data");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(80);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.ClinicaId, x.Data }).IsUnique().HasDatabaseName("uq_feriados_dia");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_feriados_clinica").OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>===================== PACIENTES E CONSULTAS (FASE 2, BLOCO 5) =====================
    ///
    /// ⚠️ A GARANTIA ANTI-DUPLO MORA NA MIGRATION `ReservaAntiDuplo`, não aqui: o EF não modela
    /// exclusion constraint. `ex_consultas_sem_sobreposicao` (btree_gist) recusa dois intervalos
    /// sobrepostos do mesmo profissional enquanto ocupam a agenda (agendada, confirmada, faltou,
    /// atendida) e não são encaixe forçado. Dois cliques ao mesmo tempo: um grava, o outro recebe
    /// 23P01 e vira 409 com frase.
    /// ======================================================================</summary>
    private static void ConfigurarConsultas(ModelBuilder mb)
    {
        mb.HasPostgresExtension("btree_gist");
        // Busca de paciente sem acento: "julia" acha "Júlia".
        mb.HasPostgresExtension("unaccent");

        // ==================================================================== pacientes
        mb.Entity<Paciente>(e =>
        {
            e.ToTable("pacientes", t =>
            {
                t.HasCheckConstraint("ck_pacientes_telefone", "telefone IS NULL OR telefone ~ '^55[0-9]{10,11}$'");
                t.HasCheckConstraint("ck_pacientes_cpf", "cpf IS NULL OR cpf ~ '^[0-9]{11}$'");
                t.HasCheckConstraint("ck_pacientes_email", "email IS NULL OR email = lower(email)");
                t.HasCheckConstraint("ck_pacientes_autorizacao_lembrete", TextosContatos.Autorizacao.Check("autorizacao_lembrete"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(Paciente.MaxNome);
            e.Property<string>("NomeChave").HasColumnName("nome_chave").HasMaxLength(Paciente.MaxNome)
                .HasComputedColumnSql("lower(nome)", stored: true);
            e.Property(x => x.Telefone).HasColumnName("telefone").HasMaxLength(13);
            e.Property(x => x.Email).HasColumnName("email").HasMaxLength(200);
            e.Property(x => x.DataNascimento).HasColumnName("data_nascimento");
            e.Property(x => x.Cpf).HasColumnName("cpf").HasMaxLength(11);
            e.Property(x => x.Observacao).HasColumnName("observacao").HasMaxLength(Paciente.MaxObservacao);
            e.Property(x => x.Ativo).HasColumnName("ativo").HasDefaultValue(true);
            e.Property(x => x.Teste).HasColumnName("teste").HasDefaultValue(false);
            e.HasIndex(x => x.ClinicaId).IsUnique().HasDatabaseName("uq_pacientes_teste").HasFilter("teste");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_pacientes_id_clinica");
            e.HasIndex(x => new { x.ClinicaId, x.Telefone }).HasDatabaseName("ix_pacientes_telefone");
            // O mesmo telefone pode ser de vários (família); o mesmo telefone com o mesmo nome, não.
            e.HasIndex("ClinicaId", "Telefone", "NomeChave").IsUnique().HasDatabaseName("uq_pacientes_telefone_nome")
                .HasFilter("telefone IS NOT NULL");
            e.HasIndex(x => new { x.ClinicaId, x.Cpf }).IsUnique().HasDatabaseName("uq_pacientes_cpf").HasFilter("cpf IS NOT NULL");
            e.HasIndex("ClinicaId", "NomeChave").HasDatabaseName("ix_pacientes_nome");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_pacientes_clinica").OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.AutorizacaoLembrete).HasColumnName("autorizacao_lembrete").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosContatos.Autorizacao)).HasDefaultValue(AutorizacaoLembrete.Autorizado);
            e.Property(x => x.ImportacaoId).HasColumnName("importacao_id");
            e.HasIndex(x => new { x.ClinicaId, x.ImportacaoId }).HasDatabaseName("ix_pacientes_importacao").HasFilter("importacao_id IS NOT NULL");
            e.HasOne<ImportacaoContatos>().WithMany().HasForeignKey(x => new { x.ImportacaoId, x.ClinicaId })
                .HasPrincipalKey(i => new { i.Id, i.ClinicaId })
                .HasConstraintName("fk_pacientes_importacao").OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ImportacaoAgendaId).HasColumnName("importacao_agenda_id");
            e.HasIndex(x => new { x.ClinicaId, x.ImportacaoAgendaId }).HasDatabaseName("ix_pacientes_importacao_agenda").HasFilter("importacao_agenda_id IS NOT NULL");
            e.HasOne<ImportacaoAgenda>().WithMany().HasForeignKey(x => new { x.ImportacaoAgendaId, x.ClinicaId })
                .HasPrincipalKey(i => new { i.Id, i.ClinicaId })
                .HasConstraintName("fk_pacientes_importacao_agenda").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== importacoes_contatos
        mb.Entity<ImportacaoContatos>(e =>
        {
            e.ToTable("importacoes_contatos", t =>
            {
                t.HasCheckConstraint("ck_importacoes_contatos_origem", TextosContatos.Origem.Check("origem"));
                t.HasCheckConstraint("ck_importacoes_contatos_origem_detalhe", "origem <> 'outra' OR origem_detalhe IS NOT NULL");
                t.HasCheckConstraint("ck_importacoes_contatos_regra", TextosContatos.Regra.Check("regra"));
                t.HasCheckConstraint("ck_importacoes_contatos_desfeita",
                    "(desfeita_em IS NULL) = (desfeita_por IS NULL) AND (desfeita_em IS NULL) = (apagados IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Origem).HasColumnName("origem").IsRequired().HasMaxLength(30).HasConversion(Texto(TextosContatos.Origem));
            e.Property(x => x.OrigemDetalhe).HasColumnName("origem_detalhe").HasMaxLength(ImportacaoContatos.MaxDetalhe);
            e.Property(x => x.Fonte).HasColumnName("fonte").IsRequired().HasMaxLength(ImportacaoContatos.MaxFonte);
            e.Property(x => x.Regra).HasColumnName("regra").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosContatos.Regra));
            e.Property(x => x.Criados).HasColumnName("criados");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.DesfeitaEm).HasColumnName("desfeita_em");
            e.Property(x => x.DesfeitaPor).HasColumnName("desfeita_por");
            e.Property(x => x.Apagados).HasColumnName("apagados");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_importacoes_contatos_id_clinica");
            e.HasIndex(x => x.ClinicaId).HasDatabaseName("ix_importacoes_contatos_clinica");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_importacoes_contatos_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.CriadoPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_importacoes_contatos_criado_por").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.DesfeitaPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_importacoes_contatos_desfeita_por").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== importacoes_agenda
        mb.Entity<ImportacaoAgenda>(e =>
        {
            e.ToTable("importacoes_agenda", t =>
            {
                t.HasCheckConstraint("ck_importacoes_agenda_liberada", "(liberada_em IS NULL) = (liberada_por IS NULL)");
                t.HasCheckConstraint("ck_importacoes_agenda_desfeita",
                    "(desfeita_em IS NULL) = (desfeita_por IS NULL) AND (desfeita_em IS NULL) = (apagadas IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Fonte).HasColumnName("fonte").IsRequired().HasMaxLength(ImportacaoAgenda.MaxFonte);
            e.Property(x => x.Consultas).HasColumnName("consultas");
            e.Property(x => x.Pacientes).HasColumnName("pacientes");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.LiberadaEm).HasColumnName("liberada_em");
            e.Property(x => x.LiberadaPor).HasColumnName("liberada_por");
            e.Property(x => x.DesfeitaEm).HasColumnName("desfeita_em");
            e.Property(x => x.DesfeitaPor).HasColumnName("desfeita_por");
            e.Property(x => x.Apagadas).HasColumnName("apagadas");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_importacoes_agenda_id_clinica");
            e.HasIndex(x => x.ClinicaId).HasDatabaseName("ix_importacoes_agenda_clinica");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_importacoes_agenda_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.CriadoPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_importacoes_agenda_criado_por").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.LiberadaPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_importacoes_agenda_liberada_por").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.DesfeitaPor, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_importacoes_agenda_desfeita_por").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== consultas
        mb.Entity<Consulta>(e =>
        {
            e.ToTable("consultas", t =>
            {
                t.HasCheckConstraint("ck_consultas_estado", TextosConsulta.Estado.Check("estado"));
                t.HasCheckConstraint("ck_consultas_periodo", "inicio < fim");
                t.HasCheckConstraint("ck_consultas_origem", "origem_id IS NULL OR origem_id <> id");
                t.HasCheckConstraint("ck_consultas_canal", TextosConsulta.Canal.Check("canal"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.PacienteId).HasColumnName("paciente_id");
            e.Property(x => x.TipoConsultaId).HasColumnName("tipo_consulta_id");
            e.Property(x => x.Inicio).HasColumnName("inicio");
            e.Property(x => x.Fim).HasColumnName("fim");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosConsulta.Estado));
            e.Property(x => x.Encaixe).HasColumnName("encaixe");
            e.Property(x => x.Canal).HasColumnName("canal").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosConsulta.Canal)).HasDefaultValue(CanalConsulta.Recepcao);
            e.Property(x => x.Observacao).HasColumnName("observacao").HasMaxLength(500);
            e.Property(x => x.OrigemId).HasColumnName("origem_id");
            e.Property(x => x.RetornoDeId).HasColumnName("retorno_de_id");
            e.Property(x => x.RetornoAte).HasColumnName("retorno_ate");
            e.Property(x => x.ChegouEm).HasColumnName("chegou_em");
            e.Property(x => x.ChamadoEm).HasColumnName("chamado_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            // Concorrência otimista: duas pessoas mudando o estado ao mesmo tempo → uma recebe 409.
            e.Property<uint>("xmin").HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_consultas_id_clinica");
            e.HasIndex(x => new { x.ProfissionalId, x.Inicio }).HasDatabaseName("ix_consultas_profissional_inicio");
            e.HasIndex(x => new { x.ClinicaId, x.Inicio }).HasDatabaseName("ix_consultas_clinica_inicio");
            e.HasIndex(x => x.PacienteId).HasDatabaseName("ix_consultas_paciente");
            // Uma consulta só é remarcada UMA vez: a origem aparece em no máximo uma consulta nova.
            e.HasIndex(x => x.OrigemId).IsUnique().HasDatabaseName("uq_consultas_origem").HasFilter("origem_id IS NOT NULL");

            e.HasOne<Profissional>().WithMany().HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_profissional").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Paciente>().WithMany().HasForeignKey(x => new { x.PacienteId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_paciente").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoConsulta>().WithMany().HasForeignKey(x => new { x.TipoConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_tipo").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.OrigemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_origem").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.RetornoDeId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_retorno_de").OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ImportacaoAgendaId).HasColumnName("importacao_agenda_id");
            e.HasIndex(x => new { x.ClinicaId, x.ImportacaoAgendaId }).HasDatabaseName("ix_consultas_importacao_agenda").HasFilter("importacao_agenda_id IS NOT NULL");
            e.HasOne<ImportacaoAgenda>().WithMany().HasForeignKey(x => new { x.ImportacaoAgendaId, x.ClinicaId })
                .HasPrincipalKey(i => new { i.Id, i.ClinicaId })
                .HasConstraintName("fk_consultas_importacao_agenda").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== consultas_eventos
        mb.Entity<ConsultaEvento>(e =>
        {
            e.ToTable("consultas_eventos", t =>
            {
                t.HasCheckConstraint("ck_consultas_eventos_de", TextosConsulta.Estado.Check("de"));
                t.HasCheckConstraint("ck_consultas_eventos_para", TextosConsulta.Estado.Check("para"));
                t.HasCheckConstraint("ck_consultas_eventos_canal", TextosConsulta.CanalEvento.Check("canal"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.De).HasColumnName("de").HasMaxLength(20).HasConversion(Texto(TextosConsulta.Estado));
            e.Property(x => x.Para).HasColumnName("para").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosConsulta.Estado));
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(300);
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Canal).HasColumnName("canal").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosConsulta.CanalEvento)).HasDefaultValueSql("'recepcao'");
            e.Property(x => x.Quando).HasColumnName("quando").HasDefaultValueSql("now()");
            e.HasIndex(x => x.ConsultaId).HasDatabaseName("ix_consultas_eventos_consulta");
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_consultas_eventos_consulta").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== lembretes (Fase 3)
        mb.Entity<Lembrete>(e =>
        {
            e.ToTable("lembretes", t =>
            {
                t.HasCheckConstraint("ck_lembretes_tipo", TextosLembrete.Tipo.Check("tipo"));
                t.HasCheckConstraint("ck_lembretes_estado", TextosLembrete.Estado.Check("estado"));
                t.HasCheckConstraint("ck_lembretes_tentativas", "tentativas >= 0");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(10).HasConversion(Texto(TextosLembrete.Tipo));
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosLembrete.Estado));
            e.Property(x => x.AgendadoPara).HasColumnName("agendado_para");
            e.Property(x => x.ProximaTentativaEm).HasColumnName("proxima_tentativa_em");
            e.Property(x => x.Tentativas).HasColumnName("tentativas");
            e.Property(x => x.MensagemId).HasColumnName("mensagem_id");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(300);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");

            // O envio único: um lembrete de cada tipo por consulta.
            e.HasIndex(x => new { x.ConsultaId, x.Tipo }).IsUnique().HasDatabaseName("uq_lembretes_consulta_tipo");
            // A fila da rodada: só os que ainda esperam.
            e.HasIndex(x => x.ProximaTentativaEm).HasDatabaseName("ix_lembretes_fila").HasFilter("estado = 'pendente'");
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lembretes_consulta").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Mensagem>().WithMany().HasForeignKey(x => new { x.MensagemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lembretes_mensagem").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ConfiguracaoLembretes>(e =>
        {
            e.ToTable("configuracoes_lembretes", t =>
                t.HasCheckConstraint("ck_configuracoes_lembretes_janela", "janela_inicio < janela_fim"));
            e.HasKey(x => x.ClinicaId);
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id").ValueGeneratedNever();
            e.Property(x => x.Ativo).HasColumnName("ativo");
            e.Property(x => x.VesperaAtivo).HasColumnName("vespera_ativo");
            e.Property(x => x.DuasHorasAtivo).HasColumnName("duas_horas_ativo");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.ModeloVesperaId).HasColumnName("modelo_vespera_id");
            e.Property(x => x.ModeloDuasHorasId).HasColumnName("modelo_duas_horas_id");
            e.Property(x => x.JanelaInicio).HasColumnName("janela_inicio");
            e.Property(x => x.JanelaFim).HasColumnName("janela_fim");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasOne<Clinica>().WithOne().HasForeignKey<ConfiguracaoLembretes>(x => x.ClinicaId)
                .HasConstraintName("fk_configuracoes_lembretes_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Conexao>().WithMany().HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_configuracoes_lembretes_conexao").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ModeloMensagem>().WithMany().HasForeignKey(x => new { x.ModeloVesperaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_configuracoes_lembretes_modelo_vespera").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ModeloMensagem>().WithMany().HasForeignKey(x => new { x.ModeloDuasHorasId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_configuracoes_lembretes_modelo_duas_horas").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<RespostaPaciente>(e =>
        {
            e.ToTable("respostas_paciente", t =>
            {
                t.HasCheckConstraint("ck_respostas_paciente_estado", TextosResposta.Estado.Check("estado"));
                t.HasCheckConstraint("ck_respostas_paciente_intencao",
                    "intencao IS NULL OR intencao IN ('confirmar', 'cancelar', 'remarcar', 'ambigua', 'aceitar', 'recusar', 'sair')");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.MensagemId).HasColumnName("mensagem_id");
            e.Property(x => x.ConversaId).HasColumnName("conversa_id");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosResposta.Estado));
            e.Property(x => x.Intencao).HasColumnName("intencao").HasMaxLength(20);
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.OfertaId).HasColumnName("oferta_id");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.TratadoEm).HasColumnName("tratado_em");
            e.HasOne<OfertaVaga>().WithMany().HasForeignKey(x => new { x.OfertaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_respostas_paciente_oferta").OnDelete(DeleteBehavior.Restrict);
            // Uma mensagem, uma resposta: o webhook repetido não confirma duas vezes.
            e.HasIndex(x => x.MensagemId).IsUnique().HasDatabaseName("uq_respostas_paciente_mensagem");
            e.HasIndex(x => x.Id).HasDatabaseName("ix_respostas_paciente_fila").HasFilter("estado = 'pendente'");
            e.HasOne<Mensagem>().WithMany().HasForeignKey(x => new { x.MensagemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_respostas_paciente_mensagem").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Conversa>().WithMany().HasForeignKey(x => new { x.ConversaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_respostas_paciente_conversa").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_respostas_paciente_consulta").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<LinkRemarcacao>(e =>
        {
            e.ToTable("links_remarcacao");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash").IsRequired().HasMaxLength(64);
            e.Property(x => x.ExpiraEm).HasColumnName("expira_em");
            e.Property(x => x.UsadoEm).HasColumnName("usado_em");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("uq_links_remarcacao_token");
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_links_remarcacao_consulta").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== painel de TV (Fase 4, bloco 2)
        mb.Entity<PainelTv>(e =>
        {
            e.ToTable("paineis_tv");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(PainelTv.MaxNome);
            e.Property(x => x.TokenHash).HasColumnName("token_hash").IsRequired().HasMaxLength(64);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.RevogadoEm).HasColumnName("revogado_em");
            e.Property(x => x.UltimoAcessoEm).HasColumnName("ultimo_acesso_em");
            e.Property(x => x.TokenCifrado).HasColumnName("token_cifrado").HasMaxLength(200);
            e.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("uq_paineis_tv_token");
            e.HasIndex(x => x.ClinicaId).HasDatabaseName("ix_paineis_tv_clinica");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_paineis_tv_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== planos (Fase 4, bloco 5)
        // Catálogo global (sem clinica_id, sem filtro): só o operador escreve. O que é por clínica
        // (assinatura, cobranças) tem filtro e FK composta.
        mb.Entity<Plano>(e =>
        {
            e.ToTable("planos", t =>
            {
                t.HasCheckConstraint("ck_planos_codigo", "codigo ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
                t.HasCheckConstraint("ck_planos_preco",
                    "(gratuito and preco_mensal_centavos is null) or (not gratuito and (preco_mensal_centavos is null or preco_mensal_centavos > 0))");
                t.HasCheckConstraint("ck_planos_limite_conexoes", $"limite_conexoes between 1 and {Clinica.LimiteConexoesMaximo}");
                t.HasCheckConstraint("ck_planos_limite_profissionais",
                    $"limite_profissionais is null or limite_profissionais between 1 and {Plano.LimiteProfissionaisMaximo}");
                t.HasCheckConstraint("ck_planos_adicional",
                    "(preco_profissional_adicional_centavos is null or (preco_profissional_adicional_centavos > 0 and profissionais_incluidos is not null))"
                    + " and (profissionais_incluidos is null or profissionais_incluidos >= 1)");
                t.HasCheckConstraint("ck_planos_anual",
                    "preco_anual_parcela_centavos is null or (not gratuito and preco_anual_parcela_centavos > 0)");
                t.HasCheckConstraint("ck_planos_adicional_anual",
                    "preco_anual_profissional_adicional_centavos is null or (preco_anual_profissional_adicional_centavos > 0 and preco_anual_parcela_centavos is not null and profissionais_incluidos is not null)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Codigo).HasColumnName("codigo").IsRequired().HasMaxLength(Plano.MaxCodigo);
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(Plano.MaxNome);
            e.Property(x => x.Descricao).HasColumnName("descricao").HasMaxLength(Plano.MaxDescricao);
            e.Property(x => x.Gratuito).HasColumnName("gratuito");
            e.Property(x => x.PrecoMensalCentavos).HasColumnName("preco_mensal_centavos");
            e.Property(x => x.WhatsappOficial).HasColumnName("whatsapp_oficial");
            e.Property(x => x.LimiteConexoes).HasColumnName("limite_conexoes");
            e.Property(x => x.LimiteProfissionais).HasColumnName("limite_profissionais");
            e.Property(x => x.ProfissionaisIncluidos).HasColumnName("profissionais_incluidos");
            e.Property(x => x.PrecoProfissionalAdicionalCentavos).HasColumnName("preco_profissional_adicional_centavos");
            e.Property(x => x.PrecoAnualParcelaCentavos).HasColumnName("preco_anual_parcela_centavos");
            e.Property(x => x.PrecoAnualProfissionalAdicionalCentavos).HasColumnName("preco_anual_profissional_adicional_centavos");
            e.Ignore(x => x.AdicionalAnualCentavos);
            e.Ignore(x => x.AdicionalMensalCentavos);
            e.Property(x => x.Ativo).HasColumnName("ativo");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.Ignore(x => x.Cobravel);
            e.Ignore(x => x.AVenda);
            e.Property(x => x.VisivelNaVenda).HasColumnName("visivel_na_venda").HasDefaultValue(true).HasSentinel(true);
            e.HasIndex(x => x.Codigo).IsUnique().HasDatabaseName("uq_planos_codigo");
            e.HasData(new Plano
            {
                Id = 1, Codigo = Plano.CodigoPiloto, Nome = "Piloto",
                Descricao = "Piloto gratuito, em troca de medida e depoimento.",
                Gratuito = true, PrecoMensalCentavos = null, WhatsappOficial = false,
                LimiteConexoes = Clinica.LimiteConexoesPadrao, Ativo = true,
                CriadoEm = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc),
                AtualizadoEm = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc)
            });
        });
        mb.Entity<AssinaturaClinica>(e =>
        {
            e.ToTable("assinaturas_clinica", t =>
            {
                t.HasCheckConstraint("ck_assinaturas_clinica_situacao", TextosPlanos.SituacaoAssinatura.Check("situacao"));
                t.HasCheckConstraint("ck_assinaturas_clinica_documento", "documento_cobranca ~ '^([0-9]{11}|[0-9]{14})$'");
                t.HasCheckConstraint("ck_assinaturas_clinica_periodicidade", TextosPlanos.Periodicidade.Check("periodicidade"));
                t.HasCheckConstraint("ck_assinaturas_clinica_credito", "credito_centavos >= 0");
                t.HasCheckConstraint("ck_assinaturas_clinica_proxima_periodicidade",
                    "proxima_periodicidade is null or " + TextosPlanos.Periodicidade.Check("proxima_periodicidade"));
                t.HasCheckConstraint("ck_assinaturas_clinica_agendado", "(plano_agendado_id is null) = (plano_agendado_em is null)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PlanoId).HasColumnName("plano_id");
            e.Property(x => x.Situacao).HasColumnName("situacao").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosPlanos.SituacaoAssinatura));
            e.Property(x => x.PilotoAte).HasColumnName("piloto_ate");
            e.Property(x => x.PagoAte).HasColumnName("pago_ate");
            e.Property(x => x.DocumentoCobranca).HasColumnName("documento_cobranca").HasMaxLength(14);
            e.Property(x => x.ClienteNoGateway).HasColumnName("cliente_no_gateway").HasMaxLength(64);
            e.Property(x => x.AssinaturaNoGateway).HasColumnName("assinatura_no_gateway").HasMaxLength(64);
            e.Property(x => x.ValorContratadoCentavos).HasColumnName("valor_contratado_centavos");
            e.Property(x => x.PrecoMensalContratadoCentavos).HasColumnName("preco_mensal_contratado_centavos");
            e.Property(x => x.IncluidosContratados).HasColumnName("incluidos_contratados");
            e.Property(x => x.AdicionalMensalContratadoCentavos).HasColumnName("adicional_mensal_contratado_centavos");
            e.Property(x => x.ParcelaAnualContratadaCentavos).HasColumnName("parcela_anual_contratada_centavos");
            e.Property(x => x.AdicionalAnualContratadoCentavos).HasColumnName("adicional_anual_contratado_centavos");
            e.Property(x => x.Periodicidade).HasColumnName("periodicidade").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosPlanos.Periodicidade)).HasDefaultValue(Periodicidade.Mensal);
            e.Property(x => x.CicloInicio).HasColumnName("ciclo_inicio");
            e.Property(x => x.Ciclo).HasColumnName("ciclo").HasDefaultValue(0);
            e.Property(x => x.AdicionaisContratados).HasColumnName("adicionais_contratados").HasDefaultValue(0);
            e.Property(x => x.AdicionaisPagosNoCiclo).HasColumnName("adicionais_pagos_no_ciclo").HasDefaultValue(0);
            e.Property(x => x.RenovacaoCancelada).HasColumnName("renovacao_cancelada").HasDefaultValue(false);
            e.Property(x => x.CreditoCentavos).HasColumnName("credito_centavos").HasDefaultValue(0);
            e.Property(x => x.ProximaAssinaturaNoGateway).HasColumnName("proxima_assinatura_no_gateway").HasMaxLength(64);
            e.Property(x => x.ProximoValorCentavos).HasColumnName("proximo_valor_centavos");
            e.Property(x => x.ProximaPeriodicidade).HasColumnName("proxima_periodicidade").HasMaxLength(20)
                .HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<Periodicidade?, string?>(
                    v => v == null ? null : TextosPlanos.Periodicidade.Texto(v.Value),
                    t => t == null ? null : TextosPlanos.Periodicidade.DoTexto(t)));
            e.Property(x => x.PlanoAgendadoId).HasColumnName("plano_agendado_id");
            e.Property(x => x.PlanoAgendadoEm).HasColumnName("plano_agendado_em");
            e.HasOne<Plano>().WithMany().HasForeignKey(x => x.PlanoAgendadoId)
                .HasConstraintName("fk_assinaturas_clinica_plano_agendado").OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AssinaturaNoGateway).IsUnique().HasDatabaseName("uq_assinaturas_clinica_gateway");
            e.HasIndex(x => x.ProximaAssinaturaNoGateway).IsUnique().HasDatabaseName("uq_assinaturas_clinica_proxima");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_assinaturas_clinica_id_clinica");
            e.HasIndex(x => x.ClinicaId).IsUnique().HasDatabaseName("uq_assinaturas_clinica_clinica");
            e.HasIndex(x => x.PlanoId).HasDatabaseName("ix_assinaturas_clinica_plano");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_assinaturas_clinica_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Plano>().WithMany().HasForeignKey(x => x.PlanoId)
                .HasConstraintName("fk_assinaturas_clinica_plano").OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<Cobranca>(e =>
        {
            e.ToTable("cobrancas", t =>
            {
                t.HasCheckConstraint("ck_cobrancas_situacao", TextosPlanos.SituacaoCobranca.Check("situacao"));
                // Zero só numa linha já quitada pelo crédito da clínica.
                t.HasCheckConstraint("ck_cobrancas_valor", "valor_centavos > 0 or (valor_centavos = 0 and situacao = 'paga')");
                t.HasCheckConstraint("ck_cobrancas_paga", "(situacao = 'paga') = (paga_em is not null)");
                t.HasCheckConstraint("ck_cobrancas_tipo", TextosPlanos.TipoCobranca.Check("tipo"));
                t.HasCheckConstraint("ck_cobrancas_estorno", "estornado_centavos between 0 and valor_centavos");
                t.HasCheckConstraint("ck_cobrancas_desconto",
                    "(desconto_id is null and desconto_centavos = 0 and desconto_meses = 0) or (desconto_id is not null and desconto_centavos >= 0 and desconto_meses between 1 and 12)");
                t.HasCheckConstraint("ck_cobrancas_mes", "mes_do_ciclo is null or mes_do_ciclo between 1 and 12");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.AssinaturaId).HasColumnName("assinatura_id");
            e.Property(x => x.PlanoId).HasColumnName("plano_id");
            e.Property(x => x.ValorCentavos).HasColumnName("valor_centavos");
            e.Property(x => x.Referencia).HasColumnName("referencia").IsRequired().HasMaxLength(64);
            e.Property(x => x.Situacao).HasColumnName("situacao").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosPlanos.SituacaoCobranca));
            e.Property(x => x.IdNoGateway).HasColumnName("id_no_gateway").HasMaxLength(120);
            e.Property(x => x.UrlPagamento).HasColumnName("url_pagamento").HasMaxLength(500);
            e.Property(x => x.VenceEm).HasColumnName("vence_em");
            e.Property(x => x.CriadaEm).HasColumnName("criada_em");
            e.Property(x => x.PagaEm).HasColumnName("paga_em");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosPlanos.TipoCobranca)).HasDefaultValue(TipoCobranca.Mensalidade);
            e.Property(x => x.MesDoCiclo).HasColumnName("mes_do_ciclo");
            e.Property(x => x.Ciclo).HasColumnName("ciclo");
            e.Property(x => x.Meses).HasColumnName("meses").HasDefaultValue(1);
            e.Property(x => x.Adicionais).HasColumnName("adicionais").HasDefaultValue(0);
            e.Property(x => x.EstornadoCentavos).HasColumnName("estornado_centavos").HasDefaultValue(0);
            e.Property(x => x.BaseMensalCentavos).HasColumnName("base_mensal_centavos").HasDefaultValue(0);
            e.Property(x => x.AdicionalMensalCentavos).HasColumnName("adicional_mensal_centavos").HasDefaultValue(0);
            e.Property(x => x.CreditoAplicadoCentavos).HasColumnName("credito_aplicado_centavos").HasDefaultValue(0);
            e.Property(x => x.DescontoId).HasColumnName("desconto_id");
            e.Property(x => x.DescontoCentavos).HasColumnName("desconto_centavos").HasDefaultValue(0);
            e.Property(x => x.DescontoMeses).HasColumnName("desconto_meses").HasDefaultValue(0);
            e.HasOne<DescontoDaClinica>().WithMany().HasForeignKey(x => new { x.DescontoId, x.ClinicaId })
                .HasPrincipalKey(d => new { d.Id, d.ClinicaId })
                .HasConstraintName("fk_cobrancas_desconto").OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Referencia).IsUnique().HasDatabaseName("uq_cobrancas_referencia");
            e.HasIndex(x => new { x.ClinicaId, x.CriadaEm }).HasDatabaseName("ix_cobrancas_clinica");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_cobrancas_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AssinaturaClinica>().WithMany().HasForeignKey(x => new { x.AssinaturaId, x.ClinicaId })
                .HasPrincipalKey(a => new { a.Id, a.ClinicaId })
                .HasConstraintName("fk_cobrancas_assinatura").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Plano>().WithMany().HasForeignKey(x => x.PlanoId)
                .HasConstraintName("fk_cobrancas_plano").OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<DescontoDaClinica>(e =>
        {
            e.ToTable("descontos_da_clinica", t =>
            {
                t.HasCheckConstraint("ck_descontos_da_clinica_percentual", $"percentual between 1 and {DescontoDaClinica.MaxPercentual}");
                t.HasCheckConstraint("ck_descontos_da_clinica_total", $"total between 1 and {DescontoDaClinica.MaxCobrancas}");
                t.HasCheckConstraint("ck_descontos_da_clinica_restantes", "restantes between 0 and total");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Percentual).HasColumnName("percentual");
            e.Property(x => x.Total).HasColumnName("total");
            e.Property(x => x.Restantes).HasColumnName("restantes");
            e.Property(x => x.Motivo).HasColumnName("motivo").IsRequired().HasMaxLength(DescontoDaClinica.MaxMotivo);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em");
            e.Property(x => x.EncerradoEm).HasColumnName("encerrado_em");
            e.HasIndex(x => x.ClinicaId).IsUnique().HasFilter("encerrado_em is null").HasDatabaseName("uq_descontos_da_clinica_em_vigor");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_descontos_da_clinica_clinica").OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<PedidoDePlano>(e =>
        {
            e.ToTable("pedidos_de_plano", t =>
            {
                t.HasCheckConstraint("ck_pedidos_de_plano_situacao", TextosPlanos.SituacaoPedido.Check("situacao"));
                t.HasCheckConstraint("ck_pedidos_de_plano_resolvido", "(situacao = 'pendente') = (resolvido_em is null)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PlanoId).HasColumnName("plano_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Observacao).HasColumnName("observacao").HasMaxLength(PedidoDePlano.MaxObservacao);
            e.Property(x => x.Situacao).HasColumnName("situacao").IsRequired().HasMaxLength(20)
                .HasConversion(Texto(TextosPlanos.SituacaoPedido));
            e.Property(x => x.Resposta).HasColumnName("resposta").HasMaxLength(PedidoDePlano.MaxResposta);
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.ResolvidoEm).HasColumnName("resolvido_em");
            e.HasIndex(x => x.ClinicaId).IsUnique().HasFilter("situacao = 'pendente'").HasDatabaseName("uq_pedidos_de_plano_pendente");
            e.HasIndex(x => new { x.ClinicaId, x.CriadoEm }).HasDatabaseName("ix_pedidos_de_plano_clinica");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_pedidos_de_plano_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_pedidos_de_plano_usuario").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Plano>().WithMany().HasForeignKey(x => x.PlanoId)
                .HasConstraintName("fk_pedidos_de_plano_plano").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== LGPD (Fase 4, bloco 4)
        // Documento legal é da SoftIO, não de clínica: sem clinica_id e sem filtro.
        mb.Entity<DocumentoLegal>(e =>
        {
            e.ToTable("documentos_legais", t => t.HasCheckConstraint("ck_documentos_legais_tipo", TextosLgpd.Documento.Check("tipo")));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(30).HasConversion(Texto(TextosLgpd.Documento));
            e.Property(x => x.Versao).HasColumnName("versao").IsRequired().HasMaxLength(DocumentoLegal.MaxVersao);
            e.Property(x => x.Titulo).HasColumnName("titulo").IsRequired().HasMaxLength(DocumentoLegal.MaxTitulo);
            e.Property(x => x.Conteudo).HasColumnName("conteudo").IsRequired();
            e.Property(x => x.PublicadoEm).HasColumnName("publicado_em").HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.Tipo, x.Versao }).IsUnique().HasDatabaseName("uq_documentos_legais_versao");
        });
        mb.Entity<AceiteLegal>(e =>
        {
            e.ToTable("aceites_legais");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.DocumentoId).HasColumnName("documento_id");
            e.Property(x => x.AceitoEm).HasColumnName("aceito_em").HasDefaultValueSql("now()");
            e.Property(x => x.Ip).HasColumnName("ip").HasMaxLength(64);
            e.HasIndex(x => new { x.UsuarioId, x.DocumentoId }).IsUnique().HasDatabaseName("uq_aceites_legais_usuario_documento");
            e.HasIndex(x => x.ClinicaId).HasDatabaseName("ix_aceites_legais_clinica");
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.UsuarioId, x.ClinicaId })
                .HasPrincipalKey(u => new { u.Id, u.ClinicaId })
                .HasConstraintName("fk_aceites_legais_usuario").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentoLegal>().WithMany().HasForeignKey(x => x.DocumentoId)
                .HasConstraintName("fk_aceites_legais_documento").OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<ConsentimentoMensagem>(e =>
        {
            e.ToTable("consentimentos_mensagem", t => t.HasCheckConstraint("ck_consentimentos_mensagem_acao", TextosLgpd.Consentimento.Check("acao")));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.TelefoneChave).HasColumnName("telefone_chave").IsRequired().HasMaxLength(13);
            e.Property(x => x.Acao).HasColumnName("acao").IsRequired().HasMaxLength(30).HasConversion(Texto(TextosLgpd.Consentimento));
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(200);
            e.Property(x => x.UsuarioId).HasColumnName("usuario_id");
            e.Property(x => x.Quando).HasColumnName("quando").HasDefaultValueSql("now()");
            e.HasIndex(x => new { x.ClinicaId, x.TelefoneChave }).HasDatabaseName("ix_consentimentos_mensagem_telefone");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_consentimentos_mensagem_clinica").OnDelete(DeleteBehavior.Restrict);
        });
        mb.Entity<SolicitacaoTitular>(e =>
        {
            e.ToTable("solicitacoes_titular", t =>
            {
                t.HasCheckConstraint("ck_solicitacoes_titular_tipo", TextosLgpd.TipoSolicitacao.Check("tipo"));
                t.HasCheckConstraint("ck_solicitacoes_titular_estado", TextosLgpd.EstadoSolicitacao.Check("estado"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PacienteId).HasColumnName("paciente_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(Paciente.MaxNome);
            e.Property(x => x.Contato).HasColumnName("contato").HasMaxLength(200);
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosLgpd.TipoSolicitacao));
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosLgpd.EstadoSolicitacao));
            e.Property(x => x.Detalhe).HasColumnName("detalhe").HasMaxLength(SolicitacaoTitular.MaxTexto);
            e.Property(x => x.Resposta).HasColumnName("resposta").HasMaxLength(SolicitacaoTitular.MaxTexto);
            e.Property(x => x.RecebidaEm).HasColumnName("recebida_em");
            e.Property(x => x.PrazoEm).HasColumnName("prazo_em");
            e.Property(x => x.ConcluidaEm).HasColumnName("concluida_em");
            e.Property(x => x.RegistradaPor).HasColumnName("registrada_por");
            e.Property(x => x.ConcluidaPor).HasColumnName("concluida_por");
            e.HasIndex(x => new { x.ClinicaId, x.Estado }).HasDatabaseName("ix_solicitacoes_titular_estado");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_solicitacoes_titular_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Paciente>().WithMany().HasForeignKey(x => new { x.PacienteId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_solicitacoes_titular_paciente").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== prontuário (Fase 4, bloco 3)
        // Retenção de 20 anos: toda FK é RESTRICT (apagar clínica, paciente ou usuário falha enquanto
        // houver prontuário) e os triggers da migration Prontuario recusam mudar o assinado.
        mb.Entity<ChaveProntuario>(e =>
        {
            e.ToTable("chaves_prontuario", t => t.HasCheckConstraint("ck_chaves_prontuario_versao", "versao >= 1"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Versao).HasColumnName("versao");
            e.Property(x => x.ChaveEmbrulhada).HasColumnName("chave_embrulhada").IsRequired().HasMaxLength(200);
            e.Property(x => x.CriadaEm).HasColumnName("criada_em");
            e.HasIndex(x => new { x.ClinicaId, x.Versao }).IsUnique().HasDatabaseName("uq_chaves_prontuario_versao");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_chaves_prontuario_clinica").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ModeloAnamnese>(e =>
        {
            e.ToTable("modelos_anamnese");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property(x => x.EspecialidadeId).HasColumnName("especialidade_id");
            e.Property(x => x.CamposJson).HasColumnName("campos").HasColumnType("jsonb").IsRequired();
            e.Property(x => x.Ativo).HasColumnName("ativo");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_modelos_anamnese_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Especialidade>().WithMany().HasForeignKey(x => new { x.EspecialidadeId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_modelos_anamnese_especialidade").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<RegistroClinico>(e =>
        {
            e.ToTable("registros_clinicos", t =>
            {
                t.HasCheckConstraint("ck_registros_clinicos_tipo", TextosProntuario.TipoRegistro.Check("tipo"));
                t.HasCheckConstraint("ck_registros_clinicos_estado", TextosProntuario.Estado.Check("estado"));
                // Adendo aponta para um original; os outros não apontam. (Ele nasce assinado pelo serviço, na
                // mesma transação: a linha entra, ganha o id que amarra a cifra, e é selada.)
                t.HasCheckConstraint("ck_registros_clinicos_adendo", "(tipo = 'adendo') = (registro_origem_id is not null)");
                t.HasCheckConstraint("ck_registros_clinicos_assinatura",
                    "(estado = 'assinado') = (assinado_em is not null and hash_assinatura is not null)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PacienteId).HasColumnName("paciente_id");
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosProntuario.TipoRegistro));
            e.Property(x => x.RegistroOrigemId).HasColumnName("registro_origem_id");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosProntuario.Estado));
            e.Property(x => x.AutorId).HasColumnName("autor_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.Conteudo).HasColumnName("conteudo").IsRequired();
            e.Property(x => x.CriadoEm).HasColumnName("criado_em");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em");
            e.Property(x => x.AssinadoEm).HasColumnName("assinado_em");
            e.Property(x => x.HashAssinatura).HasColumnName("hash_assinatura").HasMaxLength(64);
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_registros_clinicos_id_clinica");
            e.HasIndex(x => new { x.ClinicaId, x.PacienteId, x.CriadoEm }).HasDatabaseName("ix_registros_clinicos_paciente");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_registros_clinicos_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Paciente>().WithMany().HasForeignKey(x => new { x.PacienteId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_registros_clinicos_paciente").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_registros_clinicos_consulta").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RegistroClinico>().WithMany().HasForeignKey(x => new { x.RegistroOrigemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_registros_clinicos_origem").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.AutorId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_registros_clinicos_autor").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Profissional>().WithMany().HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_registros_clinicos_profissional").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<DocumentoClinico>(e =>
        {
            e.ToTable("documentos_clinicos", t => t.HasCheckConstraint("ck_documentos_clinicos_tipo", TextosProntuario.TipoDocumento.Check("tipo")));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PacienteId).HasColumnName("paciente_id");
            e.Property(x => x.Tipo).HasColumnName("tipo").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosProntuario.TipoDocumento));
            e.Property(x => x.Descricao).HasColumnName("descricao").IsRequired().HasMaxLength(DocumentoClinico.MaxDescricao);
            e.Property(x => x.TipoConteudo).HasColumnName("tipo_conteudo").IsRequired().HasMaxLength(60);
            e.Property(x => x.Tamanho).HasColumnName("tamanho");
            e.Property(x => x.ArquivoChave).HasColumnName("arquivo_chave").IsRequired().HasMaxLength(80);
            e.Property(x => x.ChaveVersao).HasColumnName("chave_versao");
            e.Property(x => x.HashConteudo).HasColumnName("hash_conteudo").IsRequired().HasMaxLength(64);
            e.Property(x => x.EnviadoPor).HasColumnName("enviado_por");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.EnviadoEm).HasColumnName("enviado_em");
            e.HasIndex(x => new { x.ClinicaId, x.PacienteId }).HasDatabaseName("ix_documentos_clinicos_paciente");
            e.HasOne<Clinica>().WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_documentos_clinicos_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Paciente>().WithMany().HasForeignKey(x => new { x.PacienteId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_documentos_clinicos_paciente").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Usuario>().WithMany().HasForeignKey(x => new { x.EnviadoPor, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_documentos_clinicos_usuario").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Profissional>().WithMany().HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_documentos_clinicos_profissional").OnDelete(DeleteBehavior.Restrict);
        });

        // ==================================================================== lista de espera (Fase 3, bloco 4)
        mb.Entity<EntradaListaEspera>(e =>
        {
            e.ToTable("lista_espera", t =>
            {
                t.HasCheckConstraint("ck_lista_espera_turno", TextosListaEspera.Turno.Check("turno"));
                t.HasCheckConstraint("ck_lista_espera_estado", TextosListaEspera.EstadoEntrada.Check("estado"));
                t.HasCheckConstraint("ck_lista_espera_dias", "dias_semana BETWEEN 0 AND 127");
                // Um profissional OU uma especialidade, nunca os dois nem nenhum.
                t.HasCheckConstraint("ck_lista_espera_alvo", "(profissional_id IS NULL) <> (especialidade_id IS NULL)");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.PacienteId).HasColumnName("paciente_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.EspecialidadeId).HasColumnName("especialidade_id");
            e.Property(x => x.DiasSemana).HasColumnName("dias_semana");
            e.Property(x => x.Turno).HasColumnName("turno").IsRequired().HasMaxLength(10).HasConversion(Texto(TextosListaEspera.Turno));
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosListaEspera.EstadoEntrada));
            e.Property(x => x.Observacao).HasColumnName("observacao").HasMaxLength(EntradaListaEspera.MaxObservacao);
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_lista_espera_id_clinica");
            // O mesmo paciente não entra duas vezes para o mesmo alvo enquanto espera.
            e.HasIndex(x => new { x.ClinicaId, x.PacienteId, x.ProfissionalId, x.EspecialidadeId }).IsUnique()
                .HasDatabaseName("uq_lista_espera_ativa").HasFilter("estado IN ('aguardando', 'ofertada')").AreNullsDistinct(false);
            e.HasIndex(x => new { x.ClinicaId, x.CriadoEm }).HasDatabaseName("ix_lista_espera_fila")
                .HasFilter("estado = 'aguardando'");
            e.HasOne<Paciente>().WithMany().HasForeignKey(x => new { x.PacienteId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lista_espera_paciente").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Profissional>().WithMany().HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lista_espera_profissional").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Especialidade>().WithMany().HasForeignKey(x => new { x.EspecialidadeId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lista_espera_especialidade").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_lista_espera_consulta").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<Vaga>(e =>
        {
            e.ToTable("vagas", t =>
            {
                t.HasCheckConstraint("ck_vagas_estado", TextosListaEspera.EstadoVaga.Check("estado"));
                t.HasCheckConstraint("ck_vagas_periodo", "inicio < fim");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.ConsultaOrigemId).HasColumnName("consulta_origem_id");
            e.Property(x => x.ProfissionalId).HasColumnName("profissional_id");
            e.Property(x => x.TipoConsultaId).HasColumnName("tipo_consulta_id");
            e.Property(x => x.Inicio).HasColumnName("inicio");
            e.Property(x => x.Fim).HasColumnName("fim");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosListaEspera.EstadoVaga));
            e.Property(x => x.ConsultaId).HasColumnName("consulta_id");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_vagas_id_clinica");
            // Uma consulta que sai da agenda abre UMA vaga.
            e.HasIndex(x => x.ConsultaOrigemId).IsUnique().HasDatabaseName("uq_vagas_consulta_origem");
            e.HasIndex(x => new { x.ClinicaId, x.Inicio }).HasDatabaseName("ix_vagas_abertas").HasFilter("estado = 'aberta'");
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaOrigemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_vagas_consulta_origem").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Consulta>().WithMany().HasForeignKey(x => new { x.ConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_vagas_consulta").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Profissional>().WithMany().HasForeignKey(x => new { x.ProfissionalId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_vagas_profissional").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TipoConsulta>().WithMany().HasForeignKey(x => new { x.TipoConsultaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_vagas_tipo_consulta").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<OfertaVaga>(e =>
        {
            e.ToTable("ofertas_vaga", t =>
            {
                t.HasCheckConstraint("ck_ofertas_vaga_estado", TextosListaEspera.EstadoOferta.Check("estado"));
                t.HasCheckConstraint("ck_ofertas_vaga_origem", TextosListaEspera.Origem.Check("origem"));
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.VagaId).HasColumnName("vaga_id");
            e.Property(x => x.EntradaId).HasColumnName("entrada_id");
            e.Property(x => x.Estado).HasColumnName("estado").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosListaEspera.EstadoOferta));
            e.Property(x => x.Origem).HasColumnName("origem").IsRequired().HasMaxLength(20).HasConversion(Texto(TextosListaEspera.Origem));
            e.Property(x => x.PrazoAte).HasColumnName("prazo_ate");
            e.Property(x => x.ConversaId).HasColumnName("conversa_id");
            e.Property(x => x.MensagemId).HasColumnName("mensagem_id");
            e.Property(x => x.Motivo).HasColumnName("motivo").HasMaxLength(300);
            e.Property(x => x.CriadoPor).HasColumnName("criado_por");
            e.Property(x => x.CriadoEm).HasColumnName("criado_em").HasDefaultValueSql("now()");
            e.Property(x => x.RespondidaEm).HasColumnName("respondida_em");
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_ofertas_vaga_id_clinica");
            // Uma oferta em aberto por vaga: a vaga nunca está prometida a duas pessoas.
            e.HasIndex(x => x.VagaId).IsUnique().HasDatabaseName("uq_ofertas_vaga_aberta").HasFilter("estado = 'ofertada'");
            // E uma por entrada.
            e.HasIndex(x => x.EntradaId).IsUnique().HasDatabaseName("uq_ofertas_entrada_aberta").HasFilter("estado = 'ofertada'");
            e.HasIndex(x => x.ConversaId).HasDatabaseName("ix_ofertas_vaga_conversa");
            e.HasOne<Vaga>().WithMany().HasForeignKey(x => new { x.VagaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_ofertas_vaga_vaga").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EntradaListaEspera>().WithMany().HasForeignKey(x => new { x.EntradaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_ofertas_vaga_entrada").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Conversa>().WithMany().HasForeignKey(x => new { x.ConversaId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_ofertas_vaga_conversa").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Mensagem>().WithMany().HasForeignKey(x => new { x.MensagemId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_ofertas_vaga_mensagem").OnDelete(DeleteBehavior.Restrict);
        });

        mb.Entity<ConfiguracaoListaEspera>(e =>
        {
            e.ToTable("configuracoes_lista_espera", t =>
                t.HasCheckConstraint("ck_configuracoes_lista_espera_prazo",
                    $"prazo_minutos BETWEEN {ConfiguracaoListaEspera.PrazoMinimo} AND {ConfiguracaoListaEspera.PrazoMaximo}"));
            e.HasKey(x => x.ClinicaId);
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id").ValueGeneratedNever();
            e.Property(x => x.Ativo).HasColumnName("ativo");
            e.Property(x => x.PrazoMinutos).HasColumnName("prazo_minutos");
            e.Property(x => x.ConexaoId).HasColumnName("conexao_id");
            e.Property(x => x.ModeloId).HasColumnName("modelo_id");
            e.Property(x => x.AtualizadoEm).HasColumnName("atualizado_em").HasDefaultValueSql("now()");
            e.HasOne<Clinica>().WithOne().HasForeignKey<ConfiguracaoListaEspera>(x => x.ClinicaId)
                .HasConstraintName("fk_configuracoes_lista_espera_clinica").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Conexao>().WithMany().HasForeignKey(x => new { x.ConexaoId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_configuracoes_lista_espera_conexao").OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ModeloMensagem>().WithMany().HasForeignKey(x => new { x.ModeloId, x.ClinicaId })
                .HasPrincipalKey(p => new { p.Id, p.ClinicaId })
                .HasConstraintName("fk_configuracoes_lista_espera_modelo").OnDelete(DeleteBehavior.Restrict);
        });
    }

    /// <summary>Enum ↔ texto minúsculo, servindo também à coluna anulável (o EF aplica o conversor ao
    /// tipo de base e deixa o nulo passar).</summary>
    private static ValueConverter<T, string> Texto<T>(MapaDeTexto<T> mapa) where T : struct, Enum =>
        new(v => mapa.Texto(v), s => mapa.DoTexto(s)!.Value);

    /// <summary>O filtro global em TODA entidade de tenant, por convenção.</summary>
    private void AplicarFiltroDeClinica(ModelBuilder mb)
    {
        foreach (var tipo in mb.Model.GetEntityTypes()
                     .Where(t => typeof(IPertenceAClinica).IsAssignableFrom(t.ClrType)))
        {
            // x => x.ClinicaId == this.ClinicaDoFiltro
            var x = Expression.Parameter(tipo.ClrType, "x");
            var corpo = Expression.Equal(
                Expression.Property(x, nameof(IPertenceAClinica.ClinicaId)),
                Expression.Property(Expression.Constant(this), nameof(ClinicaDoFiltro)));
            mb.Entity(tipo.ClrType).HasQueryFilter(Expression.Lambda(corpo, x));
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardarIsolamento();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken ct = default)
    {
        GuardarIsolamento();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, ct);
    }

    /// <summary>===================== A GUARDA DE ESCRITA =====================
    ///
    /// O filtro protege a LEITURA. Esta guarda protege a ESCRITA, que o filtro não cobre: um objeto
    /// montado à mão com o id de outra clínica e anexado com `Update` passaria direto.
    ///
    /// Com clínica no contexto (requisição autenticada ou job que assumiu uma):
    ///   • linha nova sem clínica nasce com a do contexto; com OUTRA clínica, é recusada;
    ///   • linha existente de outra clínica não é alterada nem apagada;
    ///   • `clinica_id` nunca muda.
    ///
    /// Sem clínica no contexto (login, cadastro de clínica, webhook) a linha precisa vir com a
    /// clínica EXPLÍCITA — nunca 0. E a trilha de acesso só recebe INSERT.
    /// ======================================================================</summary>
    private void GuardarIsolamento()
    {
        var clinica = _contexto.ClinicaId;

        foreach (var entrada in ChangeTracker.Entries<IPertenceAClinica>())
        {
            switch (entrada.State)
            {
                case EntityState.Added:
                    if (entrada.Entity.ClinicaId == 0)
                    {
                        if (clinica == 0)
                            throw new IsolamentoVioladoException(
                                $"{entrada.Metadata.ClrType.Name} nova sem clínica, fora de contexto de clínica.");
                        entrada.Entity.ClinicaId = clinica;
                    }
                    else if (clinica != 0 && entrada.Entity.ClinicaId != clinica)
                    {
                        throw new IsolamentoVioladoException(
                            $"{entrada.Metadata.ClrType.Name} criada para outra clínica.");
                    }
                    break;

                case EntityState.Modified or EntityState.Deleted:
                    var original = (long)entrada.OriginalValues[nameof(IPertenceAClinica.ClinicaId)]!;
                    if (entrada.Property(nameof(IPertenceAClinica.ClinicaId)).IsModified
                        && entrada.Entity.ClinicaId != original)
                        throw new IsolamentoVioladoException(
                            $"{entrada.Metadata.ClrType.Name}: a clínica de uma linha não muda.");
                    if (clinica != 0 && original != clinica)
                        throw new IsolamentoVioladoException(
                            $"{entrada.Metadata.ClrType.Name} de outra clínica não pode ser alterada.");
                    if (entrada.Entity is EventoAcesso or ConsultaEvento)
                        throw new IsolamentoVioladoException("A trilha de acesso só recebe inclusões.");
                    break;
            }
        }

        foreach (var entrada in ChangeTracker.Entries<Clinica>())
        {
            if (entrada.State is EntityState.Modified or EntityState.Deleted
                && clinica != 0 && entrada.Entity.Id != clinica)
                throw new IsolamentoVioladoException("Outra clínica não pode ser alterada.");
        }
    }
}

/// <summary>Tentativa de escrita que atravessaria o isolamento. É bug, não regra de negócio: sai
/// como 500 e vai para o log — nunca como uma mensagem amigável que esconda o defeito.</summary>
public sealed class IsolamentoVioladoException(string mensagem) : InvalidOperationException(mensagem);
