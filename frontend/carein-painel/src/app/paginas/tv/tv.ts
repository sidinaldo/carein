import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { TelaTv } from '../../nucleo/modelos';

/** A TV relê a cada 10 s. Sem SignalR de propósito: o hub levaria o token na query string (e nos logs). */
export const RELER_TV_MS = 10_000;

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

  tela = signal<TelaTv | null>(null);
  desligado = signal(false);
  /** Abriram /tv sem o código: não é painel desligado, é link incompleto. */
  semLink = signal(false);
  nova = signal(false);

  private token = '';
  private relogio?: ReturnType<typeof setInterval>;
  private ultimaChave: string | null = null;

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
    this.semLink.set(!token);
    if (!token) return;
    this.ler();
    this.relogio = setInterval(() => this.ler(), RELER_TV_MS);
  }
  private parar() { if (this.relogio) { clearInterval(this.relogio); this.relogio = undefined; } }

  ler() {
    this.servico.chamadas(this.token).subscribe({
      next: t => {
        const chave = t.atual?.chave ?? null;
        if (this.ultimaChave !== null && chave !== null && chave !== this.ultimaChave) {
          this.nova.set(true);
          setTimeout(() => this.nova.set(false), 6000);
        }
        this.ultimaChave = chave;
        this.tela.set(t); this.desligado.set(false);
      },
      error: (e: HttpErrorResponse) => {
        // 404 = revogado ou inexistente: esvazia já. Outra falha (rede): mantém a última tela.
        if (e.status === 404) { this.tela.set(null); this.desligado.set(true); this.parar(); }
      }
    });
  }
}
