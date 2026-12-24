import { PrenderFoco } from '../../nucleo/ui/prender-foco';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { API } from '../../nucleo/api-base';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { CadastroMetaServico } from '../../nucleo/meta/cadastro-meta';
import {
  CadastroMeta, CanalWhatsapp, Conexao as ConexaoModel, Conexoes, EventoConexao, NovaConexao, QrCode,
  TesteConexao
} from '../../nucleo/modelos';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { erroAo } from '../../nucleo/erros';
import { FecharComEscape } from '../../nucleo/ui/fechar-com-escape';
import { Situacao } from '../../nucleo/ui/situacao';
import { avisoTelefone, telefoneBr } from '../../nucleo/ui/texto';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { DialogoServico } from '../../nucleo/ui/dialogo';

/** OS NÚMEROS DE WHATSAPP DA CLÍNICA (Fase 1, bloco 4).
 *
 *  Tela reaproveitada do painel do Nexora, só com o fluxo de conexão: criar, mostrar o QR,
 *  acompanhar o status, reconectar, desconectar e apagar; conectar com a Meta (cadastro
 *  incorporado, com ou sem o app do celular) e o modo avançado com as credenciais da clínica.
 *  O que era CRM (atendente, menu de triagem, canal padrão, limite do plano) ficou de fora.
 *
 *  Quem decide é o servidor: se o oficial é oferecido (`oficialLiberado`, a chave do operador),
 *  se o botão da Meta existe (`cadastroMeta`), se um número pode ser apagado (`podeRemover`), se o
 *  número oficial só recebe (`soRecebe`) e se a tela de templates existe (`templatesVisiveis`).
 *  A tela só desenha.
 *
 *  O polling de status existe só enquanto o QR de UMA conexão está na frente da pessoa: é assim
 *  que a tela descobre que o pareamento deu certo. */
@Component({
  selector: 'app-conexao',
  imports: [PrenderFoco, FormsModule, DatePipe, RouterLink, Situacao, FecharComEscape, TrazerParaVista, VALIDACAO],
  templateUrl: './conexao.html',
  styleUrl: './conexao.css'
})
export class Conexao implements OnInit, OnDestroy {
  private servico = inject(ConexaoServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);
  /** A janela da Meta do botão "Conectar com a Meta". */
  readonly meta = inject(CadastroMetaServico);

  lista = signal<ConexaoModel[]>([]);
  carregando = signal(true);
  erro = signal('');

  /** A chave do operador. Falsa: número novo só pelo QR Code. */
  oficialLiberado = signal(false);
  templatesVisiveis = signal(false);
  /** A frase do servidor quando há número oficial que só recebe. */
  avisoOficial = signal<string | null>(null);
  /** O teto vem do servidor: a tela não recalcula, só desenha. */
  limite = signal(0);
  emUso = signal(0);
  podeAdicionar = signal(false);
  /** O ambiente sem Evolution: estado explicado no topo, nunca erro. */
  qrConfigurado = signal(true);
  /** O que o botão da Meta precisa. Nulo = o CareIn não tem o app da Meta configurado. */
  cadastroMeta = signal<CadastroMeta | null>(null);

  /** A conexão com o painel aberto. Uma por vez: duas áreas de QR levariam a escanear a errada. */
  abertaId = signal<number | null>(null);
  aberta = computed<ConexaoModel | null>(() => this.lista().find(c => c.id === this.abertaId()) ?? null);

  eventos = signal<EventoConexao[] | null>(null);
  qr = signal<QrCode | null>(null);
  /** Estado cru do provedor para a conexão aberta. `offline` = o serviço de WhatsApp não respondeu. */
  estado = signal('');
  conectado = signal(false);
  gerandoQr = signal(false);
  numeroPareamento = signal('');
  modoPareamento = signal(false);

