import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PacientesServico } from '../../nucleo/servicos/pacientes.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DadosPaciente, PacienteDetalhe, PacienteResumo } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { PrivacidadePacienteSecao } from './privacidade-paciente';
import { Situacao } from '../../nucleo/ui/situacao';
import { CampoData } from '../../nucleo/ui/campos-data-hora';
import { avisoCpf, avisoTelefone, plural, quandoBr } from '../../nucleo/ui/texto';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, PERGUNTA_SAIR, mudou } from '../../nucleo/ui/formulario';
import { DialogoServico } from '../../nucleo/ui/dialogo';

interface FormPaciente {
  id: number | null; nome: string; telefone: string; email: string; dataNascimento: string; cpf: string;
  observacao: string; ativo: boolean;
}

const ESTADOS: Record<string, string> = {
  agendada: 'Agendada', confirmada: 'Confirmada', cancelada: 'Cancelada', remarcada: 'Remarcada',
  faltou: 'Faltou', atendida: 'Atendida', aguardando: 'Na sala de espera', em_atendimento: 'Em atendimento'
};

/** PACIENTES (Fase 2, bloco 6): busca rápida da recepção (nome sem acento, pedaço do telefone ou CPF),
 *  a ficha com as consultas e as conversas do mesmo número, e o cadastro. Abre direto num paciente com
 *  `?id=`, ou num cadastro novo vindo da conversa com `?novo=1&telefone=&nome=`. */
/** O teto da busca no servidor (ServicoPacientes.MaxResultados). */
const MAX_RESULTADOS = 30;

@Component({
  selector: 'app-pacientes',
  imports: [FormsModule, RouterLink, PrivacidadePacienteSecao, Situacao, CampoData, AcoesFormulario],
  templateUrl: './pacientes.html',
  styleUrl: './pacientes.css'
})
export class Pacientes implements OnInit, OnDestroy, ComAlteracoes {
  private dialogo = inject(DialogoServico);
  private servico = inject(PacientesServico);
  private toast = inject(ToastServico);
  private rota = inject(ActivatedRoute);
  private router = inject(Router);
  auth = inject(AuthServico);

  busca = signal('');
  inativos = signal(false);
  /** Filtro rápido da recepção (o servidor filtra). */
  filtro = signal<'hoje' | 'faltosos' | null>(null);
  mudarFiltro(f: 'hoje' | 'faltosos' | null) { this.filtro.set(f); this.buscar(); }
  /** WhatsApp na linha: abre a conversa pelo telefone (quem atende conversas). */
  podeConversar = computed(() => this.auth.atende());
  digitosFone(t: string) { return t.replace(/\D/g, ''); }
  resultados = signal<PacienteResumo[]>([]);
  buscando = signal(false);
  erroBusca = signal('');
  /** A primeira busca já voltou (antes disso, "carregando", nunca "nenhum paciente"). */
  buscou = signal(false);
  ficha = signal<PacienteDetalhe | null>(null);
  form = signal<FormPaciente | null>(null);
  /** O formulário como abriu: Salvar só acende quando algo mudou. No cadastro novo, o "original" é o
   *  vazio — o que veio preenchido da conversa já conta como algo a salvar. */
  private original = signal<FormPaciente | null>(null);
  sujo = computed(() => mudou(this.form(), this.original()));
  temAlteracoes() { return this.sujo(); }
  /** Antes de trocar o que está na tela: com alteração, pergunta. */
  private async podeSair(descartar = false) {
    return !this.sujo() || this.dialogo.confirmar(descartar ? PERGUNTA_DESCARTAR : PERGUNTA_SAIR);
  }
  salvando = signal(false);
  podeEditar = computed(() => this.auth.pode('gerenciar_pacientes'));
  podeAgendar = computed(() => this.auth.pode('agendar'));
  /** No celular a lista some quando há ficha ou cadastro aberto (volta pelo "← Pacientes"). */
  temDetalhe = computed(() => this.ficha() !== null || this.form() !== null);
  proximas = computed(() => (this.ficha()?.consultas ?? []).filter(c => c.inicio.slice(0, 16) >= this.agoraLocal()));
  anteriores = computed(() => (this.ficha()?.consultas ?? []).filter(c => c.inicio.slice(0, 16) < this.agoraLocal()));
  readonly plural = plural;

  private espera: ReturnType<typeof setTimeout> | null = null;

