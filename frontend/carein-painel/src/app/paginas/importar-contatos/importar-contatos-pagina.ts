import { Component, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ComAlteracoes } from '../../nucleo/ui/formulario';
import { ImportarContatos } from './importar-contatos';

/** Importar contatos fora da implantação, para a clínica que já está em uso. */
@Component({
  selector: 'app-importar-contatos-pagina',
  imports: [RouterLink, ImportarContatos],
  template: `<div class="pagina">
    <a class="btn-texto voltar" routerLink="/pacientes">← Pacientes</a>
    <header class="cabecalho-pagina"><div><h1>Importar contatos</h1>
      <p class="sub fraco">Traga os pacientes de uma planilha, de uma lista colada ou da agenda do celular. Importar não envia nenhuma mensagem.</p></div></header>
    <section class="cartao" aria-label="Importar contatos"><app-importar-contatos /></section>
  </div>`,
  styles: `.voltar { display: inline-flex; align-items: center; margin-left: -8px; }`
})
export class ImportarContatosPagina implements ComAlteracoes {
  private contatos = viewChild(ImportarContatos);
  temAlteracoes() { return !!this.contatos()?.temAlteracoes(); }
}
