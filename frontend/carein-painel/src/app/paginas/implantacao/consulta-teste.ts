import { Component, DestroyRef, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { GuiaDaImplantacao } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { EstadoEnvio } from '../../nucleo/ui/estado-envio';
import { Situacao } from '../../nucleo/ui/situacao';
import { avisoTelefone, mascaraTelefone, quandoBr } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';

/** De quanto em quanto tempo, e quantas vezes, se pergunta pelo lembrete que acabou de ir para a fila. */
const RELER_MS = 4000, RELEITURAS = 15;

/** ===================== A CONSULTA DE TESTE =====================
 *  A prova de que está tudo ligado: uma consulta de verdade na agenda, com o WhatsApp de quem testa. Não
 *  conta nas métricas e se apaga daqui. Só oferece o lembrete quando ele de fato sai.
 *  =============================================================== */
@Component({
  selector: 'app-consulta-teste',
  imports: [FormsModule, RouterLink, Situacao, EstadoEnvio, VALIDACAO],
  template: `
    @if (guia().teste; as t) {
      <div class="miolo">
        <dl>
          <dt>Consulta</dt><dd><strong>{{ quando(t.inicio) }}</strong>, com {{ t.profissionalNome }} <app-situacao [estado]="t.estado" modo="texto" /></dd>
          <dt>WhatsApp do teste</dt><dd>{{ telefoneDe(t.telefone) }}</dd>
          <dt>Lembrete</dt><dd role="status"><app-situacao [estado]="lembrete().estado" [texto]="lembrete().texto" modo="texto" />@if (t.lembrete?.motivo) { <span class="fraco"> {{ t.lembrete!.motivo }}</span> }</dd>
        </dl>
        <p class="fraco pequeno">Aparece na agenda com o selo "teste" e não entra nas métricas nem na lista de espera. Apagar tira a consulta e o paciente de teste; a conversa do WhatsApp fica.</p>
        <div class="linha">
          <a class="btn" routerLink="/agenda" [queryParams]="{ data: t.inicio.slice(0, 10), de: 'implantacao' }">Ver na agenda</a>
          <button type="button" class="btn btn-perigo" [disabled]="ocupado()" (click)="apagar()">{{ ocupado() ? 'Apagando…' : 'Apagar o teste' }}</button>
        </div>
      </div>
    } @else if (!guia().profissionais.length || !temHorario()) {
      <div class="miolo"><p>Cadastre quem atende e monte os horários antes: o teste ocupa um horário livre de verdade.</p></div>
    } @else {
      <form class="miolo" (ngSubmit)="marcar()" novalidate>
        <p>Marque uma consulta com o seu próprio WhatsApp e veja o lembrete chegar, como o paciente vai ver.</p>
        <div class="campos">
          <div class="campo"><label for="tst-fone">Seu WhatsApp</label>
            <input id="tst-fone" name="telefone" type="tel" inputmode="tel" autocomplete="tel" placeholder="Ex.: (84) 99999-0000" #fone [valida]="v" campo="telefone" [ngModel]="telefone()" (ngModelChange)="digitar($event, fone)" />
            <app-erro-campo [de]="v" campo="telefone" /></div>
          <div class="campo"><label for="tst-prof">Com quem</label>
            <select id="tst-prof" name="profissional" [ngModel]="profissional()" (ngModelChange)="profissional.set($event)">
              <option [ngValue]="null">Quem tiver o primeiro horário livre</option>
              @for (p of comHorario(); track p.id) { <option [ngValue]="p.id">{{ p.nome }}</option> }
            </select></div>
        </div>
        <label class="opcao-marcavel"><input type="checkbox" name="enviar" id="tst-enviar" [disabled]="!podeEnviar()" [ngModel]="podeEnviar() && enviar()" (ngModelChange)="enviar.set($event)" aria-describedby="tst-dica" /> Mandar o lembrete agora</label>
        <div class="dica" id="tst-dica">
          @if (podeEnviar()) { <span class="fraco pequeno">Ele sai em seguida, com o dia e a hora da consulta. Sem marcar, sai na véspera.</span> }
          @else { <span class="pequeno">O lembrete não sairia agora.</span> <app-estado-envio origem="implantacao" [de]="guia().whatsapp.lembretes" /> <span class="fraco pequeno">Você pode marcar mesmo assim, só para ver a agenda.</span> }
        </div>
        @if (v.invalido()) { <p class="motivo-desabilitado" id="tst-motivo">Para marcar: {{ v.impedimento() }}</p> }
        <button type="submit" class="btn" [disabled]="ocupado() || v.invalido()" [attr.aria-describedby]="v.invalido() ? 'tst-motivo' : null">{{ ocupado() ? 'Marcando…' : 'Marcar consulta de teste' }}</button>
      </form>
    }`,
  styles: `
    .miolo { padding: 16px 20px 20px; }
    p { margin: 0 0 12px; max-width: 72ch; line-height: 1.5; }
    .pequeno { font-size: 13px; }
    .campos { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 240px), 340px)); gap: 4px 20px; }
    .campos input, .campos select { width: 100%; min-height: 44px; }
    .dica { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 12px; margin: 0 0 14px; }
    dl { display: grid; grid-template-columns: 150px minmax(0, 1fr); gap: 10px 14px; margin: 0 0 14px; line-height: 1.5; }
    dt { color: var(--cor-texto-suave); }
    dd { margin: 0; }
    .linha { display: flex; flex-wrap: wrap; gap: 10px; }
    @media (max-width: 520px) { .miolo { padding: 14px; } dl { grid-template-columns: minmax(0, 1fr); gap: 0; } dd { margin-bottom: 10px; } }`
})
export class ConsultaTeste {
  private servico = inject(ImplantacaoServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  guia = input.required<GuiaDaImplantacao>();
  mudou = output<void>();

  /** O que já foi preenchido volta quando se sai para ligar os lembretes e se retorna. */
  private rascunho = this.servico.rascunhoDoTeste(inject(AuthServico).usuario()?.id);
  telefone = signal(this.rascunho?.telefone ?? '');
  profissional = signal(this.rascunho?.profissionalId ?? null);
  enviar = signal(this.rascunho?.enviarLembrete ?? true);
  ocupado = signal(false);
  private releituras = 0;
  private relogio?: ReturnType<typeof setTimeout>;

  readonly quando = quandoBr;
  comHorario = computed(() => this.guia().profissionais.filter(p => p.temHorario));
  temHorario = computed(() => this.comHorario().length > 0);
  /** `ok` ou `limitado`: o servidor é quem sabe se sai. */
  podeEnviar = computed(() => !['desligado', 'nao_envia'].includes(this.guia().whatsapp.lembretes.codigo));
  v = new Validacao<'telefone'>(() => ({ telefone: this.telefone().trim() ? avisoTelefone(this.telefone()) : 'Informe o seu WhatsApp com DDD.' }));

  lembrete = computed<{ estado: string; texto: string }>(() => {
    const l = this.guia().teste?.lembrete;
    if (!l) return { estado: 'tom_neutro', texto: 'Não vai sair: a consulta foi marcada sem lembrete da véspera.' };
    switch (l.estado) {
      case 'enviado': return { estado: 'tom_ok', texto: 'Enviado. Confira o seu WhatsApp.' };
      case 'falhou': return { estado: 'tom_perigo', texto: 'Não saiu.' };
      case 'incerto': return { estado: 'tom_atencao', texto: 'Pode ter saído. Confira o seu WhatsApp.' };
      case 'descartado': return { estado: 'tom_atencao', texto: 'Não vai sair.' };
      default: return this.naFila() ? { estado: 'tom_info', texto: 'Saindo…' } : { estado: 'tom_info', texto: `Vai sair em ${quandoBr(l.agendadoPara)}.` };
    }
  });
  /** Já venceu e ainda não saiu: a rodada do servidor pega em seguida. */
  private naFila = computed(() => {
    const l = this.guia().teste?.lembrete;
    return !!l && (l.estado === 'enviando' || (l.estado === 'pendente' && new Date(l.agendadoPara).getTime() <= Date.now() + 60_000));
  });

  constructor() {
    const dono = inject(AuthServico).usuario()?.id;
    effect(() => this.servico.guardarRascunhoDoTeste(dono, { telefone: this.telefone(), profissionalId: this.profissional(), enviarLembrete: this.enviar() }));
    inject(DestroyRef).onDestroy(() => clearTimeout(this.relogio));
    effect(() => {
      this.guia();
      const esperando = this.naFila();
      untracked(() => {
        clearTimeout(this.relogio);
        if (!esperando) { this.releituras = 0; return; }
        if (this.releituras++ < RELEITURAS) this.relogio = setTimeout(() => this.mudou.emit(), RELER_MS);
      });
    });
  }

  telefoneDe(t: string | null) { return mascaraTelefone(t) || 'Sem número'; }
  digitar(v: string, el: HTMLInputElement) { const t = mascaraTelefone(v); this.telefone.set(t); if (el.value !== t) el.value = t; }

  marcar() {
    if (this.ocupado() || !this.v.conferir()) return;
    this.ocupado.set(true);
    this.servico.marcarTeste({ telefone: this.telefone(), profissionalId: this.profissional(), enviarLembrete: this.podeEnviar() && this.enviar() }).subscribe({
      next: t => { this.ocupado.set(false); this.telefone.set(''); this.profissional.set(null); this.enviar.set(true); this.toast.sucesso(`Consulta de teste marcada para ${quandoBr(t.inicio)}.`); this.mudou.emit(); },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'marcar a consulta de teste')); this.mudou.emit(); }
    });
  }
  async apagar() {
    if (!await this.dialogo.confirmar({ titulo: 'Apagar a consulta de teste?', texto: 'Saem da agenda a consulta e o paciente de teste. Nenhum paciente de verdade é tocado.', confirmar: 'Apagar o teste', cancelar: 'Manter', perigo: true })) return;
    this.ocupado.set(true);
    this.servico.apagarTeste().subscribe({
      next: () => { this.ocupado.set(false); this.toast.sucesso('Consulta de teste apagada.'); this.mudou.emit(); },
      error: e => { this.ocupado.set(false); this.toast.erro(erroAo(e, 'apagar o teste')); this.mudou.emit(); }
    });
  }
}
