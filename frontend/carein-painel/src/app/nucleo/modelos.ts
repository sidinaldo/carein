/** Os contratos da API, espelhando os DTOs do servidor (`CareIn.Core`). A tela só desenha o que
 *  chega daqui: regra de negócio fica no backend. */

export type Papel = 'dono' | 'medico' | 'recepcionista';

export interface ClinicaResumo {
  id: number;
  nome: string;
  slug: string;
  fusoHorario: string;
  whatsappOficialLiberado: boolean;
}

export interface UsuarioLogado {
  id: number;
  nome: string;
  email: string;
  papel: Papel | string;
  clinica: ClinicaResumo;
  /** Os gestos que a pessoa pode (papel + exceções), decididos pelo servidor. */
  permissoes?: string[];
}

// ---------------------------------------------------------------- equipe e clínica
export type Gesto =
  | 'configurar_clinica' | 'gerenciar_equipe' | 'ver_trilha' | 'gerenciar_conexoes' | 'gerenciar_modelos'
  | 'atender_conversas' | 'gerenciar_cadastros' | 'gerenciar_grade' | 'ver_agenda' | 'agendar'
  | 'forcar_encaixe' | 'ver_pacientes' | 'gerenciar_pacientes' | 'ler_prontuario' | 'escrever_prontuario';

export interface LinkNovaSenhaGerado { usuarioId: number; token: string; expiraEm: string; }
export interface NovaSenhaParaCriar { nome: string; email: string; clinica: string; }

/** Uma linha do histórico de acessos. `texto` vem pronto do servidor; `fimEm` = quando a sessão acabou. */
export interface Acesso {
  id: string;
  usuarioId: number;
  pessoa: string;
  quando: string;
  navegador: string | null;
  ip: string | null;
  situacao: string;
  texto: string;
  fimEm: string | null;
  estaSessao: boolean;
}
export interface PessoaDoHistorico { id: number; nome: string; }
export interface HistoricoDeAcessos { acessos: Acesso[]; temMais: boolean; pessoas: PessoaDoHistorico[]; }

export interface MembroEquipe {
  id: number;
  nome: string;
  email: string;
  papel: string;
  ativo: boolean;
  ultimoAcessoEm: string | null;
  situacao: 'ativo' | 'inativo' | 'convite_pendente' | 'convite_expirado';
  conviteExpiraEm: string | null;
}

/** Um papel e os gestos que ele tem por padrão (nomes da API), da mesma tabela das rotas. */
export interface PapelExplicado { papel: string; pode: string[]; }

export interface ConviteGerado { usuarioId: number; token: string; expiraEm: string; }
export interface ConviteParaAceitar { nome: string; email: string; clinica: string; papel: string; }

export interface GestoDaPessoa { permissao: Gesto | string; doPapel: boolean; efetiva: boolean; excecao: boolean | null; }
export interface PermissoesDoMembro { usuarioId: number; papel: string; editavel: boolean; gestos: GestoDaPessoa[]; }

export interface DadosClinica {
  id: number; nome: string; slug: string; fusoHorario: string;
  telefone: string | null; emailContato: string | null; endereco: string | null;
  antecedenciaMinimaMinutos: number;
  portalAtivo: boolean; portalExigeAprovacao: boolean; portalDiasAFrente: number;
  /** Ligada: o próximo só é chamado depois de encerrar o atendimento anterior do mesmo profissional. */
  travaChamada: boolean;
  /** O tipo da clínica, para ler; muda na tela Modelo da clínica. Nulo = ainda não escolhido. */
  tipoNome?: string | null;
}
/** `nome` é o curto; `opcional` não segura a conclusão. */
export interface PassoOnboarding { codigo: string; titulo: string; feito: boolean; nome?: string; opcional?: boolean; pendencia?: string | null; }
export interface Onboarding { passos: PassoOnboarding[]; concluido: boolean; }

export interface RespostaToken {
  token: string;
  expiraEm: string;
  usuario: UsuarioLogado;
}

// ---------------------------------------------------------------- WhatsApp
export type CanalWhatsapp = 'evolution' | 'cloud_api';

export interface SituacaoMeta {
  qualidade: string;
  qualidadeTom: string;
  limite: string;
  conta: string;
  contaTom: string;
  motivo: string | null;
  atualizadaEm: string | null;
  /** Aviso CRÍTICO da Meta ainda não lido (título pronto do servidor). */
  alerta: string | null;
}

export interface Conexao {
  id: number;
  nome: string;
  canal: CanalWhatsapp;
  status: string;
  numero: string | null;
  numeroAnterior: string | null;
  perfilNome: string | null;
  perfilFotoUrl: string | null;
  conectadoEm: string | null;
  desconectadoEm: string | null;
  conversas: number;
  podeRemover: boolean;
  motivoNaoRemove: string | null;
  phoneNumberId: string | null;
  wabaId: string | null;
  tokenConfigurado: boolean;
  appSecretConfigurado: boolean;
  verifyToken: string | null;
  webhookVerificadoEm: string | null;
  viaMeta: boolean;
  /** Oficial com a chave do operador desligada: recebe e não envia. */
  soRecebe: boolean;
  meta: SituacaoMeta | null;
  coexistencia: boolean;
  importacao: string | null;
  /** O provedor recusou ESTE número na última conferência. Fica gravado no servidor. */
  problema?: string | null;
  situacao?: SituacaoNumero | null;
}
/** A situação do número, da fonte única do servidor. `verificadaEm`: a última conferência no provedor. */
export interface SituacaoNumero { codigo: string; tom: string; texto: string; explicacao: string | null; envia: boolean; verificadaEm: string | null; }
/** O estado efetivo de um envio automático: a frase, a versão curta do menu, a causa e onde corrige. */
export interface SituacaoEnvio {
  codigo: string; tom: string; texto: string; curto: string; causa: string | null; acao: string | null; rota: string | null;
}

export interface CadastroMeta {
  appId: string;
  configId: string;
  versao: string;
  podeConectar: boolean;
  coexistencia: boolean;
}

export interface Conexoes {
  itens: Conexao[];
  /** A chave do operador: desligada, o oficial não é oferecido na criação. */
  oficialLiberado: boolean;
  templatesVisiveis: boolean;
  cadastroMeta: CadastroMeta | null;
  /** A frase do servidor quando há número oficial que só recebe. */
  avisoOficial: string | null;
  /** O teto de números da clínica (padrão 5; só o operador aumenta). */
  limite: number;
  emUso: number;
  podeAdicionar: boolean;
  /** false = o ambiente não tem a Evolution: o QR está desligado e a tela explica (não é erro). */
  qrConfigurado?: boolean;
}

