import { Component, computed, inject, input } from '@angular/core';
import { ToastServico } from '../toast/toast.servico';
import { enderecoTv } from '../servicos/tv.servico';

/** O ENDEREÇO DE UMA TV: abrir aqui mesmo (noutra aba) ou copiar para levar ao navegador da TV. */
@Component({
  selector: 'app-link-tv',
  template: `
    <input readonly [value]="endereco()" [attr.aria-label]="'Endereço de ' + nome()" (focus)="$any($event.target).select()" />
    <a class="btn btn-pequeno" [href]="endereco()" target="_blank" rel="noopener" [attr.aria-label]="'Abrir ' + nome()">Abrir</a>
    <button type="button" class="btn btn-neutro btn-pequeno" [attr.aria-label]="'Copiar endereço de ' + nome()" (click)="copiar()">Copiar</button>`,
  styles: `
    :host { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
    input { flex: 1 1 200px; min-width: 0; font-family: ui-monospace, monospace; font-size: 12.5px; }`
})
export class LinkTvCampo {
  private toast = inject(ToastServico);
  nome = input.required<string>();
  token = input.required<string>();
  endereco = computed(() => enderecoTv(this.token()));

  copiar() {
    const falhou = () => this.toast.erro('O navegador não deixou copiar. Selecione o endereço e copie.');
    if (!navigator.clipboard) { falhou(); return; }
    navigator.clipboard.writeText(this.endereco()).then(() => this.toast.sucesso('Endereço copiado.'), falhou);
  }
}
