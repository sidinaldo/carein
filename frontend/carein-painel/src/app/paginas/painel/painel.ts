import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { PainelServico } from '../../nucleo/servicos/painel.servico';
import { FilaDoDia, ItemFilaDoDia, MetricasPainel } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

export const SITUACOES: Record<string, string> = {
  nao_respondeu: 'Não respondeu', sem_lembrete: 'Sem lembrete', aguardando_aprovacao: 'Pedido do portal',
  aguardando_lembrete: 'Lembrete ainda vai sair', confirmou: 'Confirmou', cancelou: 'Cancelou', remarcou: 'Remarcou',
  chegou: 'Na sala de espera', em_atendimento: 'Em atendimento', atendida: 'Atendida', faltou: 'Faltou'
};

function hojeLocal(): string {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

function somarDias(iso: string, n: number): string {
  const [a, m, d] = iso.split('-').map(Number);
  const x = new Date(a, m - 1, d + n);
  return `${x.getFullYear()}-${String(x.getMonth() + 1).padStart(2, '0')}-${String(x.getDate()).padStart(2, '0')}`;
}

/** O PAINEL DA RECEPÇÃO (Fase 3, bloco 5), na página inicial: a fila do dia — quem precisa da
 *  recepção primeiro — e as métricas do piloto. A situação de cada consulta vem do servidor. */
@Component({
  selector: 'app-painel',
  imports: [FormsModule, RouterLink],
  templateUrl: './painel.html',
  styleUrl: './painel.css'
})
export class Painel implements OnInit {
  auth = inject(AuthServico);
  private servico = inject(PainelServico);

  dia = signal(hojeLocal());
  fila = signal<FilaDoDia | null>(null);
  de = signal(somarDias(hojeLocal(), -29));
  ate = signal(hojeLocal());
  metricas = signal<MetricasPainel | null>(null);
  erro = signal('');

  agir = computed(() => (this.fila()?.itens ?? []).filter(i => i.precisaAgir));
  resto = computed(() => (this.fila()?.itens ?? []).filter(i => !i.precisaAgir));

  ngOnInit() {
    if (!this.auth.pode('ver_agenda')) return;
    this.carregarFila();
    this.carregarMetricas();
  }

  carregarFila() {
    this.servico.filaDoDia(this.dia()).subscribe({ next: f => this.fila.set(f), error: e => this.erro.set(erroAo(e, 'carregar a fila do dia')) });
  }

  carregarMetricas() {
    this.servico.metricas(this.de(), this.ate()).subscribe({
      next: m => { this.metricas.set(m); this.erro.set(''); },
      error: e => this.erro.set(erroAo(e, 'carregar as métricas'))
    });
  }

  mudarDia(v: string) { if (v) { this.dia.set(v); this.carregarFila(); } }
  andar(n: number) { this.mudarDia(somarDias(this.dia(), n)); }
  periodo(de: string, ate: string) { if (de && ate) { this.de.set(de); this.ate.set(ate); this.carregarMetricas(); } }

  rotulo(s: string) { return SITUACOES[s] ?? s; }
  hora(i: ItemFilaDoDia) { return i.inicio.split('T')[1]; }
  taxa(v: number | null) { return v === null ? '—' : `${v}%`; }
}
