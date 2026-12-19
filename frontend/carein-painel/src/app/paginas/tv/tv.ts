import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { CanalTvServico } from '../../nucleo/servicos/canal-tv.servico';
import { TelaTv } from '../../nucleo/modelos';

/** Sem o canal ao vivo (caiu, reconectando), a TV relê a cada 10 s. */
export const RELER_TV_MS = 10_000;
/** Com o canal ao vivo, o aviso chega na hora; a releitura vira rede de segurança, a cada 60 s. */
export const RELER_TV_AO_VIVO_MS = 60_000;

/** ===================== A TELA DA TV (Fase 4, bloco 2) =====================
 *  Pública, sem menu. O token do painel vem no fragmento (`/tv#t=...`), que o navegador nunca manda a
 *  servidor; à API ele vai no corpo. A chamada mais recente em destaque, as anteriores ao lado. Token
 *  revogado: a tela esvazia e avisa, sem mostrar nome nenhum.
 *  ======================================================================== */
@Component({
  selector: 'app-tv',
  templateUrl: './tv.html',
  styleUrl: './tv.css'
})
export class TelaTvPagina implements OnInit, OnDestroy {
  private servico = inject(TvServico);
  private canal = inject(CanalTvServico);

  tela = signal<TelaTv | null>(null);
  desligado = signal(false);
  /** Abriram /tv sem o código: não é painel desligado, é link incompleto. */
  semLink = signal(false);
  nova = signal(false);
  /** Última leitura falhou (rede): a tela mantém o que tinha e avisa desde quando está sem atualizar.
   *  Guarda a hora da última leitura que deu certo ("14:32"), ou '' se nenhuma deu. null = tudo em dia. */
  semAtualizarDesde = signal<string | null>(null);
  private ultimaOk = '';

  private token = '';
  private relogio?: ReturnType<typeof setInterval>;
  private ultimaChave: string | null = null;
  private fecharCanal?: () => void;
  private aoVivo = false;
  private ultimaLeitura = 0;

  /** Colar outro link na mesma aba só troca o fragmento: o navegador não recarrega a página, então a
   *  tela relê o token quando o fragmento muda (senão ficaria em "Falta o link" ou no painel antigo). */
  private aoTrocarLink = () => this.comecar();

  ngOnInit() {
    window.addEventListener('hashchange', this.aoTrocarLink);
    this.comecar();
  }
  ngOnDestroy() {
    window.removeEventListener('hashchange', this.aoTrocarLink);
    this.parar();
  }

  private comecar() {
    const token = new URLSearchParams(location.hash.replace(/^#/, '')).get('t') ?? '';
    if (token && token === this.token && this.relogio) return;
    this.parar();
    this.token = token;
    this.tela.set(null); this.desligado.set(false); this.nova.set(false); this.ultimaChave = null;
    this.semAtualizarDesde.set(null); this.ultimaOk = '';
    this.semLink.set(!token);
    if (!token) return;
    this.ler();
    // Chamar/encerrar/check-in avisam na hora pelo canal; o relógio só cobre a queda dele.
    this.relogio = setInterval(() => {
      if (!this.aoVivo || Date.now() - this.ultimaLeitura >= RELER_TV_AO_VIVO_MS) this.ler();
    }, RELER_TV_MS);
    this.fecharCanal = this.canal.abrir(token, {
      mudou: () => this.ler(),
      desligado: () => this.ler(),
      conectado: sim => this.aoVivo = sim
    });
  }
  private parar() {
    if (this.relogio) { clearInterval(this.relogio); this.relogio = undefined; }
    this.fecharCanal?.(); this.fecharCanal = undefined; this.aoVivo = false;
  }

  ler() {
    if (!this.token) return;
    this.ultimaLeitura = Date.now();
    this.servico.chamadas(this.token).subscribe({
      next: t => {
        const chave = t.atual?.chave ?? null;
        if (this.ultimaChave !== null && chave !== null && chave !== this.ultimaChave) {
          this.nova.set(true);
          setTimeout(() => this.nova.set(false), 6000);
        }
        this.ultimaChave = chave;
        this.tela.set(t); this.desligado.set(false);
        this.semAtualizarDesde.set(null); this.ultimaOk = horaLocal();
      },
      error: (e: HttpErrorResponse) => {
        // 404 = revogado ou inexistente: esvazia já. Outra falha (rede): mantém a última tela.
        if (e.status === 404) { this.tela.set(null); this.desligado.set(true); this.parar(); return; }
        this.semAtualizarDesde.set(this.ultimaOk);
      }
    });
  }
}

/** "14:32", a hora local agora. */
function horaLocal() {
  const d = new Date();
  return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
}
