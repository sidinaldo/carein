import { PrenderFoco } from '../../nucleo/ui/prender-foco';
import { Dialogo, DialogoServico } from '../../nucleo/ui/dialogo';
import { Component, ElementRef, Injector, OnDestroy, OnInit, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { NgTemplateOutlet } from '@angular/common';
import { Subscription, filter, merge, debounceTime } from 'rxjs';
import { HttpClient } from '@angular/common/http';
import { API } from '../../nucleo/api-base';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastPilha } from '../../nucleo/toast/toast';
import { PlanoServico } from '../../nucleo/servicos/plano.servico';
import { LISTA_DE_ATALHOS, teclaDeAtalho } from '../../nucleo/ui/atalhos';
import { IndicaRolagem } from '../../nucleo/ui/indica-rolagem';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';

/** Um item do menu. `curto` é o nome na barra de baixo do celular (cabe numa linha). */
export interface ItemMenu { rota: string; rotulo: string; curto?: string; icone: string; fragmento?: string; contador?: 'conversas' | 'sala'; }
/** Os números do menu: só o que pede ação (nulo = a pessoa não tem o gesto). */
export interface ContadoresMenu { conversas: number | null; sala: number | null; }
export interface GrupoMenu { nome: string; itens: ItemMenu[]; }

/** Desenhos dos itens (traço 24×24). */
const I = {
  inicio: 'M3 11.5 12 4l9 7.5M5.5 10v10h13V10',
  agenda: 'M7 3v3M17 3v3M4 9h16M5 5h14a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1Z',
  sala: 'M5 11V8a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v3M3 11h3v4h12v-4h3v6H3v-6ZM5 17v2M19 17v2',
  conversas: 'M4 5h16v11H9l-5 4V5Z',
  pacientes: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7ZM2.5 20a6.5 6.5 0 0 1 13 0M16 4.5a3.5 3.5 0 0 1 0 6.5M18 14a6 6 0 0 1 3.5 6',
  lista: 'M9 6h11M9 12h11M9 18h11M4.5 6h.01M4.5 12h.01M4.5 18h.01',
  cadastros: 'M5 4h14v16H5zM9 9h6M9 13h6M9 17h3',
  grade: 'M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z',
  equipe: 'M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8ZM4 21a8 8 0 0 1 16 0',
  clinica: 'M4 21V8l8-5 8 5v13M9 21v-5h6v5M12 8v4M10 10h4',
  conexao: 'M8 3h8a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1ZM11 18h2',
  modelos: 'M6 3h9l4 4v14H6zM14 3v5h5M9 13h7M9 17h5',
  plano: 'M3 6h18v12H3zM3 10h18M7 15h4',
  acessos: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18ZM12 7v5l3.5 2',
  lgpd: 'M12 3 4 6v6c0 4.5 3.4 8 8 9 4.6-1 8-4.5 8-9V6l-8-3Z'
};

/** A casca do painel. Menu agrupado (Dia, Pacientes, Gestão, WhatsApp, Conta), cada item só para
 *  quem tem o gesto. No computador, menu lateral; no celular, barra de baixo com o Dia e "Menu"
 *  abrindo a gaveta com o resto. */
