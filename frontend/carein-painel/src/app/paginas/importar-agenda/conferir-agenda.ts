import { Component, Injector, OnInit, afterNextRender, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AgendaParaConferir, ImportacaoDeAgendaFeita } from '../../nucleo/modelos';
import { AgendaImportadaServico } from '../../nucleo/servicos/agenda-importada.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { plural, quandoBr } from '../../nucleo/ui/texto';

/** O dono confere a agenda que entrou e libera os lembretes. Até lá, nenhum lembrete dela sai. */
@Component({
  selector: 'app-conferir-agenda',
  imports: [RouterLink],
  template: `
    <section class="conferir" [attr.aria-labelledby]="'ca-' + de().id">
      <h3 [id]="'ca-' + de().id" tabindex="-1">Confira a agenda importada</h3>
      <p>Os lembretes de <strong>{{ plural(de().consultas, 'consulta', 'consultas') }}</strong> ({{ de().fonte }}, {{ quando(de().quando) }}) estão <strong>parados</strong>. Compare dia, hora e quem atende com a sua agenda antiga e libere.</p>
      @if (erro()) {
        <div class="erro-carga" role="alert"><span>{{ erro() }}</span><button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div>
      }
      @if (v(); as a) {
        @if (a.consultas) {
          <p class="fraco">{{ plural(a.consultas, 'consulta ainda vai acontecer', 'consultas ainda vão acontecer') }}. {{ a.comLembrete ? plural(a.comLembrete, 'recebe lembrete', 'recebem lembrete') : 'Nenhuma recebe lembrete' }} depois de liberar.</p>
          <div class="dias">
            @for (d of a.dias; track d.data) {
              <details [open]="$index < 2">
                <summary><strong>{{ quando(d.data) }}</strong> <span class="fraco">{{ plural(d.consultas.length, 'consulta', 'consultas') }}</span></summary>
                <ul>
                  @for (c of d.consultas; track c.id) {
                    <li><strong class="hora">{{ c.hora }}</strong>
                      <span class="quem">{{ c.paciente }} <span class="fraco">com {{ c.profissional }}{{ c.tipo ? ', ' + c.tipo : '' }}{{ c.encaixe ? ', encaixe' : '' }}</span>
                        @if (c.semLembretePorque) { <span class="fraco sem">Sem lembrete: {{ c.semLembretePorque }}</span> }</span></li>
                  }
                </ul>
                <a class="btn-texto" routerLink="/agenda" [queryParams]="{ data: d.data }" [attr.aria-label]="'Ver ' + quando(d.data) + ' na agenda'">Ver na agenda</a>
              </details>
            }
          </div>
          @if (a.aviso) { <p class="resumo-acao">{{ a.aviso }}</p> }
          <label class="opcao-marcavel"><input type="checkbox" [checked]="conferi()" (change)="conferi.set($any($event.target).checked)" /><span>Conferi os dias, os horários e quem atende.</span></label>
          <div class="acoes">
            <button type="button" class="btn" [disabled]="!conferi()" [attr.aria-busy]="liberando()" [attr.aria-describedby]="conferi() ? null : 'ca-porque-' + de().id" (click)="liberar()">{{ liberando() ? 'Liberando…' : 'Liberar os lembretes' }}</button>
            <button type="button" class="btn btn-neutro" (click)="desfazer.emit()">Desfazer a importação</button>
            @if (!conferi()) { <span class="fraco" [id]="'ca-porque-' + de().id">Para liberar, marque que conferiu.</span> }
          </div>
        } @else {
          <p class="fraco">Nenhuma consulta desta importação ainda vai acontecer: não há lembrete para liberar.</p>
          <div class="acoes"><button type="button" class="btn btn-neutro" [attr.aria-busy]="liberando()" (click)="liberar()">Encerrar a conferência</button></div>
        }
      } @else if (!erro()) { <p class="fraco" role="status">Abrindo as consultas…</p> }
    </section>`,
  styles: `
    .conferir { margin-bottom: 16px; padding: 14px 16px; border: 1px solid var(--cor-aviso-borda); border-radius: 10px; background: var(--cor-aviso-area); }
    h3 { margin: 0 0 6px; font-size: 15px; }
    p { margin: 0 0 10px; line-height: 1.5; }
    .dias { max-height: 420px; overflow-y: auto; margin-bottom: 10px; border: 1px solid var(--cor-borda); border-radius: 8px; background: var(--cor-superficie); }
    details + details { border-top: 1px solid var(--cor-borda); }
    summary { display: flex; align-items: center; gap: 10px; min-height: 44px; padding: 0 12px; cursor: pointer; }
    summary::before { content: '›'; width: 10px; transition: transform .15s; }
    details[open] > summary::before { transform: rotate(90deg); }
    summary::-webkit-details-marker { display: none; }
    ul { list-style: none; margin: 0; padding: 0 12px; }
    li { display: flex; gap: 12px; padding: 6px 0; border-top: 1px solid var(--cor-borda); font-size: 14px; }
    .hora { flex: 0 0 44px; font-variant-numeric: tabular-nums; }
    .quem { min-width: 0; overflow-wrap: anywhere; }
    .sem { display: block; font-size: 13px; }
    details .btn-texto { display: inline-flex; align-items: center; min-height: 44px; margin-left: 4px; }
    .resumo-acao { padding: 10px 12px; border: 1px solid var(--cor-borda); border-radius: 8px; background: var(--cor-superficie); }
    .acoes { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-top: 8px; font-size: 13.5px; }`
})
export class ConferirAgenda implements OnInit {
  private servico = inject(AgendaImportadaServico);
  private toast = inject(ToastServico);
  private injector = inject(Injector);
  de = input.required<ImportacaoDeAgendaFeita>();
  /** Quem acabou de importar cai direto aqui. */
  focar = input(false);
  liberou = output<void>();
  desfazer = output<void>();

  v = signal<AgendaParaConferir | null>(null);
  erro = signal('');
  conferi = signal(false);
  liberando = signal(false);
  readonly plural = plural;
  readonly quando = (iso: string) => quandoBr(iso);

  ngOnInit() {
    this.carregar();
    if (this.focar()) afterNextRender(() => document.getElementById(`ca-${this.de().id}`)?.focus(), { injector: this.injector });
  }
  carregar() {
    this.erro.set('');
    this.servico.paraConferir(this.de().id).subscribe({ next: a => this.v.set(a), error: e => this.erro.set(erroAo(e, 'abrir a agenda importada')) });
  }
  liberar() {
    if (this.liberando()) return;
    this.liberando.set(true);
    this.servico.liberar(this.de().id).subscribe({
      next: r => {
        this.liberando.set(false);
        this.toast.sucesso(r.lembretes && this.v()?.aviso ? 'Lembretes liberados. Eles só saem depois de ligar em Clínica, Lembretes.' : r.lembretes ? `Lembretes liberados: ${plural(r.lembretes, 'mensagem programada', 'mensagens programadas')}.` : 'Conferência encerrada.');
        this.liberou.emit();
      },
      error: e => { this.liberando.set(false); this.toast.erro(erroAo(e, 'liberar os lembretes')); }
    });
  }
}