  // ---- novo número
  fNome = signal('');
  fCanal = signal<CanalWhatsapp>('evolution');
  fPhoneNumberId = signal('');
  fWabaId = signal('');
  fToken = signal('');
  fAppSecret = signal('');
  /** O aviso do oficial é CONFIRMADO, e não só mostrado: o número sai do aplicativo do celular e o
   *  histórico do aparelho não vem junto. */
  fCiente = signal(false);
  /** Número do app WhatsApp Business do celular (coexistência) em vez de um número novo. */
  fCoexistencia = signal(false);
  criando = signal(false);
  erroNovo = signal('');
  modoAvancado = signal(false);

  /** O que falta no "Novo número", na ordem da tela. Cada jeito de conectar pede coisas diferentes. */
  vNovo = new Validacao<'nome' | 'pnid' | 'waba' | 'token' | 'segredo' | 'ciente' | 'meta'>(() => {
    const oficial = this.fCanal() === 'cloud_api', pelaMeta = oficial && this.cadastroMeta() !== null && !this.modoAvancado(), chaves = oficial && !pelaMeta;
    const id = (v: string, falta: string) => !chaves ? '' : !v.trim() ? falta : /^\d+$/.test(v.trim()) ? '' : 'Use só os números, como aparecem no painel da Meta.';
    return {
      nome: this.fNome().trim().length >= 2 ? '' : 'Dê um nome ao número, com pelo menos 2 letras. Ex.: Recepção.',
      pnid: id(this.fPhoneNumberId(), 'Informe a identificação do número (Phone Number ID).'),
      waba: id(this.fWabaId(), 'Informe a conta do WhatsApp Business (WABA ID).'),
      token: chaves && !this.fToken().trim() ? 'Cole a chave de acesso do app da Meta.' : '',
      segredo: chaves && !this.fAppSecret().trim() ? 'Cole a chave secreta do app da Meta.' : '',
      ciente: oficial && !this.fCiente() ? 'Marque que entendeu o aviso acima.' : '',
      meta: !pelaMeta ? '' : this.cadastroMeta()?.podeConectar !== true ? 'A conexão pela Meta ainda não está disponível.'
        : this.meta.pronto() ? '' : this.meta.falhou() ? 'A janela da Meta não carregou. Libere este site no bloqueador de anúncios.' : 'Aguarde a janela da Meta carregar.'
    };
  });
  vNome = new Validacao<'nome'>(() => ({ nome: this.eNome().trim().length >= 2 ? '' : 'Dê um nome com pelo menos 2 letras. Ex.: Recepção.' }));
  vPar = new Validacao<'numero'>(() => ({ numero: this.numeroPareamento().trim() ? avisoTelefone(this.numeroPareamento()) : 'Digite o número do celular com DDD.' }));

  // ---- oficial aberto
  teste = signal<TesteConexao | null>(null);
  testando = signal(false);
  reconectando = signal(false);
  cToken = signal('');
  cAppSecret = signal('');
  /** Onde a Meta entrega as mensagens: é esta URL que a clínica cadastra no app dela (modo avançado). */
  readonly urlWebhook = `${API}/webhook/meta`;

  editandoId = signal<number | null>(null);
  eNome = signal('');
  /** A conexão cuja remoção está sendo confirmada. */
  removendo = signal<ConexaoModel | null>(null);
  /** Chegou aqui vindo de /modelos sem número oficial: a tela explica em vez de só trocar de página. */
  semModelos = signal(inject(ActivatedRoute).snapshot.queryParamMap.get('sem') === 'modelos');

  private timer: ReturnType<typeof setInterval> | null = null;
  private destruido = false;

  /** Mostra a lista do banco (rápida) e pede UMA conferência ao servidor, que pergunta ao provedor
   *  e corrige o status gravado. Uma vez, e não em polling. */
  ngOnInit() { this.carregar(true); }

  ngOnDestroy() {
    this.destruido = true;
    this.pararPolling();
  }

