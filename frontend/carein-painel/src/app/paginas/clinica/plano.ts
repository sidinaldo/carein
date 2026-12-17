import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { concat, last } from 'rxjs';
import { PlanoServico, ESTADOS_PLANO, diaBr, reais } from '../../nucleo/servicos/plano.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { CobrancaPlano, PlanoDaClinica } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../lgpd/lgpd';

/** O plano da clínica, na tela Clínica (Fase 4, bloco 5). Estado, prazo, aviso e o que dá para
 * pagar vêm do servidor. Assinar = mensalidade no Asaas (Pix, boleto ou cartão, à escolha na página dele). */
@Component({
  selector: 'app-plano-clinica',
  imports: [FormsModule],
  templateUrl: './plano.html',
  styleUrl: './plano.css'
})
export class PlanoClinica implements OnInit {
  private servico = inject(PlanoServico);
  private toast = inject(ToastServico);
  plano = signal<PlanoDaClinica | null>(null);
  documento = signal('');
  assinando = signal(false);

  ngOnInit() { this.carregar(); }
  carregar() {
    this.servico.obter().subscribe({
      next: p => { this.plano.set(p); this.documento.set(p.documentoCobranca ?? ''); },
      error: () => { }
    });
  }

  assinar() {
    const p = this.plano();
    if (!p || !this.documento().trim()) { this.toast.erro('Informe o CPF ou CNPJ de quem paga.'); return; }
    this.assinando.set(true);
    const passos = this.documento().trim() === (p.documentoCobranca ?? '')
      ? this.servico.assinar()
      : concat(this.servico.documento(this.documento().trim()), this.servico.assinar());
    passos.pipe(last()).subscribe({
      next: c => {
        this.assinando.set(false);
        this.carregar();
        const url = (c as CobrancaPlano | null)?.urlPagamento;
        if (url) window.open(url, '_blank', 'noopener');
      },
      error: e => { this.assinando.set(false); this.carregar(); this.toast.erro(erroAo(e, 'assinar o plano')); }
    });
  }

  estado(e: string) { return ESTADOS_PLANO[e] ?? e; }
  dia(s: string | null) { return diaBr(s); }
  quando(s: string | null) { return s ? dataBr(s) : '—'; }
  valor(c: number | null) { return reais(c); }
  ruim(e: string) { return e === 'piloto_vencido' || e === 'vencido' || e === 'cancelado'; }
}
