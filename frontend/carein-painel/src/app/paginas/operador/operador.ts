import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { ClinicaDoOperador, DetalheClinicaOperador, UsuarioDoOperador } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { dataBr } from '../lgpd/lgpd';

const PAPEIS: Record<string, string> = { dono: 'Dono', recepcionista: 'Recepção', medico: 'Profissional' };
const ACOES: Record<string, string> = {
  clinica_criada: 'Clínica criada', clinica_bloqueada: 'Bloqueada', clinica_desbloqueada: 'Desbloqueada',
  convite_reenviado_operador: 'Convite reenviado', whatsapp_oficial_alterado: 'WhatsApp oficial alterado',
  limite_conexoes_alterado: 'Limite de números alterado'
};
const STATUS: Record<string, string> = {
  conectado: 'Conectado', conectando: 'Conectando', desconectado: 'Desconectado', offline: 'Fora do ar', nao_criada: 'Não criada'
};

/** Tela do operador SoftIO (Fase 4, bloco 6). Fora do shell da clínica: quem entra aqui não é usuário
 *  de clínica, é o operador com a chave. Todas as regras (o que aparece, quem pode receber convite,
 *  bloquear com motivo) são do servidor; a tela só mostra e pede. */
@Component({
  selector: 'app-operador',
  imports: [FormsModule],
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

  carregar() {
    this.servico.clinicas().subscribe({
      next: l => { this.clinicas.set(l); this.entrando.set(false); },
      error: e => this.falhou(e, 'carregar as clínicas')
    });
  }

  abrir(id: number) {
    this.link.set(null);
    this.pedindoBloqueio.set(false);
    this.motivo = '';
    this.servico.detalhe(id).subscribe({ next: d => this.detalhe.set(d), error: e => this.falhou(e, 'abrir a clínica') });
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