  ngOnInit() {
    const q = this.rota.snapshot.queryParamMap;
    if (q.get('novo') === '1') this.novo(q.get('nome') ?? '', q.get('telefone') ?? '');
    else if (q.get('id')) this.abrir(Number(q.get('id')));
    this.buscar();
  }
  ngOnDestroy() { if (this.espera) clearTimeout(this.espera); }

  digitou(texto: string) {
    this.busca.set(texto);
    if (this.espera) clearTimeout(this.espera);
    this.espera = setTimeout(() => this.buscar(), 250);
  }
  mudarInativos(v: boolean) { this.inativos.set(v); this.buscar(); }

  private carregouUmaVez = false;
  buscar() {
    this.buscando.set(true);
    this.servico.buscar(this.busca().trim(), this.inativos(), this.filtro()).subscribe({
      next: r => {
        this.resultados.set(r); this.buscando.set(false); this.buscou.set(true); this.erroBusca.set('');
        // Sem painel vazio: no computador, a tela abre na ficha do primeiro da lista (quem vem hoje, se houver).
        const primeira = !this.carregouUmaVez; this.carregouUmaVez = true;
        if (primeira && !this.ficha() && !this.form() && r.length && !this.rota.snapshot.queryParamMap.get('id')
            && matchMedia('(min-width: 861px)').matches) this.abrir(r[0].id);
      },
      error: e => { this.erroBusca.set(erroAo(e, 'buscar pacientes')); this.buscando.set(false); this.buscou.set(true); }
    });
  }

  /** A seção de privacidade avisa quando mudou o cadastro (anonimização): a ficha e a busca releem. */
  recarregar = () => { const id = this.ficha()?.paciente?.id; if (id) this.abrir(id); this.buscar(); };

  /** A busca devolve no máximo 30: com a lista cheia, diz que pode haver mais em vez de dar um total. */
  contagem() {
    const n = this.resultados().length;
    return n >= MAX_RESULTADOS ? `Mostrando ${n}. Para achar outros, busque pelo nome.` : plural(n, 'paciente', 'pacientes');
  }

  /** "Hoje às 15:00 · Dra. Lia" / "Qui, 21/12 às 10:00 · Dr. Bruno" / "Sem consulta marcada". */
  quando(p: PacienteResumo) {
    if (!p.proxima) return null;
    const [data, hora] = p.proxima.split('T');
    const quando = p.hoje && data === this.hojeIso() ? `Hoje às ${hora}` : quandoBr(p.proxima);
    return `${quando}${p.proximaProfissional ? ' · ' + p.proximaProfissional : ''}`;
  }
  private hojeIso() { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; }
  /** O rótulo do grupo antes da linha i (só sem busca: "Hoje" e depois "Todos os pacientes"). */
  grupo(i: number): string | null {
    if (this.busca().trim() || this.filtro()) return null;
    const r = this.resultados(), atual = !!r[i]?.hoje, antes = i > 0 ? !!r[i - 1]?.hoje : null;
    if (i === 0) return atual ? 'Vêm hoje' : null;
    return antes && !atual ? 'Todos os pacientes' : null;
  }

  async escolher(id: number) { if (await this.podeSair()) this.abrir(id); }

  abrir(id: number) {
    this.form.set(null); this.original.set(null);
    this.servico.obter(id).subscribe({
      next: f => this.ficha.set(f),
      error: e => this.toast.erro(erroAo(e, 'abrir o paciente'))
    });
  }

  /** Volta à lista (no celular é a única forma de vê-la com uma ficha aberta). */
  async voltar() {
    if (!await this.podeSair()) return;
    this.ficha.set(null); this.form.set(null); this.original.set(null);
    this.router.navigate([], { queryParams: {} });
  }
  async cancelarForm() {
    if (!await this.podeSair(true)) return;
    const f = this.form();
    this.form.set(null); this.original.set(null);
    if (f?.id === null && !this.ficha()) { this.router.navigate([], { queryParams: {} }); this.focar('#busca-paciente'); }
    else this.focar('#ficha-titulo');
  }

  /** Fechar o formulário devolve o foco à ficha (ou à busca), nunca ao menu. */
  private focar(seletor: string) {
    setTimeout(() => (document.querySelector(seletor) as HTMLElement | null)?.focus());
  }

  async pedirNovo(nome = '') { if (await this.podeSair()) this.novo(nome); }

