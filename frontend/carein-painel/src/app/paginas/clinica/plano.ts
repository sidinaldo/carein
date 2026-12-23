import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { concat, last } from 'rxjs';
import { PlanoServico, ESTADOS_PLANO, diaBr, reais } from '../../nucleo/servicos/plano.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { CancelamentoPlano, CobrancaPlano, OpcaoDowngrade, OpcaoUpgrade, Periodicidade, PlanoDaClinica } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../lgpd/lgpd';
import { avisoDocumento, plural } from '../../nucleo/ui/texto';
import { RouterLink } from '@angular/router';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { Situacao } from '../../nucleo/ui/situacao';
import { EstadoEnvio } from '../../nucleo/ui/estado-envio';
import { QueroContratar } from './quero-contratar';

/** O plano da clínica, na tela Clínica (Fase 4, bloco 5). Estado, prazo, aviso e o que dá para
 * pagar vêm do servidor. Assinar = mensalidade no Asaas (Pix, boleto ou cartão, à escolha na página dele). */
@Component({
  selector: 'app-plano-clinica',
  imports: [FormsModule, RouterLink, Situacao, EstadoEnvio, TrazerParaVista, QueroContratar],
  templateUrl: './plano.html',
  styleUrl: './plano.css'
})
export class PlanoClinica implements OnInit {
  private servico = inject(PlanoServico);
  private toast = inject(ToastServico);
  plano = signal<PlanoDaClinica | null>(null);
  documento = signal('');
  assinando = signal(false);
  periodicidade = signal<Periodicidade>('mensal');
  cancelamento = signal<CancelamentoPlano | null>(null);
  cancelando = signal(false);
  /** Ação do anual esperando confirmação: não renovar ou passar ao mensal. */
  confirmarAnual = signal<'nao_renovar' | 'mensal' | null>(null);
  upgrades = signal<OpcaoUpgrade[] | null>(null);
  escolhido = signal<OpcaoUpgrade | null>(null);
  ocupado = signal(false);
  downgrades = signal<OpcaoDowngrade[] | null>(null);
  menorEscolhido = signal<OpcaoDowngrade | null>(null);
  /** Mensal → anual: forma escolhida, esperando confirmação. */
  paraAnual = signal<Periodicidade | null>(null);

  ngOnInit() { this.carregar(); }
  /** Validação junto do campo de CPF/CNPJ, depois que a pessoa passou por ele (o servidor decide ao salvar). */
  tocouDocumento = signal(false);
  avisoDoc = computed(() => {
    if (!this.tocouDocumento()) return '';
    if (!this.documento().trim()) return 'Informe o CPF ou CNPJ de quem paga.';
    return avisoDocumento(this.documento());
  });
  /** Falha ao carregar o plano: erro com "Tentar de novo", nunca a tela em branco. */
  erroCarga = signal('');
  carregar() {
    this.erroCarga.set('');
    this.servico.obter().subscribe({
      next: p => {
        this.plano.set(p); this.documento.set(p.documentoCobranca ?? '');
      },
      error: e => this.erroCarga.set(erroAo(e, 'carregar o plano'))
    });
  }

