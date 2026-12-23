import { Component, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { OperadorServico } from '../../nucleo/servicos/operador.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { ClinicaCriada, ClinicaDoOperador, PedidoDePlano, PlanoCatalogo } from '../../nucleo/modelos';
import { ESTADOS_PLANO, diaBr } from '../../nucleo/servicos/plano.servico';
import { dataBr, plural } from '../../nucleo/ui/texto';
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
type Aba = (typeof ABAS)[number]['id'];

/** Tela do operador SoftIO (Fase 4, bloco 6). Fora do shell da clínica: quem entra aqui não é usuário
 *  de clínica, é o operador com a chave. Todas as regras (o que aparece, quem pode receber convite,
 *  bloquear com motivo) são do servidor; a tela só mostra e pede.
 *
 *  As abas escondem, não destroem: um formulário pela metade continua lá ao voltar. */
@Component({
  selector: 'app-operador',
  imports: [FormsModule, Situacao, ClinicaOperador, PlanosOperador, NovaClinicaOperador, PedidosOperador, AlertasOperador, DocumentosOperador],
  templateUrl: './operador.html',
  styleUrl: './operador.css'
})
export class OperadorPagina {
  protected servico = inject(OperadorServico);
  private toast = inject(ToastServico);

  chaveDigitada = '';
  erroChave = this.servico.erroChave;
  entrando = signal(false);
  clinicas = signal<ClinicaDoOperador[] | null>(null);
  planos = signal<PlanoCatalogo[]>([]);
  pedidos = signal<PedidoDePlano[] | null>(null);

  readonly abas = ABAS;
  aba = signal<Aba>('clinicas');
  /** As abas já abertas: alertas e documentos só buscam no servidor quando alguém os abre. */
  vistas = signal<ReadonlySet<Aba>>(new Set());
  criando = signal(false);
  aberta = signal<number | null>(null);
  link = signal<LinkDeConvite | null>(null);
  totalPedidos = computed(() => (this.pedidos() ?? []).filter(p => p.situacao === 'pendente').length);
  totalAlertas = computed(() => (this.clinicas() ?? []).reduce((n, c) => n + c.whatsapp.alertasCriticos, 0));

  entrar() {
    if (!this.chaveDigitada.trim()) return;
    this.servico.usar(this.chaveDigitada);
    this.chaveDigitada = '';
    this.entrando.set(true);
    this.aba.set('clinicas'); this.vistas.set(new Set());
    this.carregar();
  }

  sair() {
    this.servico.esquecer();
    this.clinicas.set(null);
    this.planos.set([]);
    this.pedidos.set(null);
    this.aberta.set(null);
    this.criando.set(false);
    this.link.set(null);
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
  /** "Atualizar" do topo vale para a aba aberta também: a lista de clínicas e, se já vistos, os alertas. */
  atualizar() { this.carregar(); this.alertas()?.carregar(); }

  irPara(a: Aba) { this.aba.set(a); this.vistas.update(v => new Set(v).add(a)); }

  abrir(id: number) {
    this.link.set(null);
    this.aba.set('clinicas');
    this.aberta.set(id);
  }

  clinicaCriada(c: { clinica: ClinicaCriada; dono: string }) {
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

  /** Chave errada: volta ao pedido da chave, sem nada da tela anterior. */
  private falhou(e: unknown, acao: string): string {
    this.entrando.set(false);
    const frase = this.servico.falha(e, acao);
    if (!this.servico.temChave()) this.sair(); else this.toast.erro(frase);
    return frase;
  }
}

/** O instante da API (ISO, UTC) na hora deste computador, no formato das outras datas ("aaaa-mm-dd hh:mm"). */
function horaLocal(iso: string | null): string {
  if (!iso) return '';
  const d = new Date(iso), dois = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${dois(d.getMonth() + 1)}-${dois(d.getDate())} ${dois(d.getHours())}:${dois(d.getMinutes())}`;
}