export interface NovaConexao {
  nome: string;
  canal?: CanalWhatsapp;
  phoneNumberId?: string;
  wabaId?: string;
  accessToken?: string;
  appSecret?: string;
}

export interface ConexaoPelaMeta {
  nome: string;
  codigo: string;
  wabaId: string;
  phoneNumberId: string | null;
  coexistencia: boolean;
}

export interface StatusConexao { estado: string; conectado: boolean; }

export interface QrCode {
  base64: string | null;
  codigo: string | null;
  pairingCode: string | null;
  estado: string;
  conectado: boolean;
}

export interface TesteConexao {
  ok: boolean;
  numero: string | null;
  nomeVerificado: string | null;
  qualidade: string | null;
  webhookVerificado: boolean;
  problemas: string[];
}

export interface EventoConexao {
  id: number;
  em: string;
  titulo: string;
  detalhe: string | null;
  severidade: string;
  tom: string;
  lido: boolean;
}

// ---------------------------------------------------------------- conversas (bloco 5)
export interface ConversaResumo {
  id: number;
  conexaoId: number;
  conexaoNome: string;
  canal: CanalWhatsapp | string;
  telefone: string;
  telefoneFormatado: string;
  nomePerfil: string | null;
  ultimaMensagemEm: string;
  ultimaMensagemDirecao: 'entrada' | 'saida' | string | null;
  ultimaMensagemPrevia: string | null;
  naoLidas: number;
  aguardandoDesde: string | null;
  optOut: boolean;
  /** Os pacientes com este telefone (o elo é a chave do número). Vazio = ninguém cadastrado. */
  pacientes?: PacienteDaConversa[] | null;
}

/** `aguardando`/`aguardandoMaisAntiga` valem para TODAS as conversas (não só a página ou a busca). */
export interface PaginaConversas { itens: ConversaResumo[]; pagina: number; temMais: boolean; aguardando?: number; aguardandoMaisAntiga?: number | null; }

export interface JanelaWhatsapp { avisoEm: string | null; fechaEm: string | null; bloqueia: boolean; }

export interface ModeloParaConversa { id: number; nome: string; previa: string; }

/** O que dá para mandar AGORA, decidido pelo servidor. */
/** O anexo que dá para mandar agora, decidido pela API. `limiteFotoBytes` só no oficial (5 MB). */
export interface AnexoDaConversa {
  pode: boolean; motivo: string | null; limiteBytes: number; limiteFotoBytes: number | null; tetoLegenda: number; aceitos: string[];
}

export interface EnvioDaConversa {
  textoLivre: boolean;
  motivo: string | null;
  janela: JanelaWhatsapp | null;
  anexo?: AnexoDaConversa | null;
  modelos: ModeloParaConversa[];
}

export interface MidiaDaMensagem {
  tipo: string;
  nome: string | null;
  estado: 'anunciada' | 'pendente' | 'baixada' | 'recusada' | 'falhou' | 'apagada' | string;
  mime: string | null;
  tamanhoBytes: number | null;
  motivo: string | null;
  expiraEm: string | null;
  podeBaixar: boolean;
}

export interface MensagemDaConversa {
  id: number;
  direcao: 'entrada' | 'saida' | string;
  texto: string | null;
  quando: string;
  situacao: string;
  erro: string | null;
  origem: 'manual' | 'automatica' | string | null;
  enviadaPor: string | null;
  modelo: string | null;
  midia: MidiaDaMensagem | null;
  historico: boolean;
  editadaEm: string | null;
}

export interface ConversaAberta {
  conversa: ConversaResumo;
  envio: EnvioDaConversa;
  mensagens: MensagemDaConversa[];
  temAnteriores: boolean;
  /** Nulo para quem não vê a agenda; vazio quando o número não tem paciente cadastrado. */
  agenda?: AgendaNaConversa[] | null;
}

/** A próxima consulta de um paciente do número e o que dá para fazer dela, já decidido pela API. */
export interface AgendaNaConversa {
  pacienteId: number; nome: string; proxima: ProximaConsulta | null; naListaDeEspera: boolean;
  acoes: { confirmar: boolean; remarcar: boolean; marcar: boolean; listaDeEspera: boolean };
}
/** `inicio`/`fim` em hora local da clínica (yyyy-MM-ddTHH:mm). */
export interface ProximaConsulta { id: number; inicio: string; fim: string; profissionalNome: string; estado: string; encaixe: boolean; }

export interface ResultadoEnvio { mensagemId: number; resultado: 'enviada' | 'falhou' | 'incerta' | string; erro: string | null; }

// ---------------------------------------------------------------- templates (bloco 5)
export interface ModeloMensagem {
  id: number;
  nome: string;
  categoria: string;
  idioma: string;
  corpo: string;
  variaveis: string[];
  status: string;
  statusRotulo: string;
  statusTom: string;
  motivoRejeicao: string | null;
  qualidade: string | null;
  qualidadeTom: string | null;
  atualizadoEm: string;
  podeEditar: boolean;
  podeSubmeter: boolean;
  podeAtualizar: boolean;
  podeExcluir: boolean;
  usadoPor: string | null;
  /** "Lembrete da consulta" (o nome da Meta é lembrete_da_consulta). */
  titulo?: string | null;
  /** O texto como o paciente lê, com dados de exemplo: nunca {{1}} cru. */
  previa?: string | null;
}

export interface NumeroDaConta { conexaoId: number; nome: string; numero: string | null; }

export interface ContaDosModelos {
  wabaId: string;
  rotulo: string;
  numeros: NumeroDaConta[];
  semNumero: boolean;
  aviso: string | null;
  modelos: ModeloMensagem[];
}

export interface ModelosDaClinica { escolherConta: boolean; variaveisPermitidas: string[]; contas: ContaDosModelos[]; exemplos?: Record<string, string> | null; }

export interface NovoModelo { nome: string; corpo: string; idioma?: string | null; wabaId?: string | null; }

