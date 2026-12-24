using CareIn.Core.Entidades;
using CareIn.Core.Implantacao;
using CareIn.Core.Seguranca;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using CareIn.Infra.Persistencia;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>Cria uma clínica e o dono dela. Roda SEM clínica no contexto (quem chama é a equipe
/// do CareIn, pela chave de administração), então tudo é gravado com a clínica explícita.</summary>
public sealed class ServicoCadastro(CareInDbContext db, TimeProvider relogio) : IServicoCadastro
{
    public async Task<ClinicaCriada> CriarClinicaAsync(NovaClinica nova, string? ip, CancellationToken ct)
    {
        var nome = Validacao.Nome(nova.Nome, "nome da clínica");
        var slug = Validacao.Slug(nova.Slug);
        var fuso = string.IsNullOrWhiteSpace(nova.FusoHorario) ? Clinica.FusoPadrao : nova.FusoHorario.Trim();
        if (!HorarioDaClinica.FusoValido(fuso))
            throw new RegraDeNegocioException("Fuso horário desconhecido. Use o nome IANA, como America/Fortaleza.");
        var nomeDono = Validacao.Nome(nova.NomeDono, "nome do dono");
        var emailDono = Validacao.Email(nova.EmailDono);
        var senha = nova.SenhaDono is null ? null : Validacao.Senha(nova.SenhaDono);

        var modelo = nova.Tipo is null ? ((TipoClinica Tipo, TipoClinica[] Areas)?)null : ModelosDeClinica.Ler(nova.Tipo, nova.Areas);

        if (await db.Clinicas.IgnoreQueryFilters().AnyAsync(c => c.Slug == slug, ct))
            throw new RegraDeNegocioException("Já existe uma clínica com este endereço.", conflito: true);
        if (await db.Usuarios.IgnoreQueryFilters().AnyAsync(u => u.Email == emailDono, ct))
            throw new RegraDeNegocioException("Este e-mail já tem acesso ao CareIn.", conflito: true);

        var agora = relogio.GetUtcNow().UtcDateTime;
        await using var transacao = await db.Database.BeginTransactionAsync(ct);

        var clinica = new Clinica { Nome = nome, Slug = slug, FusoHorario = fuso, Ativa = true, CriadoEm = agora };
        if (modelo is { } m) (clinica.Tipo, clinica.Areas) = (m.Tipo, m.Areas.Select(TextosClinica.Tipo.Texto).ToArray());
        db.Clinicas.Add(clinica);
        await db.SaveChangesAsync(ct);

        // Os cadastros do modelo, na mesma transação: ou a clínica nasce pronta, ou não nasce.
        if (modelo is { } escolhido)
        {
            var pronto = ModelosDeClinica.Montar(escolhido.Tipo, escolhido.Areas);
            db.Especialidades.AddRange(pronto.Especialidades.Select(e => new Especialidade { ClinicaId = clinica.Id, Nome = e, CriadoEm = agora }));
            db.TiposConsulta.AddRange(pronto.TiposConsulta.Select(t => new TipoConsulta
            {
                ClinicaId = clinica.Id, Nome = t.Nome, DuracaoMinutos = t.DuracaoMinutos, CriadoEm = agora, AtualizadoEm = agora
            }));
        }

        // Toda clínica nasce no plano piloto (gratuito), sem prazo até o operador definir.
        var piloto = await db.Planos.Where(p => p.Codigo == Plano.CodigoPiloto).Select(p => p.Id).FirstAsync(ct);
        db.AssinaturasClinica.Add(new AssinaturaClinica
        {
            ClinicaId = clinica.Id, PlanoId = piloto, Situacao = SituacaoAssinatura.Piloto, CriadoEm = agora, AtualizadoEm = agora
        });

        var dono = new Usuario
        {
            ClinicaId = clinica.Id,
            Nome = nomeDono,
            Email = emailDono,
            Papel = PapelUsuario.Dono,
            SenhaHash = senha is null ? null : HashSenha.Gerar(senha),
            CriadoEm = agora
        };
        // Sem senha: o dono entra pelo convite (uso único, 7 dias), como quem a clínica convida.
        var token = senha is null ? ServicoOperador.NovoToken() : null;
        if (token is not null)
        {
            dono.ConviteHash = ServicoEquipe.HashDoToken(token);
            dono.ConviteExpiraEm = agora.Add(ServicoEquipe.ValidadeConvite);
        }
        db.Usuarios.Add(dono);
        await db.SaveChangesAsync(ct);

        ServicoTrilha.Registrar(db, relogio, clinica.Id, null, AcoesTrilha.ClinicaCriada, $"clinica:{slug}{(nova.Tipo is null ? "" : $";tipo:{TextosClinica.Tipo.Texto(clinica.Tipo!.Value)}")}", ip);
        await db.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);

        return new ClinicaCriada(clinica.Id, slug, dono.Id, token, dono.ConviteExpiraEm);
    }

    /// <summary>Sem clínica no contexto (rota do operador): a clínica vem EXPLÍCITA, com
    /// `IgnoreQueryFilters`. Registra na trilha da própria clínica quem mudou e para quê.</summary>
    public async Task<WhatsappOficialDaClinica> AlterarWhatsappOficialAsync(
        long clinicaId, bool liberado, string? ip, CancellationToken ct)
    {
        var clinica = await db.Clinicas.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == clinicaId, ct)
                      ?? throw new NaoEncontradoException("Clínica não encontrada.");

        if (clinica.WhatsappOficialLiberado != liberado)
        {
            clinica.WhatsappOficialLiberado = liberado;
            ServicoTrilha.Registrar(db, relogio, clinica.Id, null, AcoesTrilha.WhatsappOficialAlterado,
                liberado ? "whatsapp_oficial:ligado" : "whatsapp_oficial:desligado", ip);
            await db.SaveChangesAsync(ct);
        }

        return new WhatsappOficialDaClinica(clinica.Id, clinica.WhatsappOficialLiberado);
    }

    public async Task<LimiteConexoesDaClinica> AlterarLimiteConexoesAsync(
        long clinicaId, AlteracaoLimiteConexoes alteracao, string? ip, CancellationToken ct)
    {
        var clinica = await db.Clinicas.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == clinicaId, ct)
                      ?? throw new NaoEncontradoException("Clínica não encontrada.");
        if (alteracao.VoltarAoPlano == alteracao.Limite is not null)
            throw new RegraDeNegocioException("Informe o limite de números ou volte ao do plano.");
        var motivo = alteracao.Motivo?.Trim();
        if (!alteracao.VoltarAoPlano && string.IsNullOrEmpty(motivo))
            throw new RegraDeNegocioException("Escreva o motivo do limite próprio: ele fica registrado na trilha da clínica.");
        if (motivo is { Length: > ServicoOperador.MaxMotivo })
            throw new RegraDeNegocioException($"O motivo tem no máximo {ServicoOperador.MaxMotivo} caracteres.");
        var limite = alteracao.Limite ?? await LeituraDoPlano.LimiteDoPlanoAsync(db, clinicaId, ct);
        if (limite < 1 || limite > Clinica.LimiteConexoesMaximo)
            throw new RegraDeNegocioException($"O limite vai de 1 a {Clinica.LimiteConexoesMaximo} números.");

        var emUso = await db.Conexoes.IgnoreQueryFilters().CountAsync(c => c.ClinicaId == clinicaId, ct);
        if (limite < emUso)
            throw new RegraDeNegocioException(
                $"A clínica já tem {emUso} números e o limite passaria a {limite}. Desconecte e apague os que sobram antes de baixar o limite.",
                conflito: true);

        var antes = await LeituraDoPlano.LimiteConexoesAsync(db, clinicaId, ct);
        if (clinica.LimiteConexoes != alteracao.Limite)
        {
            clinica.LimiteConexoes = alteracao.Limite;
            ServicoTrilha.Registrar(db, relogio, clinica.Id, null, AcoesTrilha.LimiteConexoesAlterado,
                $"limite_conexoes:{antes}->{limite}{(alteracao.VoltarAoPlano ? ";do_plano" : "")}{(string.IsNullOrEmpty(motivo) ? "" : $";motivo:{motivo}")}", ip);
            await db.SaveChangesAsync(ct);
        }

        return new LimiteConexoesDaClinica(clinica.Id, limite, emUso, alteracao.VoltarAoPlano);
    }
}
