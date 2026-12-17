import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { PacientesServico } from '../../nucleo/servicos/pacientes.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DadosPaciente, PacienteDetalhe, PacienteResumo } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { PrivacidadePacienteSecao } from './privacidade-paciente';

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
@Component({
  selector: 'app-pacientes',
  imports: [FormsModule, RouterLink, PrivacidadePacienteSecao],
  templateUrl: './pacientes.html',
  styleUrl: './pacientes.css'
})
export class Pacientes implements OnInit, OnDestroy {
  private servico = inject(PacientesServico);
  private toast = inject(ToastServico);
  private rota = inject(ActivatedRoute);
  private router = inject(Router);
  auth = inject(AuthServico);

  busca = signal('');
  inativos = signal(false);
  resultados = signal<PacienteResumo[]>([]);
  buscando = signal(false);
  ficha = signal<PacienteDetalhe | null>(null);
  form = signal<FormPaciente | null>(null);
  salvando = signal(false);
  podeEditar = computed(() => this.auth.pode('gerenciar_pacientes'));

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

  buscar() {
    this.buscando.set(true);
    this.servico.buscar(this.busca().trim(), this.inativos()).subscribe({
      next: r => { this.resultados.set(r); this.buscando.set(false); },
      error: e => { this.toast.erro(erroAo(e, 'buscar pacientes')); this.buscando.set(false); }
    });
  }

  /** A seção de privacidade avisa quando mudou o cadastro (anonimização): a ficha e a busca releem. */
  recarregar = () => { const id = this.ficha()?.paciente?.id; if (id) this.abrir(id); this.buscar(); };

  abrir(id: number) {
    this.form.set(null);
    this.servico.obter(id).subscribe({
      next: f => this.ficha.set(f),
      error: e => this.toast.erro(erroAo(e, 'abrir o paciente'))
    });
  }

  novo(nome = '', telefone = '') {
    this.ficha.set(null);
    this.form.set({ id: null, nome, telefone, email: '', dataNascimento: '', cpf: '', observacao: '', ativo: true });
  }

  editar() {
    const p = this.ficha()?.paciente;
    if (!p) return;
    this.form.set({
      id: p.id, nome: p.nome, telefone: p.telefone ?? '', email: p.email ?? '', dataNascimento: p.dataNascimento ?? '',
      cpf: p.cpf ?? '', observacao: p.observacao ?? '', ativo: p.ativo
    });
  }

  campo<K extends keyof FormPaciente>(c: K, v: FormPaciente[K]) {
    const f = this.form();
    if (f) this.form.set({ ...f, [c]: v });
  }

  salvar() {
    const f = this.form();
    if (!f) return;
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
}
