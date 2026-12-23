import { Component, input, output } from '@angular/core';
import { PreviaDePlano } from '../../nucleo/modelos';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';

/** O que muda antes de trocar ou editar um plano. As frases e quem fica acima vêm prontas do servidor,
 *  que também recusa (409) quem salvar sem confirmar. */
@Component({
  selector: 'app-previa-plano',
  imports: [TrazerParaVista],
  styleUrl: './operador.css',
  template: `
    <div class="confirmar previa" role="group" aria-labelledby="titulo-previa">
      <strong id="titulo-previa">{{ titulo() }}</strong>
      @if (previa().mudancas.length) {
        <table class="tabela-previa">
          <thead><tr><th scope="col">O que muda</th><th scope="col">Hoje</th><th scope="col">Depois</th></tr></thead>
          <tbody>
            @for (m of previa().mudancas; track m.item) { <tr><th scope="row">{{ m.item }}</th><td>{{ m.antes }}</td><td><strong>{{ m.depois }}</strong></td></tr> }
          </tbody>
        </table>
      }
      @if (previa().avisos.length) { <ul class="lista">@for (a of previa().avisos; track $index) { <li>{{ a }}</li> }</ul> }
      @if (previa().acima.length) {
        <div class="acima">
          <strong>{{ previa().acima.length === 1 ? '1 clínica usa' : previa().acima.length + ' clínicas usam' }} mais do que o plano dá</strong>
          <ul class="lista">
            @for (c of previa().acima; track c.clinicaId) { @for (m of c.motivos; track $index) { <li><strong>{{ c.clinica }}:</strong> {{ m }}</li> } }
          </ul>
        </div>
      }
      <div class="linha">
        <button type="button" class="btn" [disabled]="ocupado()" (click)="confirmar.emit()">{{ previa().acima.length ? acao() + ' mesmo assim' : acao() }}</button>
        <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="voltar.emit()">Voltar</button>
      </div>
    </div>`
})
export class PreviaPlano {
  previa = input.required<PreviaDePlano>();
  titulo = input.required<string>();
  acao = input('Salvar plano');
  ocupado = input(false);
  confirmar = output<void>();
  voltar = output<void>();
}
