import { Component, OnInit, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DadosClinica } from '../../nucleo/modelos';
import { ClinicaServico } from '../../nucleo/servicos/equipe.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { AcoesFormulario, horaAgora } from '../../nucleo/ui/formulario';
import { avisoTelefoneDaClinica, mascaraTelefone } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';

/** O telefone de contato: o único dado da clínica que a implantação exige. O resto fica em Clínica. */
@Component({
  selector: 'app-telefone-clinica',
  imports: [FormsModule, AcoesFormulario, VALIDACAO],
  template: `
    @if (erro()) {
      <div class="erro-carga" role="alert"><span>{{ erro() }}</span><button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div>
    }
    @if (dados()) {
      <form (ngSubmit)="salvar()" novalidate>
        <div class="miolo campo curto">
          <label for="imp-telefone">Telefone da clínica</label>
          <input id="imp-telefone" name="telefone" type="tel" inputmode="tel" autocomplete="tel" placeholder="Ex.: (84) 3222-1100" [valida]="v" campo="telefone" #campo
            [ngModel]="telefone()" (ngModelChange)="digitar($event, campo)" />
          <app-erro-campo [de]="v" campo="telefone" />
          <span class="ajuda">Aparece para o paciente na agenda online. Pode ser fixo.</span>
        </div>
        <app-acoes-formulario [sujo]="temAlteracoes()" [impedimento]="temAlteracoes() ? v.impedimento() : ''" [salvando]="salvando()" [salvoEm]="salvoEm()" textoSalvar="Salvar telefone" [podeDescartar]="false" />
      </form>
    } @else if (!erro()) { <p class="carregando-linha" role="status">Carregando…</p> }`,
  styles: `.miolo { padding: 16px 20px 0; box-sizing: content-box; } input { width: 100%; min-height: 44px; }`
})
export class TelefoneDaClinica implements OnInit {
  private servico = inject(ClinicaServico);
  private toast = inject(ToastServico);
  salvou = output<void>();

  dados = signal<DadosClinica | null>(null);
  telefone = signal('');
  erro = signal('');
  salvando = signal(false);
  salvoEm = signal<string | null>(null);
  private sujo = computed(() => !!this.dados() && this.telefone() !== mascaraTelefone(this.dados()!.telefone));
  v = new Validacao<'telefone'>(() => ({ telefone: this.telefone().trim() ? avisoTelefoneDaClinica(this.telefone()) : 'Informe o telefone com DDD.' }));
  temAlteracoes() { return this.sujo(); }

  ngOnInit() { this.carregar(); }
  carregar() {
    this.erro.set('');
    this.servico.obter().subscribe({
      next: d => { this.dados.set(d); this.telefone.set(mascaraTelefone(d.telefone)); },
      error: e => this.erro.set(erroAo(e, 'carregar o telefone'))
    });
  }
  digitar(v: string, el: HTMLInputElement) { const t = mascaraTelefone(v); this.telefone.set(t); if (el.value !== t) el.value = t; }
  salvar() {
    const d = this.dados();
    if (!d || this.salvando() || !this.v.conferir()) return;
    this.salvando.set(true);
    this.servico.alterar({ ...d, telefone: this.telefone() }).subscribe({
      next: n => {
        this.dados.set(n); this.telefone.set(mascaraTelefone(n.telefone));
        this.salvando.set(false); this.salvoEm.set(horaAgora());
        this.toast.sucesso('Telefone salvo.'); this.salvou.emit();
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'salvar o telefone')); }
    });
  }
}
