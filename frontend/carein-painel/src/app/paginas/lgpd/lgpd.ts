import { Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AceiteLegal, Encarregado, PrazoSolicitacao, SolicitacaoTitular } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { avisoEmail, avisoTelefone, dataBr, mascaraTelefone } from '../../nucleo/ui/texto';
import { Situacao } from '../../nucleo/ui/situacao';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { PrenderFoco } from '../../nucleo/ui/prender-foco';

export const TIPOS_PEDIDO: Record<string, string> = {
  acesso: 'Acesso aos dados', correcao: 'Correção', exclusao: 'Exclusão', oposicao: 'Não receber mensagens', informacao: 'Informação'
};
export const ESTADOS_PEDIDO: Record<string, string> = { aberta: 'Aberto', atendida: 'Atendido', recusada: 'Recusado' };
/** O tom de cada situação do pedido (ícone + texto, nunca só cor). Prazo vencido é tom_perigo, à parte. */
export const TONS_PEDIDO: Record<string, string> = { aberta: 'tom_info', atendida: 'tom_ok', recusada: 'tom_neutro' };
const FILTROS: [string, string][] = [['aberta', 'Abertos'], ['atendida', 'Atendidos'], ['recusada', 'Recusados'], ['', 'Todos']];
const DIAS_SEMANA = ['dom', 'seg', 'ter', 'qua', 'qui', 'sex', 'sáb'];
/** "aaaa-mm-dd hh:mm" → "seg 04/01/2027" (a data do prazo, sem a hora). */
export function diaDoPrazo(s: string): string {
  const [a, m, d] = s.slice(0, 10).split('-').map(Number);
  const dia = DIAS_SEMANA[new Date(a, m - 1, d).getDay()];
  return `${dia} ${String(d).padStart(2, '0')}/${String(m).padStart(2, '0')}/${a}`;
}

type Canal = 'whatsapp' | 'email' | null;
interface NovoPedido { pacienteId: number | null; nome: string; canal: Canal; contato: string; tipo: string; detalhe: string; }

const VAZIOS: Record<string, string> = { aberta: 'Nenhum pedido aberto.', atendida: 'Nenhum pedido atendido ainda.', recusada: 'Nenhum pedido recusado.', '': 'Nenhum pedido registrado ainda.' };

/** PRIVACIDADE (LGPD, Fase 4, bloco 4): os pedidos do titular com prazo de 15 dias, o encarregado da
 *  clínica e, para o dono, quem aceitou quais termos. A recepção registra; o dono conclui. */
@Component({
  selector: 'app-lgpd',
  imports: [FormsModule, RouterLink, Situacao, FecharComEscape, PrenderFoco, VALIDACAO],
  templateUrl: './lgpd.html',
  styleUrl: './lgpd.css'
})
export class LgpdPagina implements OnInit {
  private servico = inject(LgpdServico);
  private toast = inject(ToastServico);
  private rota = inject(ActivatedRoute);
  auth = inject(AuthServico);

  pedidos = signal<SolicitacaoTitular[]>([]);
  filtro = signal<string>('aberta');
  encarregado = signal<Encarregado>({ nome: null, contato: null });
  aceites = signal<AceiteLegal[]>([]);
  /** O modal "Registrar pedido" (aberto = não nulo). */
  novo = signal<NovoPedido | null>(null);
  /** A recusa do servidor que não é de um campo: fica no rodapé do modal. */
  erroGeral = signal('');
  v = new Validacao<'nome' | 'contato'>(() => { const n = this.novo(); return n ? this.conferirNovo(n) : {}; });
  prazoNovo = signal<PrazoSolicitacao | null>(null);
  enviando = signal(false);
  /** Os dois juntos ou nenhum (regra do servidor): o erro aparece no campo que falta. */
  vEnc = new Validacao<'nome' | 'contato'>(() => {
    const nome = this.encarregado().nome?.trim() ?? '', contato = this.encarregado().contato?.trim() ?? '';
    return {
      nome: contato && !nome ? 'Informe o nome do responsável.' : '',
      contato: nome && !contato ? 'Informe o contato do responsável (e-mail ou telefone).' : contato.includes('@') ? avisoEmail(contato) : avisoTelefone(contato)
    };
  });
  impedimentoEncarregado = computed(() => {
    const e = this.encarregado(), s = this.encarregadoSalvo();
    if (this.vEnc.invalido()) return `Para salvar: ${this.vEnc.impedimento()}`;
    if ((e.nome ?? '') !== (s.nome ?? '') || (e.contato ?? '') !== (s.contato ?? '')) return '';
    return s.nome ? 'Nada alterado.' : 'Preencha o nome e o contato para salvar.';
  });
  /** O encarregado como está salvo (o aviso de falta olha o salvo, não o que está sendo digitado). */
  encarregadoSalvo = signal<Encarregado>({ nome: null, contato: null });
  private botaoNovo = viewChild<ElementRef<HTMLButtonElement>>('botaoNovo');
  respostas = signal<Partial<Record<number, string>>>({});
  tipos = Object.entries(TIPOS_PEDIDO);
  readonly filtros = FILTROS;
  carregando = signal(true);
  erroCarga = signal('');

  ngOnInit() {
    const q = this.rota.snapshot.queryParamMap;
    if (q.get('paciente')) this.abrirNovo(Number(q.get('paciente')), q.get('nome') ?? '');
    this.carregar();
    this.servico.encarregado().subscribe({ next: e => { this.encarregado.set(e); this.encarregadoSalvo.set(e); }, error: () => { } });
    if (this.auth.pode('configurar_clinica')) this.servico.aceites().subscribe({ next: a => this.aceites.set(a), error: () => { } });
  }