// ===================== Cadastros do núcleo clínico (Fase 2, bloco 2) =====================
export interface Especialidade { id: number; nome: string; ativa: boolean; }
export interface OpcoesProfissional { cores: string[]; duracoes: number[]; salas: string[]; }
export interface ProfissionalDesativado { profissional: Profissional; consultasMarcadas: number; }
export interface Profissional {
  id: number; nome: string; registro: string | null; duracaoPadraoMinutos: number; cor: string; ativo: boolean;
  usuarioId: number | null; usuarioNome: string | null; especialidades: { id: number; nome: string }[];
  /** Onde atende ("Sala 2"); nula = sem sala. */
  sala?: string | null;
}
export interface ProfissionalEdicao {
  nome: string; registro: string | null; duracaoPadraoMinutos: number; cor: string;
  especialidadeIds: number[]; usuarioId: number | null; ativo: boolean; sala?: string | null;
}
export interface TipoConsulta { id: number; nome: string; duracaoMinutos: number; precoReferencia: number | null; ativo: boolean; }

// ===================== Grade e bloqueios (Fase 2, bloco 3) — horas locais da clínica =====================
/** `especialidadeId` nulo = o turno vale para todas; `sala` nula = a do profissional. */
export interface TurnoSemanal { diaSemana: number; inicio: string; fim: string; especialidadeId?: number | null; sala?: string | null; }
/** Consulta marcada que uma mudança de grade, exceção, bloqueio ou feriado deixou fora do horário.
 *  NADA é cancelado sozinho: a lista é para a recepção remarcar. */
export interface ConsultaAfetada { id: number; profissionalNome: string; pacienteNome: string; inicio: string; motivo: string; }
export interface Grade { profissionalId: number; turnos: TurnoSemanal[]; consultasAfetadas?: ConsultaAfetada[] | null; }
export interface Horario { inicio: string; fim: string; }
/** Quem atende hoje: situação atende, folga, feriado ou bloqueado. */
export interface ProfissionalHoje { id: number; nome: string; cor: string; situacao: 'atende' | 'folga' | 'feriado' | 'bloqueado'; excecao: boolean;
  feriado: string | null; turnos: Horario[]; livre: Horario[]; sala: string | null; }
export interface QuemAtendeHoje { data: string; profissionais: ProfissionalHoje[]; }
export interface ExcecaoGrade { data: string; motivo: string | null; turnos: Horario[]; consultasAfetadas?: ConsultaAfetada[] | null; }
export interface Bloqueio {
  id: number; profissionalId: number | null; profissionalNome: string | null; tipo: string;
  inicio: string; fim: string; motivo: string | null; recorrencia: string; recorrenteAte: string | null;
  consultasAfetadas?: ConsultaAfetada[] | null;
}
export interface NovoBloqueio {
  profissionalId: number | null; tipo: string; inicio: string; fim: string; motivo: string | null;
  recorrencia: string; recorrenteAte: string | null;
}
export interface OfertaDeHorarios { profissionalId: number; duracaoMinutos: number; antecedenciaMinimaMinutos: number; dias: { data: string; horarios: Horario[] }[]; }
export interface Feriado { id: number; data: string; nome: string; consultasAfetadas?: ConsultaAfetada[] | null; }
export interface DisponibilidadeDoDia { data: string; feriado: boolean; nomeFeriado: string | null; excecao: boolean; turnos: Horario[]; livre: Horario[]; }

// ===================== Pacientes (Fase 2, bloco 6) =====================
/** Só cadastro: nada clínico (Fase 4). Telefone e CPF chegam formatados. */
export interface PacienteResumo {
  id: number; nome: string; telefone: string | null; dataNascimento: string | null; ativo: boolean;
  /** Contexto da lista: próxima consulta (hora local), quem atende, faltas e se vem hoje. */
  proxima?: string | null; proximaProfissional?: string | null; faltas?: number; hoje?: boolean;
}
export interface Paciente {
  id: number; nome: string; telefone: string | null; email: string | null; dataNascimento: string | null;
  cpf: string | null; observacao: string | null; ativo: boolean; criadoEm: string;
}
export interface ConsultaDoPaciente { id: number; inicio: string; profissionalNome: string; estado: string; encaixe: boolean; }
export interface ConversaDoPaciente { id: number; conexaoNome: string; ultimaMensagemEm: string; }
/** `conversas` nulo = quem pediu não atende conversas (o servidor nem conta que existem). */
export interface PacienteDetalhe { paciente: Paciente; consultas: ConsultaDoPaciente[]; conversas: ConversaDoPaciente[] | null; }
export interface DadosPaciente {
  nome: string; telefone: string | null; email: string | null; dataNascimento: string | null; cpf: string | null;
  observacao: string | null; ativo?: boolean | null;
}
export interface PacienteDaConversa { id: number; nome: string; }

// ===================== Consultas (Fase 2, blocos 5 e 7) — horas locais da clínica =====================
export type EstadoConsulta = 'agendada' | 'confirmada' | 'cancelada' | 'remarcada' | 'faltou' | 'atendida' | 'solicitada'
  | 'aguardando' | 'em_atendimento';
export interface Consulta {
  id: number; profissionalId: number; profissionalNome: string; profissionalCor: string;
  pacienteId: number; pacienteNome: string; pacienteTelefone: string | null;
  tipoConsultaId: number | null; tipoConsultaNome: string | null;
  inicio: string; fim: string; estado: EstadoConsulta | string; encaixe: boolean; observacao: string | null;
  origemId: number | null; origemInicio?: string | null; remarcadaParaId: number | null; retornoDeId: number | null; retornoAte: string | null;
  canal?: 'recepcao' | 'portal' | string;
  /** A consulta de teste da implantação: fora das métricas. */
  teste?: boolean;
}
export interface EventoConsulta { de: string | null; para: string; motivo: string | null; usuarioNome: string | null; quando: string; canal?: 'recepcao' | 'portal' | 'whatsapp'; }
/** O que quem vê pode fazer com a consulta agora (o servidor decide; o painel só desenha). */
export interface AcoesDaConsulta {
  aprovar: boolean; confirmar: boolean; chegou: boolean; chamar: boolean; desfazerChegada: boolean; encerrar: boolean;
  atendida: boolean; faltou: boolean; remarcar: boolean; cancelar: boolean; marcarDeNovo: boolean;
  /** Trava da chamada: o profissional ainda está com este paciente (nome curto). */
  chamadaTravadaPor?: string | null;
}
export interface ConsultaDetalhe {
  consulta: Consulta; historico: EventoConsulta[]; lembretes?: LembreteConsulta[] | null;
  acoes?: AcoesDaConsulta | null;
  /** A conversa de WhatsApp mais recente do paciente (só para quem atende conversas). */
  conversaId?: number | null;
}

