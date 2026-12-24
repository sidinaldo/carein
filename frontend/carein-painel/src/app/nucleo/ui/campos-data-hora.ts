import { Component, ElementRef, booleanAttribute, forwardRef, inject, input, signal, viewChild } from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { Valida } from './validacao';

/** ===================== DATA E HORA SEMPRE EM pt-BR =====================
 *  `<input type="date">` e `type="time"` seguem o idioma do NAVEGADOR, não o `lang` da página: num
 *  Chrome em inglês a recepção via 12/18/2026 e 03:00 PM. Estes campos mostram e aceitam
 *  dd/mm/aaaa e hh:mm (24 h) em qualquer navegador; o valor trocado com o formulário continua o de
 *  sempre (aaaa-mm-dd e HH:mm). O calendário nativo segue disponível pelo botão, só para escolher.
 *  ========================================================================== */

function paraBr(iso: string | null | undefined) { return iso && /^\d{4}-\d{2}-\d{2}$/.test(iso) ? `${iso.slice(8, 10)}/${iso.slice(5, 7)}/${iso.slice(0, 4)}` : ''; }
/** dd/mm/aaaa → aaaa-mm-dd, só se a data existe (31/02 não passa). */
export function deBr(texto: string): string | null {
  const m = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(texto);
  if (!m) return null;
  const [d, mes, a] = [+m[1], +m[2], +m[3]];
  const dt = new Date(Date.UTC(a, mes - 1, d));
  return dt.getUTCFullYear() === a && dt.getUTCMonth() === mes - 1 && dt.getUTCDate() === d ? `${m[3]}-${m[2]}-${m[1]}` : null;
}
function mascara(digitos: string, partes: number[], sep: string) {
  let r = '', i = 0;
  for (const [k, n] of partes.entries()) { const p = digitos.slice(i, i + n); if (!p) break; r += (k ? sep : '') + p; i += n; }
  return r;
}

@Component({
  selector: 'app-campo-data',
  template: `<span class="campo-data" [class.so-botao]="soBotao()">
    <input type="text" inputmode="numeric" autocomplete="off" placeholder="dd/mm/aaaa" maxlength="10"
      [attr.id]="idCampo()" [attr.aria-label]="rotulo() || null" [value]="texto()" [disabled]="desligado()"
      [attr.aria-invalid]="invalido() || !!erroId() || valida?.temErro() || null" [attr.aria-describedby]="erroId() ?? valida?.descricao() ?? null" (input)="digitou($event)" (blur)="tocado()" />
    <button type="button" class="abrir" [disabled]="desligado()" [attr.aria-label]="(rotulo() || 'Data') + ': abrir calendário'" (click)="abrir()">
      <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true">
        <path d="M7 3v3M17 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1Z" /></svg>
      @if (soBotao()) { <span class="texto-botao">{{ texto() }}</span> }
    </button>
    <input #nativo type="date" class="nativo" tabindex="-1" aria-hidden="true" [value]="valor() ?? ''" (change)="escolheu($event)" />
  </span>`,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => CampoData), multi: true }]
})
export class CampoData implements ControlValueAccessor {
  /** O erro que a tela atribui a este campo (ex.: fim antes do início). */
  protected valida = inject(Valida, { optional: true, self: true });
  /** Id da frase de erro que a tela mostra para este campo (quando não usa `[valida]`). */
  erroId = input<string | null>(null);
  /** Sair com o campo vazio ou incompleto avisa a tela (nulo), em vez de manter calado o valor anterior. */
  podeEsvaziar = input(false, { transform: booleanAttribute });
  private esvaziou() {
    if (!(this.valida || this.podeEsvaziar()) || this.valor() === null) return;
    this.valor.set(null); this.mudou(null);
  }
  idCampo = input<string | null>(null);
  rotulo = input('');
  /** Só o botão com a data curta (barra do celular). */
  soBotao = input(false);
  valor = signal<string | null>(null);
  texto = signal('');
  invalido = signal(false);
  desligado = signal(false);
  private nativo = viewChild.required<ElementRef<HTMLInputElement>>('nativo');
  private mudou: (v: string | null) => void = () => { };
  private tocou: () => void = () => { };

  writeValue(v: string | null) { this.valor.set(v || null); this.texto.set(paraBr(v)); this.invalido.set(false); }
  registerOnChange(f: (v: string | null) => void) { this.mudou = f; }
  registerOnTouched(f: () => void) { this.tocou = f; }
  setDisabledState(d: boolean) { this.desligado.set(d); }

