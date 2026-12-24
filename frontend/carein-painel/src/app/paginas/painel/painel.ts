import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { NgTemplateOutlet } from '@angular/common';
import { ClinicaServico } from '../../nucleo/servicos/equipe.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { PainelServico } from '../../nucleo/servicos/painel.servico';
import { EscopoDaFila, FilaDoDia, ItemFilaDoDia, MetricasPainel, Onboarding } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao, contagemSituacao, rotuloSituacao } from '../../nucleo/ui/situacao';
import { CampoData } from '../../nucleo/ui/campos-data-hora';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Observable } from 'rxjs';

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
  /** O menu já leu os números ao entrar: aqui só se mostra o aviso de quem ainda não conectou. */
  private conexoes = inject(ConexaoServico);
  avisarWhatsapp = computed(() => this.auth.pode('gerenciar_conexoes') && this.conexoes.semNumero() === true);
  private servico = inject(PainelServico);
  private clinica = inject(ClinicaServico);
  private consultas = inject(ConsultasServico);
  private toast = inject(ToastServico);
  /** A consulta cuja ação de um toque está indo ao servidor (o botão fica ocupado só nela). */
  ocupado = signal<number | null>(null);
  readonly rotulosAcao: Record<string, string> = { chegou: 'Chegou', chamar: 'Chamar', encerrar: 'Encerrar', aprovar: 'Aprovar', confirmar: 'Confirmar' };

  /** Um toque: faz a ação na própria linha e relê a fila (o servidor confere a regra de novo). */
  agir1(i: ItemFilaDoDia, a: string | null | undefined = i.acao) {
    if (!a || this.ocupado() !== null) return;
    const pedidos: Record<string, () => Observable<unknown>> = {
      chegou: () => this.consultas.checkIn(i.consultaId),
      chamar: () => this.consultas.chamar(i.consultaId),
      encerrar: () => this.consultas.finalizar(i.consultaId),
      aprovar: () => this.consultas.mudarEstado(i.consultaId, 'agendada', null),
      confirmar: () => this.consultas.mudarEstado(i.consultaId, 'confirmada', null),
      atendida: () => this.consultas.mudarEstado(i.consultaId, 'atendida', null),
      faltou: () => this.consultas.mudarEstado(i.consultaId, 'faltou', null)
    };
    const feito: Record<string, string> = {
      chegou: `${i.paciente} chegou.`, chamar: `Chamando ${i.paciente}.`, encerrar: `Atendimento de ${i.paciente} encerrado.`,
      aprovar: `Pedido de ${i.paciente} aprovado.`, confirmar: `Consulta de ${i.paciente} confirmada.`,
      atendida: `${i.paciente}: consulta atendida.`, faltou: `Falta de ${i.paciente} registrada.`
    };
    this.confirmandoFalta.set(null);
    this.ocupado.set(i.consultaId);
    pedidos[a]().subscribe({
      next: () => { this.ocupado.set(null); this.toast.sucesso(feito[a]); this.carregarFila(); },
      error: e => { this.ocupado.set(null); this.toast.erro(erroAo(e, 'fazer isso agora')); this.carregarFila(); }
    });
  }

  /** A falta não se desfaz: pergunta na própria linha, como na sala de espera. */
  confirmandoFalta = signal<number | null>(null);
  pedirFalta(i: ItemFilaDoDia) { this.confirmandoFalta.set(i.consultaId); setTimeout(() => document.getElementById('falta-sim-' + i.consultaId)?.focus()); }
  voltarDaFalta(i: ItemFilaDoDia) { this.confirmandoFalta.set(null); setTimeout(() => document.getElementById('falta-' + i.consultaId)?.focus()); }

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
  agir = computed(() => [...(this.fila()?.itens ?? []).filter(i => i.precisaAgir), ...(this.fila()?.esquecidos ?? []), ...(this.fila()?.vencidas ?? [])]);
  /** Vencidas que ficaram fora da lista (ela traz só as mais recentes), e a conta do que precisa de ação. */
  vencidasFora = computed(() => Math.max(0, (this.fila()?.totalVencidas ?? 0) - (this.fila()?.vencidas?.length ?? 0)));
  totalAgir = computed(() => this.agir().length + this.vencidasFora());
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

  /** Só para quem configura a clínica, e só enquanto falta algum passo. Se não carregar, não atrapalha o dia. */
  private passos = signal<Onboarding | null>(null);
  implantacao = computed(() => {
    const p = this.passos();
    if (!p || p.concluido) return null;
    const conta = p.passos.filter(x => !x.opcional), proximo = conta.find(x => !x.feito);
    return proximo ? { feitos: conta.filter(x => x.feito).length, total: conta.length, proximo: proximo.nome || proximo.titulo } : null;
  });

  ngOnInit() {
    if (this.auth.pode('configurar_clinica')) this.clinica.primeirosPassos().subscribe({ next: p => this.passos.set(p), error: () => { } });
    if (!this.auth.pode('ver_agenda')) return;
    this.carregarFila();
    this.carregarMetricas();
  }

  /** O que o médico escolheu ver; nulo = o servidor decide como abrir. Vale também ao trocar de dia. */
  private escopo = signal<EscopoDaFila | null>(null);
  soMinhas = computed(() => this.fila()?.escopo === 'minhas');
  mostrar(e: EscopoDaFila) { if (this.fila()?.escopo !== e) { this.escopo.set(e); this.carregarFila(); } }

  private pedido = 0;
  carregarFila() {
    const este = ++this.pedido; // trocar rápido de dia ou de escopo: só a última resposta vale
    this.carregandoFila.set(true);
    this.servico.filaDoDia(this.dia(), this.escopo()).subscribe({
      next: f => { if (este !== this.pedido) return; this.fila.set(f); this.erroFila.set(''); this.carregandoFila.set(false); },
      error: e => { if (este !== this.pedido) return; this.fila.set(null); this.erroFila.set(erroAo(e, 'carregar a fila do dia')); this.carregandoFila.set(false); }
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
  /** Vencidas e esquecidos são de outro dia: a agenda abre no dia da consulta. */
  diaDe(i: ItemFilaDoDia) { return i.inicio.slice(0, 10); }
  hora(i: ItemFilaDoDia) { return i.inicio.split('T')[1]?.slice(0, 5) ?? ''; }
  taxa(v: number | null) { return v === null ? '—' : `${v}%`; }
  /** Link de discagem: só os dígitos, com +55 quando o número veio sem o país. */
  tel(t: string) { const d = t.replace(/\D/g, ''); return `tel:+${d.length <= 11 ? '55' + d : d}`; }
  dataBr(iso: string) { const [a, m, d] = iso.split('-'); return `${d}/${m}/${a}`; }
}
