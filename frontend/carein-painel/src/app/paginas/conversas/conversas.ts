import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { Subscription, merge } from 'rxjs';
import { ConversaServico } from '../../nucleo/servicos/conversa.servico';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AgendaNaConversa, ConversaAberta, ConversaResumo, MensagemDaConversa, ProximaConsulta } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';

export type FiltroConversas = 'todas' | 'nao_lidas' | 'aguardando';
const dia = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/** O rótulo de cada situação de mensagem (a palavra vem do servidor; aqui só o texto da tela). */
export const ROTULO_SITUACAO: Record<string, string> = {
  enviando: 'Enviando…',
  enviada: 'Enviada',
  entregue: 'Entregue',
  lida: 'Lida',
  falhou: 'Não enviada',
  incerta: 'Sem confirmação',
  nao_saiu: 'Não saiu'
};

/** A CAIXA DE CONVERSAS DA RECEPÇÃO (Fase 1, bloco 5).
 *
 *  A mensagem que chega vira conversa do paciente e aparece aqui. Sem CRM: sem responsável, funil
 *  ou "resolver" — o elo com o paciente é da Fase 2.
 *
 *  Quem decide o que dá para mandar é o servidor (`envio`): texto livre, ou o motivo de não poder
 *  (janela de 24h fechada, oficial fora do plano) e os templates aprovados. A tela só desenha.
 *
 *  Ao vivo (Fase 2, bloco 7): o servidor avisa pelo SignalR quando algo muda, e a lista e a conversa
 *  aberta são relidas. Sem polling. */
@Component({
  selector: 'app-conversas',
  imports: [FormsModule, DatePipe, RouterLink, Situacao],
  templateUrl: './conversas.html',
  styleUrl: './conversas.css'
})
export class Conversas implements OnInit, OnDestroy {
  private servico = inject(ConversaServico);
  private consultas = inject(ConsultasServico);
  private toast = inject(ToastServico);
  private rota = inject(ActivatedRoute);
  auth = inject(AuthServico);

  lista = signal<ConversaResumo[]>([]);
  temMais = signal(false);
  pagina = signal(1);
  carregando = signal(true);
  erro = signal('');

  aberta = signal<ConversaAberta | null>(null);
  abertaId = computed(() => this.aberta()?.conversa.id ?? null);
  carregandoConversa = signal(false);

  texto = signal('');
  modeloId = signal<number | null>(null);
  previa = computed(() => this.aberta()?.envio.modelos.find(m => m.id === this.modeloId())?.previa ?? null);
  enviando = signal(false);

  /** A próxima consulta de cada paciente do número (nulo = quem não vê a agenda). */
  agenda = computed(() => this.aberta()?.agenda ?? null);
  confirmando = signal<number | null>(null);

  readonly rotulo = ROTULO_SITUACAO;
  readonly plural = plural;

  /** Filtros nomeados da lista (no que já veio do servidor). */
  filtro = signal<FiltroConversas>('todas');
  naoLidas = computed(() => this.lista().filter(c => c.naoLidas > 0).length);
  aguardando = computed(() => this.lista().filter(c => !!c.aguardandoDesde).length);
  listaFiltrada = computed(() => {
    const f = this.filtro(), l = this.lista();
    return f === 'nao_lidas' ? l.filter(c => c.naoLidas > 0) : f === 'aguardando' ? l.filter(c => !!c.aguardandoDesde) : l;
  });
  resumo = computed(() => [
    this.naoLidas() > 0 ? plural(this.naoLidas(), 'conversa não lida', 'conversas não lidas') : '',
    this.aguardando() > 0 ? `${this.aguardando()} aguardando resposta` : ''
  ].filter(Boolean).join(' · '));
  /** As mensagens agrupadas por dia ("Hoje", "Ontem", "18/12/2026"), no fuso do navegador. */
  dias = computed(() => {
    const grupos: { chave: string; rotulo: string; mensagens: MensagemDaConversa[] }[] = [];
    for (const m of this.aberta()?.mensagens ?? []) {
      const chave = dia(new Date(m.quando));
      let g = grupos[grupos.length - 1];
      if (!g || g.chave !== chave) { g = { chave, rotulo: this.rotuloDia(chave), mensagens: [] }; grupos.push(g); }
      g.mensagens.push(m);
    }
    return grupos;
  });
  private aoVivo = inject(AoVivoServico);
  private inscricao?: Subscription;

  ngOnInit() {
    this.carregarLista();
    // Vindo da ficha do paciente: abre a conversa pedida.
    const id = Number(this.rota.snapshot.queryParamMap.get('id'));
    if (id) this.abrirPorId(id);
    this.inscricao = merge(this.aoVivo.conversas$, this.aoVivo.reconectou$).subscribe(() => this.atualizar());
  }

  ngOnDestroy() {
    this.inscricao?.unsubscribe();
  }

  private atualizar() {
    this.carregarLista(true);
    const id = this.abertaId();
    if (id) this.recarregarAberta(id);
  }

