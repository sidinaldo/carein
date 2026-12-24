import { Component, computed, input, output } from '@angular/core';
import { OpcaoDeTipoDeClinica } from '../modelos';

export interface TipoEscolhido { tipo: string; areas: string[]; }

/** A escolha do tipo de clínica, igual na tela do operador e na do dono: um cartão por tipo e, na
 *  multiprofissional, as áreas que ela junta. Só mostra e avisa a escolha; o catálogo é do servidor. */
@Component({
  selector: 'app-escolha-tipo-clinica',
  template: `
    <fieldset class="tipos">
      <legend>{{ rotulo() }}</legend>
      @for (o of opcoes(); track o.tipo) {
        <label class="tipo" [class.escolhido]="tipo() === o.tipo">
          <input type="radio" name="tipo-clinica" [id]="'tipo-' + o.tipo" [value]="o.tipo" [checked]="tipo() === o.tipo"
            (change)="escolher.emit({ tipo: o.tipo, areas: o.pedeAreas ? areas() : [] })" />
          <span><strong>{{ o.nome }}</strong><small>{{ o.descricao }}</small></span>
        </label>
      }
    </fieldset>
    @if (pedeAreas()) {
      <fieldset class="areas">
        <legend>Quais áreas a clínica atende?</legend>
        @for (o of asAreas(); track o.tipo) {
          <label class="opcao-marcavel"><input type="checkbox" [id]="'area-' + o.tipo" [checked]="areas().includes(o.tipo)" (change)="alternar(o.tipo)" /> {{ o.nome }}</label>
        }
      </fieldset>
    }`,
  styles: `
    :host { display: block; container-type: inline-size; }
    fieldset { border: 0; margin: 0; padding: 0; min-width: 0; }
    legend { padding: 0; margin-bottom: 8px; font-size: 13px; font-weight: 500; color: var(--cor-texto-suave); }
    .tipos { display: grid; grid-template-columns: minmax(0, 1fr); gap: 8px; }
    @container (min-width: 460px) { .tipos { grid-template-columns: repeat(2, minmax(0, 1fr)); } }
    @container (min-width: 900px) { .tipos { grid-template-columns: repeat(4, minmax(0, 1fr)); } }
    .tipo { display: flex; align-items: flex-start; gap: 10px; min-height: 44px; margin: 0; padding: 10px 12px; border: 1px solid var(--cor-borda); border-radius: 10px;
      background: var(--cor-superficie); color: var(--cor-texto); cursor: pointer; }
    .tipo:hover { border-color: var(--cor-primaria); }
    .tipo.escolhido { border-color: var(--cor-primaria); background: var(--cor-primaria-suave); box-shadow: inset 0 0 0 1px var(--cor-primaria); }
    .tipo:focus-within { outline: 2px solid var(--cor-primaria); outline-offset: 2px; }
    .tipo input { width: 18px; height: 18px; flex: none; margin: 2px 0 0; accent-color: var(--cor-primaria); }
    .tipo strong, .tipo small { display: block; }
    .tipo strong { font-size: 14.5px; }
    .tipo small { margin-top: 2px; font-size: 12.5px; font-weight: 400; line-height: 1.4; color: var(--cor-texto-suave); }
    .areas { display: flex; flex-wrap: wrap; gap: 0 20px; margin-top: 14px; }`
})
export class EscolhaTipoClinica {
  opcoes = input.required<OpcaoDeTipoDeClinica[]>();
  tipo = input<string | null>(null);
  areas = input<string[]>([]);
  rotulo = input('Tipo de clínica');
  escolher = output<TipoEscolhido>();

  pedeAreas = computed(() => !!this.opcoes().find(o => o.tipo === this.tipo())?.pedeAreas);
  asAreas = computed(() => this.opcoes().filter(o => o.ehArea));

  alternar(area: string) {
    const atuais = this.areas();
    this.escolher.emit({ tipo: this.tipo()!, areas: atuais.includes(area) ? atuais.filter(a => a !== area) : [...atuais, area] });
  }
}
