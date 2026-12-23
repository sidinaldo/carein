import { Component, OnInit, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { PlanoServico, reais } from '../../nucleo/servicos/plano.servico';
import { VendaDePlanos } from '../../nucleo/modelos';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { erroAo } from '../../nucleo/erros';

/** Os planos à venda para a clínica que ainda não assina, e o "Quero contratar". O pedido só avisa o
 *  CareIn: não troca o plano nem cobra. Preço, o que cabe e a situação do pedido vêm do servidor. */
@Component({
  selector: 'app-quero-contratar',
  imports: [FormsModule, TrazerParaVista],
  styleUrl: './quero-contratar.css',
  template: `
    @if (erro()) {
      <div class="erro-carga" role="alert"><span><strong>Os planos não carregaram.</strong> {{ erro() }}</span>
        <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div>
    }
    @if (venda(); as v) { @if (v.podePedir && (v.planos.length || v.pedido)) {
      <section class="venda" aria-labelledby="venda-titulo">
        <h2 id="venda-titulo">{{ piloto() ? 'Planos para depois do piloto' : 'Outros planos' }}</h2>
        @if (v.pedido; as p) {
          @if (p.situacao === 'pendente') {
            <div class="pedido" role="status">
              <p><strong>Pedido do plano {{ p.plano }} enviado em {{ br(p.criadoEm) }}.</strong> O CareIn vai conferir e trocar o plano. Até lá, tudo continua como está e nada é cobrado.</p>
              <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="cancelar()">Cancelar pedido</button>
            </div>
          } @else {
            <div class="pedido recusado">
              <p><strong>O pedido do plano {{ p.plano }} não foi aceito.</strong> {{ p.resposta }}</p>
              <p class="fraco">Você pode pedir de novo ou escolher outro plano.</p>
            </div>
          }
        }
        <ul class="planos">
          @for (o of v.planos; track o.id) {
            <li class="plano-venda" [class.pedido-aqui]="v.pedido?.situacao === 'pendente' && v.pedido?.planoId === o.id">
              <h3>{{ o.nome }}</h3>
              <p class="preco"><strong>{{ valor(o.valorMensalCentavos) }}</strong> por mês</p>
              <p class="fraco">@if (o.cabe) { {{ profissionais() ? 'com ' + plural(profissionais(), 'profissional ativo', 'profissionais ativos') : 'nenhum profissional cadastrado ainda (o dono não conta)' }} }@if (o.valorParcelaAnualCentavos !== null) { {{ o.cabe ? '· no' : 'No' }} anual, 12x de {{ valor(o.valorParcelaAnualCentavos) }} }</p>
              <ul class="inclui">
                <li>{{ o.limiteConexoes === 1 ? '1 número de WhatsApp' : 'Até ' + o.limiteConexoes + ' números de WhatsApp' }}</li>
                <li>{{ o.whatsappOficial ? 'WhatsApp oficial incluído' : 'Sem WhatsApp oficial' }}</li>
                <li>{{ quantos(o.limiteProfissionais, o.profissionaisIncluidos, o.precoProfissionalAdicionalCentavos) }}</li>
              </ul>
              @if (!o.cabe) { <p class="nao-cabe">{{ o.motivo }}</p> }
              @else if (v.pedido?.situacao !== 'pendente' && escolhido() !== o.id) {
                <button type="button" class="btn" [attr.aria-label]="'Quero contratar o plano ' + o.nome" (click)="escolher(o.id)">Quero contratar</button>
              }
            </li>
          }
        </ul>
        @if (planoEscolhido(); as o) {
          <form class="confirmar" [trazerParaVista]="o.id" (ngSubmit)="pedir()">
            <strong>Pedir o plano {{ o.nome }}?</strong>
            <span>O pedido vai para o CareIn e não cobra nada agora. Depois da troca, você assina e paga nesta tela@if (piloto()) {; o piloto termina, e as mensagens automáticas voltam a sair com o primeiro pagamento}.</span>
            <div class="campo"><label for="obs-pedido">Quer dizer algo? (opcional)</label>
              <input id="obs-pedido" name="observacao" maxlength="300" [(ngModel)]="observacao" placeholder="ex.: começar em janeiro" /></div>
            <div class="linha">
              <button type="submit" class="btn" [disabled]="ocupado()">{{ ocupado() ? 'Enviando…' : 'Enviar pedido' }}</button>
              <button type="button" class="btn btn-neutro" [disabled]="ocupado()" (click)="escolhido.set(null)">Voltar</button>
            </div>
          </form>
        }
      </section>
    } }`
})
export class QueroContratar implements OnInit {
  private servico = inject(PlanoServico);
  private toast = inject(ToastServico);
  profissionais = input.required<number>();
  piloto = input(false);

  venda = signal<VendaDePlanos | null>(null);
  erro = signal('');
  escolhido = signal<number | null>(null);
  ocupado = signal(false);
  observacao = '';
  readonly br = dataBr;
  readonly plural = plural;
  readonly valor = reais;

  ngOnInit() { this.carregar(); }
  carregar() {
    this.erro.set('');
    this.servico.venda().subscribe({ next: v => this.venda.set(v), error: e => this.erro.set(erroAo(e, 'carregar os planos')) });
  }
  planoEscolhido() { return this.venda()?.planos.find(p => p.id === this.escolhido()) ?? null; }
  escolher(id: number) { this.observacao = ''; this.escolhido.set(id); }
  pedir() {
    const o = this.planoEscolhido();
    if (o) this.enviar(this.servico.pedir(o.id, this.observacao.trim() || null), 'Pedido enviado ao CareIn.', 'enviar o pedido');
  }
  cancelar() { this.enviar(this.servico.cancelarPedido(), 'Pedido cancelado.', 'cancelar o pedido'); }

  quantos(teto: number | null, incluidos: number | null, adicional: number | null) {
    const base = teto !== null ? (teto === 1 ? '1 profissional' : `Até ${teto} profissionais`)
      : incluidos !== null ? `${plural(incluidos, 'profissional incluído', 'profissionais incluídos')}` : 'Profissionais sem limite';
    return adicional !== null ? `${base}, +${reais(adicional)} por mês cada adicional` : base;
  }

  private enviar(pedido: Observable<VendaDePlanos>, frase: string, acao: string) {
    if (this.ocupado()) return;
    this.ocupado.set(true);
    pedido.subscribe({
      next: v => { this.ocupado.set(false); this.escolhido.set(null); this.venda.set(v); this.toast.sucesso(frase); },
      // A tela pode estar velha (outra aba pediu, o plano saiu da venda): busca de novo.
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, acao)); this.carregar(); }
    });
  }
}
