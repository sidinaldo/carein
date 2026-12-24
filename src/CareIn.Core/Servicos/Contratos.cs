namespace CareIn.Core.Servicos;

public interface IServicoAutenticacao
{
    Task<RespostaLogin> EntrarAsync(PedidoLogin pedido, OrigemDoAcesso origem, CancellationToken ct);
    Task<UsuarioLogado> EuAsync(CancellationToken ct);

    /// <summary>Encerra no servidor a sessão que pediu (`versao` é a do token dela).</summary>
    Task SairAsync(int versao, string? ip, CancellationToken ct);

    /// <summary>A própria pessoa troca a senha. Toda sessão dela cai, inclusive a que pediu.</summary>
    Task TrocarSenhaAsync(TrocaDeSenha troca, string? ip, CancellationToken ct);
}

public interface IServicoEquipe
{
    Task<IReadOnlyList<MembroEquipe>> ListarAsync(CancellationToken ct);
    Task<MembroEquipe> ObterAsync(long id, CancellationToken ct);
    Task<MembroEquipe> CriarAsync(NovoMembro novo, CancellationToken ct);
    Task<MembroEquipe> MudarPapelAsync(long id, NovoPapel novo, CancellationToken ct);
    Task<ConviteGerado> ConvidarAsync(NovoConvite novo, CancellationToken ct);
    Task<ConviteGerado> RenovarConviteAsync(long id, CancellationToken ct);
    Task<MembroEquipe> AlterarAtivoAsync(long id, AlteracaoAtivo alteracao, CancellationToken ct);
    Task<PermissoesDoMembro> PermissoesAsync(long id, CancellationToken ct);
    Task<PermissoesDoMembro> AlterarPermissaoAsync(long id, AlteracaoPermissao alteracao, CancellationToken ct);
}

/// <summary>O lado ANÔNIMO do convite: quem recebeu o link vê de onde veio e escolhe a senha.</summary>
public interface IServicoConvite
{
    Task<ConviteParaAceitar> ObterAsync(string token, CancellationToken ct);
    Task AceitarAsync(string token, AceiteConvite aceite, string? ip, CancellationToken ct);
}

/// <summary>Nova senha para quem esqueceu: o dono gera o link (ou o operador, para um dono); a pessoa o usa sem login.</summary>
public interface IServicoNovaSenha
{
    Task<LinkNovaSenhaGerado> GerarAsync(long usuarioId, string? ip, string? navegador, CancellationToken ct);
    Task<ConviteDoOperador> GerarParaDonoAsync(long clinicaId, long usuarioId, string? ip, string? navegador, CancellationToken ct);
    Task<NovaSenhaParaCriar> ObterAsync(string? token, CancellationToken ct);
    Task UsarAsync(string? token, string? senha, string? ip, string? navegador, CancellationToken ct);
}

public interface IServicoClinica
{
    Task<DadosClinica> ObterAsync(CancellationToken ct);
    Task<DadosClinica> AlterarAsync(AlteracaoClinica alteracao, CancellationToken ct);
    Task<OnboardingDto> OnboardingAsync(CancellationToken ct);
}

/// <summary>O modelo da clínica do token: conferir o que ele traz e aplicar as escolhas do dono.</summary>
public interface IServicoImplantacao
{
    /// <summary>Sem `tipo`, confere o que está salvo na clínica.</summary>
    Task<ConferenciaDoModelo> ConferirModeloAsync(string? tipo, IReadOnlyList<string>? areas, CancellationToken ct);
    Task<ModeloAplicado> AplicarModeloAsync(AplicacaoDoModelo pedido, CancellationToken ct);
}

public interface IServicoCadastro
{
    Task<ClinicaCriada> CriarClinicaAsync(NovaClinica nova, string? ip, CancellationToken ct);

    /// <summary>Só o operador do CareIn: liga ou desliga o WhatsApp oficial da clínica. Clínica que
    /// não existe = `NaoEncontradoException`.</summary>
    Task<WhatsappOficialDaClinica> AlterarWhatsappOficialAsync(
        long clinicaId, bool liberado, string? ip, CancellationToken ct);

    /// <summary>Só o operador: muda o teto de números de WhatsApp. Abaixo do que a clínica já usa é
    /// recusado (não some número de ninguém), também ao voltar para o teto do plano.</summary>
    Task<LimiteConexoesDaClinica> AlterarLimiteConexoesAsync(
        long clinicaId, AlteracaoLimiteConexoes alteracao, string? ip, CancellationToken ct);
}

public interface IServicoTrilha
{
    Task<IReadOnlyList<EventoTrilha>> RecentesAsync(int quantidade, CancellationToken ct);
}

/// <summary>O histórico de acessos da clínica (`VerTrilha`): cada login e cada tentativa recusada.</summary>
public interface IServicoAcessos
{
    Task<HistoricoDeAcessos> HistoricoAsync(long? usuarioId, int pagina, int? versaoAtual, CancellationToken ct);
}