// ===================== Lembretes D-1 e H-2 (Fase 3, bloco 2) =====================
export type TipoLembrete = 'd1' | 'h2';
export type EstadoLembrete = 'pendente' | 'enviando' | 'enviado' | 'descartado' | 'falhou' | 'incerto';
export interface LembreteConsulta { tipo: TipoLembrete; agendadoPara: string; estado: EstadoLembrete; motivo: string | null; tentativas: number; }
export interface ConexaoParaLembrete { id: number; nome: string; canal: string; conectada: boolean; situacao?: SituacaoNumero | null; }
export interface ModeloParaLembrete { id: number; conexaoId: number; nome: string; status: string; corpo: string; situacao?: string | null; tom?: string | null; titulo?: string | null; }
export interface AlteracaoLembretes {
  ativo: boolean; vesperaAtivo: boolean; duasHorasAtivo: boolean; conexaoId: number | null;
  modeloVesperaId: number | null; modeloDuasHorasId: number | null; janelaInicio: string; janelaFim: string;
}
export interface ConfiguracaoLembretes extends AlteracaoLembretes {
  conexoes: ConexaoParaLembrete[]; modelos: ModeloParaLembrete[]; avisos: string[]; situacao?: SituacaoEnvio | null;
}
export interface NovaConsulta {
  profissionalId: number; pacienteId: number | null; paciente: { nome: string; telefone: string | null } | null;
  tipoConsultaId: number | null; inicio: string; observacao: string | null; forcarEncaixe: boolean; retornoDeId: number | null;
  /** Especialidade escolhida na marcação: só os turnos dela (e os de "Todas") valem. */
  especialidadeId?: number | null;
}
export interface Remarcacao { inicio: string; profissionalId: number | null; tipoConsultaId: number | null; motivo: string | null; forcarEncaixe: boolean; }
/** O 409 de conflito de agenda: a frase e os motivos, para a tela oferecer "forçar encaixe" a quem pode. */
export interface ConflitoDeAgenda { motivo: string; descricao: string; com: Horario | null; }

// ===================== PORTAL PÚBLICO (Fase 3) =====================
export interface EspecialidadePortal { id: number; nome: string; }
export interface ProfissionalPortal { id: number; nome: string; especialidadeIds: number[]; }
export interface PortalDaClinica {
  nome: string; telefone: string | null; endereco: string | null; hoje: string; ate: string; exigeAprovacao: boolean;
  especialidades: EspecialidadePortal[]; profissionais: ProfissionalPortal[];
}
export interface HorarioPortal { profissionalId: number; inicio: string; }
export interface DiaPortal { data: string; horarios: HorarioPortal[]; }
export interface HorariosPortal { dias: DiaPortal[]; }
export interface PedidoPortal { profissionalId: number; inicio: string; nome: string; whatsapp: string; especialidadeId?: number | null; }
export interface MarcacaoPortal {
  clinica: string; profissional: string; data: string; hora: string; aguardaAprovacao: boolean;
  telefoneClinica: string | null; endereco: string | null;
}

// ===================== Remarcação pelo link do WhatsApp (Fase 3, bloco 3) =====================
export interface RemarcacaoPortal { profissionalId: number; profissional: string; data: string; hora: string; }

// ===================== LISTA DE ESPERA (Fase 3, bloco 4) =====================
export interface EntradaLista {
  id: number; posicao: number | null; pacienteId: number; paciente: string; telefone: string | null;
  profissionalId: number | null; profissional: string | null; especialidadeId: number | null; especialidade: string | null;
  dias: number[]; turno: string; estado: string; observacao: string | null; desde: string; consultaId: number | null;
}
export interface OfertaVaga {
  id: number; entradaId: number; paciente: string; estado: string; origem: string; prazo: string;
  motivo: string | null; quando: string; por: string | null;
}
export interface VagaLista {
  id: number; profissionalId: number; profissional: string; inicio: string; fim: string; estado: string;
  consultaId: number | null; ofertas: OfertaVaga[];
}
/** A vaga aberta pelo cancelamento de uma consulta e quem da fila combina com ela. */
export interface VagaDaConsulta { ativa: boolean; vaga: VagaLista | null; candidatos: EntradaLista[]; motivo: string | null; }
export interface ListaEspera { ativa: boolean; entradas: EntradaLista[]; vagas: VagaLista[]; }
export interface NovaEntradaLista {
  pacienteId: number; profissionalId: number | null; especialidadeId: number | null; dias: number[]; turno: string; observacao: string | null;
}
export interface AlteracaoListaEspera { ativo: boolean; prazoMinutos: number; conexaoId: number | null; modeloId: number | null; }
export interface ConfiguracaoListaEspera extends AlteracaoListaEspera {
  conexoes: ConexaoParaLembrete[]; modelos: ModeloParaLembrete[]; avisos: string[]; situacao?: SituacaoEnvio | null;
}

// ===================== PAINEL DA RECEPÇÃO (Fase 3, bloco 5) =====================
export interface ItemFilaDoDia {
  consultaId: number; inicio: string; fim: string; profissionalId: number; profissional: string; pacienteId: number;
  paciente: string; telefone: string | null; estado: string; situacao: string; detalhe: string | null; precisaAgir: boolean;
  /** A consulta já terminou (o fim é antes de agora). */
  passou?: boolean;
  /** A ação de um toque que o servidor libera ali mesmo; null = só abrir. */
  acao?: 'chegou' | 'chamar' | 'encerrar' | 'aprovar' | 'confirmar' | 'registrar' | null;
}
export type EscopoDaFila = 'minhas' | 'clinica';
export interface FilaDoDia {
  data: string; resumo: { situacao: string; quantidade: number }[]; itens: ItemFilaDoDia[];
  /** Só na fila de hoje: quem chegou ou foi chamado em outro dia e ninguém encerrou. */
  esquecidos?: ItemFilaDoDia[] | null;
  /** Só na fila de hoje, para quem agenda: as mais recentes de outros dias sem dizer se o paciente veio. */
  vencidas?: ItemFilaDoDia[] | null; totalVencidas?: number;
  /** O médico que atende alterna entre as suas e a clínica; nulo = sem alternância, a clínica inteira. */
  escopo?: EscopoDaFila | null;
}
export interface MetricasPainel {
  de: string; ate: string; consultas: number; confirmacoes: number; confirmacoesPeloPaciente: number; taxaDeConfirmacao: number | null;
  cancelamentos: number; cancelamentosPeloPaciente: number; remarcacoes: number; atendidas: number; faltas: number;
  taxaDeFalta: number | null; vagasAbertas: number; vagasReaproveitadas: number; lembretesEnviados: number; lembretesNaoSairam: number;
}

