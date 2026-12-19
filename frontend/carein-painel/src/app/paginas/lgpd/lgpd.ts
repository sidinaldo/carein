import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AceiteLegal, Encarregado, SolicitacaoTitular } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../../nucleo/ui/texto';
import { Situacao } from '../../nucleo/ui/situacao';

export const TIPOS_PEDIDO: Record<string, string> = {
  acesso: 'Acesso aos dados', correcao: 'Correção', exclusao: 'Exclusão', oposicao: 'Não receber mensagens', informacao: 'Informação'
};
export const ESTADOS_PEDIDO: Record<string, string> = { aberta: 'Aberto', atendida: 'Atendido', recusada: 'Recusado' };
/** O tom de cada situação do pedido (ícone + texto, nunca só cor). Prazo vencido é tom_perigo, à parte. */
export const TONS_PEDIDO: Record<string, string> = { aberta: 'tom_info', atendida: 'tom_ok', recusada: 'tom_neutro' };
const FILTROS: [string, string][] = [['aberta', 'Abertos'], ['atendida', 'Atendidos'], ['recusada', 'Recusados'], ['', 'Todos']];
const VAZIOS: Record<string, string> = { aberta: 'Nenhum pedido aberto.', atendida: 'Nenhum pedido atendido ainda.', recusada: 'Nenhum pedido recusado.', '': 'Nenhum pedido registrado ainda.' };

/** PRIVACIDADE (LGPD, Fase 4, bloco 4): os pedidos do titular com prazo de 15 dias, o encarregado da
 *  clínica e, para o dono, quem aceitou quais termos. A recepção registra; o dono conclui. */
@Component({
  selector: 'app-lgpd',
  imports: [FormsModule, RouterLink, Situacao],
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
  novo = signal<{ pacienteId: number | null; nome: string; contato: string; tipo: string; detalhe: string } | null>(null);
  respostas = signal<Partial<Record<number, string>>>({});
  tipos = Object.entries(TIPOS_PEDIDO);
  readonly filtros = FILTROS;
  carregando = signal(true);
  erroCarga = signal('');

  ngOnInit() {
    const q = this.rota.snapshot.queryParamMap;
    if (q.get('paciente')) this.abrirNovo(Number(q.get('paciente')), q.get('nome') ?? '');
    this.carregar();
    this.servico.encarregado().subscribe({ next: e => this.encarregado.set(e), error: () => { } });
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

  abrirNovo(pacienteId: number | null = null, nome = '') { this.novo.set({ pacienteId, nome, contato: '', tipo: 'acesso', detalhe: '' }); }
  campo(k: 'nome' | 'contato' | 'tipo' | 'detalhe', v: string) { const n = this.novo(); if (n) this.novo.set({ ...n, [k]: v }); }
  registrar() {
    const n = this.novo();
    if (!n) return;
    this.servico.registrar({ pacienteId: n.pacienteId, nome: n.nome || null, contato: n.contato || null, tipo: n.tipo, detalhe: n.detalhe || null }).subscribe({
      next: () => { this.toast.sucesso('Pedido registrado. Prazo de resposta: 15 dias.'); this.novo.set(null); this.filtro.set('aberta'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'registrar o pedido'))
    });
  }

  resposta(id: number, v: string) { this.respostas.set({ ...this.respostas(), [id]: v }); }
  concluir(p: SolicitacaoTitular, atendida: boolean) {
    this.servico.concluir(p.id, atendida, this.respostas()[p.id] || null).subscribe({
      next: () => { this.toast.sucesso(atendida ? 'Pedido atendido.' : 'Pedido recusado com o motivo.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'concluir o pedido'))
    });
  }

  campoEncarregado(k: 'nome' | 'contato', v: string) { this.encarregado.set({ ...this.encarregado(), [k]: v || null }); }
  salvarEncarregado() {
    this.servico.alterarEncarregado(this.encarregado()).subscribe({
      next: e => { this.encarregado.set(e); this.toast.sucesso('Encarregado salvo.'); },
      error: e => this.toast.erro(erroAo(e, 'salvar o encarregado'))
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
