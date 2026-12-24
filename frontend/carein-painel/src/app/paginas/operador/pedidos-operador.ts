import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { reais } from '../../nucleo/servicos/plano.servico';
import { PedidoDePlano, PreviaDePlano } from '../../nucleo/modelos';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { Situacao } from '../../nucleo/ui/situacao';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { PreviaPlano } from './previa-plano';

const SITUACOES = {
  pendente: { tom: 'tom_atencao', texto: 'Pendente' }, atendido: { tom: 'tom_ok', texto: 'Atendido' },
  recusado: { tom: 'tom_neutro', texto: 'Recusado' }, cancelado: { tom: 'tom_neutro', texto: 'Cancelado pela clínica' }
};

/** Os "Quero contratar" dos donos. Atender é trocar o plano da clínica (com a mesma prévia); o servidor
 *  marca o pedido como atendido. Recusar pede um motivo, que o dono lê na tela do plano. */
@Component({
  selector: 'app-pedidos-operador',
  imports: [FormsModule, Situacao, TrazerParaVista, PreviaPlano],
  styleUrl: './operador.css',
  template: `
    <section class="cartao">
      <div class="cartao-topo"><div><h2>Pedidos de plano</h2>
        <span class="fraco pequeno">Donos que clicaram em Quero contratar. Nada muda na clínica até você trocar o plano.</span></div></div>
      @if (erro()) {
        <div class="cartao-corpo"><div class="erro-carga" role="alert"><span><strong>Os pedidos não carregaram.</strong> {{ erro() }}</span>
          <button type="button" class="btn btn-neutro btn-pequeno" (click)="recarregar.emit()">Tentar de novo</button></div></div>
      } @else if (pedidos() === null) { <p class="carregando-linha" role="status">Carregando os pedidos…</p> }
      @else {
        @for (p of pendentes(); track p.id) {
          <article class="pedido" [attr.aria-label]="p.clinica + ' pede o plano ' + p.plano">
            <div class="pedido-topo">
              <strong>{{ p.clinica }} quer o plano {{ p.plano }}</strong>
              <span class="fraco pequeno">pedido em {{ br(p.criadoEm) }}</span>
            </div>
            <p>{{ p.planoAtual ? 'Hoje está no ' + p.planoAtual + '.' : 'Hoje está sem plano.' }} @if (p.profissionaisAtivos) { Com {{ plural(p.profissionaisAtivos, 'profissional', 'profissionais') }}, o plano sai por {{ valor(p.valorMensalCentavos) }} por mês. }
              @else { O plano sai por {{ valor(p.valorMensalCentavos) }} por mês, sem adicionais: nenhum profissional ativo cadastrado ainda (o dono não conta). }</p>
            @if (p.observacao) { <blockquote>{{ p.observacao }}</blockquote> }
            <p class="fraco pequeno">{{ p.quem }} · {{ p.email }}</p>
            @if (aberto() === p.id && previa(); as v) {
              <app-previa-plano [previa]="v" [titulo]="'Trocar o plano de ' + p.clinica + '?'" acao="Trocar plano" [ocupado]="ocupado()" (confirmar)="atender(p)" (voltar)="fechar()" />
            } @else if (aberto() === p.id && recusando()) {
              <form class="confirmar perigo" [trazerParaVista]="p.id" (ngSubmit)="recusar(p)">
                <div class="campo"><label for="motivo-recusa">Motivo da recusa (obrigatório, o dono vai ler)</label>
                  <input id="motivo-recusa" name="motivo" maxlength="300" [(ngModel)]="motivo" /></div>
                <div class="linha">
                  <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="fechar()">Voltar</button>
                  <button type="submit" class="btn btn-perigo" [disabled]="ocupado() || !motivo.trim()">Recusar pedido</button>
                </div>
              </form>
            } @else {
              <div class="linha">
                <button type="button" class="btn" [disabled]="ocupado()" (click)="ver(p)">Ver o que muda</button>
                <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="abrirRecusa(p)">Recusar…</button>
                <button type="button" class="btn btn-neutro" [attr.aria-label]="'Abrir a clínica ' + p.clinica" (click)="abrirClinica.emit(p.clinicaId)">Abrir clínica</button>
              </div>
            }
          </article>
        } @empty { <div class="estado-vazio"><strong>Nenhum pedido pendente.</strong><span>Quando um dono pedir um plano em Plano, no menu dele, aparece aqui.</span></div> }
      }
    </section>
    @if (resolvidos().length) {
      <section class="cartao">
        <div class="cartao-topo"><h2>Já resolvidos</h2></div>
        <div class="tabela-rolagem"><table class="tabela tabela-cartoes">
          <thead><tr><th>Clínica</th><th>Plano pedido</th><th>Situação</th><th>Resolvido em</th></tr></thead>
          <tbody>@for (p of resolvidos(); track p.id) {
            <tr><td data-rotulo="Clínica"><strong>{{ p.clinica }}</strong></td><td data-rotulo="Plano pedido">{{ p.plano }}</td>
              <td data-rotulo="Situação"><app-situacao [estado]="situacoes[p.situacao].tom" [texto]="situacoes[p.situacao].texto" modo="texto" />
                @if (p.resposta) { <div class="fraco pequeno">{{ p.resposta }}</div> }</td>
              <td data-rotulo="Resolvido em">{{ p.resolvidoEm ? br(p.resolvidoEm) : '—' }}</td></tr>
          }</tbody></table></div>
      </section>
    }`
})
export class PedidosOperador {
  private servico = inject(OperadorServico);
  private toast = inject(ToastServico);
  pedidos = input.required<PedidoDePlano[] | null>();
  erro = input('');
  recarregar = output<void>();
  abrirClinica = output<number>();

