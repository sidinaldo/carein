import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { DocumentoLegal } from '../../nucleo/modelos';
import { dataBr } from '../../nucleo/ui/texto';

/** Quebra o texto do operador em parágrafos (linha em branco separa). Texto puro: nada vira HTML. */
export function paragrafos(texto: string): string[] {
  return texto.split(/\n\s*\n/).map(p => p.trim()).filter(p => p.length > 0);
}

/** Termos de uso e política de privacidade: PÚBLICOS, a versão vigente publicada pela SoftIO. */
@Component({
  selector: 'app-documento-publico',
  imports: [RouterLink],
  template: `
    <div class="pagina-publica">
      <header class="pagina-publica-topo">
        <a class="logotipo" routerLink="/entrar" aria-label="CareIn, ir para o login"><span class="logotipo-ponto" aria-hidden="true"></span>CareIn</a>
        <a class="btn btn-neutro" routerLink="/entrar">Voltar ao login</a>
      </header>
      <main class="pagina-publica-corpo">
        @if (doc(); as d) {
          <h1>{{ d.titulo }}</h1>
          <p class="fraco">Versão {{ d.versao }} · publicada em {{ br(d.publicadoEm) }}</p>
          <div class="texto-legal">
            @for (p of paragrafos(d.conteudo); track $index) { <p>{{ p }}</p> }
          </div>
        } @else if (erro()) {
          <div class="estado-vazio">
            <h1>{{ titulo() }}</h1>
            <p>{{ erro() }}</p>
            <a class="btn" routerLink="/entrar">Voltar ao login</a>
          </div>
        } @else {
          <p class="carregando-linha" role="status">Abrindo {{ titulo().toLowerCase() }}…</p>
        }
      </main>
    </div>`
})
export class DocumentoPublico implements OnInit {
  private servico = inject(LgpdServico);
  private rota = inject(ActivatedRoute);
  doc = signal<DocumentoLegal | null>(null);
  erro = signal('');
  paragrafos = paragrafos;
  br = dataBr;
  titulo = signal('Documento');

  ngOnInit() {
    const tipo = this.rota.snapshot.data['tipo'];
    this.titulo.set(tipo === 'politica_privacidade' ? 'Política de privacidade' : 'Termos de uso');
    this.servico.documento(tipo).subscribe({
      next: d => this.doc.set(d),
      error: e => this.erro.set(e?.status === 404
        ? 'A versão oficial deste documento ainda não foi publicada pelo CareIn. Volte mais tarde ou fale com a sua clínica.'
        : 'Não deu para abrir o documento agora: o servidor do CareIn não respondeu. Recarregue a página em instantes.')
    });
  }
}
