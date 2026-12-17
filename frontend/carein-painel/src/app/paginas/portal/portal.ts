import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { PortalServico } from '../../nucleo/servicos/portal.servico';
import { DiaPortal, HorarioPortal, MarcacaoPortal, PortalDaClinica, ProfissionalPortal, RemarcacaoPortal } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

type Passo = 'especialidade' | 'profissional' | 'horario' | 'dados' | 'pronto';

/** Soma dias a uma data AAAA-MM-DD, sem fuso (conta no calendário). */
export function somarDiasPortal(data: string, dias: number): string {
  const [a, m, d] = data.split('-').map(Number);
  const x = new Date(Date.UTC(a, m - 1, d + dias));
  return x.toISOString().slice(0, 10);
}

/** O token de remarcação do fragmento (#r=...), que o navegador nunca manda a servidor. */
export function tokenDoFragmento(fragmento: string | null): string | null {
  const m = /(?:^|&)r=([0-9a-f]{16,100})(?:&|$)/.exec(fragmento ?? '');
  return m ? m[1] : null;
}

/** O PORTAL PÚBLICO (Fase 3, bloco 1): o paciente marca sozinho, no celular, sem login.
 *  especialidade → profissional (ou o primeiro disponível) → horário livre → nome e WhatsApp → pronto.
 *  Toda regra é do servidor: aqui só se mostra o que a API ofereceu e se manda o escolhido. */
@Component({
  selector: 'app-portal',
  imports: [FormsModule],
  templateUrl: './portal.html',
  styleUrl: './portal.css'
})
export class Portal implements OnInit {
  private servico = inject(PortalServico);
  private rota = inject(ActivatedRoute);

  slug = '';
  clinica = signal<PortalDaClinica | null>(null);
  naoEncontrada = signal(false);
  passo = signal<Passo>('especialidade');
  especialidadeId = signal<number | null>(null);
  profissionalId = signal<number | null>(null);
  semana = signal('');
  dias = signal<DiaPortal[]>([]);
  carregando = signal(false);
  escolhido = signal<{ data: string; horario: HorarioPortal } | null>(null);
  nome = signal('');
  whatsapp = signal('');
  enviando = signal(false);
  erro = signal('');
  feito = signal<MarcacaoPortal | null>(null);
  /** Remarcando pelo link do WhatsApp (bloco 3): a consulta atual e o token. */
  remarcacao = signal<RemarcacaoPortal | null>(null);
  linkInvalido = signal(false);
  private token: string | null = null;

  readonly profissionaisDaEspecialidade = computed(() => {
    const c = this.clinica(); const e = this.especialidadeId();
    return (c?.profissionais ?? []).filter(p => e === null || p.especialidadeIds.includes(e));
  });
  readonly podeVoltarSemana = computed(() => !!this.clinica() && this.semana() > this.clinica()!.hoje);
  readonly podeAvancarSemana = computed(() => !!this.clinica() && somarDiasPortal(this.semana(), 7) <= this.clinica()!.ate);

  ngOnInit() {
    this.slug = this.rota.snapshot.paramMap.get('slug') ?? '';
    this.token = tokenDoFragmento(this.rota.snapshot.fragment);
    // O token sai da barra de endereço (não fica no histórico nem vai num print).
    if (this.token) history.replaceState(null, '', location.pathname + location.search);
    this.servico.obter(this.slug).subscribe({
      next: c => {
        this.clinica.set(c);
        this.semana.set(c.hoje);
        document.title = `Agendar · ${c.nome}`;
        if (this.token) this.abrirRemarcacao(this.token);
        else if (c.especialidades.length === 0) this.irParaProfissional();
      },
      error: e => {
        if (e?.status === 404) this.naoEncontrada.set(true); else this.erro.set(erroAo(e, 'abrir a agenda online'));
      }
    });
  }

  private abrirRemarcacao(token: string) {
    this.servico.lerRemarcacao(this.slug, token).subscribe({
      next: r => { this.remarcacao.set(r); this.escolherProfissional(r.profissionalId); },
      error: e => {
        this.token = null;
        if (e?.status === 404) this.linkInvalido.set(true); else this.erro.set(erroAo(e, 'abrir a remarcação'));
        if (this.clinica()!.especialidades.length === 0) this.irParaProfissional();
      }
    });
  }

  remarcar() {
    const e = this.escolhido(); if (!e || !this.token) return;
    this.enviando.set(true);
    this.erro.set('');
    this.servico.remarcar(this.slug, this.token, `${e.data}T${e.horario.inicio}`).subscribe({
      next: m => { this.feito.set(m); this.passo.set('pronto'); this.enviando.set(false); this.token = null; },
      error: err => {
        this.enviando.set(false);
        this.erro.set(erroAo(err, 'remarcar'));
        if (err?.status === 409) { this.passo.set('horario'); this.carregarSemana(true); }
      }
    });
  }

