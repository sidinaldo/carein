namespace CareIn.Core;

/// <summary>===================== AVISO AO VIVO (FASE 2, BLOCO 7) =====================
///
/// "Algo mudou, releia." Vai pelo SignalR a quem está com a agenda ou a caixa de conversas aberta,
/// no lugar do polling de 15 s. O AVISO NÃO LEVA DADO: nem paciente, nem horário, nem texto — só
/// qual agenda (profissional) ou que as conversas mudaram. A tela relê pela API, que confere gesto e
/// clínica como sempre. Assim um aviso que chegasse a quem não devia não vaza nada.
///
/// Chamado DEPOIS do commit. Falhar o aviso nunca desfaz nem derruba a operação: quem implementa
/// engole e loga.
/// ======================================================================</summary>
public interface IAvisosAoVivo
{
    /// <summary>A agenda da clínica mudou. `profissionalId` nulo = vários ou todos (bloqueio da clínica,
    /// feriado).</summary>
    Task AgendaMudouAsync(long clinicaId, long? profissionalId);

    /// <summary>As conversas da clínica mudaram (mensagem nova, status, mídia, lida).</summary>
    Task ConversasMudaramAsync(long clinicaId);

    /// <summary>A sala de espera mudou (check-in, chamada, fim do atendimento): as TVs da clínica releem
    /// na hora. Sem dado nenhum: a TV relê pela rota dela, que confere o token de novo.</summary>
    Task TvMudouAsync(long clinicaId);

    /// <summary>Um painel de TV foi revogado: as conexões dele saem do grupo e são avisadas de que o
    /// painel foi desligado.</summary>
    Task PainelTvRevogadoAsync(long clinicaId, long painelId);
}

/// <summary>Sem SignalR (testes de unidade, jobs fora da API): ninguém escuta.</summary>
public sealed class AvisosNulos : IAvisosAoVivo
{
    public Task AgendaMudouAsync(long clinicaId, long? profissionalId) => Task.CompletedTask;
    public Task ConversasMudaramAsync(long clinicaId) => Task.CompletedTask;
    public Task TvMudouAsync(long clinicaId) => Task.CompletedTask;
    public Task PainelTvRevogadoAsync(long clinicaId, long painelId) => Task.CompletedTask;
}