  assinar() {
    const p = this.plano();
    if (!p || !this.documento().trim()) { this.tocouDocumento.set(true); this.toast.erro('Informe o CPF ou CNPJ de quem paga.'); return; }
    this.assinando.set(true);
    const passos = this.documento().trim() === (p.documentoCobranca ?? '')
      ? this.servico.assinar(this.periodicidade())
      : concat(this.servico.documento(this.documento().trim()), this.servico.assinar(this.periodicidade()));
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

  simularCancelamento() {
    this.servico.simularCancelamento().subscribe({
      next: c => this.cancelamento.set(c),
      error: e => this.toast.erro(erroAo(e, 'simular o cancelamento'))
    });
  }

  confirmarCancelamento() {
    this.cancelando.set(true);
    this.servico.cancelar().subscribe({
      next: c => { this.cancelando.set(false); this.cancelamento.set(c); this.toast.sucesso('Assinatura cancelada.'); this.carregar(); },
      error: e => { this.cancelando.set(false); this.toast.erro(erroAo(e, 'cancelar a assinatura')); }
    });
  }

  anual(p: PlanoDaClinica) { return p.periodicidade !== 'mensal'; }

  executarAnual() {
    const acao = this.confirmarAnual();
    if (!acao) return;
    this.ocupado.set(true);
    const pedido = acao === 'nao_renovar' ? this.servico.cancelarRenovacao() : this.servico.passarParaMensal();
    pedido.subscribe({
      next: p => {
        this.ocupado.set(false); this.confirmarAnual.set(null); this.plano.set(p);
        this.toast.sucesso(acao === 'nao_renovar' ? 'Renovação cancelada.' : 'Mensal agendado para o fim do ano.');
      },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, acao === 'nao_renovar' ? 'cancelar a renovação' : 'passar para o mensal')); }
    });
  }

  verUpgrades() {
    this.servico.upgrades().subscribe({
      next: l => { this.upgrades.set(l); this.escolhido.set(null); },
      error: e => this.toast.erro(erroAo(e, 'listar os planos'))
    });
  }

  confirmarUpgrade() {
    const o = this.escolhido();
    if (!o) return;
    this.ocupado.set(true);
    this.servico.trocarPlano(o.id).subscribe({
      next: p => {
        this.ocupado.set(false); this.escolhido.set(null); this.upgrades.set(null); this.plano.set(p);
        this.toast.sucesso(`Plano trocado para ${o.nome}.`);
      },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'trocar de plano')); }
    });
  }

  verDowngrades() {
    this.servico.downgrades().subscribe({
      next: l => { this.downgrades.set(l); this.menorEscolhido.set(null); },
      error: e => this.toast.erro(erroAo(e, 'listar os planos'))
    });
  }

  agendarDowngrade() {
    const o = this.menorEscolhido();
    if (!o) return;
    this.ocupado.set(true);
    this.servico.trocarPlano(o.id).subscribe({
      next: p => {
        this.ocupado.set(false); this.menorEscolhido.set(null); this.downgrades.set(null); this.plano.set(p);
        this.toast.sucesso(`Plano ${o.nome} agendado para ${this.dia(o.valeEm)}.`);
      },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'agendar a troca de plano')); }
    });
  }

  desfazerDowngrade() {
    this.ocupado.set(true);
    this.servico.desfazerTroca().subscribe({
      next: p => { this.ocupado.set(false); this.plano.set(p); this.toast.sucesso('Troca de plano desfeita.'); },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'desfazer a troca de plano')); }
    });
  }

  passarParaAnual() {
    const forma = this.paraAnual();
    if (!forma) return;
    this.ocupado.set(true);
    this.servico.trocarPeriodicidade(forma).subscribe({
      next: p => { this.ocupado.set(false); this.paraAnual.set(null); this.plano.set(p); this.toast.sucesso('Anual agendado para o próximo vencimento.'); },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'passar para o anual')); }
    });
  }

  porForma(f: Periodicidade) { return f === 'anual_12x' ? 'por parcela, em 12x' : f === 'anual_a_vista' ? 'à vista, pelo ano' : 'por mês'; }

  nomePeriodicidade(p: Periodicidade) { return p === 'anual_12x' ? 'anual em 12x' : p === 'anual_a_vista' ? 'anual à vista' : 'mensal'; }

  estado(e: string) { return ESTADOS_PLANO[e] ?? e; }
  readonly plural = plural;
  dia(s: string | null) { return diaBr(s); }
  /** Dias até o vencimento (data local "aaaa-mm-dd…"); null sem data ou já vencido. */
  faltam(s: string | null, hoje = new Date()): number | null {
    if (!s) return null;
    const [a, m, d] = s.slice(0, 10).split('-').map(Number);
    const n = Math.round((new Date(a, m - 1, d).getTime() - new Date(hoje.getFullYear(), hoje.getMonth(), hoje.getDate()).getTime()) / 86400000);
    return n < 0 ? null : n;
  }
  quando(s: string | null) { return s ? dataBr(s) : '—'; }
  valor(c: number | null) { return reais(c); }
  /** O teto que a barra mede: só o LIMITE do plano (incluídos no preço não são teto: passa e paga o adicional). */
  tetoProfissionais(p: PlanoDaClinica): { teto: number; nota: string } | null {
    if (p.limiteProfissionais === null) return null;
    return { teto: p.limiteProfissionais, nota: p.profissionaisAtivos > p.limiteProfissionais
      ? 'Acima do plano: os atuais continuam; novos só depois de desativar alguém.'
      : p.profissionaisAtivos === p.limiteProfissionais ? 'Limite atingido: para mais um, troque de plano.' : 'Dentro do plano.' };
  }
  /** Sem limite: quantos o preço inclui e quanto custa cada um a mais. */
  notaProfissionais(p: PlanoDaClinica) {
    const adicional = p.precoProfissionalAdicionalCentavos !== null ? `+${this.valor(p.precoProfissionalAdicionalCentavos)} por profissional adicional por mês.` : '';
    if (p.profissionaisIncluidos === null) return 'Sem limite no plano.';
    const extra = Math.max(0, p.profissionaisAtivos - p.profissionaisIncluidos);
    return `${p.profissionaisIncluidos} incluídos no preço${extra ? `, ${extra} ${extra === 1 ? 'adicional' : 'adicionais'}` : ''}. ${adicional}`.trim();
  }
  pct(n: number, teto: number) { return teto > 0 ? Math.min(100, Math.round(100 * n / teto)) : 0; }
  ruim(e: string) { return e === 'piloto_vencido' || e === 'vencido' || e === 'cancelado'; }
}
