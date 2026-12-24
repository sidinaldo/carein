import { Component, effect, inject, input, model, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DetalheClinicaOperador, PlanoCatalogo, PreviaDePlano, UsuarioDoOperador } from '../../nucleo/modelos';
import { ESTADOS_PLANO, diaBr, reais } from '../../nucleo/servicos/plano.servico';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { CampoData } from '../../nucleo/ui/campos-data-hora';
import { DescontoOperador } from './desconto-operador';
import { PreviaPlano } from './previa-plano';

const PAPEIS: Record<string, string> = { dono: 'Dono', recepcionista: 'Recepção', medico: 'Profissional' };
const ACOES: Record<string, string> = {
  clinica_criada: 'Clínica criada', clinica_bloqueada: 'Bloqueada', clinica_desbloqueada: 'Desbloqueada',
  convite_reenviado_operador: 'Convite reenviado', link_nova_senha_gerado: 'Link de nova senha gerado', whatsapp_oficial_alterado: 'WhatsApp oficial alterado',
  limite_conexoes_alterado: 'Limite de números alterado', plano_alterado: 'Plano alterado',
  desconto_concedido: 'Desconto dado', desconto_encerrado: 'Desconto encerrado',
  demonstracao_alterada: 'Selo de demonstração',
  plano_pedido: 'Pediu um plano', pedido_plano_cancelado: 'Cancelou o pedido de plano', pedido_plano_recusado: 'Pedido de plano recusado',
  cobranca_paga: 'Mensalidade paga', cobranca_recusada: 'Pagamento recusado (valor não confere)'
};
const STATUS: Record<string, string> = {
  conectado: 'Conectado', conectando: 'Conectando', desconectado: 'Desconectado', offline: 'Fora do ar', nao_criada: 'Não criada'
};

export interface LinkDeConvite { nome: string; url: string; expiraEm: string; novaSenha?: boolean; }
/** O token vai depois do `#`: não chega ao servidor nem ao log de acesso. */
export function linkDoConvite(nome: string, token: string, expiraEm: string): LinkDeConvite {
  return { nome, url: `${location.origin}/convite#${token}`, expiraEm };
}

/** O detalhe de uma clínica para o operador: plano, equipe, WhatsApp e o que o operador já fez nela. */
@Component({
  selector: 'app-clinica-operador',
  imports: [FormsModule, Situacao, CampoData, TrazerParaVista, PreviaPlano, DescontoOperador],
  templateUrl: './clinica-operador.html',
  styleUrl: './operador.css'
})
export class ClinicaOperador {
  private servico = inject(OperadorServico);
  private toast = inject(ToastServico);

  id = input.required<number>();
  planos = input.required<PlanoCatalogo[]>();
  link = model<LinkDeConvite | null>(null);
  /** Algo mudou nesta clínica: a lista de cima se atualiza. */
  mudou = output<void>();

  detalhe = signal<DetalheClinicaOperador | null>(null);
  erro = signal('');
  motivo = '';
  pedindoBloqueio = signal(false);
  ocupado = signal(false);
  planoEscolhido: number | null = null;
  pilotoAte = '';
  previa = signal<PreviaDePlano | null>(null);
  mudandoLimite = signal(false);
  limite: number | null = null;
  motivoLimite = '';
  confirmandoOficial = signal(false);

  constructor() {
    effect(() => { this.id(); untracked(() => { this.detalhe.set(null); this.abrir(); }); });
  }

  abrir() {
    const id = this.id();
    this.erro.set('');
    this.pedindoBloqueio.set(false); this.mudandoLimite.set(false); this.confirmandoOficial.set(false); this.previa.set(null);
    this.motivo = '';
    this.servico.detalhe(id).subscribe({
      next: d => {
        if (id !== this.id()) return;   // já trocou de clínica: a resposta atrasada não vale
        this.detalhe.set(d);
        this.planoEscolhido = this.planoAtual(d)?.id ?? null;
        this.pilotoAte = d.clinica.plano?.gratuito ? (d.clinica.plano.venceEm ?? '') : '';
      },
      error: e => { if (id === this.id()) this.erro.set(this.servico.falha(e, 'abrir a clínica')); }
    });
  }

