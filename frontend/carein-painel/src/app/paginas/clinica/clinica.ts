import { avisoEmail, avisoFaixa, avisoTelefoneDaClinica, mascaraTelefone } from '../../nucleo/ui/texto';
import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ClinicaServico } from '../../nucleo/servicos/equipe.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { LembretesServico } from '../../nucleo/servicos/lembretes.servico';
import { ListaEsperaServico } from '../../nucleo/servicos/lista-espera.servico';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DadosClinica, Onboarding, PassoOnboarding } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { LembretesClinica } from './lembretes';
import { ListaEsperaClinica } from './lista-espera-config';
import { PaineisTvClinica } from './paineis-tv';
import { ResumoSecao, resumoDoEnvio } from './resumo-secao';
import { Situacao } from '../../nucleo/ui/situacao';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, PERGUNTA_SAIR, horaAgora } from '../../nucleo/ui/formulario';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';

export type AbaClinica = 'dados' | 'agenda-online' | 'lembretes' | 'lista-espera' | 'sala-espera' | 'tv';
export const ABAS_CLINICA: { id: AbaClinica; rotulo: string }[] = [
  { id: 'dados', rotulo: 'Dados' },
  { id: 'agenda-online', rotulo: 'Agenda online' },
  { id: 'lembretes', rotulo: 'Lembretes' },
  { id: 'lista-espera', rotulo: 'Lista de espera' },
  { id: 'sala-espera', rotulo: 'Sala de espera' },
  { id: 'tv', rotulo: 'TV da sala' }
];

/** Fusos do Brasil com o nome que a clínica reconhece (o valor gravado continua o IANA). */
export const FUSOS: { id: string; rotulo: string }[] = [
  { id: 'America/Fortaleza', rotulo: 'Fortaleza (UTC-3)' },
  { id: 'America/Recife', rotulo: 'Recife (UTC-3)' },
  { id: 'America/Bahia', rotulo: 'Salvador (UTC-3)' },
  { id: 'America/Sao_Paulo', rotulo: 'São Paulo e Brasília (UTC-3)' },
  { id: 'America/Belem', rotulo: 'Belém (UTC-3)' },
  { id: 'America/Manaus', rotulo: 'Manaus (UTC-4)' },
  { id: 'America/Cuiaba', rotulo: 'Cuiabá (UTC-4)' },
  { id: 'America/Campo_Grande', rotulo: 'Campo Grande (UTC-4)' },
  { id: 'America/Porto_Velho', rotulo: 'Porto Velho (UTC-4)' },
  { id: 'America/Boa_Vista', rotulo: 'Boa Vista (UTC-4)' },
  { id: 'America/Rio_Branco', rotulo: 'Rio Branco (UTC-5)' },
  { id: 'America/Noronha', rotulo: 'Fernando de Noronha (UTC-2)' }
];

/** Antecedência mínima para marcar, em opções (Muse): nada de digitar minutos. */
export const ANTECEDENCIAS: { minutos: number; rotulo: string }[] = [
  { minutos: 0, rotulo: 'Até em cima da hora' },
  { minutos: 30, rotulo: '30 min' },
  { minutos: 60, rotulo: '1 hora' },
  { minutos: 120, rotulo: '2 horas' },
  { minutos: 1440, rotulo: '1 dia' }
];

/** Os campos de cada aba que salva os dados da clínica (o PUT leva tudo; cada aba compara só os seus). */
const CAMPOS_DADOS = ['nome', 'telefone', 'emailContato', 'fusoHorario', 'endereco'] as const;
const CAMPOS_AGENDA = ['portalAtivo', 'portalExigeAprovacao', 'portalDiasAFrente', 'antecedenciaMinimaMinutos'] as const;
const CAMPOS_SALA = ['travaChamada'] as const;

