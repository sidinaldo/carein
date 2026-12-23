using System.Globalization;
using CareIn.Core;
using CareIn.Core.Entidades;
using CareIn.Core.Planos;
using CareIn.Core.Servicos;
using CareIn.Core.Tempo;
using Microsoft.EntityFrameworkCore;

namespace CareIn.Infra.Servicos;

/// <summary>===================== A PRÉVIA ANTES DE MUDAR PLANO (OPERADOR) =====================
///
/// Trocar o plano de uma clínica, ou editar um plano que já tem clínicas, muda direito e cobrança na
/// hora. A prévia diz o que muda, o que acontece com o que está pago e QUEM fica acima do plano novo.
/// Ficar acima não apaga nem desliga nada do que a clínica já tem (só impede cadastrar mais); a exceção
/// é o número oficial, que para de enviar. Por isso salvar exige `ConfirmarExcedente`: o servidor
/// recusa com 409 quem salvar sem ter visto.
/// ==========================================================================================</summary>
public sealed partial class ServicoPlanos
{
    private sealed record UsoDaClinica(long Id, string Nome, int Numeros, int Oficiais, int Ativos, int? LimiteProprio, bool OficialPorFora);

    private async Task<List<UsoDaClinica>> UsosAsync(IReadOnlyCollection<long> clinicaIds, CancellationToken ct) =>
        await db.Clinicas.IgnoreQueryFilters().AsNoTracking().Where(c => clinicaIds.Contains(c.Id)).OrderBy(c => c.Nome)
            .Select(c => new UsoDaClinica(c.Id, c.Nome,
                db.Conexoes.Count(x => x.ClinicaId == c.Id),
                db.Conexoes.Count(x => x.ClinicaId == c.Id && x.Canal == CanalWhatsapp.CloudApi),
                db.Profissionais.Count(x => x.ClinicaId == c.Id && x.Ativo),
                c.LimiteConexoes, c.WhatsappOficialLiberado))
            .ToListAsync(ct);

    /// <summary>O que a clínica usa além do que `plano` dá, já com a consequência.</summary>
    private static List<string> AcimaDe(UsoDaClinica u, Plano plano)
    {
        var motivos = new List<string>();
        var numeros = u.LimiteProprio ?? plano.LimiteConexoes;
        if (u.Numeros > numeros)
            motivos.Add($"Usa {Numeros(u.Numeros)} e o limite passa a {numeros}. Os atuais continuam ligados, mas ela não cadastra outro.");
        if (plano.LimiteProfissionais is { } teto && u.Ativos > teto)
            motivos.Add($"Tem {Profissionais(u.Ativos)} e o plano vai até {teto}. Ninguém é desativado, mas ela não cadastra nem reativa outro.");
        if (u.Oficiais > 0 && !plano.WhatsappOficial && !u.OficialPorFora)
            motivos.Add($"Tem {Numeros(u.Oficiais)} no WhatsApp oficial, que o plano não inclui. O oficial para de enviar e continua recebendo.");
        return motivos;
    }

    /// <summary>Só quem fica acima POR CAUSA da mudança: quem já estava não pede confirmação de novo.</summary>
    private static List<ClinicaAcimaDoPlano> PassamDoPlano(IEnumerable<UsoDaClinica> usos, Plano? antes, Plano depois) =>
        usos.Select(u => new ClinicaAcimaDoPlano(u.Id, u.Nome, AcimaDe(u, depois).Except(antes is null ? [] : AcimaDe(u, antes)).ToList()))
            .Where(x => x.Motivos.Count > 0).ToList();

    private static void ExigirConfirmacao(IReadOnlyList<ClinicaAcimaDoPlano> acima, bool confirmado)
    {
        if (confirmado || acima.Count == 0) return;
        throw new RegraDeNegocioException(acima.Count == 1
            ? $"{acima[0].Clinica} usa mais do que o plano dá. Veja o que muda e confirme."
            : $"{acima.Count} clínicas usam mais do que o plano dá. Veja o que muda e confirme.", conflito: true);
    }

