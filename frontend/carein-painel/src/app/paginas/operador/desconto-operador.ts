import { Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { DescontoDoOperador, PreviaDeDesconto } from '../../nucleo/modelos';
import { reais } from '../../nucleo/servicos/plano.servico';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { dataBr, plural } from '../../nucleo/ui/texto';

/** O desconto de uma clínica: o operador dá (vendo antes quanto ela passa a pagar) e encerra. */
@Component({
  selector: 'app-desconto-operador',
  imports: [FormsModule],
  styleUrl: './operador.css',
  template: `
    @if (desconto(); as d) {
      <div class="direito">
        <strong>{{ d.percentual }}% de desconto · {{ d.restantes === 1 ? 'falta' : 'faltam' }} {{ plural(d.restantes, 'cobrança', 'cobranças') }} de {{ d.total }}</strong>
        <span>{{ d.texto }}</span>
        <span class="fraco pequeno">Dado em {{ br(d.criadoEm) }}. Motivo: {{ d.motivo }}</span>
        @if (encerrando()) {
          <span role="alert">Encerrar agora? As próximas cobranças voltam ao valor cheio. As que já saíram com desconto continuam com ele.</span>
          <div class="linha">
            <button type="button" class="btn btn-neutro" (click)="encerrando.set(false)">Voltar</button>
            <button type="button" class="btn btn-perigo" [disabled]="ocupado()" (click)="encerrar()">Encerrar desconto</button>
          </div>
        } @else {
          <div class="linha"><button type="button" class="btn btn-neutro" (click)="encerrando.set(true)">Encerrar desconto…</button></div>
        }
      </div>
    } @else if (!abrindo()) {
      <p class="fraco pequeno">Sem desconto. A clínica paga o valor do plano.</p>
      <div class="linha"><button type="button" class="btn btn-neutro" (click)="abrindo.set(true)">Dar desconto…</button></div>
    } @else {
      <form class="direito" (ngSubmit)="previa() ? conceder() : conferir()">
        <div class="desconto-campos">
          <div class="campo"><label for="desc-pct">Desconto (%)</label>
            <input id="desc-pct" name="percentual" type="number" min="1" max="90" step="1" [(ngModel)]="percentual" (ngModelChange)="previa.set(null)" /></div>
          <div class="campo"><label for="desc-n">Em quantas cobranças</label>
            <input id="desc-n" name="cobrancas" type="number" min="1" max="24" step="1" [(ngModel)]="cobrancas" (ngModelChange)="previa.set(null)" /></div>
          <div class="campo desconto-motivo"><label for="desc-motivo">Motivo (obrigatório, só você vê)</label>
            <input id="desc-motivo" name="motivo" maxlength="300" [(ngModel)]="motivo" (ngModelChange)="previa.set(null)" /></div>
        </div>
        <span class="fraco pequeno">Cada cobrança vale um mês. No anual à vista, para dar desconto no ano todo, use 12.</span>
        @if (previa(); as v) {
          @if (v.planos.length) {
            <div class="campo"><label for="desc-plano">Simular com o plano</label>
              <select id="desc-plano" name="planoSimulado" [ngModel]="v.planoSimuladoId" (ngModelChange)="conferir($event)">
                @for (p of v.planos; track p.id) { <option [ngValue]="p.id">{{ p.nome }} · {{ reais(p.valorMensalCentavos) }}</option> }
              </select>
              <span class="fraco pequeno">Só para ver o valor. A clínica continua no plano atual.</span></div>
          }
          <div class="confirmar" role="status"><strong>Com este desconto</strong>
            @for (l of v.linhas; track l) { <span>{{ l }}</span> }</div>
        }
        <div class="linha">
          <button type="button" class="btn btn-neutro" (click)="fechar()">Voltar</button>
          <button type="submit" class="btn" [disabled]="ocupado() || !!impedimento" [attr.aria-describedby]="impedimento ? 'desc-falta' : null">{{ previa() ? 'Dar desconto' : 'Ver quanto fica' }}</button>
          @if (impedimento) { <p class="motivo-desabilitado" id="desc-falta">Para continuar: {{ impedimento }}</p> }
        </div>
      </form>
    }`
})
export class DescontoOperador {
  private servico = inject(OperadorServico);
  private toast = inject(ToastServico);
  clinicaId = input.required<number>();
  desconto = input<DescontoDoOperador | null>(null);
  mudou = output<void>();

  abrindo = signal(false);
  encerrando = signal(false);
  ocupado = signal(false);
  previa = signal<PreviaDeDesconto | null>(null);
  percentual: number | null = null;
  cobrancas: number | null = null;
  motivo = '';
  readonly plural = plural;
  readonly reais = reais;
  readonly br = dataBr;

  /** O primeiro que falta, escrito ao lado do botão desabilitado ('' = pode seguir). */
  get impedimento() {
    return !this.percentual ? 'informe o desconto.' : !this.cobrancas ? 'informe em quantas cobranças.' : !this.motivo.trim() ? 'informe o motivo.' : '';
  }
  private get dados() { return { percentual: Number(this.percentual), cobrancas: Number(this.cobrancas), motivo: this.motivo.trim() }; }
  conferir(plano: number | null = null) { this.fazer(this.servico.previaDoDesconto(this.clinicaId(), this.dados, plano), 'ver quanto fica', p => this.previa.set(p)); }
  conceder() {
    this.fazer(this.servico.darDesconto(this.clinicaId(), this.dados), 'dar o desconto',
      () => { this.fechar(); this.toast.sucesso('Desconto dado.'); this.mudou.emit(); });
  }
  encerrar() {
    this.fazer(this.servico.encerrarDesconto(this.clinicaId()), 'encerrar o desconto',
      () => { this.encerrando.set(false); this.toast.sucesso('Desconto encerrado.'); this.mudou.emit(); });
  }
  fechar() { this.abrindo.set(false); this.previa.set(null); this.percentual = this.cobrancas = null; this.motivo = ''; }

  private fazer<T>(pedido: Observable<T>, acao: string, depois: (r: T) => void) {
    this.ocupado.set(true);
    pedido.subscribe({
      next: r => { this.ocupado.set(false); depois(r); },
      error: e => { this.ocupado.set(false); const frase = this.servico.falha(e, acao); if (this.servico.temChave()) this.toast.erro(frase); }
    });
  }
}