@Component({
  selector: 'app-shell',
  host: { '(document:keydown)': 'atalho($event)' },
  imports: [PrenderFoco, RouterOutlet, RouterLink, RouterLinkActive, NgTemplateOutlet, ToastPilha, FecharComEscape, Dialogo, IndicaRolagem],
  templateUrl: './shell.html',
  styleUrl: './shell.css'
})
export class Shell implements OnInit, OnDestroy {
  auth = inject(AuthServico);
  conexoes = inject(ConexaoServico);
  aoVivo = inject(AoVivoServico);
  private plano = inject(PlanoServico);
  private dialogo = inject(DialogoServico);
  private router = inject(Router);
  private injector = inject(Injector);
  /** Faixa do plano (só para o dono): piloto acabando, vencido ou em atraso. O texto é do servidor. */
  avisoPlano = signal<{ texto: string; ruim: boolean } | null>(null);
  gavetaAberta = signal(false);
  private botaoMenu = viewChild<ElementRef<HTMLButtonElement>>('botaoMenu');
  private gaveta = viewChild<ElementRef<HTMLElement>>('gaveta');
  private navegacao?: Subscription;
  private http = inject(HttpClient);
  contadores = signal<ContadoresMenu>({ conversas: null, sala: null });
  private vivo?: Subscription;
  private relogioContadores?: ReturnType<typeof setInterval>;
  /** O número de um item (0 ou sem gesto = nada aparece). */
  contador(i: ItemMenu): number { return i.contador ? this.contadores()[i.contador] ?? 0 : 0; }
  /** A última leitura dos contadores falhou: o número mostrado (ou a falta dele) pode não valer mais. */
  contadoresDesatualizados = signal(false);
  rotuloContador(i: ItemMenu): string {
    if (this.contadoresDesatualizados()) {
      const o = i.contador === 'conversas' ? 'quantas conversas aguardam resposta' : 'quantos pacientes estão na sala';
      return this.contador(i) > 0 ? `${this.contador(i)}, número sem atualizar: não foi possível ver ${o}` : `Não foi possível ver ${o}`;
    }
    const n = this.contador(i);
    return i.contador === 'conversas' ? `${n} ${n === 1 ? 'conversa aguardando resposta' : 'conversas aguardando resposta'}`
      : `${n} ${n === 1 ? 'paciente na sala esperando' : 'pacientes na sala esperando'}`;
  }
  private lerContadores() {
    this.http.get<ContadoresMenu>(`${API}/menu/contadores`).subscribe({
      next: c => { this.contadores.set(c); this.contadoresDesatualizados.set(false); },
      error: () => this.contadoresDesatualizados.set(true)
    });
  }
  readonly icones = I;
  // ---------------------------------------------------------------- atalhos de teclado
  readonly listaDeAtalhos = LISTA_DE_ATALHOS;
  ajudaAtalhos = signal(false);
  atalho(ev: KeyboardEvent) {
    const t = teclaDeAtalho(ev);
    if (!t) return;
    if (t === '?') { ev.preventDefault(); this.ajudaAtalhos.update(v => !v); return; }
    if (t === '/') {
      ev.preventDefault();
      const campo = [...document.querySelectorAll<HTMLInputElement>('.conteudo input[type=search]')].find(c => c.offsetParent !== null);
      if (campo) { campo.focus(); campo.select(); return; }
      if (this.auth.pode('ver_pacientes'))
        this.router.navigate(['/pacientes']).then(() => setTimeout(() => document.getElementById('busca-paciente')?.focus(), 50));
      return;
    }
    if (t === 'm' && this.auth.pode('agendar')) {
      // Com um painel aberto (marcação, consulta, ficha), M não troca de tela por baixo dele.
      if (document.querySelector('.painel-lateral')) return;
      ev.preventDefault();
      this.router.navigate(['/agenda'], { queryParams: { marcar: 1 } });
    }
  }

  /** Ativo pelo caminho (a aba da Clínica vai em ?aba= e não muda o item ativo). */
  readonly exato = { paths: 'exact', fragment: 'ignored', queryParams: 'ignored', matrixParams: 'ignored' } as const;

  grupos = computed<GrupoMenu[]>(() => {
    const a = this.auth, pode = (g: Parameters<AuthServico['pode']>[0]) => a.pode(g);
    a.usuario(); // relê quando a sessão muda
    const ou = (c: boolean, i: ItemMenu) => (c ? [i] : []);
    const grupos: GrupoMenu[] = [
      { nome: 'Dia', itens: [
        { rota: '/inicio', rotulo: 'Início', icone: I.inicio },
        ...ou(pode('ver_agenda'), { rota: '/agenda', rotulo: 'Agenda', icone: I.agenda }),
        ...ou(pode('ver_agenda'), { rota: '/sala-de-espera', rotulo: 'Sala de espera', curto: 'Sala', icone: I.sala, contador: 'sala' }),
        ...ou(a.atende(), { rota: '/conversas', rotulo: 'Conversas', icone: I.conversas, contador: 'conversas' })
      ] },
      { nome: 'Pacientes', itens: [
        ...ou(pode('ver_pacientes'), { rota: '/pacientes', rotulo: 'Pacientes', icone: I.pacientes }),
        ...ou(pode('agendar'), { rota: '/lista-espera', rotulo: 'Lista de espera', icone: I.lista })
      ] },
      { nome: 'Gestão', itens: [
        ...ou(pode('gerenciar_cadastros'), { rota: '/cadastros', rotulo: 'Cadastros', icone: I.cadastros }),
        ...ou(pode('gerenciar_grade'), { rota: '/grade', rotulo: 'Grade', icone: I.grade }),
        ...ou(pode('gerenciar_equipe'), { rota: '/equipe', rotulo: 'Equipe', icone: I.equipe }),
        ...ou(pode('configurar_clinica'), { rota: '/clinica', rotulo: 'Clínica', icone: I.clinica })
      ] },
      { nome: 'WhatsApp', itens: [
        ...ou(pode('gerenciar_conexoes'), { rota: '/conexoes', rotulo: 'Conexão', icone: I.conexao }),
        ...ou(pode('gerenciar_modelos') && this.conexoes.templatesVisiveis(), { rota: '/modelos', rotulo: 'Modelos', icone: I.modelos })
      ] },
      { nome: 'Conta', itens: [
        ...ou(pode('configurar_clinica'), { rota: '/plano', rotulo: 'Plano', icone: I.plano }),
        ...ou(pode('ver_trilha'), { rota: '/acessos', rotulo: 'Acessos', icone: I.acessos }),
        ...ou(pode('ver_pacientes'), { rota: '/privacidade-lgpd', rotulo: 'LGPD', icone: I.lgpd })
      ] }
    ];
    return grupos.filter(g => g.itens.length);
  });
  /** Barra de baixo do celular: os itens do Dia (até quatro) e "Menu". */
  barraDeBaixo = computed(() => (this.grupos().find(g => g.nome === 'Dia')?.itens ?? []).slice(0, 4));