  carregarLista(silencioso = false) {
    if (!silencioso) this.carregando.set(true);
    this.servico.listar(1).subscribe({
      next: p => {
        // A página 1 nova, mais as que já estavam carregadas abaixo dela.
        const vistas = new Set(p.itens.map(i => i.id));
        const resto = this.pagina() > 1 ? this.lista().filter(i => !vistas.has(i.id)).slice(p.itens.length) : [];
        this.lista.set([...p.itens, ...resto]);
        if (this.pagina() === 1) this.temMais.set(p.temMais);
        this.erro.set('');
        this.carregando.set(false);
      },
      error: e => {
        if (!silencioso) this.erro.set(erroAo(e, 'carregar as conversas'));
        this.carregando.set(false);
      }
    });
  }

  carregarMais() {
    const proxima = this.pagina() + 1;
    this.servico.listar(proxima).subscribe({
      next: p => {
        const vistas = new Set(this.lista().map(i => i.id));
        this.lista.set([...this.lista(), ...p.itens.filter(i => !vistas.has(i.id))]);
        this.pagina.set(proxima);
        this.temMais.set(p.temMais);
      },
      error: e => this.toast.erro(erroAo(e, 'carregar mais conversas'))
    });
  }

  private abrirPorId(id: number) {
    this.carregandoConversa.set(true);
    this.servico.abrir(id).subscribe({
      next: a => { this.aberta.set(a); this.carregandoConversa.set(false); },
      error: e => { this.carregandoConversa.set(false); this.toast.erro(erroAo(e, 'abrir a conversa')); }
    });
  }

  abrir(c: ConversaResumo) {
    if (this.abertaId() === c.id) return;
    this.carregandoConversa.set(true);
    this.texto.set('');
    this.modeloId.set(null);
    this.servico.abrir(c.id).subscribe({
      next: a => {
        this.aberta.set(a);
        this.carregandoConversa.set(false);
        if (c.naoLidas > 0) {
          this.servico.marcarLida(c.id).subscribe({
            next: () => this.lista.update(l => l.map(i => i.id === c.id ? { ...i, naoLidas: 0 } : i))
          });
        }
      },
      error: e => {
        this.carregandoConversa.set(false);
        this.toast.erro(erroAo(e, 'abrir a conversa'));
      }
    });
  }

  /** Relê a conversa aberta mantendo as anteriores já carregadas. */
  private recarregarAberta(id: number) {
    this.servico.abrir(id).subscribe({
      next: a => {
        const atual = this.aberta();
        if (!atual || atual.conversa.id !== id) return;
        const novas = new Set(a.mensagens.map(m => m.id));
        const antigas = atual.mensagens.filter(m => !novas.has(m.id) && m.id < (a.mensagens[0]?.id ?? Infinity));
        this.aberta.set({ ...a, mensagens: [...antigas, ...a.mensagens], temAnteriores: antigas.length ? atual.temAnteriores : a.temAnteriores });
      }
    });
  }

  carregarAnteriores() {
    const atual = this.aberta();
    if (!atual || atual.mensagens.length === 0) return;
    this.servico.abrir(atual.conversa.id, atual.mensagens[0].id).subscribe({
      next: a => this.aberta.set({ ...atual, mensagens: [...a.mensagens, ...atual.mensagens], temAnteriores: a.temAnteriores }),
      error: e => this.toast.erro(erroAo(e, 'carregar as mensagens anteriores'))
    });
  }

  enviarTexto() {
    const atual = this.aberta();
    const texto = this.texto().trim();
    if (!atual || !texto || this.enviando()) return;
    this.enviando.set(true);
    this.servico.enviarTexto(atual.conversa.id, texto).subscribe({
      next: r => {
        this.enviando.set(false);
        this.texto.set('');
        this.avisarResultado(r.resultado, r.erro);
        this.recarregarAberta(atual.conversa.id);
        this.carregarLista(true);
      },
      error: e => {
        this.enviando.set(false);
        this.toast.erro(erroAo(e, 'enviar a mensagem'));
        this.recarregarAberta(atual.conversa.id);
      }
    });
  }

  /** Enter envia; Shift+Enter quebra a linha. */
  enter(e: Event) {
    if ((e as KeyboardEvent).shiftKey) return;
    e.preventDefault();
    this.enviarTexto();
  }

  enviarModelo() {
    const atual = this.aberta();
    const id = this.modeloId();
    if (!atual || !id || this.enviando()) return;
    this.enviando.set(true);
    this.servico.enviarModelo(atual.conversa.id, id).subscribe({
      next: r => {
        this.enviando.set(false);
        this.modeloId.set(null);
        this.avisarResultado(r.resultado, r.erro);
        this.recarregarAberta(atual.conversa.id);
        this.carregarLista(true);
      },
      error: e => {
        this.enviando.set(false);
        this.toast.erro(erroAo(e, 'enviar o template'));
      }
    });
  }

  private avisarResultado(resultado: string, erro: string | null) {
    if (resultado === 'falhou') this.toast.erro(erro ?? 'A mensagem não foi enviada.');
    else if (resultado === 'incerta') this.toast.info(erro ?? 'Não deu para confirmar o envio.');
  }