/** O que fazer com cada pendência dos primeiros passos: ir ao campo ou à tela certa. */
const ACOES_PASSO: Record<string, { rotulo: string; rota?: string; query?: Record<string, string>; campo?: string }> = {
  dados_clinica: { rotulo: 'Preencher o telefone', campo: 'ktel' },
  equipe: { rotulo: 'Convidar', rota: '/equipe' },
  whatsapp: { rotulo: 'Conectar', rota: '/conexoes' },
  profissional: { rotulo: 'Cadastrar', rota: '/cadastros' },
  grade: { rotulo: 'Montar a grade', rota: '/grade' },
  tipo_consulta: { rotulo: 'Usar um modelo', rota: '/modelo-da-clinica' },
  contatos: { rotulo: 'Importar', rota: '/importar-contatos' },
  agenda_marcada: { rotulo: 'Importar', rota: '/importar-agenda' },
  consulta_teste: { rotulo: 'Marcar o teste', rota: '/implantacao' }
};

/** A TELA DA CLÍNICA: menu de seções à esquerda, cada uma com o estado SALVO escrito embaixo do nome
 *  (Ligada, Desligados, Falta o telefone), a configuração no meio e, à direita, o que ela muda na prática.
 *  A aba vai na URL (?aba=). Cada aba com formulário segue o sistema de formulários: Salvar fixo, só
 *  ativo com mudança, e trocar de aba ou de tela com alteração pergunta antes. O Plano virou tela
 *  própria (/plano, em Conta). Os passos vêm do servidor, derivados do estado real. */