// ===================== SALA DE ESPERA (FASE 4, BLOCO 1) =====================
/** Uma consulta de hoje vista da recepção. Atraso, espera e cada botão vêm decididos do servidor. */
export interface ItemSalaDeEspera {
  consultaId: number; inicio: string; fim: string; profissionalId: number; profissional: string; cor: string;
  pacienteId: number; paciente: string; estado: string; chegouEm: string | null; chamadoEm: string | null;
  atrasoMinutos: number | null; esperaMinutos: number | null; podeCheckIn: boolean; podeDesfazerCheckIn: boolean; podeChamar: boolean; podeFinalizar: boolean;
  sala?: string | null;
  /** O profissional ainda está com este paciente (nome curto): o botão vira "Encerrar e chamar". */
  encerraAntes?: string | null;
  /** A clínica trava a chamada: só "Encerrar e chamar" vale enquanto o profissional está com `encerraAntes`. */
  chamadaTravada?: boolean;
  /** Na sala: chegou cedo e faltam X min para o horário (não é espera). */
  faltamMinutos?: number | null;
  /** Na sala: espera depois do horário (do horário, ou da chegada se chegou depois). */
  alemDoHorarioMinutos?: number | null;
  /** Na sala: chegou X min depois do horário. */
  chegouAtrasadoMinutos?: number | null;
  /** Em atendimento: desde a chamada. */
  emAtendimentoMinutos?: number | null;
  podeMarcarFalta?: boolean;
  podeVerFicha?: boolean;
  /** A conversa de WhatsApp mais recente do paciente (só para quem atende conversas). */
  conversaId?: number | null;
}
/** Atendimento de dia anterior que ficou aberto: a recepção vê e encerra (nada se encerra sozinho). */
export interface ItemSalaDeEsperaEsquecido {
  consultaId: number; data: string; inicio: string; profissional: string; paciente: string; estado: string; podeFinalizar: boolean;
}
export interface SalaDeEspera {
  data: string; agora: string; aChegar: ItemSalaDeEspera[]; naSala: ItemSalaDeEspera[]; emAtendimento: ItemSalaDeEspera[];
  atendidas: number; faltas: number;
  /** Os mais recentes (a lista tem teto); `totalEsquecidos` conta todos. */
  esquecidos?: ItemSalaDeEsperaEsquecido[]; totalEsquecidos?: number;
}

// ===================== PAINEL DE TV (FASE 4, BLOCO 2) =====================
export interface PainelTv { id: number; nome: string; criadoEm: string; ultimoAcessoEm: string | null; ativo: boolean; revogadoEm: string | null; }
/** Painel ligado e o token do endereço; nulo = painel antigo, o endereço aparece depois que a TV abrir. */
export interface LinkTv { id: number; nome: string; token: string | null; }
export interface PainelTvCriado { painel: PainelTv; token: string; }
export interface ChamadaTv { chave: string; paciente: string; profissional: string; hora: string; sala?: string | null; }
export interface TelaTv { clinica: string; agora: string; atual: ChamadaTv | null; anteriores: ChamadaTv[]; }

// ===================== LGPD MÍNIMA (FASE 4, BLOCO 4) =====================
export interface DocumentoLegal { id: number; tipo: string; versao: string; titulo: string; conteudo: string; publicadoEm: string; }
export interface PendenciasLegais { pendentes: DocumentoLegal[]; }
export interface AceiteLegal { usuario: string; papel: string; tipo: string; versao: string; aceitoEm: string; }
export interface Consentimento { acao: string; motivo: string | null; usuario: string | null; quando: string; }
export interface SolicitacaoTitular {
  id: number; pacienteId: number | null; nome: string; contato: string | null; tipo: string; estado: string; detalhe: string | null;
  resposta: string | null; recebidaEm: string; prazoEm: string; vencida: boolean; concluidaEm: string | null;
}
export interface PrivacidadePaciente {
  naoQuerMensagem: boolean; historico: Consentimento[]; solicitacoes: SolicitacaoTitular[]; podeAnonimizar: boolean; motivoNaoAnonimiza: string | null;
  autorizacaoLembrete: 'autorizado' | 'sem_autorizacao' | 'recusado'; origem: string | null;
}
export interface Encarregado { nome: string | null; contato: string | null; }
/** Até quando responder um pedido registrado agora (servidor, fuso da clínica: "aaaa-mm-dd hh:mm"). */
export interface PrazoSolicitacao { dias: number; responderAte: string; }

// ===================== OPERADOR SOFTIO (FASE 4, BLOCO 6) =====================
/** A clínica vista pelo operador: cliente, equipe, WhatsApp. Nada de paciente. Sem plano: os planos
 *  ainda não existem (a tela diz "sem plano definido"). */