  digitou(ev: Event) {
    const el = ev.target as HTMLInputElement;
    const t = mascara(el.value.replace(/\D/g, '').slice(0, 8), [2, 2, 4], '/');
    el.value = t; this.texto.set(t);
    const iso = t.length === 10 ? deBr(t) : null;
    this.invalido.set(t.length === 10 && !iso);
    if (iso && iso !== this.valor()) { this.valor.set(iso); this.mudou(iso); }
  }
  tocado() {
    this.tocou();
    if (deBr(this.texto())) return;
    if (this.texto()) this.invalido.set(true);
    this.esvaziou();
  }
  abrir() { const n = this.nativo().nativeElement; try { n.showPicker(); } catch { n.focus(); n.click(); } }
  escolheu(ev: Event) {
    const iso = (ev.target as HTMLInputElement).value;
    if (!iso) return;
    this.valor.set(iso); this.texto.set(paraBr(iso)); this.invalido.set(false); this.mudou(iso);
  }
}

@Component({
  selector: 'app-campo-hora',
  template: `<input type="text" class="campo-hora" inputmode="numeric" autocomplete="off" placeholder="hh:mm" maxlength="5"
    [attr.id]="idCampo()" [attr.aria-label]="rotulo() || null" [value]="texto()" [disabled]="desligado()"
    [attr.aria-invalid]="invalido() || !!erroId() || valida?.temErro() || null" [attr.aria-describedby]="erroId() ?? valida?.descricao() ?? null" (input)="digitou($event)" (blur)="tocado()" />`,
  providers: [{ provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => CampoHora), multi: true }]
})
export class CampoHora implements ControlValueAccessor {
  /** O erro que a tela atribui a este campo (ex.: fim antes do início). */
  protected valida = inject(Valida, { optional: true, self: true });
  /** Id da frase de erro que a tela mostra para este campo (quando não usa `[valida]`). */
  erroId = input<string | null>(null);
  /** Sair com o campo vazio ou incompleto avisa a tela (nulo), em vez de manter calado o valor anterior. */
  podeEsvaziar = input(false, { transform: booleanAttribute });
  private esvaziou() {
    if (!(this.valida || this.podeEsvaziar()) || this.valor() === null) return;
    this.valor.set(null); this.mudou(null);
  }
  idCampo = input<string | null>(null);
  rotulo = input('');
  valor = signal<string | null>(null);
  texto = signal('');
  invalido = signal(false);
  desligado = signal(false);
  private mudou: (v: string | null) => void = () => { };
  private tocou: () => void = () => { };

  writeValue(v: string | null) { const ok = !!v && /^\d{2}:\d{2}/.test(v); this.valor.set(ok ? v!.slice(0, 5) : null); this.texto.set(ok ? v!.slice(0, 5) : ''); this.invalido.set(false); }
  registerOnChange(f: (v: string | null) => void) { this.mudou = f; }
  registerOnTouched(f: () => void) { this.tocou = f; }
  setDisabledState(d: boolean) { this.desligado.set(d); }

  digitou(ev: Event) {
    const el = ev.target as HTMLInputElement;
    const t = mascara(el.value.replace(/\D/g, '').slice(0, 4), [2, 2], ':');
    el.value = t; this.texto.set(t);
    const ok = t.length === 5 && +t.slice(0, 2) < 24 && +t.slice(3) < 60;
    this.invalido.set(t.length === 5 && !ok);
    if (ok && t !== this.valor()) { this.valor.set(t); this.mudou(t); }
  }
  tocado() {
    this.tocou();
    // "9" ou "930" ao sair: completa para 09:00 / 09:30, o jeito como a recepção digita.
    const d = this.texto().replace(/\D/g, '');
    if (d.length && d.length < 4) {
      const t = d.length <= 2 ? `${d.padStart(2, '0')}:00` : `${d.slice(0, d.length - 2).padStart(2, '0')}:${d.slice(-2)}`;
      if (+t.slice(0, 2) < 24 && +t.slice(3) < 60) { this.texto.set(t); this.valor.set(t); this.mudou(t); this.invalido.set(false); return; }
    }
    if (this.texto().length === 5 && !this.invalido()) return;
    if (this.texto()) this.invalido.set(true);
    this.esvaziou();
  }
}
