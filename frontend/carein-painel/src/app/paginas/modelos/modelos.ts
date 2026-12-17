import { Component } from '@angular/core';

/** A tela de templates. Só abre quando o servidor diz que ela existe (`guardaTemplates`): oficial
 *  liberado pelo operador e um número oficial. O conteúdo (criar, enviar à Meta, acompanhar a
 *  revisão) entra no bloco 5, com o `ServicoModelos`. */
@Component({
  selector: 'app-modelos',
  template: `
    <div class="pagina">
      <div class="topo">
        <h1>Templates</h1>
        <p class="sub fraco">As mensagens aprovadas pela Meta para falar com o paciente fora das 24h.</p>
      </div>
      <div class="cartao"><div class="cartao-corpo fraco">
        A lista de templates entra na próxima etapa.
      </div></div>
    </div>`
})
export class Modelos { }