  // ---------------------------------------------------------------- lista
  carregar(conferir = false) {
    this.servico.listar().subscribe({
      next: r => {
        this.aplicar(r);
        if (conferir) this.servico.conferir().subscribe({ next: c => this.aplicarEAlinhar(c), error: () => { } });
      },
      error: e => {
        this.erro.set(erroAo(e, 'carregar os números'));
        this.carregando.set(false);
      }
    });
  }

  private aplicarEAlinhar(r: Conexoes) {
    this.aplicar(r);
    const a = this.aberta();
    if (a && !this.qr()) this.conectado.set(a.status === 'conectado');
  }

  private aplicar(r: Conexoes) {
    this.lista.set(r.itens);
    this.oficialLiberado.set(r.oficialLiberado);
    this.templatesVisiveis.set(r.templatesVisiveis);
    this.avisoOficial.set(r.avisoOficial);
    this.limite.set(r.limite);
    this.emUso.set(r.emUso);
    this.podeAdicionar.set(r.podeAdicionar);
    this.qrConfigurado.set(r.qrConfigurado !== false);
    this.cadastroMeta.set(r.cadastroMeta);
    if (!r.oficialLiberado) this.fCanal.set('evolution');
    this.carregando.set(false);
    this.erro.set('');
    if (this.fCanal() === 'cloud_api' || r.itens.some(c => c.viaMeta)) this.prepararMeta();
    if (this.abertaId() !== null && !r.itens.some(c => c.id === this.abertaId())) this.fechar();
  }

  abrir(c: ConexaoModel) {
    if (this.abertaId() === c.id) { this.fechar(); return; }
    this.pararPolling();
    this.abertaId.set(c.id);
    this.qr.set(null);
    this.modoPareamento.set(false);
    this.estado.set('');
    this.conectado.set(c.status === 'conectado');
    this.teste.set(null);
    this.cToken.set('');
    this.cAppSecret.set('');
    if (c.viaMeta) this.prepararMeta();
    this.eventos.set(null);
    if (c.meta) this.carregarEventos(c.id);
  }

  private carregarEventos(id: number) {
    this.servico.eventos(id).subscribe({
      next: e => { if (this.abertaId() === id) this.eventos.set(e); },
      error: () => { }
    });
  }

  entendi(c: ConexaoModel) {
    this.servico.marcarEventosLidos(c.id).subscribe({
      next: () => {
        this.carregar();
        if (this.abertaId() === c.id) this.carregarEventos(c.id);
      },
      error: e => this.toast.erro(erroAo(e, 'marcar os avisos como lidos'))
    });
  }

  fechar() {
    this.pararPolling();
    this.abertaId.set(null);
    this.qr.set(null);
    this.eventos.set(null);
    this.estado.set('');
  }

  // ---------------------------------------------------------------- pareamento (QR)
  gerarQr(id: number) {
    this.gerandoQr.set(true);
    this.erro.set('');
    this.modoPareamento.set(false);
    this.servico.conectar(id).subscribe({
      next: q => {
        this.qr.set(q);
        this.gerandoQr.set(false);
        if (q.conectado) this.toast.info('Este número já está conectado.');
        else this.comecarPolling(id);
      },
      error: e => {
        this.erro.set(erroAo(e, 'gerar o QR Code'));
        this.gerandoQr.set(false);
      }
    });
  }

  parear(id: number) {
    if (!this.vPar.conferir()) return;
    this.gerandoQr.set(true);
    this.erro.set('');
    this.servico.parear(id, this.numeroPareamento()).subscribe({
      next: q => {
        this.qr.set(q);
        this.gerandoQr.set(false);
        this.comecarPolling(id);
        if (!q.pairingCode) this.toast.info('Não deu para gerar o código agora. Conecte pelo QR Code.');
      },
      error: e => {
        this.erro.set(erroAo(e, 'gerar o código'));
        this.gerandoQr.set(false);
      }
    });
  }

