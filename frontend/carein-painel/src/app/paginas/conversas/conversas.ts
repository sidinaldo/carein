import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe, NgTemplateOutlet } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { Subscription, merge } from 'rxjs';
import { ConversaServico } from '../../nucleo/servicos/conversa.servico';
import { ConsultasServico } from '../../nucleo/servicos/consultas.servico';
import { PacientesServico } from '../../nucleo/servicos/pacientes.servico';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AgendaNaConversa, ConsultaDoPaciente, ConversaAberta, ConversaResumo, MensagemDaConversa, PacienteDetalhe, ProximaConsulta } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';

export type FiltroConversas = 'todas' | 'nao_lidas' | 'aguardando';
const dia = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const CHAVE_RASCUNHOS = 'carein.rascunhos';
const lerRascunhos = (): Record<number, string> => { try { return JSON.parse(sessionStorage.getItem(CHAVE_RASCUNHOS) ?? '{}'); } catch { return {}; } };
const gravarRascunhos = (r: Record<number, string>) => {
  try { if (Object.keys(r).length) sessionStorage.setItem(CHAVE_RASCUNHOS, JSON.stringify(r)); else sessionStorage.removeItem(CHAVE_RASCUNHOS); } catch { }
};
const agoraLocal = () => { const d = new Date(); return `${dia(d)}T${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`; };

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
  imports: [FormsModule, DatePipe, NgTemplateOutlet, RouterLink, Situacao, FecharComEscape],
  templateUrl: './conversas.html',
  styleUrl: './conversas.css'
})
export class Conversas implements OnInit, OnDestroy {
  private servico = inject(ConversaServico);
  private consultas = inject(ConsultasServico);
  private pacientes = inject(PacientesServico);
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
  /** Guarda o texto da conversa aberta (vazio apaga). */
  guardarRascunho() {
    const id = this.abertaId();
    if (id == null) return;
    const r = lerRascunhos(), t = this.texto();
    if (t.trim()) r[id] = t; else delete r[id];
    gravarRascunhos(r);
  }
  private apagarRascunho(id: number) { const r = lerRascunhos(); delete r[id]; gravarRascunhos(r); }
  /** Janela de 24 h do oficial: aviso antes de fechar (o servidor manda os instantes, a tela conta). */
  avisoJanela = computed(() => {
    const j = this.aberta()?.envio.janela;
    if (!j?.bloqueia || !j.fechaEm || !this.aberta()?.envio.textoLivre) return null;
    const fecha = new Date(j.fechaEm).getTime(), agora = this.agora();
    if (fecha <= agora) return null;
    const aviso = j.avisoEm ? new Date(j.avisoEm).getTime() : fecha - 2 * 3_600_000;
    if (agora < aviso) return null;
    const min = Math.ceil((fecha - agora) / 60_000);
    const falta = min < 60 ? `${min} min` : `${Math.floor(min / 60)} h${min % 60 ? ' ' + String(min % 60).padStart(2, '0') : ''}`;
    const hora = new Date(fecha).toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
    return `A janela de 24 h do WhatsApp oficial fecha às ${hora} (em ${falta}). Depois disso, só dá para mandar modelo aprovado.`;
  });
  carregandoConversa = signal(false);

  texto = signal('');
  modeloId = signal<number | null>(null);
  previa = computed(() => this.aberta()?.envio.modelos.find(m => m.id === this.modeloId())?.previa ?? null);
  enviando = signal(false);

  /** A próxima consulta de cada paciente do número (nulo = quem não vê a agenda). */
  agenda = computed(() => this.aberta()?.agenda ?? null);
  confirmando = signal<number | null>(null);