  escolherEspecialidade(id: number | null) { this.especialidadeId.set(id); this.irParaProfissional(); }

  private irParaProfissional() {
    const lista = this.profissionaisDaEspecialidade();
    if (lista.length === 1) { this.escolherProfissional(lista[0].id); return; }
    this.passo.set('profissional');
  }

  escolherProfissional(id: number | null) {
    this.profissionalId.set(id);
    this.passo.set('horario');
    this.carregarSemana();
  }

  mudarSemana(delta: number) {
    const c = this.clinica(); if (!c) return;
    let nova = somarDiasPortal(this.semana(), delta * 7);
    if (nova < c.hoje) nova = c.hoje;
    this.semana.set(nova);
    this.carregarSemana();
  }

  carregarSemana(manterErro = false) {
    this.carregando.set(true);
    if (!manterErro) this.erro.set('');
    const ate = somarDiasPortal(this.semana(), 6);
    this.servico.horarios(this.slug, this.semana(), ate, this.profissionalId(), this.profissionalId() ? null : this.especialidadeId())
      .subscribe({
        next: h => { this.dias.set(h.dias.filter(d => d.horarios.length > 0).map(d => ({ ...d, horarios: this.primeiroPorHora(d.horarios) }))); this.carregando.set(false); },
        error: e => { this.erro.set(erroAo(e, 'buscar os horários')); this.carregando.set(false); }
      });
  }

  /** "Primeiro disponível": o mesmo horário em vários profissionais aparece uma vez (o servidor já
   *  manda em ordem de hora e, no empate, de profissional). */
  private primeiroPorHora(lista: HorarioPortal[]): HorarioPortal[] {
    if (this.profissionalId()) return lista;
    const vistos = new Set<string>();
    return lista.filter(h => !vistos.has(h.inicio) && !!vistos.add(h.inicio));
  }

  escolherHorario(data: string, horario: HorarioPortal) {
    this.escolhido.set({ data, horario });
    this.erro.set('');
    this.passo.set('dados');
  }

  marcar() {
    const e = this.escolhido(); if (!e) return;
    this.enviando.set(true);
    this.erro.set('');
    this.servico.marcar(this.slug, {
      profissionalId: e.horario.profissionalId, inicio: `${e.data}T${e.horario.inicio}`, nome: this.nome(), whatsapp: this.whatsapp()
    }).subscribe({
      next: m => { this.feito.set(m); this.passo.set('pronto'); this.enviando.set(false); },
      error: err => {
        this.enviando.set(false);
        this.erro.set(erroAo(err, 'marcar'));
        // Horário tomado enquanto a pessoa digitava: volta para a lista, já atualizada.
        if (err?.status === 409 && /horário/i.test(this.erro())) { this.passo.set('horario'); this.carregarSemana(true); }
      }
    });
  }

  voltar() {
    const p = this.passo();
    this.erro.set('');
    if (p === 'dados') this.passo.set('horario');
    else if (p === 'horario') {
      if (this.profissionaisDaEspecialidade().length > 1) this.passo.set('profissional');
      else if (this.clinica()!.especialidades.length > 0) this.passo.set('especialidade');
    } else if (p === 'profissional' && this.clinica()!.especialidades.length > 0) this.passo.set('especialidade');
  }

  podeVoltar() {
    const p = this.passo(); const c = this.clinica();
    if (!c || p === 'pronto' || p === 'especialidade') return false;
    if (this.remarcacao()) return p === 'dados';
    if (p === 'profissional') return c.especialidades.length > 0;
    if (p === 'horario') return this.profissionaisDaEspecialidade().length > 1 || c.especialidades.length > 0;
    return true;
  }

  nomeDoProfissional(id: number) { return this.clinica()?.profissionais.find(p => p.id === id)?.nome ?? ''; }
  especialidadesDe(p: ProfissionalPortal) {
    const c = this.clinica();
    return (c?.especialidades ?? []).filter(e => p.especialidadeIds.includes(e.id)).map(e => e.nome).join(', ');
  }

  diaPorExtenso(data: string) {
    const [a, m, d] = data.split('-').map(Number);
    const texto = new Intl.DateTimeFormat('pt-BR', { weekday: 'long', day: '2-digit', month: 'long', timeZone: 'UTC' })
      .format(new Date(Date.UTC(a, m - 1, d)));
    return texto.charAt(0).toUpperCase() + texto.slice(1);
  }

  novaMarcacao() {
    this.remarcacao.set(null); this.linkInvalido.set(false);
    this.feito.set(null); this.escolhido.set(null); this.nome.set(''); this.whatsapp.set('');
    this.especialidadeId.set(null); this.profissionalId.set(null);
    const c = this.clinica()!;
    this.semana.set(c.hoje);
    if (c.especialidades.length > 0) this.passo.set('especialidade'); else this.irParaProfissional();
  }
}
