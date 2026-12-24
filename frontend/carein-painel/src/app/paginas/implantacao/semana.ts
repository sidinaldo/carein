import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ConsultaAfetada, ProfissionalNoGuia, SemanaSugerida } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { AcoesFormulario, horaAgora } from '../../nucleo/ui/formulario';
import { plural, quandoBr } from '../../nucleo/ui/texto';
import { EditorSemana, SemanaSimples, erroDaSemana, semanaDe, semanaEmTexto, turnosDa } from './editor-semana';

interface FeriadoDaCidade { id: number; data: string; nome: string; }

const minuscula = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);

/** "21/11" existe? (29/02 vale: entra nos anos que o têm.) */
function dataSemAno(t: string): { dia: number; mes: number } | null {
  const m = /^(\d{2})\/(\d{2})$/.exec(t);
  if (!m) return null;
  const dia = +m[1], mes = +m[2];
  return mes >= 1 && mes <= 12 && dia >= 1 && dia <= new Date(2000, mes, 0).getDate() ? { dia, mes } : null;
}

/** ===================== A SEMANA SUGERIDA =====================
 *  Uma semana para a clínica, a exceção de quem atende em outro horário e os feriados. Quem ainda não
 *  tem horário já vem marcado; quem tem só muda se a pessoa marcar, porque substitui o que está lá.
 *  =============================================================== */
@Component({
  selector: 'app-semana-clinica',
  imports: [FormsModule, RouterLink, EditorSemana, AcoesFormulario],
  templateUrl: './semana.html',
  styleUrl: './semana.css'
})
export class SemanaDaClinica {
  private servico = inject(ImplantacaoServico);
  private toast = inject(ToastServico);
  /** Do guia: quando a lista de pessoas muda, a semana relê. */
  profissionais = input.required<ProfissionalNoGuia[]>();
  salvou = output<void>();

  dados = signal<SemanaSugerida | null>(null);
  erro = signal('');
  salvando = signal(false);
  salvoEm = signal<string | null>(null);
  afetadas = signal<ConsultaAfetada[]>([]);

  semana = signal<SemanaSimples>(semanaDe([], []));
  marcados = signal<ReadonlySet<number>>(new Set());
  proprias = signal<Record<number, SemanaSimples>>({});
  nacionais = signal(true);
  municipais = signal<FeriadoDaCidade[]>([]);
  private tocados = signal<ReadonlySet<number>>(new Set());
  private mexeu = signal(false);
  private proximoId = 1;

  readonly plural = plural;
  readonly quando = quandoBr;
  readonly emTexto = semanaEmTexto;
  readonly voltar = { de: 'implantacao' };

  constructor() {
    const ids = computed(() => this.profissionais().map(p => p.id).join());
    effect(() => { ids(); untracked(() => this.carregar()); });
  }

  carregar() {
    this.erro.set('');
    this.servico.semana().subscribe({
      next: s => {
        // Quem já escolheu os horários da clínica não perde a escolha porque uma pessoa nova entrou.
        if (!this.mexeu()) this.semana.set(semanaDe(s.turnos, s.sabado));
        const conhecidos = new Set(this.dados()?.profissionais.map(p => p.id));
        const semHorario = s.profissionais.filter(p => !p.turnos.length && !conhecidos.has(p.id)).map(p => p.id);
        this.marcados.update(m => new Set([...m, ...semHorario]));
        if (!this.dados()) this.nacionais.set(!s.temNacionais);
        this.dados.set(s);
      },
      error: e => this.erro.set(erroAo(e, 'carregar os horários'))
    });
  }

