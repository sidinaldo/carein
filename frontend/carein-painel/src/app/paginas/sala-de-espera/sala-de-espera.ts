import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, Subscription, merge } from 'rxjs';
import { SalaDeEsperaServico } from '../../nucleo/servicos/sala-de-espera.servico';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Consulta, ItemSalaDeEspera, ItemSalaDeEsperaEsquecido, Profissional, SalaDeEspera } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';

export type ColunaSala = 'aChegar' | 'naSala' | 'emAtendimento';
/** Espera a partir da qual a sala avisa (vermelho + ícone). */
const ESPERA_LONGA_MIN = 30;

/** Releitura periódica só para os minutos de espera andarem; mudança de verdade chega pelo SignalR. */
const RELER_MS = 60_000;

/** ===================== A SALA DE ESPERA (Fase 4, bloco 1) =====================
 *  Hoje, em três colunas: a chegar, na sala, em atendimento. Check-in, chamar, encerrar e desfazer a
 *  chegada — cada botão aparece só quando o servidor diz que pode. Atraso e espera vêm prontos.
 *  Ao vivo: outra recepcionista registrou a chegada, ou o médico chamou da sala dele, a tela relê.
 *  ============================================================================== */
@Component({
  selector: 'app-sala-de-espera',
  imports: [FormsModule, Situacao],
  templateUrl: './sala-de-espera.html',
  styleUrl: './sala-de-espera.css'
})
export class SalaDeEsperaPagina implements OnInit, OnDestroy {
  private servico = inject(SalaDeEsperaServico);
  private consultas = inject(ConsultasServico);
  private cadastros = inject(CadastrosServico);
  private aoVivo = inject(AoVivoServico);
  private toast = inject(ToastServico);

  sala = signal<SalaDeEspera | null>(null);
  profissionais = signal<Profissional[]>([]);
  profissionalId = signal<number | null>(null);
  erro = signal('');
  ocupado = signal<number | null>(null);
  /** No celular uma coluna por vez; abre em "Na sala" quando tem gente lá. */
  aba = signal<ColunaSala>('aChegar');
  private abaEscolhida = false;
  readonly colunas: { chave: ColunaSala; nome: string; curto: string; estado: string }[] = [
    { chave: 'aChegar', nome: 'A chegar', curto: 'A chegar', estado: 'agendada' },
    { chave: 'naSala', nome: 'Na sala', curto: 'Na sala', estado: 'aguardando' },
    { chave: 'emAtendimento', nome: 'Em atendimento', curto: 'Atendendo', estado: 'em_atendimento' }
  ];
  nomeProfissional = computed(() => this.profissionais().find(p => p.id === this.profissionalId())?.nome ?? null);

  private inscricao?: Subscription;
  private relogio?: ReturnType<typeof setInterval>;

  ngOnInit() {
    this.cadastros.profissionais(false).subscribe({ next: p => this.profissionais.set(p), error: () => { } });
    this.carregar();
    this.inscricao = merge(this.aoVivo.agenda$, this.aoVivo.reconectou$).subscribe(() => this.carregar());
    this.relogio = setInterval(() => this.carregar(), RELER_MS);
  }
  ngOnDestroy() { this.inscricao?.unsubscribe(); if (this.relogio) clearInterval(this.relogio); }

  carregar() {
    this.servico.obter(this.profissionalId()).subscribe({
      next: s => {
        this.sala.set(s); this.erro.set('');
        if (!this.abaEscolhida) this.aba.set(s.naSala.length ? 'naSala' : s.aChegar.length || !s.emAtendimento.length ? 'aChegar' : 'emAtendimento');
      },
      error: e => this.erro.set(erroAo(e, 'carregar a sala de espera'))
    });
  }
  filtrar(id: number | null) { this.profissionalId.set(id); this.carregar(); }
  escolherAba(c: ColunaSala) { this.aba.set(c); this.abaEscolhida = true; }
  itens(s: SalaDeEspera, c: ColunaSala) { return s[c]; }
  esperaLonga(i: ItemSalaDeEspera) { return (i.esperaMinutos ?? 0) >= ESPERA_LONGA_MIN; }

  checkIn(i: ItemSalaDeEspera) { this.agir(i, this.consultas.checkIn(i.consultaId), `${i.paciente} chegou.`, 'registrar a chegada'); }
  desfazer(i: ItemSalaDeEspera) { this.agir(i, this.consultas.desfazerCheckIn(i.consultaId), 'Chegada desfeita.', 'desfazer a chegada'); }
  chamar(i: ItemSalaDeEspera) { this.agir(i, this.consultas.chamar(i.consultaId), `${i.paciente} chamado.`, 'chamar o paciente'); }
  encerrarEChamar(i: ItemSalaDeEspera) {
    this.agir(i, this.consultas.encerrarEChamar(i.consultaId), `Atendimento de ${i.encerraAntes} encerrado. ${i.paciente} chamado.`, 'encerrar e chamar');
  }
  finalizarEsquecido(e: ItemSalaDeEsperaEsquecido) {
    this.agir({ consultaId: e.consultaId } as ItemSalaDeEspera, this.consultas.finalizar(e.consultaId), `Atendimento de ${e.paciente} encerrado.`, 'encerrar o atendimento');
  }
  finalizar(i: ItemSalaDeEspera) { this.agir(i, this.consultas.finalizar(i.consultaId), 'Atendimento encerrado.', 'encerrar o atendimento'); }

  private agir(i: ItemSalaDeEspera, pedido: Observable<Consulta>, ok: string, acao: string) {
    this.ocupado.set(i.consultaId);
    pedido.subscribe({
      next: () => { this.ocupado.set(null); this.toast.sucesso(ok); this.carregar(); },
      error: e => { this.ocupado.set(null); this.toast.erro(erroAo(e, acao)); this.carregar(); }
    });
  }

  readonly plural = plural;
  minutos(n: number) { return n < 60 ? `${n} min` : `${Math.floor(n / 60)} h ${String(n % 60).padStart(2, '0')}`; }
  dataBr(iso: string) { const [a, m, d] = iso.split('-'); return `${d}/${m}/${a}`; }
}
