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
}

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
