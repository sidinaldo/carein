import { DIAS, linkTel, preferenciaLegivel } from '../../nucleo/ui/texto';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subject, debounceTime, switchMap } from 'rxjs';
import { ListaEsperaServico } from '../../nucleo/servicos/lista-espera.servico';
import { PacientesServico } from '../../nucleo/servicos/pacientes.servico';
import { CadastrosServico } from '../../nucleo/servicos/cadastros.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { EntradaLista, Especialidade, ListaEspera, PacienteResumo, Profissional, VagaLista } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { PERGUNTA_DESCARTAR, mudou } from '../../nucleo/ui/formulario';

export { DIAS, preferenciaLegivel } from '../../nucleo/ui/texto';

const ESTADOS_OFERTA: Record<string, string> = {
  ofertada: 'esperando resposta', aceita: 'aceitou', recusada: 'recusou (segue na lista)', saiu: 'recusou e saiu da lista',
  expirada: 'não respondeu a tempo', nao_saiu: 'mensagem não saiu: ligar', perdida: 'vaga deixou de existir'
};
const ESTADOS_VAGA: Record<string, string> = {
  aberta: 'aberta', preenchida: 'preenchida pela lista', perdida: 'ocupada por outro caminho', expirada: 'ninguém aceitou a tempo'
};

interface FormEntrada {
  paciente: PacienteResumo | null; alvo: 'profissional' | 'especialidade'; profissionalId: number | null;
  especialidadeId: number | null; dias: number[]; turno: string; observacao: string;
}

/** A LISTA DE ESPERA (Fase 3, bloco 4): a fila, as vagas que abriram e o que aconteceu com cada
 *  oferta. A ordem, quem combina e o prazo são do servidor; a recepção inclui, tira e pode oferecer
 *  uma vaga aberta a quem escolher. */