/// <summary>Quem muda o acesso de alguém avisa aqui, DEPOIS de gravar, para a mudança valer na hora.</summary>
public interface IEsquecerSessao
{
    /// <summary>A guarda em memória da Api relê a pessoa na próxima requisição; a sessão continua.</summary>
    void Esquecer(long usuarioId);

    /// <summary>A sessão acabou: além de esquecer, corta as conexões ao vivo da pessoa abertas com
    /// versão menor que `versaoAtual`.</summary>
    void Encerrar(long usuarioId, int versaoAtual);
}

/// <summary>Profissionais, especialidades e tipos de consulta (Fase 2, bloco 2). Ler é de toda a
/// equipe (a agenda precisa); alterar é `GerenciarCadastros`, conferido na rota.</summary>
public interface IServicoCadastrosClinicos
{
    Task<IReadOnlyList<EspecialidadeDto>> EspecialidadesAsync(bool incluirInativas, CancellationToken ct);
    Task<EspecialidadeDto> CriarEspecialidadeAsync(NovaEspecialidade nova, CancellationToken ct);
    Task<EspecialidadeDto> AlterarEspecialidadeAsync(long id, AlteracaoEspecialidade alteracao, CancellationToken ct);

    Task<IReadOnlyList<ProfissionalDto>> ProfissionaisAsync(bool incluirInativos, CancellationToken ct);
    Task<ProfissionalDto> ProfissionalAsync(long id, CancellationToken ct);
    Task<ProfissionalDto> CriarProfissionalAsync(NovoProfissional novo, CancellationToken ct);
    Task<ProfissionalDto> AlterarProfissionalAsync(long id, AlteracaoProfissional alteracao, CancellationToken ct);
    Task<OpcoesProfissionalDto> OpcoesProfissionalAsync(CancellationToken ct);
    Task<ProfissionalDesativadoDto> DesativarProfissionalAsync(long id, DesativacaoProfissional pedido, CancellationToken ct);

    Task<IReadOnlyList<TipoConsultaDto>> TiposConsultaAsync(bool incluirInativos, CancellationToken ct);
    Task<TipoConsultaDto> CriarTipoConsultaAsync(NovoTipoConsulta novo, CancellationToken ct);
    Task<TipoConsultaDto> AlterarTipoConsultaAsync(long id, AlteracaoTipoConsulta alteracao, CancellationToken ct);
}

/// <summary>Grade semanal, exceções de um dia, bloqueios e feriados (Fase 2, bloco 3). Ler é
/// `VerAgenda`; alterar é `GerenciarGrade`, conferido na rota.</summary>
public interface IServicoGrade
{
    Task<GradeDto> GradeAsync(long profissionalId, CancellationToken ct);
    Task<GradeDto> AlterarGradeAsync(long profissionalId, AlteracaoGrade alteracao, CancellationToken ct);
    Task<GradeDto> SimularGradeAsync(long profissionalId, AlteracaoGrade alteracao, CancellationToken ct);
    Task<QuemAtendeHojeDto> QuemAtendeHojeAsync(CancellationToken ct);

    Task<IReadOnlyList<ExcecaoDto>> ExcecoesAsync(long profissionalId, string? de, string? ate, CancellationToken ct);
    Task<ExcecaoDto> DefinirExcecaoAsync(long profissionalId, string data, DefinicaoExcecao definicao, CancellationToken ct);
    Task RemoverExcecaoAsync(long profissionalId, string data, CancellationToken ct);

    Task<IReadOnlyList<BloqueioDto>> BloqueiosAsync(long? profissionalId, CancellationToken ct);
    Task<BloqueioDto> CriarBloqueioAsync(NovoBloqueio novo, CancellationToken ct);
    Task RemoverBloqueioAsync(long id, CancellationToken ct);

    Task<IReadOnlyList<FeriadoDto>> FeriadosAsync(int? ano, CancellationToken ct);
    Task<FeriadoDto> CriarFeriadoAsync(NovoFeriado novo, CancellationToken ct);
    Task<IReadOnlyList<FeriadoDto>> ImportarFeriadosAsync(int ano, CancellationToken ct);
    Task RemoverFeriadoAsync(long id, CancellationToken ct);

    Task<SemanaSugerida> SemanaSugeridaAsync(CancellationToken ct);
    Task<SemanaAplicada> AplicarSemanaAsync(AplicacaoDaSemana semana, CancellationToken ct);

    Task<DisponibilidadeDoDia> DisponibilidadeAsync(long profissionalId, string data, CancellationToken ct);
}