export interface ClinicaDoOperador {
  id: number; nome: string; slug: string; bloqueada: boolean; bloqueadaEm: string | null; motivoBloqueio: string | null;
  criadaEm: string; usuarios: number; convitesPendentes: number; ultimoAcessoEm: string | null;
  /** `limite` e `oficialLiberado` são o que vale; os demais dizem se vem do plano ou de um ajuste nesta clínica. */
  whatsapp: {
    numeros: number; conectados: number; limite: number; oficialLiberado: boolean; alertasCriticos: number;
    limiteDoPlano: number; limiteProprio: boolean; oficialDoPlano: boolean; oficialAParte: boolean;
  };
  plano: PlanoDaClinicaResumo | null;
  /** O passo que falta (`etapa`) e o que pede atenção, decididos no servidor. */
  ativacao: { etapa: EtapaDeAtivacao | 'ativa'; paradaHaDias: number | null; primeiraMensagemEm: string | null; diasAteMensagem: number | null; atencao: AtencaoDaClinica[] };
  demonstracao: boolean;
  /** Nulo = clínica criada antes dos modelos. */
  tipoNome?: string | null;
  /** Onde a implantação parou (`passo` nulo = concluída). */
  implantacao?: { feitos: number; total: number; passo: string | null; paradaHaDias: number | null; passos: PassoOnboarding[]; texto: string } | null;
}
export type EtapaDeAtivacao = 'convite' | 'whatsapp' | 'mensagem';
export type AtencaoDaClinica = EtapaDeAtivacao | 'piloto_terminando' | 'piloto_encerrado';
export interface UsuarioDoOperador {
  id: number; nome: string; email: string; papel: string; ativo: boolean; convitePendente: boolean;
  conviteExpiraEm: string | null; ultimoAcessoEm: string | null;
}
export interface ConexaoDoOperador { id: number; nome: string; canal: string; status: string; statusEm: string | null; qualidade: string | null; }
export interface DetalheClinicaOperador {
  clinica: ClinicaDoOperador; fusoHorario: string; portalAtivo: boolean;
  usuarios: UsuarioDoOperador[]; conexoes: ConexaoDoOperador[]; metricas: MetricasPainel;
  ultimosEventosDoOperador: { quando: string; acao: string; detalhe: string | null }[];
  desconto?: DescontoDoOperador | null;
}
export interface DescontoDoOperador { percentual: number; total: number; restantes: number; motivo: string; criadoEm: string; texto: string; }
/** `planos` vem preenchida quando o plano da clínica não tem preço: o seletor é só para simular. */
export interface PreviaDeDesconto { linhas: string[]; planos: { id: number; nome: string; valorMensalCentavos: number }[]; planoSimuladoId: number | null; }
export interface NovoDesconto { percentual: number; cobrancas: number; motivo: string; }
export interface NovaClinica { nome: string; slug: string; fusoHorario: string; nomeDono: string; emailDono: string; tipo: string; areas: string[]; }
/** ---- implantação: o tipo de clínica e o modelo de cadastros dele (o catálogo é do servidor) ---- */
export interface OpcaoDeTipoDeClinica { tipo: string; nome: string; descricao: string; pedeAreas: boolean; ehArea: boolean; }
export interface PreviaDoModelo { especialidades: string[]; tiposConsulta: { nome: string; duracaoMinutos: number }[]; }
export type SituacaoNoModelo = 'nova' | 'ativa' | 'desativada';
export interface EspecialidadeNaConferencia { nome: string; situacao: SituacaoNoModelo; marcada: boolean; }
export interface TipoConsultaNaConferencia extends EspecialidadeNaConferencia { duracaoMinutos: number; duracaoSugerida: number; }
export interface ConferenciaDoModelo {
  tipoSalvo: string | null; areasSalvas: string[]; tipo: string | null; areas: string[]; opcoes: OpcaoDeTipoDeClinica[];
  especialidades: EspecialidadeNaConferencia[]; tiposConsulta: TipoConsultaNaConferencia[]; foraDoModelo: string[];
}
/** ---- implantação guiada (etapa 2) ---- */
export interface LimiteDeQuemAtende { plano: string | null; limite: number | null; ativos: number; }
export interface ProfissionalNoGuia { id: number; nome: string; temHorario: boolean; }
export interface ConsultaDeTeste { consultaId: number; inicio: string; profissionalNome: string; telefone: string | null; estado: string; lembrete: LembreteConsulta | null; }
export interface GuiaDaImplantacao {
  passos: PassoOnboarding[]; concluido: boolean; telefone: string | null; limite: LimiteDeQuemAtende; profissionais: ProfissionalNoGuia[];
  whatsapp: { conectado: boolean; numero: string | null; lembretes: SituacaoEnvio }; teste: ConsultaDeTeste | null;
  /** Nulo: clínica anterior à escolha do tipo, com consultas cadastradas à mão. */
  tipoNome?: string | null;
}
// ----- importar contatos (etapa 3)
export interface LinhaContato {
  nome: string | null; telefone: string | null; dataNascimento: string | null; cpf: string | null; email: string | null;
  /** sim, nao ou vazio; o que o servidor não reconheceu volta como veio. */
  lembrete: string | null; incluir: boolean;
}
export interface PedidoDeContatos {
  linhas: LinhaContato[]; dddPadrao: string | null; origem: string | null; origemDetalhe: string | null; regra: string | null; confirmo: boolean; fonte: string | null;
}
export interface ContatoConferido {
  numero: number; linha: LinhaContato; situacao: 'novo' | 'ja_cadastrado' | 'repetido' | 'com_erro'; telefone: string | null;
  erros: Partial<Record<keyof LinhaContato, string>>; avisos: string[]; recebeLembrete: boolean | null; semLembretePorque: string | null;
}
/** As contagens são só das linhas incluídas. */
export interface ConferenciaDeContatos {
  linhas: ContatoConferido[]; novos: number; jaCadastrados: number; repetidos: number; comErro: number; recebem: number; naoRecebem: number; colunasIgnoradas: string[];
}
export interface ContatosImportados { importacaoId: number | null; criados: number; jaCadastrados: number; repetidos: number; recebem: number; }
export interface OpcaoDeOrigem { codigo: string; nome: string; aceitaTodos: boolean; }
export interface ImportacaoFeita {
  id: number; quando: string; por: string; origem: string; fonte: string; regra: string; criados: number;
  desfeitaEm: string | null; desfeitaPor: string | null; apagados: number | null;
}
export interface TelaDeContatos { dddSugerido: string | null; maxContatos: number; origens: OpcaoDeOrigem[]; importacoes: ImportacaoFeita[]; }
export interface EfeitoDeDesfazer { apagar: number; manter: number; motivos: string[]; }