  /** A ficha rápida do paciente, num painel SOBRE a conversa: fechar volta ao mesmo ponto, com o
   *  rascunho da resposta intacto. Só cadastro e agenda; nada clínico. */
  ficha = signal<PacienteDetalhe | null>(null);
  fichaId = signal<number | null>(null);
  fichaErro = signal('');
  private abriuFicha: HTMLElement | null = null;
  /** A agenda (próxima consulta e ações) do paciente da ficha, a mesma da faixa. */
  agendaDaFicha = computed(() => this.agenda()?.find(a => a.pacienteId === this.fichaId()) ?? null);
  /** As últimas consultas que já passaram (as 5 mais recentes) e quantas faltas há entre as que vieram. */
  passadasDaFicha = computed(() => {
    const agora = agoraLocal(), proxima = this.agendaDaFicha()?.proxima?.id;
    // A consulta de agora (na sala, em atendimento) é a "próxima", não uma das últimas. A remarcada
    // não aconteceu: virou outra consulta, que já está na lista.
    return (this.ficha()?.consultas ?? []).filter(c => c.inicio < agora && c.id !== proxima && c.estado !== 'remarcada').sort((a, b) => b.inicio.localeCompare(a.inicio));
  });
  ultimasDaFicha = computed(() => this.passadasDaFicha().slice(0, 5));
  faltasDaFicha = computed(() => this.passadasDaFicha().filter(c => c.estado === 'faltou').length);
  /** "3 faltas nas últimas 10 consultas. As 5 mais recentes:" */
  resumoFaltas = computed(() => {
    const n = this.passadasDaFicha().length, f = this.faltasDaFicha(), mostradas = this.ultimasDaFicha().length;
    const faltas = f > 0 ? plural(f, 'falta', 'faltas') : 'Nenhuma falta';
    const base = `${faltas} ${n === 1 ? 'na última consulta' : `nas últimas ${n} consultas`}`;
    return n > mostradas ? `${base}. As ${mostradas} mais recentes:` : `${base}.`;
  });

  /** O anexo escolhido, ANTES de enviar: a prévia, a legenda e o erro explicado. */
  anexo = signal<{ arquivo: File; tipo: 'foto' | 'pdf' | 'audio'; url: string | null } | null>(null);
  legenda = signal('');
  erroAnexo = signal('');
  regraAnexo = computed(() => this.aberta()?.envio.anexo ?? null);
  /** "Foto (JPG ou PNG) até 5 MB, PDF ou áudio até 16 MB." */
  dicaAnexo = computed(() => {
    const r = this.regraAnexo();
    if (!r) return '';
    const total = this.tamanho(r.limiteBytes);
    return r.limiteFotoBytes
      ? `Foto (JPG ou PNG) até ${this.tamanho(r.limiteFotoBytes)}; PDF ou áudio até ${total}.`
      : `Foto (JPG ou PNG), PDF ou áudio, até ${total}.`;
  });

  readonly rotulo = ROTULO_SITUACAO;
  readonly plural = plural;

