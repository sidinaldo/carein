import { Component, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ComAlteracoes } from '../../nucleo/ui/formulario';
import { ImportarAgenda } from './importar-agenda';

/** Importar a agenda fora da implantação, para a clínica que já está em uso. */
@Component({
  selector: 'app-importar-agenda-pagina',
  imports: [RouterLink, ImportarAgenda],
  template: `<div class="pagina">
    <a class="btn-texto voltar" routerLink="/agenda">← Agenda</a>
    <header class="cabecalho-pagina"><div><h1>Importar a agenda</h1>
      <p class="sub fraco">Traga de uma planilha as consultas que já estavam marcadas. Importar não envia nenhuma mensagem.</p></div></header>
    <section class="cartao" aria-label="Importar a agenda"><app-importar-agenda /></section>
  </div>`,
  styles: `.voltar { display: inline-flex; align-items: center; margin-left: -8px; }`
})
export class ImportarAgendaPagina implements ComAlteracoes {
  private agenda = viewChild(ImportarAgenda);
  temAlteracoes() { return !!this.agenda()?.temAlteracoes(); }
}