    // ==================================================================== trocar o plano de uma clínica
    public async Task<PreviaDePlano> PreviaDaClinicaAsync(long clinicaId, DefinicaoPlanoDaClinica definicao, CancellationToken ct)
    {
        var (clinica, novo, a, pilotoAte) = await ConferirDefinicaoAsync(clinicaId, definicao, ct);
        var contratado = a is null ? null : await db.Planos.AsNoTracking().FirstAsync(p => p.Id == a.PlanoId, ct);
        var antigo = a is null ? null : contratado!.ComPrecosDe(a);
        var uso = (await UsosAsync([clinicaId], ct))[0];
        var agora = Agora;
        var trocou = antigo?.Id != novo.Id;
        var depois = new AssinaturaClinica
        {
            ClinicaId = clinicaId, PagoAte = a?.PagoAte, PilotoAte = pilotoAte,
            Situacao = novo.Gratuito ? SituacaoAssinatura.Piloto : SituacaoAssinatura.Ativa
        };
        var enviava = VigenciaDoPlano.EnviaAutomatico(VigenciaDoPlano.Estado(a, agora));
        var envia = VigenciaDoPlano.EnviaAutomatico(VigenciaDoPlano.Estado(depois, agora));

        var mudancas = new List<MudancaDoPlano>();
        void Linha(string item, string? antes, string valor) { if (antes != valor) mudancas.Add(new(item, antes ?? "Sem plano", valor)); }
        Linha("Plano", antigo?.Nome, novo.Nome);
        Linha(uso.Ativos == 0 ? "Preço por mês" : $"Preço por mês, com {Profissionais(uso.Ativos)}", antigo is null ? null : PrecoPorMes(antigo, uso.Ativos), PrecoPorMes(trocou ? novo : antigo!, uso.Ativos));
        if (uso.LimiteProprio is null)
            Linha("Números de WhatsApp", antigo is null ? null : $"até {antigo.LimiteConexoes}", $"até {novo.LimiteConexoes}");
        Linha("Profissionais", antigo is null ? null : Teto(antigo), Teto(novo));
        if (!uso.OficialPorFora)
            Linha("WhatsApp oficial", antigo is null ? null : Incluido(antigo.WhatsappOficial), Incluido(novo.WhatsappOficial));
        Linha("Mensagens automáticas", PeloPlano(enviava), PeloPlano(envia));
        if (novo.Gratuito || a?.Situacao == SituacaoAssinatura.Piloto)
            Linha("Fim do piloto", UltimoDia(a?.PilotoAte, clinica.FusoHorario) ?? "Sem prazo",
                novo.Gratuito ? UltimoDia(pilotoAte, clinica.FusoHorario) ?? "Sem prazo" : "Não se aplica");

        var avisos = new List<string>();
        if (uso.Ativos == 0 && novo.Cobravel) avisos.Add(SemProfissional + " O preço é o do plano, sem adicionais.");
        if (trocou && a?.AssinaturaNoGateway is not null)
            avisos.Add("A assinatura atual no Asaas, a troca que estiver agendada e as cobranças em aberto são canceladas."
                       + (novo.Cobravel ? $" Para pagar pelo {novo.Nome}, a clínica assina de novo no menu Plano." : ""));
        if (trocou && a?.PagoAte is { } pago && pago > agora)
            avisos.Add($"O que já foi pago continua valendo até {UltimoDia(pago, clinica.FusoHorario)}.");
        if (trocou && a is { CreditoCentavos: > 0 })
            avisos.Add($"O crédito de {Valor(a.CreditoCentavos)} continua com a clínica e abate a próxima cobrança.");
        if (trocou && await DescontoVigenteAsync(clinicaId, ct) is { Restantes: > 0 } desconto)
            avisos.Add($"O desconto de {desconto.Percentual}% continua com a clínica e vale nas cobranças do plano novo ({(desconto.Restantes == 1 ? "falta 1 cobrança" : $"faltam {desconto.Restantes} cobranças")}).");
        if (enviava && !envia)
            avisos.Add("Lembretes, ofertas da lista de espera e respostas automáticas ficam bloqueados pelo plano na hora. Agenda, conversas e prontuário continuam.");
        if (!novo.Gratuito && !novo.Cobravel)
            avisos.Add("Este plano ainda não tem preço, então a clínica não consegue pagar por ele.");
        else if (novo.Cobravel && !CobrancaLigada)
            avisos.Add("A cobrança está desligada no CareIn, então a clínica ainda não consegue pagar por este plano.");
        if (uso.LimiteProprio is { } proprio)
            avisos.Add($"O limite próprio desta clínica ({Numeros(proprio)}) continua valendo no lugar do limite do plano.");
        if (uso.OficialPorFora && !novo.WhatsappOficial)
            avisos.Add("O WhatsApp oficial foi liberado à parte para esta clínica e continua liberado.");
        return new PreviaDePlano(mudancas, avisos, PassamDoPlano([uso], antigo, novo));
    }