  /** Filtros nomeados da lista (no que já veio do servidor). */
  filtro = signal<FiltroConversas>('todas');
  /** Busca no servidor (nome do perfil, nome do paciente com o número ou pedaço do telefone). */
  busca = signal('');
  private esperaBusca?: ReturnType<typeof setTimeout>;
  /** Da clínica inteira, não só da página: quantas esperam resposta e qual espera há mais tempo. */
  totalAguardando = signal(0);
  maisAntigaId = signal<number | null>(null);
  maisAntiga = computed(() => this.lista().find(c => c.id === this.maisAntigaId()) ?? null);
  /** Relógio da tela: o "aguardando há X" anda sozinho. */
  agora = signal(Date.now());
  private relogio?: ReturnType<typeof setInterval>;
  private abriuSozinha = false;
  private abrirSeUnica = false;
  naoLidas = computed(() => this.lista().filter(c => c.naoLidas > 0).length);
  aguardando = computed(() => Math.max(this.totalAguardando(), this.lista().filter(c => !!c.aguardandoDesde).length));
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
    // Vindo da ficha do paciente: abre a conversa pedida (e não a que espera há mais tempo).
    const id = Number(this.rota.snapshot.queryParamMap.get('id'));
    if (id) { this.abriuSozinha = true; this.abrirPorId(id); }
    // Vindo da lista de espera (WhatsApp do paciente): já busca pelo telefone e abre se for uma só.
    const busca = this.rota.snapshot.queryParamMap.get('busca');
    if (busca) { this.busca.set(busca); this.abrirSeUnica = true; this.abriuSozinha = true; }
    this.carregarLista();
    this.relogio = setInterval(() => this.agora.set(Date.now()), 30_000);
    this.inscricao = merge(this.aoVivo.conversas$, this.aoVivo.reconectou$).subscribe(() => this.atualizar());
  }

  ngOnDestroy() {
    this.inscricao?.unsubscribe();
    clearInterval(this.relogio);
    clearTimeout(this.esperaBusca);
    this.tirarAnexo();
  }

  private atualizar() {
    this.carregarLista(true);
    const id = this.abertaId();
    if (id) this.recarregarAberta(id);
  }

  /** Digitou na busca: espera parar de digitar e relê a lista do começo. */
  buscar(termo: string) {
    this.busca.set(termo);
    clearTimeout(this.esperaBusca);
    this.esperaBusca = setTimeout(() => { this.pagina.set(1); this.carregarLista(); }, 300);
  }

  limparBusca() { this.buscar(''); clearTimeout(this.esperaBusca); this.pagina.set(1); this.carregarLista(); }

  carregarLista(silencioso = false) {
    if (!silencioso) this.carregando.set(true);
    this.agora.set(Date.now());
    this.servico.listar(1, this.busca()).subscribe({
      next: p => {
        this.totalAguardando.set(p.aguardando ?? 0);
        this.maisAntigaId.set(p.aguardandoMaisAntiga ?? null);
        this.abrirAMaisAntiga(p.aguardandoMaisAntiga ?? null, p.itens);
        if (this.abrirSeUnica) { this.abrirSeUnica = false; if (p.itens.length === 1) this.abrir(p.itens[0]); }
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
    this.servico.listar(proxima, this.busca()).subscribe({
      next: p => {
        const vistas = new Set(this.lista().map(i => i.id));
        this.lista.set([...this.lista(), ...p.itens.filter(i => !vistas.has(i.id))]);
        this.pagina.set(proxima);
        this.temMais.set(p.temMais);
      },
      error: e => this.toast.erro(erroAo(e, 'carregar mais conversas'))
    });
  }

  /** Ao chegar na tela (no computador, sem conversa pedida), abre a que espera resposta há mais tempo:
   * é a próxima a responder. No celular a lista vem primeiro, sem pular para dentro da conversa. */
  private abrirAMaisAntiga(id: number | null, itens: ConversaResumo[]) {
    if (this.abriuSozinha) return;
    this.abriuSozinha = true;
    if (!id || this.aberta() || !matchMedia('(min-width: 861px)').matches) return;
    const c = itens.find(i => i.id === id);
    if (c) this.abrir(c); else this.abrirPorId(id);
  }

  /** Botão do painel inicial: a que espera há mais tempo. */
  abrirMaisAntiga() {
    const id = this.maisAntigaId();
    if (!id) return;
    const c = this.lista().find(i => i.id === id);
    if (c) this.abrir(c); else this.abrirPorId(id);
  }

  /** "Aguardando há 25 min" / "há 2 h" / "há 3 dias", a partir de quando o paciente escreveu sem resposta. */
  aguardandoHa(desde: string | null): string {
    if (!desde) return '';
    const min = Math.max(0, Math.floor((this.agora() - new Date(desde).getTime()) / 60_000));
    if (min < 1) return 'Aguardando agora';
    if (min < 60) return `Aguardando há ${min} min`;
    const h = Math.floor(min / 60);
    if (h < 24) return `Aguardando há ${h} h`;
    return `Aguardando há ${plural(Math.floor(h / 24), 'dia', 'dias')}`;
  }

  /** Esperando há 30 min ou mais: o aviso sobe de tom. */
  esperaLonga(desde: string | null) { return !!desde && this.agora() - new Date(desde).getTime() >= 30 * 60_000; }

  private abrirPorId(id: number) {
    this.carregandoConversa.set(true);
    this.servico.abrir(id).subscribe({
      next: a => { this.aberta.set(a); this.carregandoConversa.set(false); },
      error: e => { this.carregandoConversa.set(false); this.toast.erro(erroAo(e, 'abrir a conversa')); }
    });
  }

  abrir(c: ConversaResumo) {
    if (this.abertaId() === c.id) return;
    this.fecharFicha();
    this.tirarAnexo();
    this.carregandoConversa.set(true);
    // O rascunho fica guardado por conversa (nesta aba): trocar de conversa ou de tela não apaga.
    this.guardarRascunho();
    this.texto.set(lerRascunhos()[c.id] ?? '');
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
        this.apagarRascunho(atual.conversa.id);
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

  // ---------------------------------------------------------------- anexo
  /** Confere o que dá para conferir no navegador (tipo e tamanho), com a frase do motivo. A API
   *  confere de novo, pelo CONTEÚDO, e é ela quem decide. */
  escolherAnexo(ev: Event) {
    const input = ev.target as HTMLInputElement;
    const arquivo = input.files?.[0];
    input.value = '';
    const r = this.regraAnexo();
    if (!arquivo || !r) return;
    this.tirarAnexo();
    const mime = arquivo.type || (/\.pdf$/i.test(arquivo.name) ? 'application/pdf' : '');
    const tipo = mime.startsWith('image/') ? 'foto' : mime === 'application/pdf' ? 'pdf' : mime.startsWith('audio/') ? 'audio' : null;
    if (!tipo || (mime && !r.aceitos.includes(mime) && !(tipo === 'audio' && mime === 'audio/x-m4a'))) {
      this.erroAnexo.set(`"${arquivo.name}" não sai pela conversa. Dá para enviar foto (JPG ou PNG), PDF ou áudio (MP3, M4A, OGG).`);
      return;
    }
    const limite = tipo === 'foto' && r.limiteFotoBytes ? r.limiteFotoBytes : r.limiteBytes;
    if (arquivo.size > limite) {
      this.erroAnexo.set(tipo === 'foto' && r.limiteFotoBytes
        ? `A foto tem ${this.tamanho(arquivo.size)}. Por este número, foto vai até ${this.tamanho(limite)}: diminua a foto ou mande como PDF.`
        : `O arquivo tem ${this.tamanho(arquivo.size)}, acima do limite de ${this.tamanho(limite)} do WhatsApp.`);
      return;
    }
    if (arquivo.size === 0) { this.erroAnexo.set('O arquivo está vazio.'); return; }
    this.anexo.set({ arquivo, tipo, url: tipo === 'pdf' ? null : URL.createObjectURL(arquivo) });
  }

  tirarAnexo() {
    const a = this.anexo();
    if (a?.url) URL.revokeObjectURL(a.url);
    this.anexo.set(null);
    this.legenda.set('');
    this.erroAnexo.set('');
  }

  enviarAnexo() {
    const atual = this.aberta(), a = this.anexo();
    if (!atual || !a || this.enviando()) return;
    this.enviando.set(true);
    this.servico.enviarAnexo(atual.conversa.id, a.arquivo, a.tipo === 'audio' ? '' : this.legenda()).subscribe({
      next: r => {
        this.enviando.set(false);
        this.tirarAnexo();
        this.avisarResultado(r.resultado, r.erro);
        this.recarregarAberta(atual.conversa.id);
        this.carregarLista(true);
      },
      error: e => {
        this.enviando.set(false);
        // O anexo fica escolhido: a recepção lê o motivo e decide (trocar, diminuir, tirar).
        this.erroAnexo.set(erroAo(e, 'enviar o anexo'));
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

  // ---------------------------------------------------------------- ficha rápida
  abrirFicha(pacienteId: number, ev?: Event) {
    this.abriuFicha = (ev?.currentTarget as HTMLElement | null) ?? (document.activeElement as HTMLElement | null);
    this.fichaId.set(pacienteId);
    this.ficha.set(null);
    this.fichaErro.set('');
    this.pacientes.obter(pacienteId).subscribe({
      next: d => {
        if (this.fichaId() !== pacienteId) return;
        this.ficha.set(d);
        // O foco entra no painel (no título), para quem usa teclado ou leitor de tela.
        setTimeout(() => document.getElementById('ficha-titulo')?.focus());
      },
      error: e => { if (this.fichaId() === pacienteId) this.fichaErro.set(erroAo(e, 'abrir a ficha')); }
    });
  }

  fecharFicha() {
    this.fichaId.set(null);
    this.ficha.set(null);
    const voltar = this.abriuFicha;
    this.abriuFicha = null;
    if (voltar?.isConnected) setTimeout(() => voltar.focus());
  }

  /** "Seg 15/12/2026 às 09:30" para a lista da ficha. */
  quandoPassada(c: ConsultaDoPaciente) {
    const [d, h] = c.inicio.split('T');
    const [a, m, dd] = d.split('-').map(Number);
    return `${['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'][new Date(a, m - 1, dd).getDay()]} ${String(dd).padStart(2, '0')}/${String(m).padStart(2, '0')}/${a} às ${h}`;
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
    return bytes < 1024 * 1024 ? `${Math.ceil(bytes / 1024)} KB` : `${(bytes / 1024 / 1024).toFixed(1).replace(/\.0$/, '').replace('.', ',')} MB`;
  }

  rotuloMidia(tipo: string) {
    return ({ imagem: 'Imagem', audio: 'Áudio', video: 'Vídeo', documento: 'Documento', figurinha: 'Figurinha' } as Record<string, string>)[tipo] ?? 'Anexo';
  }
}