@Component({
  selector: 'app-lista-espera',
  imports: [FormsModule, RouterLink],
  templateUrl: './lista-espera.html',
  styleUrl: './lista-espera.css'
})
export class ListaEsperaPagina implements OnInit {
  private servico = inject(ListaEsperaServico);
  private pacientes = inject(PacientesServico);
  private cadastros = inject(CadastrosServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  auth = inject(AuthServico);
  private rota = inject(ActivatedRoute);

  readonly dias = DIAS;
  lista = signal<ListaEspera | null>(null);
  erro = signal('');
  profissionais = signal<Profissional[]>([]);
  especialidades = signal<Especialidade[]>([]);
  form = signal<FormEntrada | null>(null);
  busca = signal('');
  achados = signal<PacienteResumo[]>([]);
  salvando = signal(false);
  escolha = signal<Record<number, number | null>>({});

  private digitos = new Subject<string>();

  naFila = computed(() => (this.lista()?.entradas ?? []).filter(e => e.posicao !== null));
  sairam = computed(() => (this.lista()?.entradas ?? []).filter(e => e.posicao === null));
  aguardando = computed(() => this.naFila().filter(e => e.estado === 'aguardando'));
  ligar = computed(() => (this.lista()?.vagas ?? []).filter(v => v.estado === 'aberta')
    .flatMap(v => v.ofertas.filter(o => o.estado === 'nao_saiu').map(o => ({ v, o }))));

  ngOnInit() {
    this.carregar();
    this.cadastros.profissionais(false).subscribe(p => this.profissionais.set(p));
    this.cadastros.especialidades(false).subscribe(e => this.especialidades.set(e));
    this.digitos.pipe(debounceTime(250), switchMap(b => this.pacientes.buscar(b))).subscribe(r => this.achados.set(r));
    // Vindo da conversa (ou de outra tela) com ?paciente=: abre a inclusão com o paciente já escolhido.
    const id = Number(this.rota.snapshot.queryParamMap.get('paciente'));
    if (id) {
      this.pacientes.obter(id).subscribe({
        next: d => {
          const p = d.paciente;
          this.novo();
          this.campo('paciente', { id: p.id, nome: p.nome, telefone: p.telefone, dataNascimento: p.dataNascimento, ativo: p.ativo });
          this.formInicial = this.form();
        },
        error: e => this.toast.erro(erroAo(e, 'abrir o paciente'))
      });
    }
  }

  carregar() {
    this.erro.set('');
    this.servico.listar().subscribe({ next: l => this.lista.set(l), error: e => this.erro.set(erroAo(e, 'carregar a lista de espera')) });
  }

  // ---------------------------------------------------------------- incluir
  /** O formulário como abriu: Cancelar com algo diferente disso pergunta antes de descartar. */
  private formInicial: FormEntrada | null = null;
  async cancelarInclusao() {
    const preenchido = mudou(this.form(), this.formInicial) || !!this.busca().trim();
    if (preenchido && !await this.dialogo.confirmar({ ...PERGUNTA_DESCARTAR, titulo: 'Descartar esta inclusão?',
      texto: 'O que você preencheu para incluir na lista de espera ainda não foi salvo e será perdido.' })) return;
    this.form.set(null);
  }
  novo() {
    this.form.set({ paciente: null, alvo: 'profissional', profissionalId: null, especialidadeId: null, dias: [], turno: 'qualquer', observacao: '' });
    this.formInicial = this.form();
    this.busca.set('');
    this.achados.set([]);
  }

  campo<K extends keyof FormEntrada>(k: K, v: FormEntrada[K]) {
    const f = this.form();
    if (f) this.form.set({ ...f, [k]: v });
  }

  digitou(v: string) {
    this.busca.set(v);
    if (v.trim().length >= 2) this.digitos.next(v.trim()); else this.achados.set([]);
  }

  escolherPaciente(p: PacienteResumo) { this.campo('paciente', p); this.achados.set([]); this.busca.set(''); }

  alternarDia(d: number) {
    const f = this.form();
    if (!f) return;
    this.campo('dias', f.dias.includes(d) ? f.dias.filter(x => x !== d) : [...f.dias, d].sort());
  }

  /** O que falta para o servidor aceitar a inclusão, dito junto do botão ('' = nada falta). */
  faltaNaInclusao(f: FormEntrada): string {
    const falta: string[] = [];
    if (!f.paciente) falta.push('escolha o paciente');
    if (f.alvo === 'profissional' && !f.profissionalId) falta.push('escolha o profissional');
    if (f.alvo === 'especialidade' && !f.especialidadeId) falta.push('escolha a especialidade');
    return falta.join(' e ');
  }
  salvar() {
    const f = this.form();
    if (!f?.paciente) { this.toast.erro('Escolha o paciente.'); return; }
    this.salvando.set(true);
    this.servico.incluir({
      pacienteId: f.paciente.id,
      profissionalId: f.alvo === 'profissional' ? Number(f.profissionalId) || null : null,
      especialidadeId: f.alvo === 'especialidade' ? Number(f.especialidadeId) || null : null,
      dias: f.dias, turno: f.turno, observacao: f.observacao.trim() || null
    }).subscribe({
      next: () => { this.salvando.set(false); this.form.set(null); this.toast.sucesso('Paciente incluído na lista de espera.'); this.carregar(); },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'incluir na lista')); }
    });
  }

  /** Tirar da lista pergunta antes na linha (não tem volta: só incluindo de novo); foco no Voltar. */
  confirmandoTirar = signal<number | null>(null);
  pedirTirar(e: EntradaLista) { this.confirmandoTirar.set(e.id); setTimeout(() => document.getElementById('tirar-voltar-' + e.id)?.focus()); }
  cancelarTirar(e: EntradaLista) { this.confirmandoTirar.set(null); setTimeout(() => document.getElementById('tirar-' + e.id)?.focus()); }
  retirar(e: EntradaLista) {
    this.confirmandoTirar.set(null);
    this.servico.retirar(e.id).subscribe({
      next: () => { this.toast.sucesso(`${e.paciente} saiu da lista.`); this.carregar(); },
      error: x => this.toast.erro(erroAo(x, 'tirar da lista'))
    });
  }

  // ---------------------------------------------------------------- oferecer
  escolher(vagaId: number, v: string | number | null) { this.escolha.set({ ...this.escolha(), [vagaId]: v ? Number(v) : null }); }

  emAberto(v: VagaLista) { return v.ofertas.some(o => o.estado === 'ofertada'); }

  ofertar(v: VagaLista) {
    const entradaId = this.escolha()[v.id];
    if (!entradaId) return;
    this.servico.ofertar(v.id, entradaId).subscribe({
      next: n => {
        const o = n.ofertas[n.ofertas.length - 1];
        if (o?.estado === 'nao_saiu') this.toast.erro(`A mensagem não saiu: ${o.motivo ?? ''} Ligue para ${o.paciente}.`);
        else this.toast.sucesso('Vaga oferecida pelo WhatsApp.');
        this.carregar();
      },
      error: e => this.toast.erro(erroAo(e, 'oferecer a vaga'))
    });
  }

  // ---------------------------------------------------------------- texto
  alvo(e: EntradaLista) { return e.profissional ?? (e.especialidade ? `${e.especialidade} (qualquer profissional)` : ''); }

  /** A preferência como se fala: "Dias úteis, de manhã", "Seg a qui, à tarde", "Qualquer dia e horário". */
  preferencia(e: EntradaLista) { return preferenciaLegivel(e.dias, e.turno); }

  /** Vagas abertas sem oferta esperando resposta: dá para oferecer agora. */
  vagasLivres = computed(() => (this.lista()?.vagas ?? []).filter(v => v.estado === 'aberta' && !this.emAberto(v)));
  /** A linha da fila com "Oferecer vaga" aberto, e a vaga escolhida nela. */
  oferecendo = signal<number | null>(null);
  vagaEscolhida = signal<number | null>(null);

  abrirOferta(e: EntradaLista) {
    this.oferecendo.set(this.oferecendo() === e.id ? null : e.id);
    const livres = this.vagasLivres();
    this.vagaEscolhida.set(livres.length === 1 ? livres[0].id : null);
  }

  oferecerA(e: EntradaLista) {
    const v = this.vagasLivres().find(x => x.id === Number(this.vagaEscolhida()));
    if (!v) return;
    this.escolha.set({ ...this.escolha(), [v.id]: e.id });
    this.oferecendo.set(null);
    this.ofertar(v);
  }

  /** Só os dígitos, para o tel: (ligar pelo celular ou pelo softphone). */
  tel(fone: string | null) { return linkTel(fone); }

  estadoOferta(s: string) { return ESTADOS_OFERTA[s] ?? s; }
  estadoVaga(s: string) { return ESTADOS_VAGA[s] ?? s; }

  /** "2026-12-24T09:00" → "qui 24/12 09:00". */
  quando(iso: string) {
    const [d, h] = iso.split('T');
    const [a, m, dia] = d.split('-').map(Number);
    return `${DIAS[new Date(a, m - 1, dia).getDay()]} ${String(dia).padStart(2, '0')}/${String(m).padStart(2, '0')} ${h}`;
  }

  hora(iso: string) { return iso.split('T')[1]; }
}
