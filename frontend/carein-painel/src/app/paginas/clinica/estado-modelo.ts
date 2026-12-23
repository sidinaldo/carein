import { Component, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ModeloParaLembrete } from '../../nucleo/modelos';
import { Situacao } from '../../nucleo/ui/situacao';

/** O modelo escolhido, com a situação inteira à vista FORA do select (onde ela saía cortada): o mesmo
 *  selo da tela Modelos. */
@Component({
  selector: 'app-estado-modelo',
  imports: [Situacao, RouterLink],
  host: { class: 'estado-modelo' },
  template: `
    @if (modelo(); as m) {
      <app-situacao [estado]="'tom_' + (m.tom || (m.status === 'aprovado' ? 'ok' : 'neutro'))" [texto]="m.situacao || (m.status === 'aprovado' ? 'Aprovado' : 'Ainda não aprovado')" />
      @if (m.status !== 'aprovado') { <a routerLink="/modelos">Ver em Modelos</a> }
    } @else { <span class="ajuda">Sem modelo, a mensagem só sai para quem escreveu nas últimas 24h.</span> }`
})
export class EstadoModelo { modelo = input<ModeloParaLembrete | null>(null); }