  /** Desconectar pergunta no modal do próprio CareIn (não no confirm do navegador), foco no Voltar. */
  async desconectar(c: ConexaoModel) {
    if (!await this.dialogo.confirmar({
      titulo: `Desconectar "${c.nome}"?`,
      texto: 'As mensagens desse número param de entrar e sair. O histórico fica no CareIn.',
      confirmar: 'Desconectar', cancelar: 'Voltar', perigo: true
    })) return;
    this.servico.desconectar(c.id).subscribe({
      next: () => {
        this.pararPolling();
        this.conectado.set(false);
        this.qr.set(null);
        this.carregar();
      },
      error: e => this.erro.set(erroAo(e, 'desconectar o número'))
    });
  }

  reconhecerTroca(c: ConexaoModel) {
    this.servico.reconhecerTroca(c.id).subscribe({
      next: () => this.carregar(),
      error: e => this.toast.erro(erroAo(e, 'confirmar a troca de número'))
    });
  }

  private comecarPolling(id: number) {
    this.pararPolling();
    if (this.destruido) return;
    this.timer = setInterval(() => this.verificarStatus(id), 3000);
    this.verificarStatus(id);
  }

  private pararPolling() {
    if (this.timer) { clearInterval(this.timer); this.timer = null; }
  }

  private verificarStatus(id: number) {
    this.servico.status(id).subscribe({
      next: s => {
        const acabouDeConectar = s.conectado && !this.conectado();
        this.estado.set(s.estado);
        this.conectado.set(s.conectado);
        if (acabouDeConectar) {
          this.pararPolling();
          this.qr.set(null);
          this.toast.sucesso('WhatsApp conectado.');
          this.carregar();
        }
      },
      error: () => { }
    });
  }

  // ---------------------------------------------------------------- criar
  escolherCanal(canal: CanalWhatsapp) {
    if (canal === 'cloud_api' && !this.oficialLiberado()) return;
    this.fCanal.set(canal);
    this.fCiente.set(false);
    this.erroNovo.set('');
    if (canal === 'cloud_api') this.prepararMeta();
  }

  escolherModoMeta(coexistencia: boolean) {
    if (this.fCoexistencia() === coexistencia) return;
    if (coexistencia && this.cadastroMeta()?.coexistencia !== true) return;
    this.fCoexistencia.set(coexistencia);
    this.fCiente.set(false);
  }

  criar() {
    if (this.criando() || !this.vNovo.conferir()) return;
    const nome = this.fNome().trim();

    const oficial = this.fCanal() === 'cloud_api';
    const nova: NovaConexao = { nome, canal: this.fCanal() };
    if (oficial) {
      nova.phoneNumberId = this.fPhoneNumberId().trim();
      nova.wabaId = this.fWabaId().trim();
      nova.accessToken = this.fToken().trim();
      nova.appSecret = this.fAppSecret().trim();
    }

    this.criando.set(true);
    this.erroNovo.set('');
    this.servico.criar(nova).subscribe({
      next: r => {
        this.criando.set(false);
        this.fNome.set('');
        this.limparOficial();
        this.toast.sucesso(oficial
          ? `"${nome}" conectado no WhatsApp oficial. Falta terminar a configuração no app da Meta.`
          : `"${nome}" criado. Agora conecte o celular da clínica.`);
        this.fecharNovo(false);
        this.recarregarEAbrir(r.id);
      },
      error: e => {
        this.criando.set(false);
        this.erroNovo.set(erroAo(e, 'criar o número'));
      }
    });
  }

  private recarregarEAbrir(id: number) {
    this.servico.listar().subscribe(l => {
      this.aplicar(l);
      const nova = l.itens.find(c => c.id === id);
      if (nova) this.abrir(nova);
    });
  }

