import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { PrivacidadePaciente } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { Situacao } from '../../nucleo/ui/situacao';
import { ESTADOS_PEDIDO, TIPOS_PEDIDO, dataBr } from '../lgpd/lgpd';

/** A privacidade na ficha do paciente: consentimento para mensagem (com histórico), pedidos dele e,
 *  para o dono, exportar os dados e anonimizar — o servidor diz se pode e por quê. */
@Component({
  selector: 'app-privacidade-paciente',
  imports: [FormsModule, RouterLink, Situacao, TrazerParaVista],
  template: `
    @if (dados(); as d) {
      <section class="cartao" aria-labelledby="tit-lgpd">
        <div class="cartao-topo"><h2 id="tit-lgpd">Privacidade (LGPD)</h2></div>
        <div class="cartao-corpo">
          <p class="linha-estado">Mensagens automáticas:
            @if (d.naoQuerMensagem) { <app-situacao estado="sem_mensagem" texto="pediu para não receber" /> }
            @else if (d.autorizacaoLembrete === 'recusado') { <app-situacao estado="sem_mensagem" texto="não aceita receber" /> }
            @else if (d.autorizacaoLembrete === 'sem_autorizacao') { <app-situacao estado="tom_atencao" texto="ainda sem autorização, nenhum lembrete sai" /> }
            @else { <app-situacao estado="confirmada" texto="recebe" /> }</p>
          @if (d.origem) { <p class="pequeno fraco">{{ d.origem }}</p> }
          @if (d.autorizacaoLembrete !== 'autorizado' && !d.naoQuerMensagem && auth.pode('gerenciar_pacientes')) {
            @if (!autorizando()) { <button type="button" class="btn btn-neutro" (click)="autorizando.set(true)">Registrar autorização</button> }
            @else {
              <form class="autorizar" (ngSubmit)="autorizar()" novalidate>
                <div class="campo"><label for="lgpd-como">Como a pessoa autorizou receber lembretes?</label>
                  <input id="lgpd-como" name="como" maxlength="200" autocomplete="off" placeholder="Ex.: no balcão, por telefone" [ngModel]="como()" (ngModelChange)="como.set($event)" /></div>
                <div class="em-linha">
                  <button type="submit" class="btn" [disabled]="!como().trim() || gravando()">{{ gravando() ? 'Registrando…' : 'Registrar' }}</button>
                  <button type="button" class="btn btn-neutro" (click)="autorizando.set(false)">Cancelar</button>
                </div>
              </form>
            }
          }
          @if (d.historico.length) {
            <ul class="hist">
              @for (h of d.historico; track $index) {
                <li class="pequeno">{{ h.quando }} · {{ acoes[h.acao] }}@if (h.usuario) { · por {{ h.usuario }} }@if (h.motivo) { · {{ h.motivo }} }</li>
              }
            </ul>
          }
          @for (s of d.solicitacoes; track s.id) {
            <p class="pequeno">Pedido de {{ tipo(s.tipo).toLowerCase() }} em {{ br(s.recebidaEm) }}: <strong>{{ estado(s.estado).toLowerCase() }}</strong>@if (s.vencida) { <span class="nao"> (prazo vencido)</span> }</p>
          }
          <div class="em-linha">
            <a class="btn btn-neutro" [routerLink]="['/privacidade-lgpd']" [queryParams]="{ paciente: pacienteId(), nome: nome() }">Registrar pedido do paciente</a>
            @if (auth.pode('configurar_clinica')) {
              <button type="button" class="btn btn-neutro" (click)="exportar()">Exportar dados (JSON)</button>
              @if (d.podeAnonimizar && !confirmando()) {
                <button type="button" class="btn btn-perigo" (click)="confirmando.set(true)">Anonimizar cadastro</button>
              }
            }
          </div>
          @if (confirmando()) {
            <div class="confirmar perigo" role="alert">
              <span><strong>Anonimizar {{ nome() }}?</strong> Apaga nome, telefone, e-mail, CPF e nascimento. Não tem volta.</span>
              <div class="em-linha">
                <button type="button" class="btn btn-neutro" (click)="confirmando.set(false)">Voltar</button>
                <button type="button" class="btn btn-perigo" (click)="anonimizar()">Sim, anonimizar</button>
              </div>
            </div>
          }
          @if (auth.pode('configurar_clinica') && !d.podeAnonimizar && d.motivoNaoAnonimiza) { <p class="fraco pequeno">{{ d.motivoNaoAnonimiza }}</p> }
        </div>
      </section>
    } @else if (erro()) {
      <section class="cartao" aria-labelledby="tit-lgpd">
        <div class="cartao-topo"><h2 id="tit-lgpd">Privacidade (LGPD)</h2></div>
        <div class="cartao-corpo">
          <div class="erro-carga" role="alert"><span><strong>A privacidade deste paciente não carregou.</strong> {{ erro() }}</span>
            <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div>
        </div>
      </section>
    }`,
  styles: [`.nao { color: var(--cor-erro); font-weight: 500; } .autorizar { margin: 8px 0; max-width: 420px; } .hist { margin: 4px 0 8px; padding-left: 18px; } .pequeno { font-size: 12.5px; }
    .linha-estado { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; margin: 0 0 8px; }
    .em-linha { display: flex; gap: 8px; align-items: center; flex-wrap: wrap; margin-top: 10px; }
    .confirmar { margin-top: 12px; padding: 12px 14px; border: 1px solid var(--cor-erro-borda); background: var(--cor-erro-area); border-radius: 10px; font-size: 13.5px; }`]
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
  autorizando = signal(false);
  como = signal('');
  gravando = signal(false);
  readonly acoes: Record<string, string> = { nao_quer_mensagem: 'pediu para não receber', voltou_a_receber: 'voltou a receber', autorizou: 'autorizou receber lembretes' };
  /** Falha ao carregar: a seção aparece com o erro, nunca some em silêncio. */
  erro = signal('');

  constructor() { effect(() => { const id = this.pacienteId(); this.confirmando.set(false); this.autorizando.set(false); this.como.set(''); this.carregar(id); }); }

  carregar(id = this.pacienteId()) {
    this.erro.set('');
    this.servico.privacidade(id).subscribe({ next: d => this.dados.set(d), error: e => { this.dados.set(null); this.erro.set(erroAo(e, 'carregar a privacidade do paciente')); } });
  }
  tipo(t: string) { return TIPOS_PEDIDO[t] ?? t; }
  estado(e: string) { return ESTADOS_PEDIDO[e] ?? e; }
  br(s: string) { return dataBr(s); }
  autorizar() {
    if (!this.como().trim() || this.gravando()) return;
    this.gravando.set(true);
    this.servico.autorizarLembretes(this.pacienteId(), this.como().trim()).subscribe({
      next: () => { this.gravando.set(false); this.autorizando.set(false); this.como.set(''); this.toast.sucesso('Autorização registrada. Os próximos lembretes saem.'); this.carregar(); },
      error: e => { this.gravando.set(false); this.toast.erro(erroAo(e, 'registrar a autorização')); }
    });
  }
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
