import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { DocumentoLegal } from '../../nucleo/modelos';

/** Quebra o texto do operador em parágrafos (linha em branco separa). Texto puro: nada vira HTML. */
export function paragrafos(texto: string): string[] {
  return texto.split(/\n\s*\n/).map(p => p.trim()).filter(p => p.length > 0);
}

/** Termos de uso e política de privacidade: PÚBLICOS, a versão vigente publicada pela SoftIO. */
@Component({
  selector: 'app-documento-publico',
  template: `
    <main class="documento">
      @if (doc(); as d) {
        <h1>{{ d.titulo }}</h1>
        <p class="fraco">Versão {{ d.versao }} · publicada em {{ d.publicadoEm }}</p>
        @for (p of paragrafos(d.conteudo); track $index) { <p>{{ p }}</p> }
      } @else if (erro()) {
        <h1>Documento indisponível</h1><p class="fraco">{{ erro() }}</p>
      }
    </main>`,
  styles: [`:host { display: block; height: 100vh; overflow-y: auto; }
    .documento { max-width: 760px; margin: 0 auto; padding: 40px 24px; line-height: 1.6; white-space: pre-line; }`]
})
export class DocumentoPublico implements OnInit {
  private servico = inject(LgpdServico);
  private rota = inject(ActivatedRoute);
  doc = signal<DocumentoLegal | null>(null);
  erro = signal('');
  paragrafos = paragrafos;

  ngOnInit() {
    this.servico.documento(this.rota.snapshot.data['tipo']).subscribe({
      next: d => this.doc.set(d),
      error: () => this.erro.set('Este documento ainda não foi publicado.')
    });
  }
}
