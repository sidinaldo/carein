import { Component, computed, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AtencaoDaClinica, ClinicaCriada, ClinicaDoOperador, PedidoDePlano, PlanoCatalogo } from '../../nucleo/modelos';
import { ESTADOS_PLANO, diaBr } from '../../nucleo/servicos/plano.servico';
import { dataBr, plural } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { Situacao } from '../../nucleo/ui/situacao';
import { ClinicaOperador, LinkDeConvite, linkDoConvite } from './clinica-operador';
import { PlanosOperador } from './planos-operador';
import { NovaClinicaOperador } from './nova-clinica';
import { PedidosOperador } from './pedidos-operador';
import { AlertasOperador } from './alertas-operador';
import { DocumentosOperador } from './documentos-operador';

const ABAS = [
  { id: 'clinicas', nome: 'Clínicas' }, { id: 'pedidos', nome: 'Pedidos' }, { id: 'planos', nome: 'Planos' },
  { id: 'alertas', nome: 'Alertas' }, { id: 'documentos', nome: 'Documentos legais' }
] as const;
/** O que pede atenção, na ordem em que a clínica avança. O servidor diz quem está em cada um. */
const ATENCOES: { id: AtencaoDaClinica; nome: string }[] = [
  { id: 'convite', nome: 'Ninguém entrou' }, { id: 'whatsapp', nome: 'Nunca conectou o WhatsApp' },
  { id: 'mensagem', nome: 'Sem nenhuma mensagem enviada' }, { id: 'piloto_terminando', nome: 'Piloto terminando' },
  { id: 'piloto_encerrado', nome: 'Piloto encerrado' }
];
const ETAPAS = { convite: 'Ninguém entrou', whatsapp: 'Falta conectar o WhatsApp', mensagem: 'Falta a primeira mensagem', ativa: 'Já enviou' };
type Aba = (typeof ABAS)[number]['id'];

/** Tela do operador SoftIO (Fase 4, bloco 6). Fora do shell da clínica: quem entra aqui não é usuário
 *  de clínica, é o operador com a chave. Todas as regras (o que aparece, quem pode receber convite,
 *  bloquear com motivo) são do servidor; a tela só mostra e pede.
 *
 *  As abas escondem, não destroem: um formulário pela metade continua lá ao voltar. */
@Component({
  selector: 'app-operador',
  imports: [FormsModule, Situacao, ClinicaOperador, PlanosOperador, NovaClinicaOperador, PedidosOperador, AlertasOperador, DocumentosOperador, VALIDACAO],
  templateUrl: './operador.html',
  styleUrl: './operador.css'
})
export class OperadorPagina {
  protected servico = inject(OperadorServico);
  private toast = inject(ToastServico);

  private rota = inject(ActivatedRoute);
  private router = inject(Router);

  chaveDigitada = signal('');
  mostrar = signal(false);
  /** Vazio e errado são erros diferentes; o errado não diz por quê. O clique em Entrar com o campo vazio
   *  mostra o erro e põe o foco nele. */
  v = new Validacao<'chave'>(() => ({ chave: this.chaveDigitada().trim() ? '' : 'Digite a chave do operador para entrar.' }));
  entrando = signal(false);
  clinicas = signal<ClinicaDoOperador[] | null>(null);
  planos = signal<PlanoCatalogo[]>([]);
  pedidos = signal<PedidoDePlano[] | null>(null);

  readonly abas = ABAS;
  aba = signal<Aba>(this.abaDaRota());
  /** As abas já abertas: alertas e documentos só buscam no servidor quando alguém os abre. */
  vistas = signal<ReadonlySet<Aba>>(new Set());
  criando = signal(false);
  aberta = signal<number | null>(Number(this.rota.snapshot.queryParamMap.get('clinica')) || null);
  link = signal<LinkDeConvite | null>(null);
  busca = signal('');
  filtro = signal<AtencaoDaClinica | null>(null);
  readonly etapas = ETAPAS;
  /** Só os filtros com alguém dentro (e o escolhido, para dar para desligar). */
  filtros = computed(() => ATENCOES.map(a => ({ ...a, total: (this.clinicas() ?? []).filter(c => c.ativacao.atencao.includes(a.id)).length }))
    .filter(a => a.total || a.id === this.filtro()));
  filtradas = computed(() => {
    const termo = semAcento(this.busca()), f = this.filtro();
    return (this.clinicas() ?? []).filter(c => (!f || c.ativacao.atencao.includes(f)) && (!termo || semAcento(`${c.nome} ${c.slug}`).includes(termo)));
  });
  limparFiltros() { this.busca.set(''); this.filtro.set(null); }
  totalPedidos = computed(() => (this.pedidos() ?? []).filter(p => p.situacao === 'pendente').length);
  totalAlertas = computed(() => (this.clinicas() ?? []).reduce((n, c) => n + c.whatsapp.alertasCriticos, 0));

  entrar() {
    if (this.entrando()) return;
    if (!this.v.conferir()) { this.focarChave(); return; }
    this.servico.usar(this.chaveDigitada());
    this.chaveDigitada.set(''); this.mostrar.set(false); this.v.limpar();
    this.entrando.set(true);
    this.vistas.set(new Set([this.aba()]));
    this.carregar();
  }
  private focarChave() { setTimeout(() => document.getElementById('chave')?.focus()); }

