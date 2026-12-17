import { Injectable, signal } from '@angular/core';
import { CadastroMeta } from '../modelos';

/** O que a janela da Meta deu, do ponto de vista da tela. COEX-XX: `coexistencia` = a janela terminou
 *  no cadastro do app WhatsApp Business, e o `phoneNumberId` pode faltar (o servidor o acha). */
export type ResultadoCadastroMeta =
  | { tipo: 'concluido'; codigo: string; wabaId: string; phoneNumberId: string | null; coexistencia: boolean }
  | { tipo: 'cancelado' }
  | { tipo: 'sem_numero' }
  | { tipo: 'erro'; mensagem: string };

/** O que interessa de uma mensagem da janela da Meta. */
export type MensagemDaMeta =
  | { evento: 'concluido'; wabaId: string; phoneNumberId: string | null; coexistencia: boolean }
  | { evento: 'sem_numero' }
  | { evento: 'cancelado'; etapa: string | null }
  | { evento: 'erro'; mensagem: string };

/** COEX-XX · a mensagem `postMessage` do cadastro incorporado (sessionInfoVersion 3), como a Meta a
 *  documenta. Tudo opcional: o que não vier é tratado como ausente. */
export interface WaEmbeddedSignupEvent {
  type: 'WA_EMBEDDED_SIGNUP';
  event: 'FINISH' | 'FINISH_ONLY_WABA' | 'FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING' | 'CANCEL' | 'ERROR' | string;
  data?: {
    waba_id?: string;
    phone_number_id?: string;
    business_id?: string;
    /** No CANCEL: em que passo a pessoa desistiu. */
    current_step?: string;
    /** No CANCEL com erro (v3) e no ERROR. */
    error_message?: string;
    error_id?: string;
    /** O formato antigo do erro no CANCEL. */
    error_code?: string | number;
  };
}

/** O que o `FB.login` leva em cada modo. COEX-XX: o fluxo do app WhatsApp Business é o mesmo cadastro
 *  incorporado com o `featureType` dele — sem isso, a janela só lista números que já estão na API. */
export function opcoesDoLogin(configId: string, coexistencia: boolean): Record<string, unknown> {
  const extras: Record<string, unknown> = { setup: {} };
  if (coexistencia) {
    extras['featureType'] = 'whatsapp_business_app_onboarding';
    extras['sessionInfoVersion'] = '3';
  }
  return {
    config_id: configId,
    response_type: 'code',
    override_default_response_type: true,
    extras
  };
}

/** O pedaço do SDK de JavaScript da Meta que o cadastro usa. */
interface SdkDaMeta {
  init(opcoes: { appId: string; autoLogAppEvents?: boolean; xfbml?: boolean; version: string }): void;
  login(
    callback: (resposta: { authResponse?: { code?: string } | null } | null | undefined) => void,
    opcoes: Record<string, unknown>
  ): void;
}

declare global {
  interface Window { FB?: SdkDaMeta; }
}

/** ⚠️ PELO ENDEREÇO COMPLETO, e não por `endsWith('facebook.com')`: este aceitaria
 *  `evilfacebook.com`. Só https, e o host `facebook.com` ou um subdomínio dele. */
export function origemDaMeta(origem: string): boolean {
  try {
    const url = new URL(origem);
    return url.protocol === 'https:'
      && (url.hostname === 'facebook.com' || url.hostname.endsWith('.facebook.com'));
  } catch {
    return false;
  }
}

/** A mensagem que a janela da Meta manda para o painel, ou nulo quando não é dela ou não é do
 *  cadastro. Função pura: é o que os testes conferem com origens falsas e JSON torto. */