  carregar() {
    this.carregando.set(true);
    this.erroCarga.set('');
    this.servico.solicitacoes(this.filtro() || undefined).subscribe({
      next: p => { this.pedidos.set(p); this.carregando.set(false); },
      error: e => { this.erroCarga.set(erroAo(e, 'carregar os pedidos')); this.carregando.set(false); }
    });
  }
  filtrar(v: string) { this.filtro.set(v); this.carregar(); }

  abrirNovo(pacienteId: number | null = null, nome = '') {
    this.novo.set({ pacienteId, nome, canal: 'whatsapp', contato: '', tipo: 'acesso', detalhe: '' });
    this.v.limpar(); this.erroGeral.set('');
    this.prazoNovo.set(null);
    this.servico.prazo().subscribe({ next: p => this.prazoNovo.set(p), error: () => { } });
    setTimeout(() => document.getElementById(nome ? 'p-contato' : 'p-nome')?.focus());
  }
  fecharNovo() {
    this.novo.set(null);
    this.v.limpar(); this.erroGeral.set('');
    setTimeout(() => this.botaoNovo()?.nativeElement.focus());
  }
  campo(k: 'nome' | 'contato' | 'tipo' | 'detalhe', v: string) {
    const n = this.novo();
    if (!n) return;
    if (k === 'contato' && n.canal === 'whatsapp') v = mascaraTelefone(v);
    this.novo.set({ ...n, [k]: v });
    this.erroGeral.set('');
  }
  canal(c: Canal) {
    const n = this.novo();
    if (!n || n.canal === c) return;
    this.novo.set({ ...n, canal: c, contato: '' });
    this.v.digitar('contato');
    if (c) setTimeout(() => document.getElementById('p-contato')?.focus());
  }
  /** O erro que o campo mostra antes de enviar ('' = ok). O servidor confere de novo. */
  private conferirNovo(n: NovoPedido): Partial<Record<'nome' | 'contato', string>> {
    const e: Partial<Record<'nome' | 'contato', string>> = {};
    if (!n.nome.trim() && !n.pacienteId) e.nome = 'Informe o nome de quem pediu.';
    const c = n.contato.trim();
    if (n.canal === 'whatsapp') e.contato = !c ? 'Informe o WhatsApp para a resposta.' : avisoTelefone(c) || undefined;
    if (n.canal === 'email') e.contato = !c ? 'Informe o e-mail para a resposta.' : avisoEmail(c);
    return e;
  }
  registrar() {
    const n = this.novo();
    if (!n || this.enviando()) return;
    if (!this.v.conferir()) {
      setTimeout(() => document.getElementById(this.v.erro('nome') ? 'p-nome' : 'p-contato')?.focus());
      return;
    }
    this.enviando.set(true);
    this.servico.registrar({
      pacienteId: n.pacienteId, nome: n.nome.trim() || null, canal: n.canal, contato: n.canal ? n.contato.trim() : null, tipo: n.tipo, detalhe: n.detalhe.trim() || null
    }).subscribe({
      next: p => {
        this.enviando.set(false);
        this.toast.sucesso(`Pedido registrado. Responder até ${diaDoPrazo(p.prazoEm)}.`);
        this.fecharNovo();
        this.filtro.set('aberta');
        this.carregar();
      },
      error: e => {
        this.enviando.set(false);
        const msg = erroAo(e, 'registrar o pedido');
        // O erro vai para o campo de que fala; o resto fica no rodapé do modal.
        if (/whatsapp|e-mail|contato/i.test(msg)) this.v.recusar('contato', msg);
        else if (/nome/i.test(msg)) this.v.recusar('nome', msg);
        else this.erroGeral.set(msg);
      }
    });
  }
  diaDoPrazo(s: string) { return diaDoPrazo(s); }

  resposta(id: number, v: string) { this.respostas.set({ ...this.respostas(), [id]: v }); }
  concluir(p: SolicitacaoTitular, atendida: boolean) {
    this.servico.concluir(p.id, atendida, this.respostas()[p.id] || null).subscribe({
      next: () => { this.toast.sucesso(atendida ? 'Pedido atendido.' : 'Pedido recusado com o motivo.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'concluir o pedido'))
    });
  }

  campoEncarregado(k: 'nome' | 'contato', v: string) {
    this.encarregado.set({ ...this.encarregado(), [k]: v || null });
  }
  salvarEncarregado() {
    const e = this.encarregado();
    if (!this.vEnc.conferir()) {
      setTimeout(() => document.getElementById(this.vEnc.erro('nome') ? 'e-nome' : 'e-contato')?.focus());
      return;
    }
    this.servico.alterarEncarregado(e).subscribe({
      next: r => { this.encarregado.set(r); this.encarregadoSalvo.set(r); this.toast.sucesso('Responsável salvo.'); },
      error: err => this.toast.erro(erroAo(err, 'salvar o responsável'))
    });
  }

  tipo(t: string) { return TIPOS_PEDIDO[t] ?? t; }
  estado(e: string) { return ESTADOS_PEDIDO[e] ?? e; }
  tomPedido(e: string) { return TONS_PEDIDO[e] ?? 'tom_neutro'; }
  textoVazio() { return VAZIOS[this.filtro()] ?? VAZIOS['']; }
  br(s: string) { return dataBr(s); }
}

/** "aaaa-mm-dd hh:mm" (já no fuso da clínica, vindo do servidor) → "dd/mm/aaaa hh:mm". */
export { dataBr } from '../../nucleo/ui/texto';
