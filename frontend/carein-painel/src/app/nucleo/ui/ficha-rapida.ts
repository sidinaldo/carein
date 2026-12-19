import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PacientesServico } from '../servicos/pacientes.servico';
import { ConsultaDoPaciente, PacienteDetalhe } from '../modelos';
import { erroAo } from '../erros';
import { Situacao } from './situacao';
import { FecharComEscape } from './fechar-com-escape';
import { linkTel, plural, telefoneBr } from './texto';

const dois = (n: number) => String(n).padStart(2, '0');
const agoraLocal = () => { const d = new Date(); return `${d.getFullYear()}-${dois(d.getMonth() + 1)}-${dois(d.getDate())}T${dois(d.getHours())}:${dois(d.getMinutes())}`; };
const SEMANA = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];

/**
 * Ficha rápida do paciente num painel lateral, sem sair da tela: contato, próxima consulta, últimas
 * consultas com as faltas e a observação da recepção. Nada clínico. Fechar devolve o foco a quem abriu.
 */
@Component({
  selector: 'app-ficha-rapida',
  imports: [RouterLink, Situacao, FecharComEscape],
  template: `
    <div class="fundo-painel" (click)="fechar.emit()"></div>
    <aside class="painel-lateral ficha-rapida" role="dialog" aria-modal="false" aria-labelledby="ficha-rapida-titulo" fecharComEscape (fechar)="fechar.emit()">
      <button type="button" class="painel-lateral-fechar" aria-label="Fechar a ficha" (click)="fechar.emit()">×</button>
      @if (ficha(); as f) {
        <div class="painel-lateral-topo">
          <span class="fraco pequeno">Ficha rápida</span>
          <h2 id="ficha-rapida-titulo" tabindex="-1">{{ f.paciente.nome }}</h2>
          @if (tel(f.paciente.telefone); as t) {
            <a class="telefone" [href]="t" [attr.aria-label]="'Ligar para ' + f.paciente.nome">{{ fone(f.paciente.telefone) }}</a>
          } @else { <span class="fraco">Sem telefone</span> }
        </div>
        <div class="painel-lateral-corpo">
          <section class="secao">
            <h3>{{ proximaEHoje() ? 'Consulta de hoje' : 'Próxima consulta' }}</h3>
            @if (proxima(); as c) {
              <p class="ficha-proxima"><strong>{{ quando(c) }}</strong> · {{ c.profissionalNome }} <app-situacao [estado]="c.estado" /></p>
            } @else { <p class="fraco">Nenhuma consulta marcada.</p> }
          </section>
          <section class="secao">
            <h3>Últimas consultas</h3>
            @if (ultimas().length > 0) {
              <p class="fraco pequeno">{{ resumoFaltas() }}</p>
              <ul class="ficha-ultimas">
                @for (c of ultimas(); track c.id) {
                  <li><span>{{ quando(c) }} · {{ c.profissionalNome }}</span><app-situacao [estado]="c.estado" modo="texto" /></li>
                }
              </ul>
            } @else { <p class="fraco">Nenhuma consulta anterior.</p> }
          </section>
          <section class="secao">
            <h3>Observação da recepção</h3>
            @if (f.paciente.observacao) { <p class="ficha-obs">{{ f.paciente.observacao }}</p> }
            @else { <p class="fraco">Sem observação.</p> }
          </section>
        </div>
        <div class="painel-lateral-rodape ficha-rodape">
          <a class="btn-texto" [routerLink]="['/pacientes']" [queryParams]="{ id: pacienteId() }">Abrir ficha completa</a>
        </div>
      } @else if (erro()) {
        <div class="painel-lateral-corpo"><div class="erro-carga" role="alert"><span>{{ erro() }}</span>
          <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div></div>
      } @else {
        <div class="painel-lateral-corpo"><p class="carregando-linha">Abrindo a ficha…</p></div>
      }
    </aside>
  `,
  styles: [`
    .ficha-rapida .telefone { font-variant-numeric: tabular-nums; display: inline-flex; align-items: center; min-height: 44px; }
    .ficha-proxima { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 8px; margin: 0; }
    .ficha-ultimas { list-style: none; margin: 0; padding: 0; }
    .ficha-ultimas li { display: flex; flex-wrap: wrap; justify-content: space-between; align-items: center; gap: 2px 10px; padding: 7px 0; font-size: 14px; }
    .ficha-ultimas li + li { border-top: 1px dashed var(--cor-borda); }
    .ficha-obs { white-space: pre-line; overflow-wrap: anywhere; margin: 0; }
    .ficha-rodape { justify-content: flex-end; }
    .ficha-rodape .btn-texto { flex: none; }
    .ficha-rapida h2:focus { outline: none; }
    .ficha-rapida h2:focus-visible { outline: 2px solid var(--cor-primaria); outline-offset: 2px; }
  `]
})
export class FichaRapida {
  private pacientes = inject(PacientesServico);
  pacienteId = input.required<number>();
  fechar = output<void>();

