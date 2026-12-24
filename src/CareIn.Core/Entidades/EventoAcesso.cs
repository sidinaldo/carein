namespace CareIn.Core.Entidades;

/// <summary>===================== A TRILHA DE ACESSO =====================
///
/// Quem fez o quê, em qual clínica, quando. Nasce na Fase 0 porque o prontuário da Fase 4 depende
/// dela (LGPD e CFM pedem saber quem abriu cada ficha) — e trilha que começa depois tem buraco.
///
/// ⚠️ SÓ INSERE. O `CareInDbContext` recusa alterar ou apagar um evento.
/// ======================================================================</summary>
public class EventoAcesso : IPertenceAClinica
{
    public long Id { get; set; }
    public long ClinicaId { get; set; }

    /// <summary>Quem fez. Nulo quando não há pessoa (sistema, ou e-mail sem conta).</summary>
    public long? UsuarioId { get; set; }

    /// <summary>Ver <see cref="AcoesTrilha"/>.</summary>
    public string Acao { get; set; } = null!;

    /// <summary>Sobre o quê, livre e curto: "usuario:42". Nunca dado clínico nem senha.</summary>
    public string? Alvo { get; set; }

    public string? Ip { get; set; }
    public DateTime Quando { get; set; }
}

public static class AcoesTrilha
{
    public const string LoginOk = "login_ok";
    public const string LoginFalhou = "login_falhou";
    public const string LoginBloqueado = "login_bloqueado";
    public const string SessaoSubstituida = "sessao_substituida";
    public const string Logout = "logout";
    public const string SenhaTrocada = "senha_trocada";
    public const string SenhaTrocaRecusada = "senha_troca_recusada";
    public const string LinkNovaSenhaGerado = "link_nova_senha_gerado";
    public const string LinkNovaSenhaUsado = "link_nova_senha_usado";
    public const string ClinicaCriada = "clinica_criada";
    public const string UsuarioCriado = "usuario_criado";
    public const string PapelAlterado = "papel_alterado";
    public const string WhatsappOficialAlterado = "whatsapp_oficial_alterado";
    public const string LimiteConexoesAlterado = "limite_conexoes_alterado";
    public const string ConexaoCriada = "conexao_criada";
    public const string ConexaoRemovida = "conexao_removida";
    public const string ConexaoCredenciais = "conexao_credenciais";
    public const string OptOutIncluido = "opt_out_incluido";
    public const string OptOutRemovido = "opt_out_removido";
    public const string ModeloSubmetido = "modelo_submetido";
    public const string ModeloTestado = "modelo_testado";
    public const string ModeloExcluido = "modelo_excluido";
    public const string MidiaBaixada = "midia_baixada";
    public const string ConviteCriado = "convite_criado";
    public const string ConviteAceito = "convite_aceito";
    public const string UsuarioDesativado = "usuario_desativado";
    public const string UsuarioReativado = "usuario_reativado";
    public const string PermissaoAlterada = "permissao_alterada";
    public const string ClinicaAlterada = "clinica_alterada";
    public const string ProfissionalCriado = "profissional_criado";
    public const string ProfissionalAlterado = "profissional_alterado";
    public const string EspecialidadeCriada = "especialidade_criada";
    public const string EspecialidadeAlterada = "especialidade_alterada";
    public const string TipoConsultaCriado = "tipo_consulta_criado";
    public const string TipoConsultaAlterado = "tipo_consulta_alterado";
    public const string GradeAlterada = "grade_alterada";
    public const string ExcecaoGradeAlterada = "excecao_grade_alterada";
    public const string ExcecaoGradeRemovida = "excecao_grade_removida";
    public const string BloqueioCriado = "bloqueio_criado";
    public const string BloqueioRemovido = "bloqueio_removido";
    public const string FeriadoCriado = "feriado_criado";
    public const string FeriadoRemovido = "feriado_removido";
    public const string ConsultaMarcada = "consulta_marcada";
    public const string ConsultaMarcadaPeloPortal = "consulta_marcada_portal";
    public const string PedidoDoPortalAprovado = "pedido_portal_aprovado";
    public const string PedidoDoPortalRecusado = "pedido_portal_recusado";
    public const string LembretesAlterados = "lembretes_alterados";
    public const string ListaEsperaAlterada = "lista_espera_alterada";
    public const string ListaEsperaEntrou = "lista_espera_entrou";
    public const string ListaEsperaSaiu = "lista_espera_saiu";
    public const string VagaOfertadaManual = "vaga_ofertada_manual";
    public const string ConsultaMarcadaPelaLista = "consulta_marcada_lista";
    public const string EncaixeForcado = "encaixe_forcado";
    public const string ConsultaRemarcada = "consulta_remarcada";
    public const string ConsultaEstadoAlterado = "consulta_estado_alterado";
    public const string RetornoIndicado = "retorno_indicado";
    public const string CheckIn = "consulta_check_in";
    public const string CheckInDesfeito = "consulta_check_in_desfeito";
    public const string PacienteChamado = "consulta_paciente_chamado";
    public const string AtendimentoFinalizado = "consulta_atendimento_finalizado";
    public const string PainelTvCriado = "painel_tv_criado";
    public const string PainelTvRevogado = "painel_tv_revogado";
    public const string DocumentoLegalAceito = "documento_legal_aceito";
    public const string SolicitacaoTitularRegistrada = "solicitacao_titular_registrada";
    public const string SolicitacaoTitularConcluida = "solicitacao_titular_concluida";
    public const string PacienteExportado = "paciente_exportado";
    public const string PacienteAnonimizado = "paciente_anonimizado";
    public const string ClinicaBloqueada = "clinica_bloqueada";
    public const string ProntuarioLido = "prontuario_lido";
    public const string ProntuarioAssinado = "prontuario_assinado";
    public const string ProntuarioAdendo = "prontuario_adendo";
    public const string ProntuarioDocumentoEnviado = "prontuario_documento_enviado";
    public const string ProntuarioDocumentoBaixado = "prontuario_documento_baixado";
    public const string ProntuarioExportado = "prontuario_exportado";
    public const string ModeloAnamneseAlterado = "modelo_anamnese_alterado";
    public const string ClinicaDesbloqueada = "clinica_desbloqueada";
    public const string ConviteReenviadoPeloOperador = "convite_reenviado_operador";
    public const string EncarregadoAlterado = "encarregado_alterado";
    public const string PacienteCriado = "paciente_criado";
    public const string PacienteAlterado = "paciente_alterado";
    public const string PlanoDaClinicaAlterado = "plano_alterado";
    public const string CobrancaCriada = "cobranca_criada";
    public const string CobrancaPaga = "cobranca_paga";
    public const string CobrancaRecusada = "cobranca_recusada";
    public const string CobrancaValorAlterado = "cobranca_valor_alterado";
    public const string CobrancaEstornada = "cobranca_estornada";
    public const string PlanoCancelado = "plano_cancelado";
    public const string RenovacaoCancelada = "renovacao_cancelada";
    public const string PeriodicidadeAgendada = "periodicidade_agendada";
    public const string CreditoGerado = "credito_gerado";
    public const string CreditoAplicado = "credito_aplicado";
    public const string PlanoAgendado = "plano_agendado";
    public const string PlanoAgendadoDesfeito = "plano_agendado_desfeito";
    public const string DescontoConcedido = "desconto_concedido";
    public const string DescontoEncerrado = "desconto_encerrado";
    public const string DescontoAplicado = "desconto_aplicado";
    public const string DemonstracaoAlterada = "demonstracao_alterada";
    public const string PlanoPedido = "plano_pedido";
    public const string PedidoDePlanoCancelado = "pedido_plano_cancelado";
    public const string ModeloDeClinicaAplicado = "modelo_clinica_aplicado";
    public const string ConsultaDeTesteMarcada = "consulta_teste_marcada";
    public const string ConsultaDeTesteApagada = "consulta_teste_apagada";
    public const string ContatosImportados = "contatos_importados";
    public const string ImportacaoDesfeita = "contatos_importacao_desfeita";
    public const string AgendaImportada = "agenda_importada";
    public const string AgendaImportadaLiberada = "agenda_importada_liberada";
    public const string AgendaImportadaDesfeita = "agenda_importada_desfeita";
    public const string LembreteAutorizado = "lembrete_autorizado";
    public const string PedidoDePlanoRecusado = "pedido_plano_recusado";
}
