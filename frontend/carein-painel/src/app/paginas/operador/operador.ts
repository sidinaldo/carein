import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { ClinicaDoOperador, DadosPlano, DetalheClinicaOperador, PlanoCatalogo, UsuarioDoOperador } from '../../nucleo/modelos';
import { ESTADOS_PLANO, diaBr, reais } from '../../nucleo/servicos/plano.servico';
import { erroAo } from '../../nucleo/erros';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { CampoData } from '../../nucleo/ui/campos-data-hora';

const PAPEIS: Record<string, string> = { dono: 'Dono', recepcionista: 'Recepção', medico: 'Profissional' };
const ACOES: Record<string, string> = {
  clinica_criada: 'Clínica criada', clinica_bloqueada: 'Bloqueada', clinica_desbloqueada: 'Desbloqueada',
  convite_reenviado_operador: 'Convite reenviado', whatsapp_oficial_alterado: 'WhatsApp oficial alterado',
  limite_conexoes_alterado: 'Limite de números alterado', plano_alterado: 'Plano alterado',
  cobranca_paga: 'Mensalidade paga', cobranca_recusada: 'Pagamento recusado (valor não confere)'
};
const STATUS: Record<string, string> = {
  conectado: 'Conectado', conectando: 'Conectando', desconectado: 'Desconectado', offline: 'Fora do ar', nao_criada: 'Não criada'
};

/** Tela do operador SoftIO (Fase 4, bloco 6). Fora do shell da clínica: quem entra aqui não é usuário
 *  de clínica, é o operador com a chave. Todas as regras (o que aparece, quem pode receber convite,
 *  bloquear com motivo) são do servidor; a tela só mostra e pede. */
@Component({
  selector: 'app-operador',
  imports: [FormsModule, Situacao, CampoData, TrazerParaVista],
  templateUrl: './operador.html',
  styleUrl: './operador.css'
})
export class OperadorPagina {
  protected servico = inject(OperadorServico);
  private toast = inject(ToastServico);

  chaveDigitada = '';
  erroChave = signal('');
  entrando = signal(false);
  clinicas = signal<ClinicaDoOperador[] | null>(null);
  detalhe = signal<DetalheClinicaOperador | null>(null);
  motivo = '';
  pedindoBloqueio = signal(false);
  ocupado = signal(false);
  link = signal<{ nome: string; url: string; expiraEm: string } | null>(null);

  // Plano (Fase 4, bloco 5)
  planos = signal<PlanoCatalogo[]>([]);
  planoEscolhido: number | null = null;
  pilotoAte = '';
  editando = signal<DadosPlano & { id: number | null } | null>(null);
  precoReais = '';
  adicionalReais = '';
  adicionalAnualReais = '';
  anualReais = '';

  entrar() {
    if (!this.chaveDigitada.trim()) return;
    this.servico.usar(this.chaveDigitada);
    this.chaveDigitada = '';
    this.entrando.set(true);
    this.erroChave.set('');
    this.carregar();
  }

  sair() {
    this.servico.esquecer();
    this.clinicas.set(null);
    this.detalhe.set(null);
    this.link.set(null);
  }

  /** Falha ao carregar a lista: a tabela diz que não carregou, nunca "Nenhuma clínica ainda". */
  erroClinicas = signal('');
  erroPlanos = signal('');
  carregouPlanos = signal(false);
  carregar() {
    this.erroClinicas.set(''); this.erroPlanos.set('');
    this.servico.clinicas().subscribe({
      next: l => { this.clinicas.set(l); this.entrando.set(false); },
      error: e => { this.erroClinicas.set(erroAo(e, 'carregar as clínicas')); this.falhou(e, 'carregar as clínicas'); }
    });
    this.servico.planos().subscribe({
      next: p => { this.planos.set(p); this.carregouPlanos.set(true); },
      error: e => { this.erroPlanos.set(erroAo(e, 'carregar os planos')); this.falhou(e, 'carregar os planos'); }
    });
  }

