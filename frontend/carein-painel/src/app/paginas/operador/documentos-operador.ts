import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { DocumentoPublicado } from '../../nucleo/modelos';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { paragrafos } from '../legal/documento';

const TIPOS = [
  { id: 'termos_uso', nome: 'Termos de uso', quem: 'Todas as pessoas de todas as clínicas aceitam ao entrar.' },
  { id: 'politica_privacidade', nome: 'Política de privacidade', quem: 'Todas as pessoas de todas as clínicas aceitam ao entrar.' },
  { id: 'contrato_operador', nome: 'Contrato de tratamento de dados', quem: 'Só o dono de cada clínica aceita, ao entrar.' },
  { id: 'registro_operacoes', nome: 'Registro das operações de tratamento', quem: 'Fica para consulta. Ninguém precisa aceitar.' }
];

/** Os documentos legais do CareIn: a versão que vale, quem falta aceitar e publicar uma versão nova.
 *  Publicado não se edita nem se apaga: cada aceite aponta para o texto que a pessoa viu. */
@Component({
  selector: 'app-documentos-operador',
  imports: [FormsModule, Situacao, TrazerParaVista],
  styleUrl: './operador.css',
  template: `
    <section class="cartao">
      <div class="cartao-topo"><div><h2>Documentos legais</h2>
        <span class="fraco pequeno">O texto é da SoftIO. Versão publicada não se edita: para corrigir, publique outra.</span></div></div>
      @if (erro()) {
        <div class="cartao-corpo"><div class="erro-carga" role="alert"><span><strong>Os documentos não carregaram.</strong> {{ erro() }}</span>
          <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div></div>
      } @else if (docs() === null) { <p class="carregando-linha" role="status">Carregando os documentos…</p> }
      @else {
        <div class="tabela-rolagem"><table class="tabela tabela-cartoes">
          <thead><tr><th>Documento</th><th>Versão que vale</th><th>Publicada em</th><th>Aceites</th><th></th></tr></thead>
          <tbody>@for (t of linhas(); track t.id) {
            <tr><td data-rotulo="Documento"><strong>{{ t.nome }}</strong><div class="fraco pequeno">{{ t.quem }}</div></td>
              <td data-rotulo="Versão que vale">@if (t.vale; as v) { {{ v.versao }} @if (t.anteriores) { <div class="fraco pequeno">{{ plural(t.anteriores, 'versão anterior', 'versões anteriores') }}</div> } }
                @else { <app-situacao estado="tom_atencao" texto="Não publicado" modo="texto" /> }</td>
              <td data-rotulo="Publicada em">{{ t.vale ? br(t.vale.publicadoEm) : '—' }}</td>
              <td data-rotulo="Aceites">@if (t.vale?.pedeAceite) { {{ plural(t.vale!.aceites, 'pessoa', 'pessoas') }}
                @if (t.vale!.faltam) { <div class="fraco pequeno">{{ t.vale!.faltam === 1 ? 'falta 1' : 'faltam ' + t.vale!.faltam }}</div> } } @else { — }</td>
              <td class="acoes">@if (t.vale; as v) { <button type="button" class="btn btn-neutro" [attr.aria-label]="'Ler ' + t.nome" (click)="ler(v.id)">Ler</button> }
                <button type="button" class="btn btn-neutro" [attr.aria-label]="'Publicar versão nova de ' + t.nome" (click)="nova(t.id, t.nome, t.vale)">{{ t.vale ? 'Nova versão' : 'Publicar' }}</button></td></tr>
          }</tbody></table></div>
      }

      @if (lendo(); as l) {
        <div class="cartao-corpo leitura" [trazerParaVista]="l.titulo + l.versao">
          <div class="cabeca"><h3>{{ l.titulo }} · versão {{ l.versao }}</h3><button type="button" class="btn btn-neutro" (click)="lendo.set(null)">Fechar</button></div>
          @for (p of paragrafos(l.conteudo); track $index) { <p>{{ p }}</p> }
        </div>
      }

      @if (tipo(); as t) {
        <form class="cartao-corpo form-secao" [trazerParaVista]="t.id" (ngSubmit)="confirmando.set(true)">
          <h3 class="titulo-form">{{ t.nome }}: publicar versão nova</h3>
          <div class="form-grade">
            <div class="campo"><label for="doc-titulo">Título</label><input id="doc-titulo" name="titulo" maxlength="120" [(ngModel)]="titulo" /></div>
            <div class="campo"><label for="doc-versao">Versão</label><input id="doc-versao" name="versao" maxlength="20" [(ngModel)]="versao" [placeholder]="'ex.: ' + exemploVersao" />
              @if (atual) { <span class="ajuda">A que vale hoje é a {{ atual }}.</span> }</div>
            <div class="campo inteiro"><label for="doc-texto">Texto</label>
              <textarea id="doc-texto" name="conteudo" rows="14" maxlength="200000" [(ngModel)]="conteudo" aria-describedby="doc-dica"></textarea>
              <span id="doc-dica" class="ajuda">Texto simples. Uma linha em branco separa os parágrafos.</span></div>
          </div>
          @if (confirmando()) {
            <div class="confirmar" role="group" aria-labelledby="doc-confirma">
              <strong id="doc-confirma">Publicar a versão {{ versao }} agora?</strong>
              <span>{{ t.id === 'registro_operacoes' ? t.quem : t.id === 'contrato_operador'
                ? 'Todos os donos de clínica precisam aceitar para continuar usando o CareIn.'
                : 'Todas as pessoas de todas as clínicas precisam aceitar para continuar usando o CareIn, inclusive quem está com a tela aberta agora.' }}
                Depois de publicada, ela não pode ser editada nem apagada.</span>
              <div class="linha">
                <button type="button" class="btn" [disabled]="ocupado()" (click)="publicar()">{{ ocupado() ? 'Publicando…' : 'Publicar para todos' }}</button>
                <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="confirmando.set(false)">Voltar</button>
              </div>
            </div>
          } @else {
            <div class="linha">
              <button type="submit" class="btn" [disabled]="!titulo.trim() || !versao.trim() || !conteudo.trim()">Publicar…</button>
              <button type="button" class="btn btn-neutro" (click)="tipo.set(null)">Cancelar</button>
            </div>
          }
        </form>
      }
    </section>`
})
export class DocumentosOperador implements OnInit {
  private servico = inject(OperadorServico);
  private toast = inject(ToastServico);
  docs = signal<DocumentoPublicado[] | null>(null);
  erro = signal('');
  lendo = signal<{ titulo: string; versao: string; conteudo: string } | null>(null);
  tipo = signal<(typeof TIPOS)[number] | null>(null);
  confirmando = signal(false);
  ocupado = signal(false);
  titulo = ''; versao = ''; conteudo = ''; atual = '';
  readonly exemploVersao = new Date().toISOString().slice(0, 10);
  readonly br = dataBr;
  readonly plural = plural;
  readonly paragrafos = paragrafos;
  linhas = computed(() => TIPOS.map(t => {
    const dele = (this.docs() ?? []).filter(d => d.tipo === t.id);
    return { ...t, vale: dele.find(d => d.vigente) ?? null, anteriores: dele.filter(d => !d.vigente).length };
  }));

