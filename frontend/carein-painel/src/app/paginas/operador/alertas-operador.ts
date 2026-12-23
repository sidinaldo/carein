import { Component, OnInit, inject, output, signal } from '@angular/core';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { AlertasWhatsapp } from '../../nucleo/modelos';
import { dataBr, plural } from '../../nucleo/ui/texto';

/** Os avisos de WhatsApp de todas as clínicas: críticos da Meta ainda não vistos pela clínica e números
 *  que receberam mensagem sem telefone (só o identificador interno do WhatsApp). Só leitura. */
@Component({
  selector: 'app-alertas-operador',
  styleUrl: './operador.css',
  template: `
    <section class="cartao">
      <div class="cartao-topo"><div><h2>Alertas críticos do WhatsApp</h2>
        <span class="fraco pequeno">Avisos da Meta e quedas que a clínica ainda não marcou como vistos. Somem daqui quando ela marca.</span></div></div>
      @if (erro()) {
        <div class="cartao-corpo"><div class="erro-carga" role="alert"><span><strong>Os alertas não carregaram.</strong> {{ erro() }}</span>
          <button type="button" class="btn btn-neutro btn-pequeno" (click)="carregar()">Tentar de novo</button></div></div>
      } @else if (alertas(); as a) {
        @if (a.criticos.length) {
          <div class="tabela-rolagem"><table class="tabela tabela-cartoes">
            <thead><tr><th>Clínica</th><th>Número</th><th>O que houve</th><th>Quando</th><th></th></tr></thead>
            <tbody>@for (x of a.criticos; track $index) {
              <tr><td data-rotulo="Clínica"><strong>{{ x.clinica }}</strong></td><td data-rotulo="Número">{{ x.conexao }}</td>
                <td data-rotulo="O que houve" class="largo">{{ x.titulo }}@if (x.detalhe) { <div class="fraco pequeno">{{ x.detalhe }}</div> }</td>
                <td data-rotulo="Quando">{{ br(x.em) }}</td>
                <td class="acoes"><button type="button" class="btn btn-neutro" [attr.aria-label]="'Abrir a clínica ' + x.clinica" (click)="abrirClinica.emit(x.clinicaId)">Abrir clínica</button></td></tr>
            }</tbody></table></div>
        } @else { <div class="estado-vazio"><strong>Nenhum alerta crítico.</strong><span>Quando a Meta avisar de bloqueio ou queda de qualidade, aparece aqui.</span></div> }
      } @else { <p class="carregando-linha" role="status">Carregando os alertas…</p> }
    </section>
    @if (alertas()?.soLid?.length) {
      <section class="cartao">
        <div class="cartao-topo"><div><h2>Mensagens sem telefone</h2>
          <span class="fraco pequeno">Números em que o WhatsApp entregou mensagem sem o telefone de quem escreveu. A clínica pode não conseguir responder.</span></div></div>
        <div class="tabela-rolagem"><table class="tabela tabela-cartoes">
          <thead><tr><th>Clínica</th><th>Número</th><th>Mensagens</th><th>Última</th><th></th></tr></thead>
          <tbody>@for (x of alertas()!.soLid; track x.conexaoId) {
            <tr><td data-rotulo="Clínica"><strong>{{ x.clinica }}</strong></td><td data-rotulo="Número">{{ x.conexao }}</td>
              <td data-rotulo="Mensagens">{{ plural(x.mensagens, 'mensagem', 'mensagens') }}</td><td data-rotulo="Última">{{ x.ultimaEm ? br(x.ultimaEm) : '—' }}</td>
              <td class="acoes"><button type="button" class="btn btn-neutro" [attr.aria-label]="'Abrir a clínica ' + x.clinica" (click)="abrirClinica.emit(x.clinicaId)">Abrir clínica</button></td></tr>
          }</tbody></table></div>
      </section>
    }`
})
export class AlertasOperador implements OnInit {
  private servico = inject(OperadorServico);
  alertas = signal<AlertasWhatsapp | null>(null);
  erro = signal('');
  abrirClinica = output<number>();
  readonly br = dataBr;
  readonly plural = plural;
  ngOnInit() { this.carregar(); }
  carregar() {
    this.erro.set('');
    this.servico.alertas().subscribe({
      next: a => this.alertas.set(a),
      error: e => this.erro.set(this.servico.falha(e, 'carregar os alertas'))
    });
  }
}