  // ---------------------------------------------------------------- botão da Meta
  private prepararMeta() {
    const cfg = this.cadastroMeta();
    if (cfg && !this.destruido) this.meta.carregar(cfg);
  }

  /** ⚠️ CHAMADO DIRETO NO CLIQUE: a janela da Meta só abre no mesmo gesto. O código vai para o
   *  servidor NA HORA e nunca é repetido sozinho. Em erro, a lista é recarregada: o servidor pode
   *  ter criado a conexão antes de falhar no fim. */
  conectarPelaMeta(): Promise<void> {
    const cfg = this.cadastroMeta();
    const nome = this.fNome().trim();
    if (!cfg || this.criando()) return Promise.resolve();
    if (!this.vNovo.conferir()) return Promise.resolve();

    this.erroNovo.set('');
    return this.meta.conectar(cfg.configId, { coexistencia: this.fCoexistencia() }).then(r => {
      if (this.destruido || r.tipo === 'cancelado') return;
      if (r.tipo === 'sem_numero') { this.erroNovo.set('Na janela da Meta, escolha um número para continuar.'); return; }
      if (r.tipo === 'erro') { this.erroNovo.set(r.mensagem); return; }

      this.criando.set(true);
      this.servico.conectarPelaMeta({
        nome, codigo: r.codigo, wabaId: r.wabaId, phoneNumberId: r.phoneNumberId, coexistencia: r.coexistencia
      }).subscribe({
        next: novo => {
          this.criando.set(false);
          this.fNome.set('');
          this.fCiente.set(false);
          this.fCoexistencia.set(false);
          this.toast.sucesso(`"${nome}" conectado pela Meta.`);
          this.fecharNovo(false);
          this.recarregarEAbrir(novo.id);
        },
        error: e => {
          this.criando.set(false);
          this.erroNovo.set(erroAo(e, 'conectar com a Meta'));
          this.carregar();
        }
      });
    });
  }

  reconectarPelaMeta(c: ConexaoModel): Promise<void> {
    const cfg = this.cadastroMeta();
    if (!cfg || this.reconectando()) return Promise.resolve();
    return this.meta.conectar(cfg.configId, { coexistencia: c.coexistencia }).then(r => {
      if (this.destruido || r.tipo === 'cancelado') return;
      if (r.tipo === 'sem_numero') { this.toast.erro('Na janela da Meta, escolha o número desta conexão.'); return; }
      if (r.tipo === 'erro') { this.toast.erro(r.mensagem); return; }

      this.reconectando.set(true);
      this.servico.reconectarPelaMeta(c.id, { codigo: r.codigo, wabaId: r.wabaId, phoneNumberId: r.phoneNumberId })
        .subscribe({
          next: () => {
            this.reconectando.set(false);
            this.toast.sucesso('Acesso renovado.');
            this.testar(c.id);
          },
          error: e => {
            this.reconectando.set(false);
            this.toast.erro(erroAo(e, 'reconectar com a Meta'));
          }
        });
    });
  }

  /** Os segredos saem do formulário assim que viram conexão. */
  private limparOficial() {
    this.fPhoneNumberId.set('');
    this.fWabaId.set('');
    this.fToken.set('');
    this.fAppSecret.set('');
    this.fCiente.set(false);
  }

  // ---------------------------------------------------------------- oficial aberto
  testar(id: number) {
    this.testando.set(true);
    this.teste.set(null);
    this.servico.testar(id).subscribe({
      next: t => {
        this.teste.set(t);
        this.testando.set(false);
        this.servico.listar().subscribe({ next: r => this.aplicarEAlinhar(r), error: () => { } });
      },
      error: e => {
        this.testando.set(false);
        this.toast.erro(erroAo(e, 'testar a conexão'));
      }
    });
  }

