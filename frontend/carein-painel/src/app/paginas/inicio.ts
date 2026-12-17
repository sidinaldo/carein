import { Component, inject } from '@angular/core';
import { AuthServico } from '../nucleo/servicos/auth.servico';

/** A página inicial enquanto as telas da agenda não chegam (Fase 2). */
@Component({
  selector: 'app-inicio',
  template: `
    <div class="pagina">
      <div class="topo">
        <h1>Olá, {{ auth.usuario()?.nome }}</h1>
        <p class="sub fraco">{{ auth.usuario()?.clinica?.nome }}</p>
      </div>
      <div class="cartao"><div class="cartao-corpo fraco">
        As telas da agenda e das confirmações chegam nas próximas etapas.
      </div></div>
    </div>`
})
export class Inicio {
  auth = inject(AuthServico);
}