  /** Validação junto do campo, depois que a pessoa passou por ele. Só avisa: quem recusa é o servidor. */
  tocados = signal<Set<string>>(new Set());
  tocar(campo: string) { if (!this.tocados().has(campo)) this.tocados.set(new Set([...this.tocados(), campo])); }
  aviso(campo: 'nome' | 'telefone' | 'email' | 'cpf'): string {
    const f = this.form();
    if (!f || !this.tocados().has(campo)) return '';
    if (campo === 'nome') return f.nome.trim() ? '' : 'Escreva o nome completo do paciente.';
    if (campo === 'telefone') return avisoTelefone(f.telefone);
    if (campo === 'email') return !f.email?.trim() || /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(f.email.trim()) ? '' : 'Confira o e-mail: falta o @ ou o domínio (ex.: nome@email.com).';
    return avisoCpf(f.cpf);
  }
  novo(nome = '', telefone = '') {
    this.tocados.set(new Set());
    this.ficha.set(null);
    const vazio: FormPaciente = { id: null, nome: '', telefone: '', email: '', dataNascimento: '', cpf: '', observacao: '', ativo: true };
    this.original.set(vazio);
    this.form.set({ ...vazio, nome, telefone });
  }

  editar() {
    this.tocados.set(new Set());
    const p = this.ficha()?.paciente;
    if (!p) return;
    const f: FormPaciente = {
      id: p.id, nome: p.nome, telefone: p.telefone ?? '', email: p.email ?? '', dataNascimento: p.dataNascimento ?? '',
      cpf: p.cpf ?? '', observacao: p.observacao ?? '', ativo: p.ativo
    };
    this.original.set(f);
    this.form.set(f);
  }

  campo<K extends keyof FormPaciente>(c: K, v: FormPaciente[K]) {
    const f = this.form();
    if (f) this.form.set({ ...f, [c]: v });
  }

  salvar() {
    const f = this.form();
    if (!f) return;
    // Campo com erro: a frase fica só nele, com o foco; nem vai ao servidor, que repetiria a recusa num aviso.
    const campos = [['nome', 'pnome'], ['telefone', 'pfone'], ['email', 'pemail'], ['cpf', 'pcpf']] as const;
    this.tocados.set(new Set(campos.map(([c]) => c)));
    const comErro = campos.find(([c]) => this.aviso(c));
    if (comErro) { document.getElementById(comErro[1])?.focus(); return; }
    const vazio = (s: string) => s.trim() === '' ? null : s.trim();
    const dados: DadosPaciente = {
      nome: f.nome, telefone: vazio(f.telefone), email: vazio(f.email), dataNascimento: vazio(f.dataNascimento),
      cpf: vazio(f.cpf), observacao: vazio(f.observacao), ativo: f.id === null ? null : f.ativo
    };
    this.salvando.set(true);
    const pedido = f.id === null ? this.servico.criar(dados) : this.servico.alterar(f.id, dados);
    pedido.subscribe({
      next: p => {
        this.salvando.set(false);
        this.original.set(this.form());
        this.toast.sucesso(f.id === null ? 'Paciente cadastrado.' : 'Cadastro salvo.');
        this.router.navigate([], { queryParams: { id: p.id } });
        this.abrir(p.id);
        this.buscar();
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'salvar o paciente')); }
    });
  }

  // ==================================================================== exibição
  br(texto: string | null): string {
    if (!texto) return '';
    const [d, h] = texto.split('T');
    const [a, m, dia] = d.split('-');
    return `${dia}/${m}/${a}${h ? ' ' + h.slice(0, 5) : ''}`;
  }
  idade(nascimento: string | null): string {
    if (!nascimento) return '';
    const n = new Date(nascimento + 'T00:00');
    const h = new Date();
    let anos = h.getFullYear() - n.getFullYear();
    if (h.getMonth() < n.getMonth() || (h.getMonth() === n.getMonth() && h.getDate() < n.getDate())) anos--;
    return `${anos} ${anos === 1 ? 'ano' : 'anos'}`;
  }
  estado(e: string) { return ESTADOS[e] ?? e; }
  /** Agora no relógio do navegador, no formato das consultas (AAAA-MM-DDTHH:MM, hora da clínica). */
  private agoraLocal() {
    const d = new Date(), z = (n: number) => String(n).padStart(2, '0');
    return `${d.getFullYear()}-${z(d.getMonth() + 1)}-${z(d.getDate())}T${z(d.getHours())}:${z(d.getMinutes())}`;
  }
  tel(t: string) { const d = t.replace(/\D/g, ''); return `tel:+${d.length <= 11 ? '55' + d : d}`; }
  iniciais(nome: string) {
    const p = nome.split(/\s+/).filter(Boolean);
    return ((p[0]?.[0] ?? '') + (p.length > 1 ? p[p.length - 1][0] : '')).toUpperCase();
  }
}
