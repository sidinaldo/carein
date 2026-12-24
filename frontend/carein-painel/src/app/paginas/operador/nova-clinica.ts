import { Component, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ClinicaCriada, OpcaoDeTipoDeClinica, PreviaDoModelo } from '../../nucleo/modelos';
import { EscolhaTipoClinica, TipoEscolhido } from '../../nucleo/ui/escolha-tipo-clinica';
import { AcoesFormulario } from '../../nucleo/ui/formulario';
import { avisoEmail } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';

/** Os fusos do Brasil (nome IANA, como o servidor guarda). */
const FUSOS = [
  { id: 'America/Fortaleza', nome: 'Nordeste (Natal, Fortaleza, Recife)' }, { id: 'America/Sao_Paulo', nome: 'Brasília, Sudeste, Sul e Goiás' },
  { id: 'America/Bahia', nome: 'Bahia' }, { id: 'America/Belem', nome: 'Pará e Amapá' }, { id: 'America/Cuiaba', nome: 'Mato Grosso' },
  { id: 'America/Campo_Grande', nome: 'Mato Grosso do Sul' }, { id: 'America/Manaus', nome: 'Amazonas' }, { id: 'America/Porto_Velho', nome: 'Rondônia' },
  { id: 'America/Boa_Vista', nome: 'Roraima' }, { id: 'America/Rio_Branco', nome: 'Acre' }, { id: 'America/Noronha', nome: 'Fernando de Noronha' }
];

/** "Clínica São José" -> "clinica-sao-jose": a sugestão do endereço público (quem confere é o servidor). */
export function sugerirEndereco(nome: string): string {
  return nome.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 60).replace(/-+$/, '');
}

/** Cadastrar uma clínica nova. Nasce no piloto, já com os cadastros do tipo escolhido, e o dono entra pelo
 *  link do convite: aqui não se define senha. O que o tipo cria vem do servidor, igual ao que ele grava. */
@Component({
  selector: 'app-nova-clinica',
  imports: [FormsModule, TrazerParaVista, EscolhaTipoClinica, AcoesFormulario, VALIDACAO],
  styleUrl: './operador.css',
  template: `
    <section class="cartao" trazerParaVista>
      <div class="cartao-topo"><h2>Nova clínica</h2></div>
      <form class="form-secao nova" (ngSubmit)="criar()" novalidate>
        <div class="cartao-corpo">
        <div class="form-grade">
          <div class="campo"><label for="nc-nome">Nome da clínica</label>
            <input id="nc-nome" name="nome" maxlength="120" [valida]="v" campo="nome" [ngModel]="nome()" (ngModelChange)="mudarNome($event)" />
            <app-erro-campo [de]="v" campo="nome" /></div>
          <div class="campo"><label for="nc-slug">Endereço na agenda online</label>
            <input id="nc-slug" name="slug" maxlength="60" [valida]="v" campo="slug" [ngModel]="slug()" (ngModelChange)="slug.set($event); mexeuNoEndereco = true" aria-describedby="nc-slug-dica" />
            <app-erro-campo [de]="v" campo="slug" />
            <span id="nc-slug-dica" class="ajuda">{{ origem }}/agendar/{{ slug() || 'nome-da-clinica' }}</span></div>
          <div class="campo"><label for="nc-dono">Nome do dono</label>
            <input id="nc-dono" name="nomeDono" maxlength="120" autocomplete="off" [valida]="v" campo="dono" [ngModel]="nomeDono()" (ngModelChange)="nomeDono.set($event)" />
            <app-erro-campo [de]="v" campo="dono" /></div>
          <div class="campo"><label for="nc-email">E-mail do dono</label>
            <input id="nc-email" name="emailDono" type="email" maxlength="160" autocomplete="off" [valida]="v" campo="email" [ngModel]="emailDono()" (ngModelChange)="emailDono.set($event)" />
            <app-erro-campo [de]="v" campo="email" /></div>
          <div class="campo"><label for="nc-fuso">Fuso horário</label>
            <select id="nc-fuso" name="fuso" [ngModel]="fuso()" (ngModelChange)="fuso.set($event)">@for (f of fusos; track f.id) { <option [value]="f.id">{{ f.nome }}</option> }</select></div>
        </div>
        @if (erroTipos()) {
          <div class="erro-carga" role="alert"><span><strong>Os tipos de clínica não carregaram.</strong> {{ erroTipos() }}</span>
            <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregarTipos()">Tentar de novo</button></div>
        } @else if (!opcoes().length) { <p class="carregando-linha" role="status">Carregando os tipos de clínica…</p> }
        @else { <app-escolha-tipo-clinica [opcoes]="opcoes()" [tipo]="tipo()" [areas]="areas()" (escolher)="escolherTipo($event)" /> }

        <div class="previa-modelo" role="status" aria-live="polite">
          @if (erroPrevia()) {
            <p class="erro">{{ erroPrevia() }}</p> <button type="button" class="btn btn-neutro btn-pequeno" (click)="buscarPrevia()">Tentar de novo</button>
          } @else if (previa(); as p) {
            <strong>A clínica nasce com</strong>
            <dl>
              <dt>Especialidades</dt><dd>{{ p.especialidades.join(', ') || 'Nenhuma. O dono cadastra as dele.' }}</dd>
              <dt>Tipos de consulta</dt><dd>@for (t of p.tiposConsulta; track t.nome; let ultimo = $last) { {{ t.nome }} ({{ t.duracaoMinutos }} min){{ ultimo ? '' : ', ' }} }</dd>
            </dl>
            <span class="fraco pequeno">O dono confere, desmarca o que não usa e informa os preços.</span>
          } @else { <span class="fraco">{{ tipo() ? 'Marque as áreas para ver o que será criado.' : 'Escolha o tipo para ver o que será criado.' }}</span> }
        </div>
        <p class="fraco pequeno">A clínica nasce no plano Piloto, sem data para terminar. Depois de criar, você recebe o link para o dono definir a senha e pode escolher o plano.</p>
        @if (erro()) { <p class="erro" role="alert">{{ erro() }}</p> }
        </div>
        <app-acoes-formulario [sujo]="sujo()" [impedimento]="sujo() ? v.impedimento() : ''" [salvando]="ocupado()" textoSalvar="Criar clínica"
          semMudanca="Preencha os dados da clínica." textoSujo="Clínica ainda não criada" textoDescartar="Cancelar" textoFechar="Cancelar" (descartar)="cancelar.emit()" (fechar)="cancelar.emit()" />
      </form>
    </section>`
})
export class NovaClinicaOperador {
  private servico = inject(OperadorServico);
  readonly fusos = FUSOS;
  readonly origem = location.host;
  nome = signal(''); slug = signal(''); nomeDono = signal(''); emailDono = signal(''); fuso = signal(FUSOS[0].id);
  mexeuNoEndereco = false;
  opcoes = signal<OpcaoDeTipoDeClinica[]>([]);
  tipo = signal<string | null>(null);
  areas = signal<string[]>([]);
  previa = signal<PreviaDoModelo | null>(null);
  erroTipos = signal('');
  erroPrevia = signal('');
  ocupado = signal(false);
  erro = signal('');
  criada = output<{ clinica: ClinicaCriada; dono: string }>();
  cancelar = output<void>();
  private buscando?: Subscription;