export interface LinhaQuemAtende {
  nome: string | null; especialidades: string | null; registro: string | null; duracao: string | null; email: string | null;
  acesso: 'sem' | 'convite' | 'meu' | string | null; papel: string | null;
}
export interface LinhaConferida { numero: number; linha: LinhaQuemAtende; situacao: 'novo' | 'ja_cadastrado' | 'com_erro'; erros: Partial<Record<keyof LinhaQuemAtende, string>>; avisos: string[]; }
export interface ConferenciaQuemAtende {
  linhas: LinhaConferida[]; novos: number; jaCadastrados: number; comErro: number; limite: LimiteDeQuemAtende; impedimento: string | null;
  especialidadesNovas: string[]; colunasIgnoradas: string[];
}
export interface ConviteDeQuemAtende { usuarioId: number; nome: string; email: string; token: string; expiraEm: string; }
export interface QuemAtendeGravado { criados: number; jaCadastrados: number; especialidadesCriadas: string[]; convites: ConviteDeQuemAtende[]; }
export interface SemanaSugerida {
  turnos: TurnoSemanal[]; sabado: TurnoSemanal[]; profissionais: { id: number; nome: string; turnos: TurnoSemanal[] }[]; feriados: Feriado[]; temNacionais: boolean;
}
export interface AplicacaoDaSemana {
  turnos: TurnoSemanal[]; profissionais: { profissionalId: number; turnos: TurnoSemanal[] | null }[];
  feriadosNacionais: boolean; feriadosMunicipais: { dia: number; mes: number; nome: string }[];
}
export interface SemanaAplicada { profissionais: number; feriadosCriados: number; consultasAfetadas: ConsultaAfetada[]; }
export interface AplicacaoDoModelo {
  tipo: string; areas: string[]; especialidades: { nome: string; marcada: boolean }[]; tiposConsulta: { nome: string; marcada: boolean; duracaoMinutos: number }[];
}
export interface ModeloAplicado { criados: number; reativados: number; desativados: number; duracoesAlteradas: number; conferencia: ConferenciaDoModelo; }
export interface ClinicaCriada { clinicaId: number; slug: string; donoId: number; conviteToken: string | null; conviteExpiraEm: string | null; }
export interface AlteracaoLimite { limite?: number; motivo?: string; voltarAoPlano?: boolean; }
export interface AlertasWhatsapp {
  criticos: { clinicaId: number; clinica: string; conexaoId: number; conexao: string; titulo: string; detalhe: string | null; em: string }[];
  soLid: { clinicaId: number; clinica: string; conexaoId: number; conexao: string; mensagens: number; ultimaEm: string | null }[];
}
export interface DocumentoPublicado {
  id: number; tipo: string; versao: string; titulo: string; publicadoEm: string; vigente: boolean; pedeAceite: boolean; aceites: number; faltam: number;
}
/** O que muda ao trocar ou editar um plano: as frases vêm prontas do servidor. */
export interface PreviaDePlano {
  mudancas: { item: string; antes: string; depois: string }[]; avisos: string[];
  acima: { clinicaId: number; clinica: string; motivos: string[] }[];
}
export interface ConviteDoOperador { usuarioId: number; token: string; expiraEm: string; }

// ===================== PRONTUÁRIO SIMPLES (FASE 4, BLOCO 3) =====================
export interface CampoAnamnese { chave: string; rotulo: string; tipo: 'texto' | 'texto_longo' | 'sim_nao'; }
export interface ModeloAnamnese { id: number; nome: string; especialidadeId: number | null; especialidade: string | null; campos: CampoAnamnese[]; ativo: boolean; }
export interface RespostaAnamnese { chave: string; rotulo: string; tipo: string; valor: string | null; }
/** Um registro já decifrado pelo servidor. As ações (editar, assinar, adendar) vêm decididas de lá. */
export interface RegistroClinico {
  id: number; tipo: 'anamnese' | 'evolucao' | 'adendo'; estado: 'rascunho' | 'assinado'; consultaId: number | null; consulta: string | null;
  autor: string; profissional: string; criadoEm: string; assinadoEm: string | null; texto: string | null; modelo: string | null;
  respostas: RespostaAnamnese[] | null; integridadeOk: boolean; podeEditar: boolean; podeAssinar: boolean; podeAdendar: boolean;
  adendos: RegistroClinico[];
}
export interface DocumentoClinico { id: number; tipo: string; descricao: string; tipoConteudo: string; tamanho: number; enviadoPor: string; enviadoEm: string; }
export interface Prontuario {
  pacienteId: number; paciente: string; nascimento: string | null; registros: RegistroClinico[]; documentos: DocumentoClinico[];
  consultas: { id: number; inicio: string; profissional: string; estado: string }[]; modelos: ModeloAnamnese[];
  /** O topo: alergias e destaques da anamnese assinada mais recente (nulo = não informadas). */
  resumo?: ResumoProntuario | null;
}
export interface DestaqueProntuario { tipo: string; rotulo: string; valor: string; origem: string; }
export interface ResumoProntuario {
  alergias: DestaqueProntuario | null; destaques: DestaqueProntuario[]; ultimoRegistro: string | null; evolucoes: number; anamneses: number;
}