export function lerMensagemDaMeta(origem: string, dados: unknown): MensagemDaMeta | null {
  if (!origemDaMeta(origem)) return null;

  let msg: unknown = dados;
  if (typeof dados === 'string') {
    try { msg = JSON.parse(dados); } catch { return null; }
  }
  if (!msg || typeof msg !== 'object') return null;

  const m = msg as Partial<WaEmbeddedSignupEvent>;
  if (m.type !== 'WA_EMBEDDED_SIGNUP') return null;
  const d = (m.data && typeof m.data === 'object' ? m.data : {}) as Record<string, unknown>;
  const texto = (campo: string) => typeof d[campo] === 'string' && d[campo] ? d[campo] as string : null;

  switch (m.event) {
    case 'FINISH': {
      const wabaId = texto('waba_id');
      const phoneNumberId = texto('phone_number_id');
      return wabaId && phoneNumberId
        ? { evento: 'concluido', wabaId, phoneNumberId, coexistencia: false }
        : { evento: 'sem_numero' };
    }
    // COEX-XX: o número veio do app WhatsApp Business. Só a conta é obrigatória — o servidor acha o
    // número nela quando a janela não o manda.
    case 'FINISH_WHATSAPP_BUSINESS_APP_ONBOARDING': {
      const wabaId = texto('waba_id');
      return wabaId
        ? { evento: 'concluido', wabaId, phoneNumberId: texto('phone_number_id'), coexistencia: true }
        : { evento: 'sem_numero' };
    }
    case 'FINISH_ONLY_WABA':
      return { evento: 'sem_numero' };
    case 'CANCEL': {
      // Na versão 3, o erro chega como CANCEL com `error_message`; no formato antigo, com `error_code`.
      const mensagem = texto('error_message');
      if (mensagem) return { evento: 'erro', mensagem: `A janela da Meta terminou com erro: ${mensagem}` };
      const codigo = d['error_code'];
      if (typeof codigo === 'string' || typeof codigo === 'number')
        return {
          evento: 'erro',
          mensagem: `A janela da Meta terminou com erro (código ${String(codigo)}). Tente de novo; se repetir, fale com o suporte.`
        };
      return { evento: 'cancelado', etapa: texto('current_step') };
    }
    case 'ERROR': {
      const mensagem = texto('error_message');
      return {
        evento: 'erro',
        mensagem: mensagem
          ? `A janela da Meta terminou com erro: ${mensagem}`
          : 'A janela da Meta terminou com erro. Tente de novo; se repetir, fale com o suporte.'
      };
    }
    default:
      return null;
  }
}

/** Quanto esperar pelo "terminou" da janela depois que o código chegou. O código vale 30 s. */
const ESPERA_PELO_TERMINOU_MS = 5000;

/** ===================== A JANELA DA META (cadastro incorporado) =====================
 *
 *  O cliente clica em "Conectar com a Meta", entra com o Facebook e escolhe o número. A janela
 *  devolve DUAS coisas, por caminhos diferentes: o CÓDIGO (no retorno do `FB.login`) e a conta e
 *  o número (numa mensagem `postMessage`). Este serviço junta as duas e entrega um resultado só.
 *
 *  ⚠️ `conectar` CHAMA O `FB.login` NA HORA, sem nada assíncrono antes: a janela só abre se sair
 *  no mesmo gesto do clique, senão o navegador a bloqueia como popup. Por isso o SDK é carregado
 *  ANTES (`carregar`), e o botão fica desligado até ele estar pronto.
 *
 *  Quem decide se o botão existe é o servidor (`Conexoes.cadastroMeta`); quem troca o código e
 *  cria a conexão também. Aqui só se conduz a janela.
 *  ================================================================================ */
@Injectable({ providedIn: 'root' })
export class CadastroMetaServico {
  /** O SDK carregou e foi iniciado com o app do CareIn: o botão pode acender. */
  readonly pronto = signal(false);
  /** O script não carregou — bloqueador de anúncios, quase sempre. A tela oferece o modo avançado. */
  readonly falhou = signal(false);

  private carregando = false;
  private emAndamento = false;