  ficha = signal<PacienteDetalhe | null>(null);
  erro = signal('');
  private abriu: HTMLElement | null = document.activeElement as HTMLElement | null;

  constructor() {
    effect(() => { this.pacienteId(); this.carregar(); });
  }

  carregar() {
    const id = this.pacienteId();
    this.ficha.set(null);
    this.erro.set('');
    this.pacientes.obter(id).subscribe({
      next: d => {
        if (this.pacienteId() !== id) return;
        this.ficha.set(d);
        setTimeout(() => document.getElementById('ficha-rapida-titulo')?.focus());
      },
      error: e => { if (this.pacienteId() === id) this.erro.set(erroAo(e, 'abrir a ficha')); }
    });
  }

  ngOnDestroy() {
    const voltar = this.abriu;
    if (voltar?.isConnected) setTimeout(() => voltar.focus());
  }

  /** Hoje vale como "próxima" enquanto não terminou (quem está na sala ou em atendimento). */
  proxima = computed(() => {
    const hoje = agoraLocal().slice(0, 10), agora = agoraLocal();
    const futuras = (this.ficha()?.consultas ?? [])
      .filter(c => ['agendada', 'confirmada', 'aguardando', 'em_atendimento', 'solicitada'].includes(c.estado)
        && (c.inicio >= agora || c.inicio.startsWith(hoje)))
      .sort((a, b) => a.inicio.localeCompare(b.inicio));
    return futuras[0] ?? null;
  });
  proximaEHoje = computed(() => this.proxima()?.inicio.startsWith(agoraLocal().slice(0, 10)) ?? false);

  private passadas = computed(() => {
    const agora = agoraLocal(), prox = this.proxima()?.id;
    return (this.ficha()?.consultas ?? [])
      .filter(c => c.inicio < agora && c.id !== prox && c.estado !== 'remarcada')
      .sort((a, b) => b.inicio.localeCompare(a.inicio));
  });
  ultimas = computed(() => this.passadas().slice(0, 5));
  resumoFaltas = computed(() => {
    const n = this.passadas().length, f = this.passadas().filter(c => c.estado === 'faltou').length, mostradas = this.ultimas().length;
    const base = `${f > 0 ? plural(f, 'falta', 'faltas') : 'Nenhuma falta'} ${n === 1 ? 'na última consulta' : `nas últimas ${n} consultas`}`;
    return n > mostradas ? `${base}. As ${mostradas} mais recentes:` : `${base}.`;
  });

  /** "Seg 15/12/2026 às 09:30" (hoje: "Hoje às 09:30"). */
  quando(c: ConsultaDoPaciente) {
    const [d, h] = c.inicio.split('T');
    if (d === agoraLocal().slice(0, 10)) return `Hoje às ${h.slice(0, 5)}`;
    const [a, m, dd] = d.split('-').map(Number);
    return `${SEMANA[new Date(a, m - 1, dd).getDay()]} ${dois(dd)}/${dois(m)}/${a} às ${h.slice(0, 5)}`;
  }
  fone(t: string | null) { return telefoneBr(t); }
  tel(t: string | null) { return linkTel(t); }
}