  pendentes = computed(() => (this.pedidos() ?? []).filter(p => p.situacao === 'pendente'));
  resolvidos = computed(() => (this.pedidos() ?? []).filter(p => p.situacao !== 'pendente'));
  aberto = signal<number | null>(null);
  previa = signal<PreviaDePlano | null>(null);
  recusando = signal(false);
  ocupado = signal(false);
  motivo = '';
  readonly situacoes = SITUACOES;
  readonly br = dataBr;
  readonly plural = plural;
  readonly valor = reais;

  fechar() { this.aberto.set(null); this.previa.set(null); this.recusando.set(false); this.motivo = ''; }
  abrirRecusa(p: PedidoDePlano) { this.fechar(); this.aberto.set(p.id); this.recusando.set(true); }

  ver(p: PedidoDePlano) {
    this.fechar();
    this.ocupado.set(true);
    this.servico.previaDaClinica(p.clinicaId, p.planoId, null).subscribe({
      next: v => { this.ocupado.set(false); this.previa.set(v); this.aberto.set(p.id); },
      error: e => this.falhou(e, 'ver o que muda')
    });
  }
  atender(p: PedidoDePlano) {
    this.ocupado.set(true);
    this.servico.definirPlano(p.clinicaId, p.planoId, null, true).subscribe({
      next: () => this.pronto(`${p.clinica} está no plano ${p.plano}.`),
      error: e => this.falhou(e, 'trocar o plano')
    });
  }
  recusar(p: PedidoDePlano) {
    if (!this.motivo.trim()) return;
    this.ocupado.set(true);
    this.servico.recusarPedido(p.id, this.motivo.trim()).subscribe({
      next: () => this.pronto('Pedido recusado. O dono vê o motivo na tela do plano.'),
      error: e => this.falhou(e, 'recusar o pedido')
    });
  }

  private pronto(frase: string) { this.ocupado.set(false); this.fechar(); this.toast.sucesso(frase); this.recarregar.emit(); }
  private falhou(e: unknown, acao: string) {
    this.ocupado.set(false);
    const frase = this.servico.falha(e, acao);
    if (this.servico.temChave()) this.toast.erro(frase);
  }
}
