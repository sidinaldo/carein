using System.Linq.Expressions;
using CareIn.Core;
using CareIn.Core.Entidades;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;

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
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<EventoAcesso> EventosAcesso => Set<EventoAcesso>();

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
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property(x => x.Slug).HasColumnName("slug").IsRequired().HasMaxLength(60);
            e.Property(x => x.FusoHorario).HasColumnName("fuso_horario").IsRequired().HasMaxLength(60)
                .HasDefaultValue(Clinica.FusoPadrao);
            e.Property(x => x.Ativa).HasColumnName("ativa");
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
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            e.Property(x => x.ClinicaId).HasColumnName("clinica_id");
            e.Property(x => x.Nome).HasColumnName("nome").IsRequired().HasMaxLength(120);
            e.Property(x => x.Email).HasColumnName("email").IsRequired().HasMaxLength(200);
            e.Property(x => x.SenhaHash).HasColumnName("senha_hash").IsRequired().HasMaxLength(200);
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

            // ⚠️ CHAVE (id, clinica_id): é nela que as tabelas filhas apontam, e assim o BANCO
            // garante que um evento da clínica A não referencia uma pessoa da clínica B. Toda tabela
            // nova que aponte para usuário (ou paciente, agenda...) segue o mesmo desenho.
            e.HasAlternateKey(x => new { x.Id, x.ClinicaId }).HasName("uq_usuarios_id_clinica");

            e.HasOne(x => x.Clinica).WithMany().HasForeignKey(x => x.ClinicaId)
                .HasConstraintName("fk_usuarios_clinica").OnDelete(DeleteBehavior.Restrict);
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
            e.Property(x => x.Alvo).HasColumnName("alvo").HasMaxLength(120);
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

        AplicarFiltroDeClinica(mb);
    }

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
                    if (entrada.Entity is EventoAcesso)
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
