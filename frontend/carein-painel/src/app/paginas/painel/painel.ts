import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NgTemplateOutlet } from '@angular/common';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { PainelServico } from '../../nucleo/servicos/painel.servico';
import { FilaDoDia, ItemFilaDoDia, MetricasPainel } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao, contagemSituacao, rotuloSituacao } from '../../nucleo/ui/situacao';
import { CampoData } from '../../nucleo/ui/campos-data-hora';

const DIAS = ['Domingo', 'Segunda-feira', 'Terça-feira', 'Quarta-feira', 'Quinta-feira', 'Sexta-feira', 'Sábado'];
const MESES = ['janeiro', 'fevereiro', 'março', 'abril', 'maio', 'junho', 'julho', 'agosto', 'setembro', 'outubro', 'novembro', 'dezembro'];

function hojeLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function somarDias(iso: string, n: number): string {
  const [a, m, d] = iso.split('-').map(Number);
  const x = new Date(a, m - 1, d + n);
  return `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`;
}

/** "Sexta-feira, 18 de dezembro". */
export function diaPorExtenso(iso: string): string {
  const [a, m, d] = iso.split('-').map(Number);
  return `${DIAS[new Date(a, m - 1, d).getDay()]}, ${d} de ${MESES[m - 1]}`;
}

/** O INÍCIO da recepção (Fase 3, bloco 5; design bloco 2): a fila do dia — quem precisa da
 *  recepção primeiro — e as métricas do piloto. A situação de cada consulta vem do servidor. */
@Component({
  selector: 'app-painel',
  imports: [FormsModule, RouterLink, NgTemplateOutlet, Situacao, CampoData],
  templateUrl: './painel.html',
  styleUrl: './painel.css'
})
export class Painel implements OnInit {
  auth = inject(AuthServico);
  private servico = inject(PainelServico);

  dia = signal(hojeLocal());
  hoje = signal(hojeLocal());
  fila = signal<FilaDoDia | null>(null);
  carregandoFila = signal(false);
  erroFila = signal('');
  de = signal(somarDias(hojeLocal(), -29));
  ate = signal(hojeLocal());
  metricas = signal<MetricasPainel | null>(null);
  carregandoMetricas = signal(false);
  erroMetricas = signal('');

  /** Precisam de você: o que a recepção resolve (inclui sala, atendimento e esquecidos de outros dias). */
  agir = computed(() => [...(this.fila()?.itens ?? []).filter(i => i.precisaAgir), ...(this.fila()?.esquecidos ?? [])]);
  resto = computed(() => (this.fila()?.itens ?? []).filter(i => !i.precisaAgir));
  /** O resto começa da próxima consulta; o que já passou fica recolhido. */
  proximas = computed(() => this.resto().filter(i => !i.passou));
  passadas = computed(() => this.resto().filter(i => i.passou));
  ehEsquecido(i: ItemFilaDoDia) { return (this.fila()?.esquecidos ?? []).includes(i); }
  /** Na sala, em atendimento ou esquecido: a ação está na sala de espera. */
  vaiParaSala(i: ItemFilaDoDia) { return i.situacao === 'chegou' || i.situacao === 'em_atendimento'; }
  primeiroNome = computed(() => (this.auth.usuario()?.nome ?? '').split(/\s+/)[0]);
  ehHoje = computed(() => this.dia() === this.hoje());
  tituloFila = computed(() => this.ehHoje() ? 'Fila de hoje' : `Fila de ${diaPorExtenso(this.dia()).replace(/-feira/, '')}`);
  hojePorExtenso = computed(() => diaPorExtenso(this.hoje()));

  ngOnInit() {
    if (!this.auth.pode('ver_agenda')) return;
    this.carregarFila();
    this.carregarMetricas();
  }

  carregarFila() {
    this.carregandoFila.set(true);
    this.servico.filaDoDia(this.dia()).subscribe({
      next: f => { this.fila.set(f); this.erroFila.set(''); this.carregandoFila.set(false); },
      error: e => { this.fila.set(null); this.erroFila.set(erroAo(e, 'carregar a fila do dia')); this.carregandoFila.set(false); }
    });
  }

  carregarMetricas() {
    this.carregandoMetricas.set(true);
    this.servico.metricas(this.de(), this.ate()).subscribe({
      next: m => { this.metricas.set(m); this.erroMetricas.set(''); this.carregandoMetricas.set(false); },
      error: e => { this.metricas.set(null); this.erroMetricas.set(erroAo(e, 'carregar as métricas')); this.carregandoMetricas.set(false); }
    });
  }

  mudarDia(v: string | null) { if (v) { this.dia.set(v); this.carregarFila(); } }
  andar(n: number) { this.mudarDia(somarDias(this.dia(), n)); }
  irParaHoje() { this.mudarDia(this.hoje()); }
  mudarDe(v: string | null) { if (v) { this.de.set(v); this.carregarMetricas(); } }
  mudarAte(v: string | null) { if (v) { this.ate.set(v); this.carregarMetricas(); } }
  /** Mantido para quem chama com os dois de uma vez. */
  periodo(de: string, ate: string) { if (de && ate) { this.de.set(de); this.ate.set(ate); this.carregarMetricas(); } }

  rotulo(s: string) { return rotuloSituacao(s); }
  contagem(n: number, s: string) { return contagemSituacao(n, s); }
  hora(i: ItemFilaDoDia) { return i.inicio.split('T')[1]?.slice(0, 5) ?? ''; }
  taxa(v: number | null) { return v === null ? '—' : `${v}%`; }
  /** Link de discagem: só os dígitos, com +55 quando o número veio sem o país. */
  tel(t: string) { const d = t.replace(/\D/g, ''); return `tel:+${d.length <= 11 ? '55' + d : d}`; }
  dataBr(iso: string) { const [a, m, d] = iso.split('-'); return `${d}/${m}/${a}`; }
}