    private async Task<(Clinica, Plano, AssinaturaClinica?, DateTime? PilotoAte)> ConferirDefinicaoAsync(
        long clinicaId, DefinicaoPlanoDaClinica definicao, CancellationToken ct)
    {
        var clinica = await db.Clinicas.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.Id == clinicaId, ct)
                      ?? throw new NaoEncontradoException("Clínica não encontrada.");
        var plano = await db.Planos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == definicao.PlanoId, ct)
                    ?? throw new NaoEncontradoException("Plano não encontrado.");
        var assinatura = await db.AssinaturasClinica.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.ClinicaId == clinicaId, ct);
        if (!plano.Ativo && assinatura?.PlanoId != plano.Id)
            throw new RegraDeNegocioException("Este plano está arquivado: não recebe clínica nova.");

        DateTime? pilotoAte = null;
        if (plano.Gratuito && !string.IsNullOrWhiteSpace(definicao.PilotoAte))
        {
            if (!DateOnly.TryParseExact(definicao.PilotoAte.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dia))
                throw new RegraDeNegocioException("Data do fim do piloto inválida.");
            // Vale até o FIM do dia local da clínica.
            pilotoAte = HorarioDaClinica.ParaUtc(dia.AddDays(1).ToDateTime(TimeOnly.MinValue), clinica.FusoHorario);
        }
        else if (!plano.Gratuito && !string.IsNullOrWhiteSpace(definicao.PilotoAte))
            throw new RegraDeNegocioException("Prazo de piloto só vale no plano gratuito.");
        return (clinica, plano, assinatura, pilotoAte);
    }

    // ==================================================================== editar um plano do catálogo
    public async Task<PreviaDePlano> PreviaDoPlanoAsync(long planoId, DadosPlano dados, CancellationToken ct)
    {
        var antes = await db.Planos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planoId, ct)
                    ?? throw new NaoEncontradoException("Plano não encontrado.");
        var depois = await db.Planos.AsNoTracking().FirstAsync(p => p.Id == planoId, ct);
        ConferirPiloto(depois, dados);
        Preencher(depois, dados);

        var mudancas = new List<MudancaDoPlano>();
        void Linha(string item, string antigo, string novo) { if (antigo != novo) mudancas.Add(new(item, antigo, novo)); }
        Linha("Preço por mês", PrecoPorMes(antes, 1), PrecoPorMes(depois, 1));
        Linha("Anual, cada parcela", Preco(antes.PrecoAnualParcelaCentavos), Preco(depois.PrecoAnualParcelaCentavos));
        Linha("Profissionais incluídos", antes.ProfissionaisIncluidos?.ToString(CultureInfo.InvariantCulture) ?? "Não se aplica",
            depois.ProfissionaisIncluidos?.ToString(CultureInfo.InvariantCulture) ?? "Não se aplica");
        Linha("Profissional adicional por mês", Preco(antes.PrecoProfissionalAdicionalCentavos), Preco(depois.PrecoProfissionalAdicionalCentavos));
        Linha("Profissional adicional no anual", Preco(antes.PrecoAnualProfissionalAdicionalCentavos), Preco(depois.PrecoAnualProfissionalAdicionalCentavos));
        var mudouPreco = mudancas.Count > 0;
        Linha("Números de WhatsApp", $"até {antes.LimiteConexoes}", $"até {depois.LimiteConexoes}");
        Linha("Profissionais", Teto(antes), Teto(depois));
        Linha("WhatsApp oficial", Incluido(antes.WhatsappOficial), Incluido(depois.WhatsappOficial));
        var mudouDireito = mudancas.Any(m => m.Item is "Números de WhatsApp" or "Profissionais" or "WhatsApp oficial");
        Linha("Aparece para os donos", antes.VisivelNaVenda ? "Sim" : "Não", depois.VisivelNaVenda ? "Sim" : "Não");
        Linha("Situação", antes.Ativo ? "Ativo" : "Arquivado", depois.Ativo ? "Ativo" : "Arquivado");

        var clinicas = await db.AssinaturasClinica.IgnoreQueryFilters().AsNoTracking().Where(a => a.PlanoId == planoId)
            .Select(a => new { a.ClinicaId, Assinou = a.AssinaturaNoGateway != null }).ToListAsync(ct);
        var avisos = new List<string>();
        if (clinicas.Count > 0)
        {
            if (mudouDireito) avisos.Add($"Os limites e recursos novos valem na hora para {Clinicas(clinicas.Count)} neste plano.");
            if (mudouPreco)
            {
                var assinaram = clinicas.Count(c => c.Assinou);
                avisos.Add("O preço novo vale para quem assinar depois."
                           + (assinaram == 0 ? "" : assinaram == 1 ? " Uma clínica já assinou e continua no valor contratado."
                               : $" {assinaram} clínicas já assinaram e continuam no valor contratado."));
            }
            if (antes.Ativo && !depois.Ativo) avisos.Add($"O plano sai da escolha, e {Clinicas(clinicas.Count)} {(clinicas.Count == 1 ? "continua" : "continuam")} nele.");
        }
        var usos = await UsosAsync(clinicas.Select(c => c.ClinicaId).ToList(), ct);
        return new PreviaDePlano(mudancas, avisos, PassamDoPlano(usos, antes, depois));
    }

    private static void ConferirPiloto(Plano plano, DadosPlano dados)
    {
        if (plano.Codigo == Plano.CodigoPiloto && (!dados.Gratuito || !dados.Ativo))
            throw new RegraDeNegocioException("O plano piloto continua gratuito e ativo.");
    }

    // ---- textos
    /// <summary>O dono e a recepção não contam: o preço olha só o cadastro de profissionais.</summary>
    private const string SemProfissional = "A clínica ainda não tem profissional ativo cadastrado (o dono não conta).";
    /// <summary>O que o PLANO permite. Se a mensagem sai de fato depende também do WhatsApp e da configuração da clínica.</summary>
    private static string PeloPlano(bool envia) => envia ? "Liberadas pelo plano" : "Bloqueadas pelo plano";
    private static string Numeros(int n) => n == 1 ? "1 número" : $"{n} números";
    private static string Profissionais(int n) => n == 1 ? "1 profissional" : $"{n} profissionais";
    private static string Clinicas(int n) => n == 1 ? "1 clínica" : $"{n} clínicas";
    private static string Incluido(bool sim) => sim ? "Incluído" : "Não incluído";
    private static string Teto(Plano p) => p.LimiteProfissionais is { } n ? $"até {n}" : "Sem limite";
    private static string Preco(int? centavos) => centavos is { } c ? Valor(c) : "Não tem";
    private static string PrecoPorMes(Plano p, int ativos) =>
        p.Gratuito ? "Gratuito" : p.ValorMensalCentavos(ativos) is { } v ? Valor(v) : "Sem preço definido";
    private static string? UltimoDia(DateTime? fimUtc, string fuso) => fimUtc is { } f
        ? HorarioDaClinica.ParaLocal(f, fuso).AddTicks(-1).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : null;
}