  salvarCredenciais(c: ConexaoModel) {
    const token = this.cToken().trim() || null;
    const segredo = this.cAppSecret().trim() || null;
    if (token === null && segredo === null) return;
    this.servico.atualizarCredenciais(c.id, token, segredo).subscribe({
      next: () => {
        this.cToken.set('');
        this.cAppSecret.set('');
        this.toast.sucesso('Chaves atualizadas.');
        this.testar(c.id);
        this.carregar(true);
      },
      error: e => this.toast.erro(erroAo(e, 'salvar as chaves'))
    });
  }

  copiar(texto: string | null) {
    if (!texto) return;
    navigator.clipboard?.writeText(texto).then(
      () => this.toast.sucesso('Copiado.'),
      () => this.toast.erro('Não foi possível copiar. Selecione e copie à mão.'));
  }

  // ---------------------------------------------------------------- renomear / apagar
  editar(c: ConexaoModel) { this.vNome.limpar(); this.editandoId.set(c.id); this.eNome.set(c.nome); this.focar('nome-' + c.id); }
  cancelarEdicao() { const id = this.editandoId(); this.editandoId.set(null); this.focar('renomear-' + id); }
  private focar(id: string) { setTimeout(() => document.getElementById(id)?.focus()); }

  salvarEdicao(c: ConexaoModel) {
    if (!this.vNome.conferir()) return;
    this.servico.renomear(c.id, this.eNome().trim()).subscribe({
      next: () => {
        this.editandoId.set(null);
        this.toast.sucesso('Nome atualizado.');
        this.carregar();
      },
      error: e => this.toast.erro(erroAo(e, 'renomear o número'))
    });
  }

  pedirRemocao(c: ConexaoModel) { this.removendo.set(c); }
  cancelarRemocao() { this.removendo.set(null); }

  confirmarRemocao() {
    const alvo = this.removendo();
    if (alvo === null) return;
    this.servico.remover(alvo.id).subscribe({
      next: () => {
        this.removendo.set(null);
        if (this.abertaId() === alvo.id) this.fechar();
        this.toast.sucesso(`"${alvo.nome}" apagado.`);
        this.carregar();
      },
      error: e => this.toast.erro(erroAo(e, 'apagar o número'))
    });
  }

  // ---------------------------------------------------------------- saúde em uma frase + reconectar
  /** Uma frase por número, da fonte única do servidor (a mesma do Plano e dos Lembretes). O resto é a
   *  leitura de uma API que ainda não manda a situação pronta. */
  saude(c: ConexaoModel): { tom: string; texto: string } {
    if (c.situacao) return { tom: 'tom_' + c.situacao.tom, texto: c.situacao.texto };
    if (c.problema) return { tom: 'tom_perigo', texto: 'Precisa reconectar' };
    switch (c.status) {
      case 'conectado': {
        if (c.soRecebe) return { tom: 'tom_atencao', texto: 'Funcionando · só recebe' };
        const q = c.meta;
        if (q && (q.qualidadeTom === 'perigo' || q.qualidadeTom === 'atencao'))
          return { tom: 'tom_' + q.qualidadeTom, texto: `Funcionando · qualidade ${q.qualidade.toLowerCase()}` };
        return { tom: 'tom_ok', texto: 'Funcionando' };
      }
      case 'conectando': return { tom: 'tom_info', texto: 'Conectando' };
      case 'offline': return { tom: 'tom_atencao', texto: 'Serviço de WhatsApp fora do ar' };
      case 'nao_criada': return { tom: 'tom_neutro', texto: 'Ainda não conectado' };
      case 'desconectado': return { tom: 'tom_perigo', texto: 'Desconectado: mensagens não saem' };
      default: return { tom: 'tom_neutro', texto: this.rotuloDoStatus(c.status) };
    }
  }
  /** O que houve com o número e o que fazer. O número por QR que caiu já tem o "Reconectar" na linha. */
  avisoDoNumero(c: ConexaoModel): string | null {
    const s = c.situacao;
    if (!s) return c.problema ?? null;
    if (s.envia || s.codigo === 'so_recebe' || (s.codigo === 'desconectado' && !this.ehOficial(c))) return null;
    return s.explicacao;
  }
  /** O aviso se resolve refazendo a conexão (e não esperando ou recorrendo na Meta)? */
  seReconecta(c: ConexaoModel) { return !c.situacao || ['reconectar', 'desconectado', 'desligado_na_meta'].includes(c.situacao.codigo); }
  /** "Reconectar número": abre os Detalhes e leva ao lugar onde a conexão é refeita. */
  irParaCredenciais(c: ConexaoModel) {
    if (this.abertaId() !== c.id) this.abrir(c);
    this.avancadoPedido.set(c.id);
    setTimeout(() => {
      const alvo = document.getElementById(c.viaMeta ? 'detalhes-conexao' : 'ctoken');
      alvo?.scrollIntoView({ block: 'center' });
      (alvo as HTMLElement | null)?.focus();
    });
  }
  private avancadoPedido = signal<number | null>(null);
  /** Os campos técnicos ficam recolhidos; abrem sozinhos quando falta terminar a ligação com a Meta. */
  avancadoAberto(c: ConexaoModel) { return this.avancadoPedido() === c.id || !c.webhookVerificadoEm || !!this.avisoDoNumero(c); }
  /** Número por QR que caiu: reconecta com um toque (abre e já gera o QR). */
  reconectaComUmToque(c: ConexaoModel) {
    return !this.ehOficial(c) && this.qrConfigurado() && !c.problema && c.status === 'desconectado';
  }
  reconectar(c: ConexaoModel) {
    if (this.abertaId() !== c.id) this.abrir(c);
    this.gerarQr(c.id);
  }

