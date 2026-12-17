import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { PrivacidadePaciente } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { ESTADOS_PEDIDO, TIPOS_PEDIDO, dataBr } from '../lgpd/lgpd';

/** A privacidade na ficha do paciente: consentimento para mensagem (com histórico), pedidos dele e,
 *  para o dono, exportar os dados e anonimizar — o servidor diz se pode e por quê. */
@Component({
  selector: 'app-privacidade-paciente',
  imports: [RouterLink],
  template: `
    @if (dados(); as d) {
      <div class="cartao"><div class="cartao-corpo">
        <strong>Privacidade (LGPD)</strong>
        <p>Mensagens automáticas: @if (d.naoQuerMensagem) { <span class="nao">pediu para não receber</span> } @else { <span>recebe</span> }</p>
        @if (d.historico.length) {
          <ul class="hist">
            @for (h of d.historico; track $index) {
              <li class="pequeno">{{ h.quando }} · {{ h.acao === 'nao_quer_mensagem' ? 'pediu para não receber' : 'voltou a receber' }}@if (h.usuario) { · por {{ h.usuario }} }@if (h.motivo) { · {{ h.motivo }} }</li>
            }
          </ul>
        }
        @for (s of d.solicitacoes; track s.id) {
          <p class="pequeno">Pedido de {{ tipo(s.tipo).toLowerCase() }} em {{ br(s.recebidaEm) }}: <strong>{{ estado(s.estado).toLowerCase() }}</strong>@if (s.vencida) { <span class="nao"> (prazo vencido)</span> }</p>
        }
        <div class="em-linha">
          <a class="btn btn-neutro btn-pequeno" [routerLink]="['/privacidade-lgpd']" [queryParams]="{ paciente: pacienteId(), nome: nome() }">Registrar pedido do titular</a>
          @if (auth.pode('configurar_clinica')) {
            <button type="button" class="btn btn-neutro btn-pequeno" (click)="exportar()">Exportar dados (JSON)</button>
            @if (d.podeAnonimizar) {
              @if (confirmando()) {
                <span class="pequeno">Apaga nome, telefone, e-mail, CPF e nascimento. Não tem volta.</span>
                <button type="button" class="btn btn-perigo btn-pequeno" (click)="anonimizar()">Confirmar</button>
                <button type="button" class="btn btn-neutro btn-pequeno" (click)="confirmando.set(false)">Cancelar</button>
              } @else { <button type="button" class="btn btn-perigo btn-pequeno" (click)="confirmando.set(true)">Anonimizar cadastro</button> }
            }
          }
        </div>
        @if (auth.pode('configurar_clinica') && !d.podeAnonimizar && d.motivoNaoAnonimiza) { <p class="fraco pequeno">{{ d.motivoNaoAnonimiza }}</p> }
      </div></div>
    }`,
  styles: [`.nao { color: #b91c1c; } .hist { margin: 4px 0 8px; padding-left: 18px; } .pequeno { font-size: 12.5px; }
    .em-linha { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; margin-top: 8px; } .cartao { margin-top: 16px; }`]
})
export class PrivacidadePacienteSecao {
  private servico = inject(LgpdServico);
  private toast = inject(ToastServico);
  auth = inject(AuthServico);

  pacienteId = input.required<number>();
  nome = input<string>('');
  mudou = input<() => void>(() => { });
  dados = signal<PrivacidadePaciente | null>(null);
  confirmando = signal(false);

  constructor() { effect(() => { const id = this.pacienteId(); this.confirmando.set(false); this.carregar(id); }); }

  carregar(id = this.pacienteId()) {
    this.servico.privacidade(id).subscribe({ next: d => this.dados.set(d), error: () => this.dados.set(null) });
  }
  tipo(t: string) { return TIPOS_PEDIDO[t] ?? t; }
  estado(e: string) { return ESTADOS_PEDIDO[e] ?? e; }
  br(s: string) { return dataBr(s); }
  exportar() {
    this.servico.exportar(this.pacienteId()).subscribe({
      next: b => {
        const url = URL.createObjectURL(b);
        const a = document.createElement('a');
        a.href = url; a.download = `paciente-${this.pacienteId()}.json`; a.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      },
      error: e => this.toast.erro(erroAo(e, 'exportar os dados'))
    });
  }
  anonimizar() {
    this.servico.anonimizar(this.pacienteId()).subscribe({
      next: () => { this.toast.sucesso('Cadastro anonimizado.'); this.confirmando.set(false); this.mudou()(); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'anonimizar o cadastro'))
    });
  }
}