// ===================== PLANOS E COBRANÇA (FASE 4, BLOCO 5) =====================
export type EstadoPlano = 'piloto' | 'piloto_vencido' | 'em_dia' | 'em_atraso' | 'vencido' | 'cancelado';
export interface PlanoDaClinicaResumo {
  plano: string; codigo: string; gratuito: boolean; estado: EstadoPlano; venceEm: string | null; enviaAutomatico: boolean; avisar: boolean;
}
export interface PlanoCatalogo {
  id: number; codigo: string; nome: string; descricao: string | null; gratuito: boolean; precoMensalCentavos: number | null;
  whatsappOficial: boolean; limiteConexoes: number; ativo: boolean; clinicas: number; limiteProfissionais: number | null;
  profissionaisIncluidos: number | null; precoProfissionalAdicionalCentavos: number | null; precoAnualParcelaCentavos: number | null;
  precoAnualProfissionalAdicionalCentavos: number | null;
  /** Falso = plano negociado: só o operador põe uma clínica nele. */
  visivelNaVenda: boolean;
}
export interface DadosPlano {
  codigo?: string; nome: string; descricao: string | null; gratuito: boolean; precoMensalCentavos: number | null;
  whatsappOficial: boolean; limiteConexoes: number; ativo: boolean; limiteProfissionais: number | null;
  profissionaisIncluidos: number | null; precoProfissionalAdicionalCentavos: number | null; precoAnualParcelaCentavos: number | null;
  precoAnualProfissionalAdicionalCentavos: number | null; visivelNaVenda: boolean; confirmarExcedente?: boolean;
}
export interface CobrancaPlano { id: number; valorCentavos: number; situacao: 'pendente' | 'paga' | 'cancelada'; criadaEm: string; pagaEm: string | null; urlPagamento: string | null; venceEm: string | null; descontoCentavos?: number; }
/** Cards de uso da tela Plano: os textos vêm prontos do servidor. */
export interface UsoDoPlano {
  numeros: number; limiteNumeros: number; numerosOficiais: number; oficialLiberado: boolean; oficialTexto: string;
  lembretes: 'saindo' | 'limitados' | 'nao_enviando' | 'desligados' | 'parados'; lembretesTexto: string; aoAcabar: string | null;
  oficialSituacao?: SituacaoEnvio | null; lembretesSituacao?: SituacaoEnvio | null;
}
export interface PlanoDaClinica {
  /** O desconto que o CareIn deu, em uma frase pronta do servidor. */
  desconto?: string | null;
  uso?: UsoDoPlano | null;
  resumo: PlanoDaClinicaResumo; descricao: string | null; precoMensalCentavos: number | null; whatsappOficial: boolean; limiteConexoes: number;
  podePagar: boolean; aviso: string | null; cobrancas: CobrancaPlano[];
  documentoCobranca: string | null; assinado: boolean;
  limiteProfissionais: number | null; profissionaisAtivos: number;
  profissionaisIncluidos: number | null; precoProfissionalAdicionalCentavos: number | null; precoAnualParcelaCentavos: number | null;
  valorMensalCentavos: number | null; valorContratadoCentavos: number | null;
  precoAnualProfissionalAdicionalCentavos: number | null; valorParcelaAnualCentavos: number | null; valorAnualAVistaCentavos: number | null;
  periodicidade: Periodicidade;
  /** Anual: último dia do ano em curso; se a renovação foi cancelada; dia em que passa ao mensal; crédito a abater. */
  planoId?: number; cicloFim?: string | null; renovacaoCancelada?: boolean; trocaParaMensalEm?: string | null; creditoCentavos?: number;
  /** Troca de forma de pagamento agendada (a forma nova, quando começa e o valor) e downgrade agendado. */
  proximaPeriodicidade?: Periodicidade | null; trocaDePeriodicidadeEm?: string | null; proximoValorCentavos?: number | null;
  planoAgendado?: string | null; planoAgendadoEm?: string | null; planoAgendadoValorCentavos?: number | null;
}
/** Os planos à venda para quem ainda não assina, e o pedido em análise (ou recusado há pouco). */
export interface VendaDePlanos { podePedir: boolean; planos: OpcaoDeVenda[]; pedido: PedidoDoDono | null; }
export interface OpcaoDeVenda {
  id: number; nome: string; descricao: string | null; valorMensalCentavos: number; valorParcelaAnualCentavos: number | null; whatsappOficial: boolean;
  limiteConexoes: number; limiteProfissionais: number | null; profissionaisIncluidos: number | null; precoProfissionalAdicionalCentavos: number | null;
  cabe: boolean; motivo: string | null;
}
export interface PedidoDoDono { planoId: number; plano: string; situacao: 'pendente' | 'recusado'; criadoEm: string; resposta: string | null; }
/** O pedido de plano como o operador vê. */
export interface PedidoDePlano {
  id: number; clinicaId: number; clinica: string; planoAtual: string | null; planoId: number; plano: string; valorMensalCentavos: number | null;
  profissionaisAtivos: number; quem: string; email: string; observacao: string | null;
  situacao: 'pendente' | 'atendido' | 'recusado' | 'cancelado'; criadoEm: string; resolvidoEm: string | null; resposta: string | null;
}
/** Plano menor para agendar o downgrade: valor na forma de pagamento que valerá, a partir de `valeEm`. */
export interface OpcaoDowngrade {
  id: number; nome: string; descricao: string | null; valorCentavos: number; forma: Periodicidade; valeEm: string;
  cabe: boolean; motivo: string | null; whatsappOficial: boolean; limiteConexoes: number; limiteProfissionais: number | null;
}
/** Plano maior para o upgrade: valor por mês (ou parcela) e a diferença cobrada agora pelos meses que faltam. */
export interface OpcaoUpgrade {
  id: number; nome: string; descricao: string | null; porMesCentavos: number; diferencaMesCentavos: number; meses: number;
  diferencaCentavos: number; whatsappOficial: boolean; limiteConexoes: number; limiteProfissionais: number | null;
}
export type Periodicidade = 'mensal' | 'anual_12x' | 'anual_a_vista';
export interface CancelamentoPlano {
  periodicidade: Periodicidade; mesesUsados: number; valorCheioCentavos: number; valorPagoCentavos: number;
  cobrarCentavos: number; devolverCentavos: number; usaAte: string | null; cancelado: boolean;
}

// ----- importar a agenda já marcada (etapa 4)
export interface LinhaAgenda {
  paciente: string | null; telefone: string | null; data: string | null; hora: string | null; profissional: string | null; tipo: string | null; duracao: string | null;
  /** Escolhas feitas na tela: vencem o texto da planilha. */
  pacienteId: number | null; profissionalId: number | null; tipoConsultaId: number | null;
  aceitar: boolean; incluir: boolean;
}
export interface PedidoDeAgenda { linhas: LinhaAgenda[]; dddPadrao: string | null; regra: string | null; confirmo: boolean; fonte: string | null; }
export type SituacaoNaAgenda = 'nova' | 'para_decidir' | 'ja_na_agenda' | 'repetida' | 'passada' | 'com_erro';
export interface ConsultaConferida {
  numero: number; linha: LinhaAgenda; situacao: SituacaoNaAgenda; telefone: string | null; inicio: string | null; duracaoMinutos: number | null;
  profissional: string | null; tipo: string | null; pacienteNovo: boolean; parecido: { id: number; nome: string } | null;
  erros: Partial<Record<keyof LinhaAgenda, string>>; avisos: string[]; conflitos: string[];
}
export interface NomeSemPar { texto: string; linhas: number; }
/** As contagens são só das linhas incluídas. */
export interface ConferenciaDeAgenda {
  linhas: ConsultaConferida[]; novas: number; paraDecidir: number; jaNaAgenda: number; repetidas: number; passadas: number; comErro: number; pacientesNovos: number;
  primeiroDia: string | null; ultimoDia: string | null; profissionaisSemPar: NomeSemPar[]; tiposSemPar: NomeSemPar[]; colunasIgnoradas: string[];
}
export interface AgendaImportada { importacaoId: number | null; consultas: number; pacientes: number; jaNaAgenda: number; passadas: number; }
export interface OpcaoDaAgenda { id: number; nome: string; }
export interface ImportacaoDeAgendaFeita {
  id: number; situacao: 'aguardando' | 'liberada' | 'desfeita'; quando: string; por: string; fonte: string; consultas: number; pacientes: number;
  liberadaEm: string | null; liberadaPor: string | null; desfeitaEm: string | null; desfeitaPor: string | null; apagadas: number | null;
}
export interface TelaDeAgenda { dddSugerido: string | null; maxConsultas: number; profissionais: OpcaoDaAgenda[]; tipos: OpcaoDaAgenda[]; importacoes: ImportacaoDeAgendaFeita[]; }
export interface ConsultaParaConferir { id: number; hora: string; paciente: string; profissional: string; tipo: string | null; encaixe: boolean; semLembretePorque: string | null; }
export interface AgendaParaConferir {
  id: number; liberada: boolean; consultas: number; comLembrete: number; aviso: string | null; dias: { data: string; consultas: ConsultaParaConferir[] }[];
}
export interface LembretesLiberados { consultas: number; lembretes: number; }
export interface EfeitoNaAgenda { apagar: number; manter: number; pacientesQueSaem: number; motivos: string[]; }