/// <summary>O motor de slots exposto (Fase 2, bloco 4): oferta de horários e conferência de um
/// horário pedido. Só leitura, `VerAgenda`.</summary>
public interface IServicoHorarios
{
    /// <summary>`tipoConsultaId` dá a duração; sem ele, vale a padrão do profissional. No máximo 31 dias.</summary>
    Task<OfertaDeHorarios> HorariosAsync(long profissionalId, long? tipoConsultaId, string de, string? ate, CancellationToken ct,
        long? especialidadeId = null);

    /// <summary>`inicio` em hora local (AAAA-MM-DDTHH:mm).</summary>
    Task<ConferenciaDeHorario> ConferirAsync(long profissionalId, long? tipoConsultaId, string inicio, CancellationToken ct,
        long? especialidadeId = null);
}

/// <summary>Reserva e ciclo de vida da consulta (Fase 2, bloco 5). Ler é `VerAgenda`; marcar, remarcar
/// e mudar estado é `Agendar`; forçar encaixe pede também `ForcarEncaixe`.</summary>
public interface IServicoPacientes
{
    Task<IReadOnlyList<PacienteResumo>> BuscarAsync(string? busca, bool incluirInativos, CancellationToken ct, string? filtro = null);
    Task<PacienteDetalhe> ObterAsync(long id, CancellationToken ct);
    Task<PacienteDto> CriarAsync(DadosPaciente dados, CancellationToken ct);
    Task<PacienteDto> AlterarAsync(long id, DadosPaciente dados, CancellationToken ct);
}

public interface IServicoConsultas
{
    Task<IReadOnlyList<ConsultaDto>> ListarAsync(string de, string? ate, long? profissionalId, CancellationToken ct);
    Task<ConsultaDetalhe> ObterAsync(long id, CancellationToken ct);
    Task<ConsultaDto> MarcarAsync(NovaConsulta nova, CancellationToken ct);
    Task<ConsultaDto> RemarcarAsync(long id, Remarcacao remarcacao, CancellationToken ct);
    Task<ConsultaDto> MudarEstadoAsync(long id, MudancaDeEstado mudanca, CancellationToken ct);
    Task<ConsultaDto> IndicarRetornoAsync(long id, IndicacaoDeRetorno indicacao, CancellationToken ct);

    /// <summary>Fase 4: o paciente chegou (só no dia da consulta) → `aguardando`.</summary>
    Task<ConsultaDto> CheckInAsync(long id, CancellationToken ct);
    /// <summary>Chegada marcada por engano: volta ao estado de antes.</summary>
    Task<ConsultaDto> DesfazerCheckInAsync(long id, CancellationToken ct);
    /// <summary>Chama da sala de espera → `em_atendimento`. Quem agenda ou o profissional da consulta.</summary>
    Task<ConsultaDto> ChamarAsync(long id, CancellationToken ct);
    /// <summary>Encerra quem está em atendimento com o mesmo profissional e chama este, numa transação.</summary>
    Task<ConsultaDto> EncerrarEChamarAsync(long id, CancellationToken ct);
    /// <summary>Fim do atendimento → `atendida`. Quem agenda ou o profissional da consulta.</summary>
    Task<ConsultaDto> FinalizarAsync(long id, CancellationToken ct);
}

/// <summary>A sala de espera do dia (Fase 4, bloco 1).</summary>
/// <summary>`Conversas` = esperando resposta; `Sala` = na sala esperando ser chamado (hoje). Nulo = sem o gesto.</summary>
public sealed record ContadoresDoMenuDto(int? Conversas, int? Sala);

public interface IServicoContadoresDoMenu
{
    Task<ContadoresDoMenuDto> ObterAsync(CancellationToken ct);
}

public interface IServicoSalaDeEspera
{
    Task<SalaDeEsperaDto> ObterAsync(long? profissionalId, CancellationToken ct);
}

/// <summary>O portal público `/agendar/&lt;slug&gt;` (Fase 3). Sem login: a clínica vem do slug.</summary>
public interface IServicoPortal
{
    Task<PortalDaClinica> ObterAsync(string slug, CancellationToken ct);
    Task<HorariosPortal> HorariosAsync(string slug, string de, string? ate, long? profissionalId, long? especialidadeId, CancellationToken ct);
    Task<MarcacaoPortal> MarcarAsync(string slug, PedidoPortal pedido, CancellationToken ct);
    Task<RemarcacaoPortal> LerRemarcacaoAsync(string slug, TokenRemarcacao t, CancellationToken ct);
    Task<MarcacaoPortal> RemarcarAsync(string slug, PedidoRemarcacaoPortal pedido, CancellationToken ct);
}

/// <summary>A configuração dos lembretes da clínica (Fase 3). O envio é do `ProcessadorLembretes`.</summary>
public interface IServicoLembretes
{
    Task<ConfiguracaoLembretesDto> ObterAsync(CancellationToken ct);
    Task<ConfiguracaoLembretesDto> AlterarAsync(AlteracaoLembretes alteracao, CancellationToken ct);
}