  abrir(id: number) {
    this.link.set(null);
    this.pedindoBloqueio.set(false);
    this.motivo = '';
    this.servico.detalhe(id).subscribe({
      next: d => {
        this.detalhe.set(d);
        this.planoEscolhido = this.planos().find(p => p.codigo === d.clinica.plano?.codigo)?.id ?? null;
        this.pilotoAte = d.clinica.plano?.gratuito ? (d.clinica.plano.venceEm ?? '') : '';
      },
      error: e => this.falhou(e, 'abrir a clínica')
    });
  }

  bloquear() {
    const d = this.detalhe();
    if (!d) return;
    this.ocupado.set(true);
    this.servico.bloquear(d.clinica.id, this.motivo).subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Clínica bloqueada. As sessões caíram e nada sai até o desbloqueio.'); this.atualizar(d.clinica.id); },
      error: e => { this.ocupado.set(false); this.falhou(e, 'bloquear a clínica'); }
    });
  }

  desbloquear() {
    const d = this.detalhe();
    if (!d) return;
    this.ocupado.set(true);
    this.servico.desbloquear(d.clinica.id).subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Clínica desbloqueada. A equipe precisa entrar de novo.'); this.atualizar(d.clinica.id); },
      error: e => { this.ocupado.set(false); this.falhou(e, 'desbloquear a clínica'); }
    });
  }

  convite(u: UsuarioDoOperador) {
    const d = this.detalhe();
    if (!d) return;
    this.servico.convite(d.clinica.id, u.id).subscribe({
      next: c => {
        this.link.set({ nome: u.nome, url: `${location.origin}/convite#${c.token}`, expiraEm: c.expiraEm });
        this.toast.sucesso('Link novo gerado. O anterior deixou de valer.');
      },
      error: e => this.falhou(e, 'gerar o convite')
    });
  }

  escolhidoGratuito() { return this.planos().find(p => p.id === Number(this.planoEscolhido))?.gratuito ?? false; }

  salvarPlanoDaClinica() {
    const d = this.detalhe();
    if (!d || !this.planoEscolhido) return;
    this.ocupado.set(true);
    const ate = this.escolhidoGratuito() && this.pilotoAte ? this.pilotoAte : null;
    this.servico.definirPlano(d.clinica.id, Number(this.planoEscolhido), ate).subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Plano da clínica salvo.'); this.atualizar(d.clinica.id); },
      error: e => { this.ocupado.set(false); this.falhou(e, 'salvar o plano da clínica'); }
    });
  }

  novoPlano() {
    this.precoReais = '';
    this.editando.set({ id: null, codigo: '', nome: '', descricao: null, gratuito: false, precoMensalCentavos: null, whatsappOficial: true, limiteConexoes: 5, ativo: true, limiteProfissionais: null,
      profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null, precoAnualParcelaCentavos: null, precoAnualProfissionalAdicionalCentavos: null });
    this.adicionalReais = ''; this.anualReais = ''; this.adicionalAnualReais = '';
  }

  editarPlano(p: PlanoCatalogo) {
    this.precoReais = p.precoMensalCentavos === null ? '' : (p.precoMensalCentavos / 100).toFixed(2).replace('.', ',');
    this.editando.set({ id: p.id, nome: p.nome, descricao: p.descricao, gratuito: p.gratuito, precoMensalCentavos: p.precoMensalCentavos,
      whatsappOficial: p.whatsappOficial, limiteConexoes: p.limiteConexoes, ativo: p.ativo,
      limiteProfissionais: p.limiteProfissionais, profissionaisIncluidos: p.profissionaisIncluidos,
      precoProfissionalAdicionalCentavos: p.precoProfissionalAdicionalCentavos, precoAnualParcelaCentavos: p.precoAnualParcelaCentavos,
      precoAnualProfissionalAdicionalCentavos: p.precoAnualProfissionalAdicionalCentavos });
    this.adicionalReais = paraReais(p.precoProfissionalAdicionalCentavos); this.anualReais = paraReais(p.precoAnualParcelaCentavos);
    this.adicionalAnualReais = paraReais(p.precoAnualProfissionalAdicionalCentavos);
  }

  /** A frase junto do campo de valor em reais ('' = em branco ou válido): a mesma conta do Salvar. */
  avisoReais(t: string): string {
    return Number.isNaN(deReais(t)) ? 'Valor inválido. Use, por exemplo, 29,00 (maior que zero), ou deixe em branco.' : '';
  }
  salvarCatalogo() {
    const e = this.editando();
    if (!e) return;
    const texto = this.precoReais.trim().replace(/\./g, '').replace(',', '.');
    const preco = e.gratuito || !texto ? null : Math.round(Number(texto) * 100);
    if (preco !== null && !(preco > 0)) { this.toast.erro('Preço inválido. Deixe em branco enquanto não houver preço.'); return; }
    const prof = e.limiteProfissionais === null || String(e.limiteProfissionais).trim() === '' ? null : Number(e.limiteProfissionais);
    const inc = e.profissionaisIncluidos === null || String(e.profissionaisIncluidos).trim() === '' ? null : Number(e.profissionaisIncluidos);
    const adicional = deReais(this.adicionalReais), anual = e.gratuito ? null : deReais(this.anualReais);
    const adicionalAnual = e.gratuito ? null : deReais(this.adicionalAnualReais);
    if (Number.isNaN(adicional) || Number.isNaN(anual) || Number.isNaN(adicionalAnual)) { this.toast.erro('Valor inválido. Use, por exemplo, 29,00.'); return; }
    const dados: DadosPlano = { ...e, precoMensalCentavos: preco, limiteConexoes: Number(e.limiteConexoes), limiteProfissionais: prof,
      profissionaisIncluidos: inc, precoProfissionalAdicionalCentavos: adicional, precoAnualParcelaCentavos: anual,
      precoAnualProfissionalAdicionalCentavos: adicionalAnual };
    const pedido = e.id === null ? this.servico.criarPlano(dados) : this.servico.alterarPlano(e.id, dados);
    this.ocupado.set(true);
    pedido.subscribe({
      next: () => { this.ocupado.set(false); this.editando.set(null); this.toast.sucesso('Plano salvo.'); this.carregar(); },
      error: err => { this.ocupado.set(false); this.falhou(err, 'salvar o plano'); }
    });
  }

  campoPlano<K extends keyof DadosPlano>(k: K, v: DadosPlano[K]) {
    const e = this.editando();
    if (e) this.editando.set({ ...e, [k]: v });
  }

  estadoPlano(e: string) { return ESTADOS_PLANO[e] ?? e; }
  readonly plural = plural;
  dia(s: string | null) { return diaBr(s); }
  valor(c: number | null) { return reais(c); }
  ruimPlano(e: string) { return e === 'piloto_vencido' || e === 'vencido' || e === 'cancelado'; }
  /** Tom da situação do plano (ícone + texto): encerrado/vencido = perigo, perto de vencer = atenção. */
  tomPlano(e: string, avisar: boolean) {
    if (this.ruimPlano(e)) return 'tom_perigo';
    if (avisar || e === 'em_atraso') return 'tom_atencao';
    return e === 'piloto' ? 'tom_info' : 'tom_ok';
  }

  private atualizar(id: number) { this.carregar(); this.abrir(id); }

  /** 401 = chave errada: esquece a chave e volta ao pedido. */
  private falhou(e: unknown, acao: string) {
    this.entrando.set(false);
    if ((e as { status?: number })?.status === 401) {
      this.sair();
      this.erroChave.set('Chave inválida.');
      return;
    }
    this.toast.erro(erroAo(e, acao));
  }

  papel(p: string) { return PAPEIS[p] ?? p; }
  acao(a: string) { return ACOES[a] ?? a; }
  status(s: string) { return STATUS[s] ?? s; }
  br(s: string | null) { return s ? dataBr(s) : '—'; }
  taxa(t: number | null) { return t === null ? '—' : `${t}%`; }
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
