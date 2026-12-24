import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { EquipeServico, NOMES_GESTOS, NOMES_PAPEIS } from '../../nucleo/servicos/equipe.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { MembroEquipe, PapelExplicado, PermissoesDoMembro } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { avisoEmail } from '../../nucleo/ui/texto';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { PrenderFoco } from '../../nucleo/ui/prender-foco';

/** A EQUIPE DA CLÍNICA (Fase 2, bloco 1). Só o dono abre.
 *
 *  Convite sem senha: o servidor devolve o link UMA vez, e o dono o entrega à pessoa (o CareIn ainda
 *  não manda e-mail). As permissões por pessoa mostram só os gestos que se entregam; o que o servidor
 *  não deixa (dono, gesto do dono) nem aparece como opção. */
@Component({
  selector: 'app-equipe',
  imports: [FormsModule, DatePipe, Situacao, FecharComEscape, PrenderFoco, TrazerParaVista, VALIDACAO],
  templateUrl: './equipe.html',
  styleUrl: './equipe.css'
})
export class Equipe implements OnInit {
  private servico = inject(EquipeServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  auth = inject(AuthServico);

  readonly gestos = NOMES_GESTOS;
  readonly papeis = NOMES_PAPEIS;

  membros = signal<MembroEquipe[]>([]);
  carregando = signal(true);
  erro = signal('');
  ocupadoId = signal<number | null>(null);
  /** Desativar tira o acesso: pede confirmação na própria linha. */
  desativando = signal<number | null>(null);

  convidando = signal(false);
  nome = signal('');
  email = signal('');
  papel = signal('recepcionista');
  enviando = signal(false);
  v = new Validacao<'nome' | 'email'>(() => ({
    nome: this.nome().trim() ? '' : 'Informe o nome da pessoa.',
    email: this.email().trim() ? avisoEmail(this.email()) : 'Informe o e-mail: é o login da pessoa.'
  }));
  abrirConvite() { this.v.limpar(); this.convidando.set(true); setTimeout(() => document.getElementById('cnome')?.focus()); }
  fecharConvite() { this.convidando.set(false); this.nome.set(''); this.email.set(''); }
  /** O último link gerado (convite ou nova senha): aparece uma vez, para copiar. */
  link = signal<{ tipo: 'convite' | 'nova-senha'; nome: string; url: string; expiraEm: string } | null>(null);

  permissoes = signal<PermissoesDoMembro | null>(null);
  nomeDasPermissoes = signal('');

  /** O que cada papel pode por padrão: vem do servidor (a mesma tabela que decide as rotas). */
  papeisExplicados = signal<PapelExplicado[]>([]);
  /** Todos os gestos que existem (o dono tem todos): o que falta a um papel é o "não pode". */
  private todos = computed(() => this.papeisExplicados().find(p => p.papel === 'dono')?.pode ?? []);
  explicacao(papel: string) { return this.papeisExplicados().find(p => p.papel === papel) ?? null; }
  naoPode(p: PapelExplicado) { return this.todos().filter(g => !p.pode.includes(g)); }
  nomesGestos(gs: string[]) { return gs.map(g => this.gestos[g] ?? g); }

  /** "Hoje, 14:32" / "Ontem, 09:10" / "há 5 dias" / "12/10/2026" / "Nunca entrou". */
  ultimoAcesso(m: MembroEquipe, agora = new Date()): string {
    if (m.situacao === 'convite_pendente' || m.situacao === 'convite_expirado') return 'Ainda não aceitou o convite';
    if (!m.ultimoAcessoEm) return 'Nunca entrou';
    const d = new Date(m.ultimoAcessoEm);
    const meiaNoite = (x: Date) => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime();
    const dias = Math.round((meiaNoite(agora) - meiaNoite(d)) / 86400000);
    const hh = `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
    if (dias <= 0) return `Hoje, ${hh}`;
    if (dias === 1) return `Ontem, ${hh}`;
    if (dias < 30) return `Há ${dias} dias`;
    return `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`;
  }

  ngOnInit() {
    this.carregar();
    this.servico.papeis().subscribe({ next: p => this.papeisExplicados.set(p), error: () => {} });
  }

  carregar() {
    this.servico.listar().subscribe({
      next: m => { this.membros.set(m); this.erro.set(''); this.carregando.set(false); },
      error: e => { this.erro.set(erroAo(e, 'carregar a equipe')); this.carregando.set(false); }
    });
  }

  convidar() {
    if (this.enviando() || !this.v.conferir()) return;
    this.enviando.set(true);
    const nome = this.nome().trim();
    this.servico.convidar(nome, this.email().trim(), this.papel()).subscribe({
      next: c => {
        this.mostrarLink(nome, c.token, c.expiraEm);
        this.nome.set(''); this.email.set(''); this.convidando.set(false); this.enviando.set(false);
        this.carregar();
      },
      error: e => {
        this.enviando.set(false);
        const msg = erroAo(e, 'convidar');
        if (/e-mail/i.test(msg)) this.v.recusar('email', msg); else this.toast.erro(msg);
      }
    });
  }

  renovar(m: MembroEquipe) {
    this.ocupadoId.set(m.id);
    this.servico.renovarConvite(m.id).subscribe({
      next: c => { this.mostrarLink(m.nome, c.token, c.expiraEm); this.ocupadoId.set(null); this.carregar(); },
      error: e => { this.toast.erro(erroAo(e, 'gerar um novo link')); this.ocupadoId.set(null); }
    });
  }

  /** Para quem esqueceu a senha. A senha atual não é mostrada nem muda até a pessoa usar o link. */
  gerarNovaSenha(m: MembroEquipe) {
    this.ocupadoId.set(m.id);
    this.servico.gerarNovaSenha(m.id).subscribe({
      next: l => { this.mostrarLink(m.nome, l.token, l.expiraEm, 'nova-senha'); this.ocupadoId.set(null); },
      error: e => { this.toast.erro(erroAo(e, 'gerar o link de nova senha')); this.ocupadoId.set(null); }
    });
  }

  private mostrarLink(nome: string, token: string, expiraEm: string, tipo: 'convite' | 'nova-senha' = 'convite') {
    this.link.set({ tipo, nome, url: `${location.origin}/${tipo}#${token}`, expiraEm });
    setTimeout(() => document.getElementById('titulo-link')?.focus({ preventScroll: true }));
  }

  copiar() {
    const l = this.link();
    if (!l) return;
    navigator.clipboard?.writeText(l.url).then(
      () => this.toast.sucesso('Link copiado.'),
      () => this.toast.erro('Não deu para copiar. Selecione o link e copie à mão.'));
  }

  /** Tornar alguém Dono, ou tirar alguém de Dono, pergunta antes (o padrão de confirmação do produto,
   *  foco no botão seguro). Os outros papéis trocam direto, como antes. Não confirmou: o seletor volta. */
  async mudarPapel(m: MembroEquipe, papel: string, seletor?: HTMLSelectElement) {
    const nome = (p: string) => this.papeis[p] || p;
    if (papel === 'dono' || m.papel === 'dono') {
      const vira = papel === 'dono';
      const sim = await this.dialogo.confirmar({
        titulo: vira ? `Tornar ${m.nome} dono?` : `Tirar ${m.nome} de dono?`,
        texto: vira
          ? `${m.nome} passa a poder tudo no CareIn, inclusive configurar a clínica e gerenciar a equipe.`
          : `${m.nome} passa ao papel ${nome(papel)} e deixa de configurar a clínica e de gerenciar a equipe.`,
        confirmar: vira ? 'Tornar dono' : `Mudar para ${nome(papel)}`,
        cancelar: 'Voltar',
        perigo: true
      });
      if (!sim) { if (seletor) seletor.value = m.papel; return; }
    }
    this.ocupadoId.set(m.id);
    this.servico.mudarPapel(m.id, papel).subscribe({
      next: () => { this.ocupadoId.set(null); this.toast.sucesso('Papel alterado.'); this.carregar(); this.fecharPermissoes(); },
      error: e => { this.toast.erro(erroAo(e, 'mudar o papel')); this.ocupadoId.set(null); this.carregar(); }
    });
  }

  alternarAtivo(m: MembroEquipe) {
    this.ocupadoId.set(m.id);
    this.servico.alterarAtivo(m.id, !m.ativo).subscribe({
      next: () => { this.ocupadoId.set(null); this.carregar(); },
      error: e => { this.toast.erro(erroAo(e, m.ativo ? 'desativar' : 'reativar')); this.ocupadoId.set(null); }
    });
  }

  abrirPermissoes(m: MembroEquipe) {
    this.nomeDasPermissoes.set(m.nome);
    this.servico.permissoes(m.id).subscribe({
      next: p => this.permissoes.set(p),
      error: e => this.toast.erro(erroAo(e, 'carregar as permissões'))
    });
  }

  fecharPermissoes() { this.permissoes.set(null); }

  /** 'papel' = sem exceção; 'sim'/'nao' = exceção. */
  escolha(excecao: boolean | null): string { return excecao === null ? 'papel' : excecao ? 'sim' : 'nao'; }

  alterarPermissao(gesto: string, valor: string) {
    const p = this.permissoes();
    if (!p) return;
    const concedida = valor === 'papel' ? null : valor === 'sim';
    this.servico.alterarPermissao(p.usuarioId, gesto, concedida).subscribe({
      next: novo => this.permissoes.set(novo),
      error: e => this.toast.erro(erroAo(e, 'alterar a permissão'))
    });
  }

  estadoDe(m: MembroEquipe) { return m.situacao === 'inativo' ? 'desativado' : m.situacao; }

  selo(m: MembroEquipe): { texto: string; classe: string } {
    switch (m.situacao) {
      case 'ativo': return { texto: 'Ativo', classe: 'selo-ok' };
      case 'inativo': return { texto: 'Desativado', classe: 'selo-perigo' };
      case 'convite_pendente': return { texto: 'Convite enviado', classe: 'selo-info' };
      default: return { texto: 'Convite vencido', classe: 'selo-atencao' };
    }
  }

  ehVoce(m: MembroEquipe) { return m.id === this.auth.usuario()?.id; }
}