  ngOnInit() {
    // Confere a sessão (e o estado do oficial, que o operador muda sem novo login) e, para o dono,
    // se o item Modelos existe. Falhas aqui não derrubam o menu.
    this.auth.atualizar().subscribe({ error: () => { } });
    if (this.auth.pode('gerenciar_conexoes') || this.auth.pode('gerenciar_modelos')) this.conexoes.listar().subscribe({ error: () => { } });
    // Agenda e conversas ao vivo para quem tem uma das duas.
    if (this.auth.pode('ver_agenda') || this.auth.pode('atender_conversas')) {
      this.aoVivo.iniciar();
      // Contadores do menu: na entrada, a cada aviso ao vivo (agrupado) e a cada minuto.
      this.lerContadores();
      this.vivo = merge(this.aoVivo.agenda$, this.aoVivo.conversas$, this.aoVivo.reconectou$).pipe(debounceTime(800)).subscribe(() => this.lerContadores());
      this.relogioContadores = setInterval(() => this.lerContadores(), 60_000);
    }
    if (this.auth.pode('configurar_clinica'))
      this.plano.obter().subscribe({
        next: p => this.avisoPlano.set(p.resumo.avisar && p.aviso
          ? { texto: p.aviso, ruim: !p.resumo.enviaAutomatico || p.resumo.estado === 'em_atraso' } : null),
        error: () => { }
      });
    this.navegacao = this.router.events.pipe(filter(e => e instanceof NavigationEnd)).subscribe(() => { this.fecharGaveta(false); this.verOrigem(); });
    this.verOrigem();
  }

  ngOnDestroy() { this.dialogo.responder(false); this.aoVivo.parar(); this.navegacao?.unsubscribe(); this.vivo?.unsubscribe(); clearInterval(this.relogioContadores); }

  /** A tela aberta a partir da implantação (?de=implantacao): o caminho de volta fica à mão enquanto se
   *  está nela, mesmo que ela troque os próprios parâmetros (abas, dia da agenda). */
  daImplantacao = signal<string | null>(null);
  private verOrigem() {
    const u = this.router.parseUrl(this.router.url), caminho = this.router.url.split(/[?#]/)[0];
    if (u.queryParams['de'] === 'implantacao') this.daImplantacao.set(caminho);
    else if (this.daImplantacao() !== caminho) this.daImplantacao.set(null);
  }

  abrirGaveta() {
    this.gavetaAberta.set(true);
    // o foco entra na gaveta (no item da página atual, se houver) depois que ela aparece
    afterNextRender(() => {
      const g = this.gaveta()?.nativeElement;
      (g?.querySelector<HTMLElement>('a.ativo') ?? g?.querySelector<HTMLElement>('a'))?.focus();
    }, { injector: this.injector });
  }
  fecharGaveta(devolverFoco = true) {
    if (!this.gavetaAberta()) return;
    this.gavetaAberta.set(false);
    if (devolverFoco) afterNextRender(() => this.botaoMenu()?.nativeElement.focus(), { injector: this.injector });
  }
}
