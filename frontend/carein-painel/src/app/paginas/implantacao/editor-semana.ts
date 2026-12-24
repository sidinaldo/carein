import { Component, computed, input, model } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TurnoSemanal } from '../../nucleo/modelos';
import { CampoHora } from '../../nucleo/ui/campos-data-hora';
import { DIAS } from '../../nucleo/ui/texto';

export interface Turno { ligado: boolean; inicio: string | null; fim: string | null; }
/** A semana de quem está começando: os mesmos turnos de segunda a sexta, e o sábado à parte. O que foge
 *  disso (domingo, um dia diferente, sala) é da tela de Grade. */
export interface SemanaSimples { dias: boolean[]; manha: Turno; tarde: Turno; sabado: Turno; }

const vazio = (): Turno => ({ ligado: false, inicio: null, fim: null });

/** Da sugestão do servidor para o formulário. */
export function semanaDe(turnos: TurnoSemanal[], sabado: TurnoSemanal[]): SemanaSimples {
  const [manha, tarde] = turnos.filter(t => t.diaSemana === turnos[0]?.diaSemana);
  const de = (t: TurnoSemanal | undefined, ligado = true): Turno => t ? { ligado, inicio: t.inicio, fim: t.fim } : vazio();
  return { dias: DIAS.map((_, d) => turnos.some(t => t.diaSemana === d)), manha: de(manha), tarde: de(tarde), sabado: de(sabado[0], false) };
}
export function turnosDa(s: SemanaSimples): TurnoSemanal[] {
  const turno = (diaSemana: number, t: Turno) => t.ligado ? [{ diaSemana, inicio: t.inicio!, fim: t.fim! }] : [];
  return [...s.dias.flatMap((ligado, d) => ligado ? [...turno(d, s.manha), ...turno(d, s.tarde)] : []), ...turno(6, s.sabado)];
}

/** O problema de um turno, ou da semana ('' = certo). Quem decide é o servidor; aqui só se evita a ida e volta. */
export function erroDoTurno(t: Turno): string {
  if (!t.ligado) return '';
  if (!t.inicio || !t.fim) return 'Informe o início e o fim.';
  return t.inicio < t.fim ? '' : 'O fim vem depois do início.';
}
export function erroDaSemana(s: SemanaSimples): string {
  const uteis = s.dias.some(Boolean);
  if (uteis && !s.manha.ligado && !s.tarde.ligado) return 'Marque a manhã, a tarde ou as duas.';
  if (!uteis && !s.sabado.ligado) return 'Marque ao menos um dia.';
  const usados = [...(uteis ? [s.manha, s.tarde] : []), s.sabado];
  const erro = usados.map(erroDoTurno).find(Boolean);
  if (erro) return erro;
  return uteis && s.manha.ligado && s.tarde.ligado && s.tarde.inicio! < s.manha.fim! ? 'A tarde começa antes de a manhã terminar.' : '';
}

/** "seg a sex, 08:00 às 12:00 e 14:00 às 18:00; sáb, 08:00 às 12:00". */
export function semanaEmTexto(turnos: TurnoSemanal[]): string {
  const grupos: { dias: number[]; horas: string }[] = [];
  for (let d = 0; d < 7; d++) {
    const horas = turnos.filter(t => t.diaSemana === d).sort((a, b) => a.inicio.localeCompare(b.inicio)).map(t => `${t.inicio} às ${t.fim}`).join(' e ');
    if (!horas) continue;
    const g = grupos.find(x => x.horas === horas);
    if (g) g.dias.push(d); else grupos.push({ dias: [d], horas });
  }
  const nomes = (dias: number[]) => dias.length > 2 && dias.at(-1)! - dias[0] === dias.length - 1
    ? `${DIAS[dias[0]]} a ${DIAS[dias.at(-1)!]}` : dias.map(d => DIAS[d]).join(', ');
  return grupos.map(g => `${nomes(g.dias)}, ${g.horas}`).join('; ');
}

@Component({
  selector: 'app-editor-semana',
  imports: [FormsModule, CampoHora],
  template: `
    <fieldset class="dias"><legend>Dias</legend>
      @for (d of uteis; track d) {
        <label class="opcao-marcavel"><input type="checkbox" [name]="id() + '-dia-' + d" [ngModel]="semana().dias[d]" (ngModelChange)="dia(d, $event)" /> {{ nomes[d] }}</label>
      }
    </fieldset>
    @for (t of turnos; track t.campo) {
      <div class="turno" role="group" [attr.aria-label]="t.nome">
        <label class="opcao-marcavel"><input type="checkbox" [name]="id() + '-' + t.campo" [ngModel]="semana()[t.campo].ligado" (ngModelChange)="mudar(t.campo, { ligado: $event })" /> {{ t.nome }}</label>
        @if (semana()[t.campo].ligado) {
          <span class="horas">
            <app-campo-hora podeEsvaziar [rotulo]="t.nome + ', início'" [name]="id() + '-' + t.campo + '-i'" [ngModel]="semana()[t.campo].inicio" (ngModelChange)="mudar(t.campo, { inicio: $event })" [erroId]="erros()[t.campo] ? id() + '-e-' + t.campo : null" />
            <span aria-hidden="true">às</span>
            <app-campo-hora podeEsvaziar [rotulo]="t.nome + ', fim'" [name]="id() + '-' + t.campo + '-f'" [ngModel]="semana()[t.campo].fim" (ngModelChange)="mudar(t.campo, { fim: $event })" [erroId]="erros()[t.campo] ? id() + '-e-' + t.campo : null" />
          </span>
          @if (erros()[t.campo]; as e) { <p class="erro-campo" role="alert" [id]="id() + '-e-' + t.campo">{{ e }}</p> }
        } @else { <span class="fraco">{{ t.campo === 'sabado' ? 'Não atende' : 'Sem atendimento' }}</span> }
      </div>
    }`,
  styles: `
    :host { display: grid; gap: 4px; }
    fieldset { display: flex; flex-wrap: wrap; gap: 0 18px; margin: 0; padding: 0; border: 0; }
    legend { padding: 0; font-size: 13px; font-weight: 500; color: var(--cor-texto-suave); }
    .turno { display: flex; flex-wrap: wrap; align-items: center; gap: 0 14px; min-height: 48px; }
    .turno .opcao-marcavel { width: 110px; }
    .horas { display: inline-flex; align-items: center; gap: 8px; }
    .horas ::ng-deep input { width: 84px; min-height: 44px; }
    .erro-campo { margin: 0; }`
})
export class EditorSemana {
  id = input.required<string>();
  semana = model.required<SemanaSimples>();
  readonly uteis = [1, 2, 3, 4, 5];
  readonly nomes = ['Domingo', 'Segunda', 'Terça', 'Quarta', 'Quinta', 'Sexta', 'Sábado'];
  readonly turnos = [{ campo: 'manha', nome: 'Manhã' }, { campo: 'tarde', nome: 'Tarde' }, { campo: 'sabado', nome: 'Sábado' }] as const;
  erros = computed(() => { const s = this.semana(); return { manha: erroDoTurno(s.manha), tarde: erroDoTurno(s.tarde), sabado: erroDoTurno(s.sabado) }; });
  dia(d: number, v: boolean) { this.semana.update(s => ({ ...s, dias: s.dias.map((x, i) => i === d ? v : x) })); }
  mudar(campo: 'manha' | 'tarde' | 'sabado', t: Partial<Turno>) { this.semana.update(s => ({ ...s, [campo]: { ...s[campo], ...t } })); }
}
