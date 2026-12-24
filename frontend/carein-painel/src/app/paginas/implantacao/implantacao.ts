import { Component, ElementRef, Injector, OnInit, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { GuiaDaImplantacao, PassoOnboarding } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { erroAo } from '../../nucleo/erros';
import { EstadoEnvio } from '../../nucleo/ui/estado-envio';
import { ComAlteracoes } from '../../nucleo/ui/formulario';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';
import { ImportarAgenda } from '../importar-agenda/importar-agenda';
import { ImportarContatos } from '../importar-contatos/importar-contatos';
import { ConsultaTeste } from './consulta-teste';
import { QuemAtendeEmLote } from './quem-atende';
import { SemanaDaClinica } from './semana';
import { TelefoneDaClinica } from './telefone-clinica';

/** ===================== A IMPLANTAÇÃO GUIADA =====================
 *  Do cadastro à primeira consulta, numa tela só e na ordem: quem atende e horários, WhatsApp e a
 *  consulta de teste. O que está feito vem do servidor, do estado real; a tela não marca nada à mão.
 *  Abre no primeiro passo que falta. O passo aberto uma vez continua montado (escondido), para fechar
 *  e abrir sem perder o que foi digitado.
 *  ================================================================ */
@Component({
  selector: 'app-implantacao',
  imports: [RouterLink, Situacao, EstadoEnvio, TelefoneDaClinica, QuemAtendeEmLote, SemanaDaClinica, ImportarContatos, ImportarAgenda, ConsultaTeste],
  templateUrl: './implantacao.html',
  styleUrl: './implantacao.css'
})
export class ImplantacaoPagina implements OnInit, ComAlteracoes {
  private servico = inject(ImplantacaoServico);
  private injector = inject(Injector);
  private el: ElementRef<HTMLElement> = inject(ElementRef);

  guia = signal<GuiaDaImplantacao | null>(null);
  erro = signal('');
  aberto = signal<string | null>(null);
  private vistos = signal<ReadonlySet<string>>(new Set());

  private telefone = viewChild(TelefoneDaClinica);
  private quemAtende = viewChild(QuemAtendeEmLote);
  private semana = viewChild(SemanaDaClinica);
  private contatos = viewChild(ImportarContatos);
  private agenda = viewChild(ImportarAgenda);

  readonly plural = plural;
  readonly voltar = { de: 'implantacao' };

  obrigatorios = computed(() => this.guia()?.passos.filter(p => !p.opcional) ?? []);
  feitos = computed(() => this.obrigatorios().filter(p => p.feito).length);
  semHorario = computed(() => this.guia()?.profissionais.filter(p => !p.temHorario) ?? []);
  temAlteracoes() { return [this.telefone(), this.quemAtende(), this.semana(), this.contatos(), this.agenda()].some(c => c?.temAlteracoes()); }

  ngOnInit() { this.carregar(true); }

  carregar(abrirPendente = false) {
    this.erro.set('');
    this.servico.guia().subscribe({
      next: g => {
        this.guia.set(g);
        if (abrirPendente) this.abrir(this.proximo(g)?.codigo ?? null);
      },
      error: e => this.erro.set(erroAo(e, 'abrir a implantação'))
    });
  }
  /** Um passo gravou: relê e, se ele se completou, segue para o próximo que falta. */
  avancou(codigo: string) {
    this.erro.set('');
    this.servico.guia().subscribe({
      next: g => {
        this.guia.set(g);
        const proximo = this.proximo(g);
        if (!g.passos.find(p => p.codigo === codigo)?.feito || !proximo || this.temAlteracoes()) return;
        this.abrir(proximo.codigo);
        afterNextRender(() => {
          const topo = this.el.nativeElement.querySelector<HTMLElement>(`#passo-${proximo.codigo}`);
          topo?.focus({ preventScroll: true });
          topo?.scrollIntoView({ block: 'nearest' });
        }, { injector: this.injector });
      },
      error: e => this.erro.set(erroAo(e, 'atualizar os passos'))
    });
  }
  private proximo(g: GuiaDaImplantacao) { return g.passos.find(p => !p.feito && !p.opcional); }

  alternar(codigo: string) { this.abrir(this.aberto() === codigo ? null : codigo); }
  private abrir(codigo: string | null) {
    this.aberto.set(codigo);
    if (codigo) this.vistos.update(v => new Set(v).add(codigo));
  }
  montado(codigo: string) { return this.vistos().has(codigo); }

  /** O que já existe, ao lado do nome do passo. */
  resumo(p: PassoOnboarding, g: GuiaDaImplantacao): string {
    switch (p.codigo) {
      case 'tipo_consulta': return g.tipoNome ?? (p.feito ? 'tipo ainda não escolhido' : '');
      case 'dados_clinica': return g.telefone ?? '';
      case 'profissional': return g.profissionais.length ? plural(g.profissionais.length, 'pessoa', 'pessoas') : '';
      case 'grade': return g.profissionais.length && this.semHorario().length ? plural(this.semHorario().length, 'pessoa sem horário', 'pessoas sem horário') : '';
      case 'whatsapp': return g.whatsapp.numero ?? '';
      default: return '';
    }
  }
}
