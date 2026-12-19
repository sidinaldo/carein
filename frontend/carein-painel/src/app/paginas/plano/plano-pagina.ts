import { Component } from '@angular/core';
import { PlanoClinica } from '../clinica/plano';

/** O PLANO como tela própria, em Conta (Muse, 19/12): o que o plano inclui, quanto a clínica usa
 *  (cards com barra) e, embaixo, assinatura e cobranças. Antes morava dentro da tela Clínica. */
@Component({
  selector: 'app-plano-pagina',
  imports: [PlanoClinica],
  template: `
    <div class="pagina">
      <header class="cabecalho-pagina">
        <div>
          <h1>Plano</h1>
          <p class="sub fraco">O que o plano da clínica inclui, quanto já está em uso e o que vem a seguir.</p>
        </div>
      </header>
      <app-plano-clinica />
    </div>
  `
})
export class PlanoPagina {}