  textoDaClinica = computed(() => erroDaSemana(this.semana()) ? '' : semanaEmTexto(turnosDa(this.semana())));
  /** A da clínica só importa se alguém marcado a segue. */
  private alguemSegue = computed(() => [...this.marcados()].some(id => !this.proprias()[id]));
  impedimento = computed(() => {
    if (!this.aplicavel()) return '';
    const nome = (id: number) => this.dados()?.profissionais.find(p => p.id === id)?.nome ?? '';
    if (this.alguemSegue() && erroDaSemana(this.semana())) return 'na semana da clínica, ' + minuscula(erroDaSemana(this.semana()));
    for (const id of this.marcados()) {
      const propria = this.proprias()[id];
      if (propria && erroDaSemana(propria)) return `no horário de ${nome(id)}, ${minuscula(erroDaSemana(propria))}`;
    }
    return this.municipais().map(f => this.erroData(f) || this.erroNome(f)).find(Boolean) ?? '';
  });
  /** Há o que aplicar: alguém marcado ou um feriado para pôr na agenda. */
  aplicavel = computed(() => !!this.dados() && (this.marcados().size > 0 || this.municipais().length > 0 || (this.nacionais() && !this.dados()!.temNacionais)));
  /** Perder a sugestão intocada não é perder trabalho: só o que a pessoa mexeu pergunta ao sair. */
  temAlteracoes() { return this.mexeu() && this.aplicavel(); }
  resumo = computed(() => [
    this.marcados().size && `horário de ${plural(this.marcados().size, 'pessoa', 'pessoas')}`,
    this.nacionais() && !this.dados()?.temNacionais && 'feriados nacionais',
    this.municipais().length && plural(this.municipais().length, 'feriado da cidade', 'feriados da cidade')
  ].filter(Boolean).join(', '));

  mudarSemana(s: SemanaSimples) { this.semana.set(s); this.mexeu.set(true); this.salvoEm.set(null); }
  marcar(id: number, sim: boolean) {
    this.mexeu.set(true); this.salvoEm.set(null);
    this.marcados.update(m => { const n = new Set(m); if (sim) n.add(id); else n.delete(id); return n; });
    if (!sim) this.seguir(id);
  }
  /** A exceção nasce igual à semana da clínica: muda-se só o que é diferente. */
  diferenciar(id: number) { this.mudarPropria(id, structuredClone(this.semana())); }
  mudarPropria(id: number, s: SemanaSimples) { this.mexeu.set(true); this.proprias.update(p => ({ ...p, [id]: s })); }
  seguir(id: number) { this.proprias.update(({ [id]: _, ...resto }) => resto); }

  // ---------------------------------------------------------------- feriados
  mudarNacionais(v: boolean) { this.nacionais.set(v); this.mexeu.set(true); }
  adicionarFeriado() { this.mexeu.set(true); this.municipais.update(l => [...l, { id: this.proximoId++, data: '', nome: '' }]); }
  removerFeriado(id: number) { this.municipais.update(l => l.filter(f => f.id !== id)); }
  mudarFeriado(id: number, m: Partial<FeriadoDaCidade>) { this.municipais.update(l => l.map(f => f.id === id ? { ...f, ...m } : f)); }
  digitarData(id: number, el: HTMLInputElement) {
    const d = el.value.replace(/\D/g, '').slice(0, 4);
    el.value = d.length > 2 ? `${d.slice(0, 2)}/${d.slice(2)}` : d;
    this.mudarFeriado(id, { data: el.value });
  }
  tocar(id: number) { this.tocados.update(t => new Set(t).add(id)); }
  tocado(id: number) { return this.tocados().has(id); }
  erroData(f: FeriadoDaCidade) { return dataSemAno(f.data) ? '' : 'Informe o dia e o mês do feriado, como 21/11.'; }
  erroNome(f: FeriadoDaCidade) { return f.nome.trim() ? '' : 'Informe o nome do feriado.'; }

  // ---------------------------------------------------------------- aplicar
  aplicar() {
    if (this.salvando() || !this.aplicavel() || this.impedimento()) return;
    this.salvando.set(true);
    const clinica = turnosDa(this.semana());
    this.servico.aplicarSemana({
      turnos: clinica,
      profissionais: [...this.marcados()].map(id => ({ profissionalId: id, turnos: this.proprias()[id] ? turnosDa(this.proprias()[id]) : null })),
      feriadosNacionais: this.nacionais() && !this.dados()?.temNacionais,
      feriadosMunicipais: this.municipais().map(f => ({ ...dataSemAno(f.data)!, nome: f.nome.trim() }))
    }).subscribe({
      next: r => {
        this.salvando.set(false); this.salvoEm.set(horaAgora()); this.afetadas.set(r.consultasAfetadas);
        this.marcados.set(new Set()); this.proprias.set({}); this.municipais.set([]); this.nacionais.set(false); this.mexeu.set(false);
        this.toast.sucesso([r.profissionais && `Horário de ${plural(r.profissionais, 'pessoa', 'pessoas')} salvo`,
          r.feriadosCriados && `${plural(r.feriadosCriados, 'feriado', 'feriados')} na agenda`].filter(Boolean).join('. ') + '.');
        this.carregar(); this.salvou.emit();
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'aplicar a semana')); }
    });
  }
}
