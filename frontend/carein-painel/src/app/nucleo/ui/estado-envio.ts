import { Component, computed, inject, input } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { SituacaoEnvio } from '../modelos';
import { AuthServico } from '../servicos/auth.servico';
import { Situacao } from './situacao';

/** Quem abre cada tela para onde o "corrigir" leva: sem a permissão, em vez do link vai quem chamar. */
const PERMISSAO = { '/conexoes': 'gerenciar_conexoes', '/modelos': 'gerenciar_modelos', '/plano': 'configurar_clinica', '/clinica': 'configurar_clinica' } as const;

/** O estado EFETIVO de um envio (lembretes, lista de espera, WhatsApp oficial), com o caminho para
 *  corrigir. A frase, a cor e o destino vêm do servidor, da mesma fonte em todas as telas. */
@Component({
  selector: 'app-estado-envio',
  imports: [RouterLink, Situacao],
  template: `<app-situacao [estado]="'tom_' + de().tom" modo="texto" [texto]="de().texto" />
    @if (destino(); as d) {
      @if (pode()) { <a [routerLink]="d">{{ de().acao }}</a> } @else { <span class="fraco">Peça a quem administra a clínica.</span> }
    }`,
  host: { class: 'estado-envio' }
})
export class EstadoEnvio {
  private router = inject(Router);
  private auth = inject(AuthServico);
  de = input.required<SituacaoEnvio>();
  /** A tela onde já se está: o link para ela mesma não aparece. */
  aqui = input('');
  /** Quem chamou (`?de=`): a tela aberta mostra o caminho de volta. */
  origem = input('');
  destino = computed(() => {
    const s = this.de(), origem = this.origem();
    if (!s.rota || !s.acao || s.rota === this.aqui()) return null;
    const url = this.router.parseUrl(s.rota);
    if (origem) url.queryParams = { ...url.queryParams, de: origem };
    return url;
  });
  pode = computed(() => {
    this.auth.usuario();
    const g = PERMISSAO[(this.de().rota ?? '').split('?')[0] as keyof typeof PERMISSAO];
    return !g || this.auth.pode(g);
  });
}
