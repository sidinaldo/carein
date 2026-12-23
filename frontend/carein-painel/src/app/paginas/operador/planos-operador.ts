import { Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DadosPlano, PlanoCatalogo, PreviaDePlano } from '../../nucleo/modelos';
import { reais } from '../../nucleo/servicos/plano.servico';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { PreviaPlano } from './previa-plano';

/** O catálogo de planos do operador: lista, criar e editar (com a prévia do que muda). */
@Component({
  selector: 'app-planos-operador',
  imports: [FormsModule, Situacao, TrazerParaVista, PreviaPlano],
  templateUrl: './planos-operador.html',
  styleUrl: './operador.css'
})
export class PlanosOperador {
  private servico = inject(OperadorServico);
  private toast = inject(ToastServico);

  planos = input.required<PlanoCatalogo[]>();
  carregou = input(true);
  erro = input('');
  recarregar = output<void>();

  editando = signal<DadosPlano & { id: number | null } | null>(null);
  previa = signal<PreviaDePlano | null>(null);
  ocupado = signal(false);
  nomeOriginal = '';
  precoReais = '';
  adicionalReais = '';
  adicionalAnualReais = '';
  anualReais = '';
  private dados: DadosPlano | null = null;

  novoPlano() {
    this.previa.set(null);
    this.precoReais = '';
    this.editando.set({ id: null, codigo: '', nome: '', descricao: null, gratuito: false, precoMensalCentavos: null, whatsappOficial: true, limiteConexoes: 5, ativo: true, limiteProfissionais: null,
      profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null, precoAnualParcelaCentavos: null, precoAnualProfissionalAdicionalCentavos: null, visivelNaVenda: true });
    this.adicionalReais = ''; this.anualReais = ''; this.adicionalAnualReais = '';
  }

  editarPlano(p: PlanoCatalogo) {
    this.previa.set(null); this.nomeOriginal = p.nome;
    this.precoReais = p.precoMensalCentavos === null ? '' : (p.precoMensalCentavos / 100).toFixed(2).replace('.', ',');
    this.editando.set({ id: p.id, nome: p.nome, descricao: p.descricao, gratuito: p.gratuito, precoMensalCentavos: p.precoMensalCentavos,
      whatsappOficial: p.whatsappOficial, limiteConexoes: p.limiteConexoes, ativo: p.ativo,
      limiteProfissionais: p.limiteProfissionais, profissionaisIncluidos: p.profissionaisIncluidos,
      precoProfissionalAdicionalCentavos: p.precoProfissionalAdicionalCentavos, precoAnualParcelaCentavos: p.precoAnualParcelaCentavos,
      precoAnualProfissionalAdicionalCentavos: p.precoAnualProfissionalAdicionalCentavos, visivelNaVenda: p.visivelNaVenda });
    this.adicionalReais = paraReais(p.precoProfissionalAdicionalCentavos); this.anualReais = paraReais(p.precoAnualParcelaCentavos);
    this.adicionalAnualReais = paraReais(p.precoAnualProfissionalAdicionalCentavos);
  }

  /** A frase junto do campo de valor em reais ('' = em branco ou válido): a mesma conta do Salvar. */
  avisoReais(t: string): string {
    return Number.isNaN(deReais(t)) ? 'Valor inválido. Use, por exemplo, 29,00 (maior que zero), ou deixe em branco.' : '';
  }

  /** Editar plano com clínicas mostra antes o que muda; plano novo, vazio ou só o nome salva direto. */
  salvarCatalogo() {
    const e = this.editando();
    const dados = this.montar();
    if (!e || !dados) return;
    this.dados = dados;
    const clinicas = this.planos().find(p => p.id === e.id)?.clinicas ?? 0;
    if (e.id === null || !clinicas) { this.gravar(); return; }
    this.ocupado.set(true);
    this.servico.previaDoPlano(e.id, dados).subscribe({
      next: v => { this.ocupado.set(false); if (v.mudancas.length || v.acima.length) this.previa.set(v); else this.gravar(); },
      error: err => { this.ocupado.set(false); this.falhou(err, 'ver o que muda no plano'); }
    });
  }

  private montar(): DadosPlano | null {
    const e = this.editando();
    if (!e) return null;
    const preco = e.gratuito ? null : deReais(this.precoReais);
    if (Number.isNaN(preco)) { this.toast.erro('Preço inválido. Deixe em branco enquanto não houver preço.'); return null; }
    const adicional = deReais(this.adicionalReais), anual = e.gratuito ? null : deReais(this.anualReais);
    const adicionalAnual = e.gratuito ? null : deReais(this.adicionalAnualReais);
    if (Number.isNaN(adicional) || Number.isNaN(anual) || Number.isNaN(adicionalAnual)) { this.toast.erro('Valor inválido. Use, por exemplo, 29,00.'); return null; }
    const { id: _, ...resto } = e;
    return { ...resto, precoMensalCentavos: preco, limiteConexoes: Number(e.limiteConexoes), limiteProfissionais: inteiro(e.limiteProfissionais),
      profissionaisIncluidos: inteiro(e.profissionaisIncluidos), precoProfissionalAdicionalCentavos: adicional, precoAnualParcelaCentavos: anual,
      precoAnualProfissionalAdicionalCentavos: adicionalAnual };
  }

  gravar() {
    const e = this.editando();
    if (!e || !this.dados) return;
    const pedido = e.id === null ? this.servico.criarPlano(this.dados)
      : this.servico.alterarPlano(e.id, { ...this.dados, confirmarExcedente: !!this.previa()?.acima.length });
    this.ocupado.set(true);
    pedido.subscribe({
      next: () => { this.ocupado.set(false); this.fechar(); this.toast.sucesso('Plano salvo.'); this.recarregar.emit(); },
      error: err => { this.ocupado.set(false); this.falhou(err, 'salvar o plano'); }
    });
  }
  fechar() { this.editando.set(null); this.previa.set(null); this.dados = null; }

  campoPlano<K extends keyof DadosPlano>(k: K, v: DadosPlano[K]) {
    const e = this.editando();
    if (e) this.editando.set({ ...e, [k]: v });
    this.previa.set(null);
  }

  valor(c: number | null) { return reais(c); }

  private falhou(e: unknown, acao: string) {
    const frase = this.servico.falha(e, acao);
    if (this.servico.temChave()) this.toast.erro(frase);
  }
}

/** Centavos -> "29,00" (vazio quando nulo). */
function paraReais(c: number | null): string { return c === null ? '' : (c / 100).toFixed(2).replace('.', ','); }
/** "29,00" -> 2900; vazio = null; inválido = NaN. */
function deReais(t: string): number | null {
  const x = (t ?? '').trim().replace(/\./g, '').replace(',', '.');
  if (!x) return null;
  const n = Math.round(Number(x) * 100);
  return n > 0 ? n : NaN;
}
/** Campo numérico em branco = nulo. */
function inteiro(v: number | string | null): number | null { return v === null || String(v).trim() === '' ? null : Number(v); }
