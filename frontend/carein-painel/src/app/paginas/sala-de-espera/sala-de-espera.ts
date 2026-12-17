import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, Subscription, merge } from 'rxjs';
import { SalaDeEsperaServico } from '../../nucleo/servicos/sala-de-espera.servico';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Consulta, ItemSalaDeEspera, Profissional, SalaDeEspera } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

/** Releitura periódica só para os minutos de espera andarem; mudança de verdade chega pelo SignalR. */
const RELER_MS = 60_000;

/** ===================== A SALA DE ESPERA (Fase 4, bloco 1) =====================
 *  Hoje, em três colunas: a chegar, na sala, em atendimento. Check-in, chamar, encerrar e desfazer a
 *  chegada — cada botão aparece só quando o servidor diz que pode. Atraso e espera vêm prontos.
 *  Ao vivo: outra recepcionista registrou a chegada, ou o médico chamou da sala dele, a tela relê.
 *  ============================================================================== */
@Component({
  selector: 'app-sala-de-espera',
  imports: [FormsModule],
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
      next: s => { this.sala.set(s); this.erro.set(''); },
      error: e => this.erro.set(erroAo(e, 'carregar a sala de espera'))
    });
  }
  filtrar(id: number | null) { this.profissionalId.set(id); this.carregar(); }

  checkIn(i: ItemSalaDeEspera) { this.agir(i, this.consultas.checkIn(i.consultaId), `${i.paciente} chegou.`, 'registrar a chegada'); }
  desfazer(i: ItemSalaDeEspera) { this.agir(i, this.consultas.desfazerCheckIn(i.consultaId), 'Chegada desfeita.', 'desfazer a chegada'); }
  chamar(i: ItemSalaDeEspera) { this.agir(i, this.consultas.chamar(i.consultaId), `${i.paciente} chamado.`, 'chamar o paciente'); }
  finalizar(i: ItemSalaDeEspera) { this.agir(i, this.consultas.finalizar(i.consultaId), 'Atendimento encerrado.', 'encerrar o atendimento'); }

  private agir(i: ItemSalaDeEspera, pedido: Observable<Consulta>, ok: string, acao: string) {
    this.ocupado.set(i.consultaId);
    pedido.subscribe({
      next: () => { this.ocupado.set(null); this.toast.sucesso(ok); this.carregar(); },
      error: e => { this.ocupado.set(null); this.toast.erro(erroAo(e, acao)); this.carregar(); }
    });
  }

  minutos(n: number) { return n < 60 ? `${n} min` : `${Math.floor(n / 60)} h ${String(n % 60).padStart(2, '0')}`; }
  dataBr(iso: string) { const [a, m, d] = iso.split('-'); return `${d}/${m}/${a}`; }
}