  /** Chave recusada, aqui ou dentro de uma aba: volta ao pedido, sem nenhum dado da tela anterior; o lugar fica guardado. */
  private aoRecusar = effect(() => {
    if (!this.servico.recusada()) return;
    untracked(() => {
      this.entrando.set(false);
      this.esquecerTudo();
      this.v.recusar('chave', 'Chave não aceita. Confira e digite de novo.');
      this.focarChave();
    });
  });

  // ---- onde o operador estava: só a aba e o número da clínica vão na URL, nunca a chave. Recarregar pede a
  //      chave de novo e devolve ao mesmo lugar.
  private abaDaRota(): Aba {
    const a = this.rota.snapshot.queryParamMap.get('aba');
    return ABAS.find(x => x.id === a)?.id ?? 'clinicas';
  }
  private lembrarLugar() {
    void this.router.navigate([], { relativeTo: this.rota, replaceUrl: true, queryParams: { aba: this.aba() === 'clinicas' ? null : this.aba(), clinica: this.aberta() } });
  }
  voltaPara = computed(() => this.entrando() ? '' : this.aba() !== 'clinicas' ? `a aba ${ABAS.find(a => a.id === this.aba())!.nome}` : this.aberta() ? 'a clínica que estava aberta' : '');

  /** O botão Sair: esquece a chave e também o lugar. */
  sair() {
    this.esquecerTudo();
    this.aba.set('clinicas'); this.aberta.set(null);
    this.lembrarLugar();
  }
  private esquecerTudo() {
    this.servico.esquecer();
    this.clinicas.set(null);
    this.planos.set([]);
    this.pedidos.set(null);
    this.criando.set(false);
    this.link.set(null);
    this.limparFiltros();
  }

  /** Falha ao carregar a lista: a tabela diz que não carregou, nunca "Nenhuma clínica ainda". */
  erroClinicas = signal('');
  erroPlanos = signal('');
  erroPedidos = signal('');
  carregouPlanos = signal(false);
  carregar() {
    this.erroClinicas.set(''); this.erroPlanos.set(''); this.erroPedidos.set('');
    this.servico.clinicas().subscribe({
      next: l => { this.clinicas.set(l); this.entrando.set(false); },
      error: e => this.erroClinicas.set(this.falhou(e, 'carregar as clínicas'))
    });
    this.servico.planos().subscribe({
      next: p => { this.planos.set(p); this.carregouPlanos.set(true); },
      error: e => this.erroPlanos.set(this.falhou(e, 'carregar os planos'))
    });
    this.servico.pedidos().subscribe({
      next: p => this.pedidos.set(p),
      error: e => this.erroPedidos.set(this.falhou(e, 'carregar os pedidos'))
    });
  }

  private alertas = viewChild(AlertasOperador);
  private detalhe = viewChild(ClinicaOperador);
  /** "Atualizar" do topo vale para a aba aberta também: a lista de clínicas e, se já vistos, os alertas. */
  atualizar() { this.carregar(); this.alertas()?.carregar(); this.detalhe()?.abrir(); }

  irPara(a: Aba) { this.aba.set(a); this.vistas.update(v => new Set(v).add(a)); this.lembrarLugar(); }

  abrir(id: number) {
    this.link.set(null);
    this.aba.set('clinicas');
    this.aberta.set(id);
    this.lembrarLugar();
  }

  clinicaCriada(c: { clinica: ClinicaCriada; dono: string }) {
    this.limparFiltros();   // a nova aparece na lista mesmo com um filtro ligado
    this.criando.set(false);
    this.toast.sucesso('Clínica criada. Entregue o link do convite ao dono.');
    this.abrir(c.clinica.clinicaId);
    if (c.clinica.conviteToken) this.link.set(linkDoConvite(c.dono, c.clinica.conviteToken, horaLocal(c.clinica.conviteExpiraEm)));
    this.carregar();
  }

  estadoPlano(e: string) { return ESTADOS_PLANO[e] ?? e; }
  readonly plural = plural;
  dia(s: string | null) { return diaBr(s); }
  /** Tom da situação do plano (ícone + texto): encerrado/vencido = perigo, perto de vencer = atenção. */
  tomPlano(e: string, avisar: boolean) {
    if (e === 'piloto_vencido' || e === 'vencido' || e === 'cancelado') return 'tom_perigo';
    if (avisar || e === 'em_atraso') return 'tom_atencao';
    return e === 'piloto' ? 'tom_info' : 'tom_ok';
  }
  br(s: string | null) { return s ? dataBr(s) : '—'; }

  private falhou(e: unknown, acao: string): string {
    this.entrando.set(false);
    const frase = this.servico.falha(e, acao);
    if (this.servico.temChave()) this.toast.erro(frase);
    return frase;
  }
}

function semAcento(t: string) { return t.trim().normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase(); }

/** O instante da API (ISO, UTC) na hora deste computador, no formato das outras datas ("aaaa-mm-dd hh:mm"). */
function horaLocal(iso: string | null): string {
  if (!iso) return '';
  const d = new Date(iso), dois = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${dois(d.getMonth() + 1)}-${dois(d.getDate())} ${dois(d.getHours())}:${dois(d.getMinutes())}`;
}