  bloquear() {
    const d = this.detalhe();
    if (!d) return;
    this.ocupado.set(true);
    this.servico.bloquear(d.clinica.id, this.motivo).subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Clínica bloqueada. As sessões caíram e nada sai até o desbloqueio.'); this.atualizar(); },
      error: e => { this.ocupado.set(false); this.falhou(e, 'bloquear a clínica'); }
    });
  }

  desbloquear() {
    const d = this.detalhe();
    if (!d) return;
    this.ocupado.set(true);
    this.servico.desbloquear(d.clinica.id).subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Clínica desbloqueada. A equipe precisa entrar de novo.'); this.atualizar(); },
      error: e => { this.ocupado.set(false); this.falhou(e, 'desbloquear a clínica'); }
    });
  }

  /** O selo não muda nada na clínica: só tira ela das contas de ativação. */
  demonstracao(marcar: boolean) {
    this.fazer(this.servico.marcarDemonstracao(this.id(), marcar), 'mudar o selo de demonstração',
      () => this.pronto(marcar ? 'Marcada como demonstração.' : 'Voltou a contar como cliente.'));
  }

  convite(u: UsuarioDoOperador) {
    const d = this.detalhe();
    if (!d) return;
    this.servico.convite(d.clinica.id, u.id).subscribe({
      next: c => {
        this.link.set(linkDoConvite(u.nome, c.token, c.expiraEm));
        this.toast.sucesso('Link novo gerado. O anterior deixou de valer.');
      },
      error: e => this.falhou(e, 'gerar o convite')
    });
  }

  /** Só para o dono que esqueceu a senha: o resto da equipe pede ao dono. Quem recusa é o servidor. */
  novaSenha(u: UsuarioDoOperador) {
    this.fazer(this.servico.novaSenha(this.id(), u.id), 'gerar o link de nova senha', l => {
      this.link.set({ nome: u.nome, url: `${location.origin}/nova-senha#${l.token}`, expiraEm: l.expiraEm, novaSenha: true });
      this.pronto('Link de nova senha gerado.');
    });
  }

  copiar(texto: string) {
    const falhou = () => this.toast.erro('O navegador não deixou copiar. Selecione o link e copie.');
    if (!navigator.clipboard) { falhou(); return; }
    navigator.clipboard.writeText(texto).then(() => this.toast.sucesso('Link copiado.'), falhou);
  }

  // ---- plano
  private planoAtual(d: DetalheClinicaOperador) { return this.planos().find(p => p.codigo === d.clinica.plano?.codigo); }
  escolhidoGratuito() { return this.planos().find(p => p.id === this.planoEscolhido)?.gratuito ?? false; }
  trocandoPlano() { const d = this.detalhe(); return !!d && !!this.planoEscolhido && this.planoAtual(d)?.id !== this.planoEscolhido; }
  private get ate() { return this.escolhidoGratuito() && this.pilotoAte ? this.pilotoAte : null; }

  /** Trocar de plano mostra antes o que muda; mudar só a data do piloto salva direto. */
  conferirPlano() {
    if (!this.trocandoPlano()) { this.salvarPlano(false); return; }
    this.fazer(this.servico.previaDaClinica(this.id(), this.planoEscolhido!, this.ate), 'ver o que muda', p => this.previa.set(p));
  }
  salvarPlano(confirmado: boolean) {
    if (!this.planoEscolhido) return;
    this.fazer(this.servico.definirPlano(this.id(), this.planoEscolhido, this.ate, confirmado), 'salvar o plano da clínica',
      () => this.pronto('Plano da clínica salvo.'));
  }

  // ---- WhatsApp
  abrirLimite(atual: number) { this.limite = atual; this.motivoLimite = ''; this.mudandoLimite.set(true); }
  salvarLimite() {
    if (!this.limite || !this.motivoLimite.trim()) return;
    this.fazer(this.servico.mudarLimite(this.id(), { limite: Number(this.limite), motivo: this.motivoLimite.trim() }), 'mudar o limite de números',
      () => this.pronto('Limite de números salvo.'));
  }
  voltarAoPlano() {
    this.fazer(this.servico.mudarLimite(this.id(), { voltarAoPlano: true }), 'voltar ao limite do plano',
      r => this.pronto(`A clínica voltou ao limite do plano: ${r.limite}.`));
  }
  mudarOficial(liberado: boolean) {
    this.fazer(this.servico.mudarOficial(this.id(), liberado), 'mudar o WhatsApp oficial',
      () => this.pronto(liberado ? 'WhatsApp oficial liberado para esta clínica.' : 'A liberação à parte saiu.'));
  }

  private fazer<T>(pedido: Observable<T>, acao: string, depois: (r: T) => void) {
    this.ocupado.set(true);
    pedido.subscribe({
      next: r => { this.ocupado.set(false); depois(r); },
      error: e => { this.ocupado.set(false); this.falhou(e, acao); }
    });
  }
  private pronto(frase: string) { this.toast.sucesso(frase); this.atualizar(); }
  atualizar() { this.mudou.emit(); this.abrir(); }
  private falhou(e: unknown, acao: string) {
    const frase = this.servico.falha(e, acao);
    if (this.servico.temChave()) this.toast.erro(frase);
  }

  estadoPlano(e: string) { return ESTADOS_PLANO[e] ?? e; }
  dia(s: string | null) { return diaBr(s); }
  readonly plural = plural;
  valor(c: number | null) { return reais(c); }
  papel(p: string) { return PAPEIS[p] ?? p; }
  acao(a: string) { return ACOES[a] ?? a; }
  status(s: string) { return STATUS[s] ?? s; }
  br(s: string | null) { return s ? dataBr(s) : '—'; }
  taxa(t: number | null) { return t === null ? '—' : `${t}%`; }
}