  ngOnInit() { this.carregar(); }
  carregar() {
    this.erro.set('');
    this.servico.documentos().subscribe({ next: d => this.docs.set(d), error: e => this.erro.set(this.servico.falha(e, 'carregar os documentos')) });
  }
  ler(id: number) {
    this.servico.documento(id).subscribe({ next: d => this.lendo.set(d), error: e => this.toast.erro(this.servico.falha(e, 'abrir o documento')) });
  }

  /** A versão nova parte do texto da que vale: corrigir uma linha não pede colar tudo de novo. */
  nova(id: string, nome: string, vale: DocumentoPublicado | null) {
    this.lendo.set(null); this.confirmando.set(false);
    this.titulo = vale?.titulo ?? nome; this.versao = ''; this.conteudo = ''; this.atual = vale?.versao ?? '';
    const abrir = () => this.tipo.set({ ...TIPOS.find(t => t.id === id)! });
    if (!vale) { abrir(); return; }
    this.servico.documento(vale.id).subscribe({
      next: d => { this.conteudo = d.conteudo; abrir(); },
      error: e => this.toast.erro(this.servico.falha(e, 'abrir o documento'))
    });
  }

  publicar() {
    const t = this.tipo();
    if (!t || this.ocupado()) return;
    this.ocupado.set(true);
    this.servico.publicarDocumento({ tipo: t.id, versao: this.versao.trim(), titulo: this.titulo.trim(), conteudo: this.conteudo.trim() }).subscribe({
      next: () => { this.ocupado.set(false); this.tipo.set(null); this.confirmando.set(false); this.toast.sucesso(`${t.nome}: versão nova publicada.`); this.carregar(); },
      error: e => { this.ocupado.set(false); this.confirmando.set(false); this.toast.erro(this.servico.falha(e, 'publicar o documento')); }
    });
  }
}