@Component({
  selector: 'app-clinica',
  imports: [FormsModule, NgTemplateOutlet, RouterLink, LembretesClinica, ListaEsperaClinica, PaineisTvClinica, Situacao, AcoesFormulario, VALIDACAO],
  templateUrl: './clinica.html',
  styleUrl: './clinica.css'
})
export class ClinicaPagina implements OnInit, ComAlteracoes {
  private servico = inject(ClinicaServico);
  private auth = inject(AuthServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  private lembretesServico = inject(LembretesServico);
  private listaServico = inject(ListaEsperaServico);
  private tvServico = inject(TvServico);
  private rota = inject(ActivatedRoute);
  private router = inject(Router);

  readonly abas = ABAS_CLINICA;
  readonly fusos = FUSOS;
  readonly antecedencias = ANTECEDENCIAS;

  aba = signal<AbaClinica>('dados');
  dados = signal<DadosClinica | null>(null);
  private original = signal<DadosClinica | null>(null);
  passos = signal<Onboarding | null>(null);
  erro = signal('');
  salvando = signal(false);
  salvoEm = signal<string | null>(null);

  /** O que está salvo nas seções com configuração própria; nulo = ainda não se sabe, e nada aparece. */
  lembretesResumo = signal<ResumoSecao | null>(null);
  listaResumo = signal<ResumoSecao | null>(null);
  tvsLigadas = signal<number | null>(null);
  agendaLigada = computed(() => !!this.original()?.portalAtivo);

  /** O estado salvo de cada seção, escrito no menu. */
  estados = computed<Partial<Record<AbaClinica, ResumoSecao>>>(() => {
    const o = this.original(), lembretes = this.lembretesResumo(), lista = this.listaResumo(), tvs = this.tvsLigadas();
    return {
      ...(o ? {
        dados: o.telefone ? { texto: o.telefone } : { texto: 'Falta o telefone', falta: true },
        'agenda-online': { texto: o.portalAtivo ? 'Ligada' : 'Desligada' },
        'sala-espera': { texto: o.travaChamada ? 'Trava ligada' : 'Trava desligada' }
      } : {}),
      ...(lembretes === null ? {} : { lembretes }),
      ...(lista === null ? {} : { 'lista-espera': lista }),
      ...(tvs === null ? {} : { tv: { texto: tvs === 0 ? 'Nenhuma ligada' : tvs === 1 ? '1 ligada' : `${tvs} ligadas` } })
    };
  });

  private lembretes = viewChild(LembretesClinica);
  private listaEspera = viewChild(ListaEsperaClinica);

  sujoDados = computed(() => this.mudouEm(CAMPOS_DADOS));
  sujoAgenda = computed(() => this.mudouEm(CAMPOS_AGENDA));
  sujoSala = computed(() => this.mudouEm(CAMPOS_SALA));

  /** A antecedência gravada fora das opções (ex.: 45 min de antes) continua escolhível. */
  antecedenciaFora = computed(() => {
    const m = Number(this.original()?.antecedenciaMinimaMinutos ?? 0);
    return this.antecedencias.some(a => a.minutos === m) ? null : m;
  });
  /** O opcional (convidar a recepção) não segura a implantação nem entra na conta. */
  obrigatorios = computed(() => this.passos()?.passos.filter(p => !p.opcional) ?? []);
  pendentes = computed(() => this.obrigatorios().filter(p => !p.feito));
  /** Primeiros passos numa linha; a lista do que falta abre sob demanda. */
  verPassos = signal(false);

  vDados = new Validacao<'nome' | 'telefone' | 'email'>(() => ({
    nome: this.dados()?.nome?.trim() ? '' : 'Informe o nome da clínica: é o que o paciente lê na agenda online.',
    telefone: avisoTelefoneDaClinica(this.dados()?.telefone),
    email: avisoEmail(this.dados()?.emailContato)
  }));
  vAgenda = new Validacao<'dias'>(() => ({
    dias: this.dados()?.portalAtivo ? avisoFaixa(this.dados()?.portalDiasAFrente, 1, 120, 'dias') : ''
  }));

  digitarTelefone(v: string, el?: HTMLInputElement) {
    const tel = mascaraTelefone(v);
    this.campo('telefone', tel);
    // Dígito a mais é cortado e o valor fica igual: o ngModel não reescreve o campo, e a tela mostraria o que não vale.
    if (el && el.value !== tel) el.value = tel;
  }

  ngOnInit() {
    this.rota.queryParamMap.subscribe(q => {
      const a = q.get('aba') as AbaClinica | null;
      this.aba.set(this.abas.some(x => x.id === a) ? a! : 'dados');
    });
    this.carregar();
    this.carregarPassos();
    this.carregarEstados();
  }

  /** Só informa o menu: se falhar, a seção fica sem o estado e o erro aparece ao abri-la. */
  private carregarEstados() {
    this.lembretesServico.obter().subscribe({ next: c => this.lembretesResumo.set(resumoDoEnvio(c, 'Ligados', 'Desligados')), error: () => { } });
    this.listaServico.configuracao().subscribe({ next: c => this.listaResumo.set(resumoDoEnvio(c, 'Oferecendo vagas', 'Desligada')), error: () => { } });
    this.tvServico.listar().subscribe({ next: t => this.tvsLigadas.set(t.filter(x => x.ativo).length), error: () => { } });
  }

  carregar() {
    this.erro.set('');
    this.servico.obter().subscribe({
      next: d => { this.dados.set(d); this.original.set(d); },
      error: e => this.erro.set(erroAo(e, 'carregar a clínica'))
    });
  }
  carregarPassos() { this.servico.primeirosPassos().subscribe({ next: p => this.passos.set(p), error: () => { } }); }

  private mudouEm(campos: readonly (keyof DadosClinica)[]) {
    const d = this.dados(), o = this.original();
    if (!d || !o) return false;
    // Direto, sem `mudou()`: ali nulo quer dizer "ainda não carregou"; aqui é campo vazio, e preenchê-lo é mudança.
    return campos.some(c => this.normal(d[c]) !== this.normal(o[c]));
  }
  /** "" e nulo são o mesmo vazio; número digitado como texto vale o número. */
  private normal(v: unknown) { return v === '' || v === undefined ? null : typeof v === 'string' && /^\d+$/.test(v) ? Number(v) : v; }

  sujoDaAba(a: AbaClinica = this.aba()) {
    switch (a) {
      case 'dados': return this.sujoDados();
      case 'agenda-online': return this.sujoAgenda();
      case 'sala-espera': return this.sujoSala();
      case 'lembretes': return this.lembretes()?.sujo() ?? false;
      case 'lista-espera': return this.listaEspera()?.sujo() ?? false;
      default: return false;
    }
  }
  temAlteracoes() { return this.sujoDaAba(); }

  /** Troca de aba (perguntando se há o que perder). Devolve se trocou. */
  async trocarAba(a: AbaClinica): Promise<boolean> {
    if (a === this.aba()) return true;
    if (this.sujoDaAba() && !await this.dialogo.confirmar(PERGUNTA_SAIR)) return false;
    this.descartarDados();
    this.salvoEm.set(null);
    this.aba.set(a);
    await this.router.navigate([], { queryParams: { aba: a === 'dados' ? null : a }, queryParamsHandling: 'merge', replaceUrl: true });
    return true;
  }

  /** Teclado no menu de seções: setas (dos dois eixos, porque no celular ele vira grade) andam, Home/End vão às pontas (padrão ARIA de tablist). */
  teclaAba(ev: KeyboardEvent, i: number) {
    const n = this.abas.length;
    const alvo = ev.key === 'ArrowRight' || ev.key === 'ArrowDown' ? (i + 1) % n : ev.key === 'ArrowLeft' || ev.key === 'ArrowUp' ? (i - 1 + n) % n
      : ev.key === 'Home' ? 0 : ev.key === 'End' ? n - 1 : -1;
    if (alvo < 0) return;
    ev.preventDefault();
    (document.getElementById(`aba-${this.abas[alvo].id}`) as HTMLElement | null)?.focus();
  }

  private descartarDados() { const o = this.original(); if (o) this.dados.set(o); this.vDados.limpar(); this.vAgenda.limpar(); }
  async pedirDescarte() {
    if (await this.dialogo.confirmar(PERGUNTA_DESCARTAR)) {
      this.descartarDados();
      setTimeout(() => (document.getElementById(`aba-${this.aba()}`) as HTMLElement | null)?.focus());
    }
  }

  acaoDoPasso(s: PassoOnboarding) { return ACOES_PASSO[s.codigo] ?? null; }
  /** A pendência que é campo desta tela: vai à aba, rola e põe o foco no campo. */
  async irAoCampo(campo: string) {
    if (!await this.trocarAba('dados')) return;
    setTimeout(() => {
      const el = document.getElementById(campo) as HTMLElement | null;
      el?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'center' });
      el?.focus({ preventScroll: true });
    }, 50);
  }

  linkPortal(slug: string) { return `${location.origin}/agendar/${slug}`; }
  copiarLink(slug: string) {
    const falhou = () => this.toast.erro('O navegador não deixou copiar. Selecione o endereço e copie.');
    if (!navigator.clipboard) { falhou(); return; }
    navigator.clipboard.writeText(this.linkPortal(slug)).then(() => this.toast.sucesso('Link copiado.'), falhou);
  }
  feitos = computed(() => this.obrigatorios().filter(s => s.feito).length);
  rotuloFusoConhecido(id: string) { return this.fusos.some(f => f.id === id); }
  minutos(m: number) { return m >= 60 && m % 60 === 0 ? `${m / 60} h` : `${m} min`; }

  campo<K extends keyof DadosClinica>(k: K, v: DadosClinica[K]) {
    const d = this.dados();
    if (d) this.dados.set({ ...d, [k]: v });
  }

  salvar() {
    const d = this.dados();
    if (!d || this.salvando()) return;
    if (this.aba() === 'dados' && !this.vDados.conferir() || this.aba() === 'agenda-online' && !this.vAgenda.conferir()) return;
    this.salvando.set(true);
    this.servico.alterar({ nome: d.nome, fusoHorario: d.fusoHorario, telefone: d.telefone, emailContato: d.emailContato, endereco: d.endereco,
      antecedenciaMinimaMinutos: Number(d.antecedenciaMinimaMinutos) || 0,
      portalAtivo: !!d.portalAtivo, portalExigeAprovacao: !!d.portalExigeAprovacao, portalDiasAFrente: Number(d.portalDiasAFrente) || 30,
      travaChamada: !!d.travaChamada })
      .subscribe({
        next: novo => {
          this.dados.set(novo); this.original.set(novo); this.salvando.set(false); this.salvoEm.set(horaAgora());
          this.toast.sucesso(this.aba() === 'agenda-online' ? 'Agenda online salva.' : this.aba() === 'sala-espera' ? 'Sala de espera salva.' : 'Dados da clínica salvos.');
          this.carregarPassos(); this.auth.atualizar().subscribe({ error: () => { } });
        },
        error: e => {
          this.salvando.set(false);
          const msg = erroAo(e, 'salvar os dados da clínica');
          if (/telefone/i.test(msg) && this.aba() === 'dados') {
            this.vDados.recusar('telefone', msg);
            (document.getElementById('ktel') as HTMLElement | null)?.focus();
          } else this.toast.erro(msg);
        }
      });
  }
}