/// <summary>A lista de espera (Fase 3, bloco 4): o que a recepção vê e faz. A oferta automática é da
/// rodada (`ProcessadorListaEspera`).</summary>
public interface IServicoListaEspera
{
    Task<ListaEsperaDto> ListarAsync(CancellationToken ct);
    Task<EntradaListaDto> IncluirAsync(NovaEntradaLista nova, CancellationToken ct);
    Task RetirarAsync(long id, CancellationToken ct);
    Task<VagaDto> OfertarAsync(long vagaId, OfertaManual oferta, CancellationToken ct);
    Task<VagaDaConsultaDto> VagaDaConsultaAsync(long consultaId, CancellationToken ct);
    Task<ConfiguracaoListaEsperaDto> ObterConfiguracaoAsync(CancellationToken ct);
    Task<ConfiguracaoListaEsperaDto> AlterarConfiguracaoAsync(AlteracaoListaEspera alteracao, CancellationToken ct);
}

/// <summary>O painel da recepção (Fase 3, bloco 5): a fila do dia e as métricas do piloto.</summary>
public interface IServicoPainel
{
    Task<FilaDoDiaDto> FilaDoDiaAsync(string? data, string? escopo, CancellationToken ct);
    Task<MetricasDto> MetricasAsync(string? de, string? ate, CancellationToken ct);
}

/// <summary>Os painéis de TV da clínica (Fase 4, bloco 2): só quem configura a clínica cria e revoga.</summary>
public interface IServicoPaineisTv
{
    Task<IReadOnlyList<PainelTvDto>> ListarAsync(CancellationToken ct);
    Task<PainelTvCriado> CriarAsync(NovoPainelTv novo, CancellationToken ct);

    /// <summary>Os endereços dos painéis ligados, para quem vê a sala abrir a TV.</summary>
    Task<IReadOnlyList<LinkTvDto>> LinksAsync(CancellationToken ct);
    Task RevogarAsync(long id, CancellationToken ct);
}

/// <summary>A tela da TV, sem login: só com o token do painel.</summary>
public interface IServicoTv
{
    Task<TelaTvDto?> ChamadasAsync(string? token, CancellationToken ct);

    /// <summary>O painel ligado deste token, ou null (desconhecido, revogado ou clínica inativa).
    /// Usado pelo canal ao vivo da TV para decidir o grupo.</summary>
    Task<PainelTvLigado?> PainelDoTokenAsync(string? token, CancellationToken ct);
}

/// <summary>Documentos legais (Fase 4, bloco 4): o operador publica; cada pessoa aceita o que lhe cabe.</summary>
public interface IServicoLegal
{
    Task<DocumentoLegalDto> PublicarAsync(NovoDocumentoLegal novo, CancellationToken ct);
    /// <summary>Só o operador: todas as versões publicadas, com quem já aceitou e quantos faltam.</summary>
    Task<IReadOnlyList<DocumentoPublicado>> PublicadosAsync(CancellationToken ct);
    Task<DocumentoLegalDto> PublicadoAsync(long id, CancellationToken ct);
    Task<DocumentoLegalDto> AtualAsync(string tipo, CancellationToken ct);
    Task<PendenciasLegais> PendenciasAsync(CancellationToken ct);
    Task AceitarAsync(AceiteDeDocumentos aceite, string? ip, CancellationToken ct);
    Task<IReadOnlyList<AceiteLegalDto>> AceitesDaClinicaAsync(CancellationToken ct);
}

/// <summary>Os direitos do titular e o consentimento para mensagem, do lado da clínica.</summary>
public interface IServicoPrivacidade
{
    Task<PrivacidadePaciente> PacienteAsync(long pacienteId, CancellationToken ct);
    Task<ExportacaoPaciente> ExportarAsync(long pacienteId, CancellationToken ct);
    Task AnonimizarAsync(long pacienteId, CancellationToken ct);
    Task AutorizarLembretesAsync(long pacienteId, NovaAutorizacaoLembrete autorizacao, CancellationToken ct);
    Task<IReadOnlyList<SolicitacaoTitularDto>> SolicitacoesAsync(string? estado, CancellationToken ct);
    Task<SolicitacaoTitularDto> RegistrarAsync(NovaSolicitacaoTitular nova, CancellationToken ct);
    Task<PrazoSolicitacaoDto> PrazoNovaSolicitacaoAsync(CancellationToken ct);
    Task<SolicitacaoTitularDto> ConcluirAsync(long id, ConclusaoSolicitacao conclusao, CancellationToken ct);
    Task<EncarregadoDto> EncarregadoAsync(CancellationToken ct);
    Task<EncarregadoDto> AlterarEncarregadoAsync(EncarregadoDto encarregado, CancellationToken ct);
}