  alternarOptOut() {
    const atual = this.aberta();
    if (!atual) return;
    const ativo = !atual.conversa.optOut;
    this.servico.alterarOptOut(atual.conversa.id, ativo).subscribe({
      next: () => {
        const conversa = { ...atual.conversa, optOut: ativo };
        this.aberta.set({ ...atual, conversa });
        this.lista.update(l => l.map(i => i.id === conversa.id ? { ...i, optOut: ativo } : i));
        this.toast.sucesso(ativo
          ? 'Este número não recebe mais mensagens automáticas.'
          : 'Este número volta a receber mensagens automáticas.');
      },
      error: e => this.toast.erro(erroAo(e, 'alterar as mensagens automáticas'))
    });
  }

  /** Baixa com o token e entrega como arquivo: o navegador não abre nada vindo do paciente. */
  baixar(m: MensagemDaConversa) {
    this.servico.baixarMidia(m.id).subscribe({
      next: blob => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `anexo-${m.id}`;
        a.click();
        setTimeout(() => URL.revokeObjectURL(url), 30_000);
      },
      error: e => this.toast.erro(erroAo(e, 'baixar o anexo'))
    });
  }

  // ---------------------------------------------------------------- a consulta ao lado da conversa
  /** "Hoje às 10:00", "Amanhã às 10:00", "Seg 22/12 às 10:00" (hora local da clínica, vinda da API). */
  quandoConsulta(c: ProximaConsulta) {
    const [d, h] = c.inicio.split('T');
    const [a, m, dd] = d.split('-').map(Number);
    const data = new Date(a, m - 1, dd);
    const hoje = new Date(); hoje.setHours(0, 0, 0, 0);
    const dif = Math.round((data.getTime() - hoje.getTime()) / 86_400_000);
    const dia = dif === 0 ? 'Hoje' : dif === 1 ? 'Amanhã'
      : `${['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'][data.getDay()]} ${String(dd).padStart(2, '0')}/${String(m).padStart(2, '0')}`;
    return `${dia} às ${h}`;
  }

  /** Remarcar abre a consulta na agenda, no dia dela, com o painel aberto. */
  linkRemarcar(c: ProximaConsulta) { return { data: c.inicio.slice(0, 10), consulta: c.id }; }

  confirmar(a: AgendaNaConversa) {
    const c = a.proxima, conversa = this.abertaId();
    if (!c || !conversa || this.confirmando()) return;
    this.confirmando.set(c.id);
    this.consultas.mudarEstado(c.id, 'confirmada', null).subscribe({
      next: () => {
        this.confirmando.set(null);
        this.toast.sucesso(`Consulta de ${a.nome} confirmada.`);
        this.recarregarAberta(conversa);
      },
      error: e => { this.confirmando.set(null); this.toast.erro(erroAo(e, 'confirmar a consulta')); }
    });
  }

  /** Volta à lista (no celular a conversa ocupa a tela). */
  voltar() { this.aberta.set(null); }

  rotuloDia(chave: string) {
    const hoje = new Date(), ontem = new Date(hoje.getFullYear(), hoje.getMonth(), hoje.getDate() - 1);
    if (chave === dia(hoje)) return 'Hoje';
    if (chave === dia(ontem)) return 'Ontem';
    const [a, m, d] = chave.split('-'); return `${d}/${m}/${a}`;
  }
  /** Hora curta na lista: hoje "14:05", ontem "Ontem", antes "16/12". */
  quandoCurto(iso: string) {
    const d = new Date(iso), chave = dia(d), r = this.rotuloDia(chave);
    if (r === 'Hoje') return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
    return r === 'Ontem' ? r : chave.slice(8, 10) + '/' + chave.slice(5, 7);
  }
  iniciais(nome: string) {
    const p = nome.replace(/[()\d-]/g, ' ').split(/\s+/).filter(Boolean);
    return p.length ? ((p[0][0] ?? '') + (p.length > 1 ? p[p.length - 1][0] : '')).toUpperCase() : '#';
  }
  tel(t: string) { const d = t.replace(/\D/g, ''); return `tel:+${d.length <= 11 ? '55' + d : d}`; }

  /** O nome do CADASTRO quando o número é de um paciente só; senão o do perfil do WhatsApp. */
  nome(c: ConversaResumo) {
    const p = c.pacientes ?? [];
    return p.length === 1 ? p[0].nome : (c.nomePerfil || c.telefoneFormatado);
  }

  tamanho(bytes: number | null) {
    if (!bytes) return '';
    return bytes < 1024 * 1024 ? `${Math.ceil(bytes / 1024)} KB` : `${(bytes / 1024 / 1024).toFixed(1).replace('.', ',')} MB`;
  }

  rotuloMidia(tipo: string) {
    return ({ imagem: 'Imagem', audio: 'Áudio', video: 'Vídeo', documento: 'Documento', figurinha: 'Figurinha' } as Record<string, string>)[tipo] ?? 'Anexo';
  }
}
