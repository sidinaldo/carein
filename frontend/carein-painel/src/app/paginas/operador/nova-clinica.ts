import { Component, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ClinicaCriada } from '../../nucleo/modelos';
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

/** Cadastrar uma clínica nova. Nasce no piloto e o dono entra pelo link do convite: aqui não se define senha. */
@Component({
  selector: 'app-nova-clinica',
  imports: [FormsModule, TrazerParaVista],
  styleUrl: './operador.css',
  template: `
    <section class="cartao" trazerParaVista>
      <div class="cartao-topo"><h2>Nova clínica</h2></div>
      <form class="cartao-corpo form-secao" (ngSubmit)="criar()">
        <div class="form-grade">
          <div class="campo"><label for="nc-nome">Nome da clínica</label>
            <input id="nc-nome" name="nome" maxlength="120" [ngModel]="nome" (ngModelChange)="mudarNome($event)" /></div>
          <div class="campo"><label for="nc-slug">Endereço na agenda online</label>
            <input id="nc-slug" name="slug" maxlength="60" [ngModel]="slug" (ngModelChange)="slug = $event; mexeuNoEndereco = true" aria-describedby="nc-slug-dica" />
            <span id="nc-slug-dica" class="ajuda">{{ origem }}/agendar/{{ slug || 'nome-da-clinica' }}</span></div>
          <div class="campo"><label for="nc-dono">Nome do dono</label>
            <input id="nc-dono" name="nomeDono" maxlength="120" autocomplete="off" [(ngModel)]="nomeDono" /></div>
          <div class="campo"><label for="nc-email">E-mail do dono</label>
            <input id="nc-email" name="emailDono" type="email" maxlength="160" autocomplete="off" [(ngModel)]="emailDono" /></div>
          <div class="campo"><label for="nc-fuso">Fuso horário</label>
            <select id="nc-fuso" name="fuso" [(ngModel)]="fuso">@for (f of fusos; track f.id) { <option [value]="f.id">{{ f.nome }}</option> }</select></div>
        </div>
        <p class="fraco pequeno">A clínica nasce no plano Piloto, sem data para terminar. Depois de criar, você recebe o link para o dono definir a senha e pode escolher o plano.</p>
        @if (erro()) { <p class="erro" role="alert">{{ erro() }}</p> }
        <div class="linha">
          <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="cancelar.emit()">Cancelar</button>
          <button type="submit" class="btn" [disabled]="ocupado() || !completo()">{{ ocupado() ? 'Criando…' : 'Criar clínica' }}</button>
        </div>
      </form>
    </section>`
})
export class NovaClinicaOperador {
  private servico = inject(OperadorServico);
  readonly fusos = FUSOS;
  readonly origem = location.host;
  nome = ''; slug = ''; nomeDono = ''; emailDono = ''; fuso = FUSOS[0].id;
  mexeuNoEndereco = false;
  ocupado = signal(false);
  erro = signal('');
  criada = output<{ clinica: ClinicaCriada; dono: string }>();
  cancelar = output<void>();

  mudarNome(v: string) { this.nome = v; if (!this.mexeuNoEndereco) this.slug = sugerirEndereco(v); }
  completo() { return !!(this.nome.trim() && this.slug.trim() && this.nomeDono.trim() && this.emailDono.trim()); }

  criar() {
    if (!this.completo() || this.ocupado()) return;
    this.ocupado.set(true); this.erro.set('');
    const dono = this.nomeDono.trim();
    this.servico.criarClinica({ nome: this.nome.trim(), slug: this.slug.trim(), nomeDono: dono, emailDono: this.emailDono.trim(), fusoHorario: this.fuso }).subscribe({
      next: clinica => { this.ocupado.set(false); this.criada.emit({ clinica, dono }); },
      error: e => { this.ocupado.set(false); this.erro.set(this.servico.falha(e, 'criar a clínica')); }
    });
  }
}
