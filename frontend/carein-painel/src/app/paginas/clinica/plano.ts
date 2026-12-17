import { Component, OnInit, inject, signal } from '@angular/core';
import { PlanoServico, ESTADOS_PLANO, diaBr, reais } from '../../nucleo/servicos/plano.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { PlanoDaClinica } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../lgpd/lgpd';

/** O plano da clínica, na tela Clínica (Fase 4, bloco 5). Estado, prazo e aviso vêm do servidor. */
@Component({
  selector: 'app-plano-clinica',
  templateUrl: './plano.html',
  styleUrl: './plano.css'
})
export class PlanoClinica implements OnInit {
  private servico = inject(PlanoServico);
  private toast = inject(ToastServico);
  plano = signal<PlanoDaClinica | null>(null);
  pagando = signal(false);

  ngOnInit() { this.carregar(); }
  carregar() { this.servico.obter().subscribe({ next: p => this.plano.set(p), error: () => { } }); }

  pagar() {
    this.pagando.set(true);
    this.servico.cobrar().subscribe({
      next: c => {
        this.pagando.set(false);
        this.carregar();
        if (c.urlPagamento) window.open(c.urlPagamento, '_blank', 'noopener');
      },
      error: e => { this.pagando.set(false); this.toast.erro(erroAo(e, 'gerar a cobrança')); }
    });
  }

  estado(e: string) { return ESTADOS_PLANO[e] ?? e; }
  dia(s: string | null) { return diaBr(s); }
  quando(s: string | null) { return s ? dataBr(s) : '—'; }
  valor(c: number | null) { return reais(c); }
  ruim(e: string) { return e === 'piloto_vencido' || e === 'vencido' || e === 'cancelado'; }
}