  private faltamAreas = computed(() => !!this.opcoes().find(o => o.tipo === this.tipo())?.pedeAreas && !this.areas().length);
  sujo = computed(() => !!(this.nome().trim() || this.slug().trim() || this.nomeDono().trim() || this.emailDono().trim() || this.tipo()));
  v = new Validacao<'nome' | 'slug' | 'dono' | 'email' | 'tipo'>(() => ({
    nome: this.nome().trim() ? '' : 'Informe o nome da clínica.',
    slug: !this.slug().trim() ? 'Informe o endereço na agenda online.'
      : /^[a-z0-9]+(-[a-z0-9]+)*$/.test(this.slug().trim()) ? '' : 'Use só letras minúsculas sem acento, números e hífen no endereço. Ex.: clinica-sorriso.',
    dono: this.nomeDono().trim() ? '' : 'Informe o nome do dono.',
    email: this.emailDono().trim() ? avisoEmail(this.emailDono()) : 'Informe o e-mail do dono: é com ele que o dono entra.',
    tipo: !this.tipo() ? 'Escolha o tipo de clínica.' : this.faltamAreas() ? 'Marque pelo menos uma área que a clínica atende.' : ''
  }));

  constructor() { this.carregarTipos(); }

  carregarTipos() {
    this.erroTipos.set('');
    this.servico.tiposDeClinica().subscribe({ next: o => this.opcoes.set(o), error: e => this.erroTipos.set(this.servico.falha(e, 'carregar os tipos de clínica')) });
  }

  escolherTipo(e: TipoEscolhido) { this.tipo.set(e.tipo); this.areas.set(e.areas); this.buscarPrevia(); }
  /** Só a última escolha vale: a resposta atrasada da anterior não pode aparecer no lugar dela. */
  buscarPrevia() {
    this.buscando?.unsubscribe();
    this.erroPrevia.set(''); this.previa.set(null);
    const tipo = this.tipo();
    if (!tipo || this.faltamAreas()) return;
    this.buscando = this.servico.previaDoModelo(tipo, this.areas()).subscribe({
      next: p => this.previa.set(p), error: e => this.erroPrevia.set(this.servico.falha(e, 'mostrar o que será criado'))
    });
  }

  mudarNome(v: string) { this.nome.set(v); if (!this.mexeuNoEndereco) this.slug.set(sugerirEndereco(v)); }

  criar() {
    if (this.ocupado() || !this.v.conferir()) return;
    this.ocupado.set(true); this.erro.set('');
    const dono = this.nomeDono().trim();
    this.servico.criarClinica({ nome: this.nome().trim(), slug: this.slug().trim(), nomeDono: dono, emailDono: this.emailDono().trim(), fusoHorario: this.fuso(),
      tipo: this.tipo()!, areas: this.areas() }).subscribe({
      next: clinica => { this.ocupado.set(false); this.criada.emit({ clinica, dono }); },
      error: e => { this.ocupado.set(false); this.erro.set(this.servico.falha(e, 'criar a clínica')); }
    });
  }
}