  /** Carrega o SDK uma vez e inicia com o app do CareIn. Chamar de novo não baixa de novo. */
  carregar(cfg: CadastroMeta): void {
    if (this.pronto() || this.carregando) return;
    this.carregando = true;
    this.falhou.set(false);

    this.injetarScript()
      .then(() => {
        const fb = window.FB;
        if (!fb) throw new Error('O SDK da Meta carregou sem o FB.');
        fb.init({ appId: cfg.appId, autoLogAppEvents: true, xfbml: false, version: cfg.versao });
        this.pronto.set(true);
      })
      .catch(() => this.falhou.set(true))
      .finally(() => { this.carregando = false; });
  }

  private injetarScript(): Promise<void> {
    if (window.FB) return Promise.resolve();
    return new Promise((resolver, recusar) => {
      const script = document.createElement('script');
      script.src = 'https://connect.facebook.net/en_US/sdk.js';
      script.async = true;
      script.defer = true;
      script.crossOrigin = 'anonymous';
      script.onload = () => resolver();
      script.onerror = () => recusar(new Error('O SDK da Meta não carregou.'));
      document.head.appendChild(script);
    });
  }

  /** Abre a janela da Meta e espera o que ela devolver. Resolve UMA vez, e solta o ouvinte da
   *  mensagem em todo caminho. Um segundo pedido com a janela aberta é recusado. */
  conectar(configId: string, opcoes: { coexistencia?: boolean } = {}): Promise<ResultadoCadastroMeta> {
    const fb = window.FB;
    if (!fb || !this.pronto())
      return Promise.resolve({ tipo: 'erro', mensagem: 'A janela da Meta ainda não carregou. Espere um instante e tente de novo.' });
    if (this.emAndamento)
      return Promise.resolve({ tipo: 'erro', mensagem: 'A janela da Meta já está aberta.' });
    this.emAndamento = true;

    return new Promise<ResultadoCadastroMeta>(resolver => {
      let codigo: string | null = null;
      let mensagem: MensagemDaMeta | null = null;
      let espera: ReturnType<typeof setTimeout> | null = null;
      let terminou = false;

      const fim = (r: ResultadoCadastroMeta) => {
        if (terminou) return;
        terminou = true;
        this.emAndamento = false;
        window.removeEventListener('message', ouvir);
        if (espera) clearTimeout(espera);
        resolver(r);
      };

      const decidir = () => {
        if (mensagem?.evento === 'erro') {
          fim({ tipo: 'erro', mensagem: mensagem.mensagem });
        } else if (mensagem?.evento === 'cancelado') {
          fim({ tipo: 'cancelado' });
        } else if (mensagem?.evento === 'sem_numero') {
          fim({ tipo: 'sem_numero' });
        } else if (mensagem?.evento === 'concluido' && codigo) {
          fim({
            tipo: 'concluido', codigo, wabaId: mensagem.wabaId, phoneNumberId: mensagem.phoneNumberId,
            coexistencia: mensagem.coexistencia
          });
        }
      };

      const ouvir = (e: MessageEvent) => {
        const m = lerMensagemDaMeta(e.origin, e.data);
        if (!m) return;
        mensagem = m;
        decidir();
      };
      window.addEventListener('message', ouvir);

      // ⚠️ O RETORNO NÃO PODE SER `async`: o SDK recusa.
      fb.login(resposta => {
        codigo = resposta?.authResponse?.code ?? null;
        if (!codigo) {
          if (mensagem?.evento === 'concluido')
            fim({ tipo: 'erro', mensagem: 'A Meta não devolveu a autorização. Clique em Conectar com a Meta de novo.' });
          else if (mensagem) decidir();
          else fim({ tipo: 'cancelado' });
          return;
        }
        decidir();
        if (!terminou) {
          espera = setTimeout(() => fim({
            tipo: 'erro',
            mensagem: 'A Meta não informou o número escolhido. Clique em Conectar com a Meta de novo.'
          }), ESPERA_PELO_TERMINOU_MS);
        }
      }, opcoesDoLogin(configId, opcoes.coexistencia === true));
    });
  }
}