  // ---------------------------------------------------------------- rótulos
  ehOficial(c: ConexaoModel): boolean { return c.canal === 'cloud_api'; }
  estaConectada(c: ConexaoModel): boolean { return c.status === 'conectado'; }

  rotuloEstado(): string {
    const cru = this.estado();
    if (cru) {
      switch (cru) {
        case 'open': return 'Conectado';
        case 'connecting': return 'Esperando a leitura do QR Code';
        case 'close': return 'Desconectado';
        case 'nao_criada': return 'Ainda não conectado';
        case 'offline': return 'Serviço de WhatsApp indisponível';
      }
    }
    const a = this.aberta();
    return a ? this.saude(a).texto : '';
  }

  tomEstado(): string {
    switch (this.estado()) {
      case 'open': return 'tom_ok';
      case 'connecting': return 'tom_info';
      case 'close': case 'offline': return 'tom_atencao';
      case 'nao_criada': return 'tom_neutro';
    }
    const a = this.aberta();
    return a ? this.saude(a).tom : 'tom_neutro';
  }

  tel(numero: string | null) { return telefoneBr(numero); }

  /** A ação do cabeçalho leva ao formulário de baixo e já põe o cursor no nome. */
  /** O formulário só aparece quando pedem um número novo: a tela abre na lista. */
  novoAberto = signal(false);
  private origemNovo: HTMLElement | null = null;

  irParaNovo() {
    this.origemNovo = document.activeElement as HTMLElement | null;
    this.erroNovo.set('');
    this.vNovo.limpar();
    this.novoAberto.set(true);
    setTimeout(() => (document.getElementById('nome') as HTMLInputElement | null)?.focus());
  }

  fecharNovo(devolverFoco = true) {
    this.novoAberto.set(false);
    if (devolverFoco) this.origemNovo?.focus?.();
    this.origemNovo = null;
  }

  rotuloDoStatus(status: string): string {
    switch (status) {
      case 'conectado': return 'Conectado';
      case 'conectando': return 'Conectando';
      case 'desconectado': return 'Desconectado';
      case 'nao_criada': return 'Ainda não conectado';
      case 'offline': return 'Serviço indisponível';
      default: return '—';
    }
  }
}
