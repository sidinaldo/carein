import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { ConferenciaDoModelo, EspecialidadeNaConferencia, SituacaoNoModelo } from '../../nucleo/modelos';
import { ImplantacaoServico } from '../../nucleo/servicos/implantacao.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { erroAo } from '../../nucleo/erros';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { EscolhaTipoClinica, TipoEscolhido } from '../../nucleo/ui/escolha-tipo-clinica';
import { AcoesFormulario, ComAlteracoes, PERGUNTA_DESCARTAR, horaAgora } from '../../nucleo/ui/formulario';
import { Situacao } from '../../nucleo/ui/situacao';
import { plural } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';

/** O que a pessoa mudou numa linha. Guardado por nome para sobreviver à troca de tipo ou de área. */
interface Ajuste { marcada?: boolean; duracao?: number | null; }

/** ===================== O MODELO DA CLÍNICA =====================
 *  O dono confere o que o tipo de clínica traz: desmarca o que não usa e ajusta as durações. Cada linha
 *  diz o que vai acontecer com ela ao aplicar. O servidor decide o que o modelo tem, o que a clínica já
 *  tem e o que abre marcado; aplicar nunca apaga nem renomeia.
 *  =============================================================== */
@Component({
  selector: 'app-modelo-clinica',
  imports: [FormsModule, RouterLink, EscolhaTipoClinica, AcoesFormulario, Situacao, VALIDACAO],
  templateUrl: './modelo-clinica.html',
  styleUrl: './modelo-clinica.css'
})
export class ModeloClinicaPagina implements OnInit, ComAlteracoes {
  private servico = inject(ImplantacaoServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);

  dados = signal<ConferenciaDoModelo | null>(null);
  erro = signal('');
  carregando = signal(true);
  salvando = signal(false);
  salvoEm = signal<string | null>(null);
  /** A escolha da tela; o que está salvo na clínica vem em `dados`. */
  tipo = signal<string | null>(null);
  areas = signal<string[]>([]);
  trocando = signal(false);
  private ajustes = signal<Record<string, Ajuste>>({});
  private buscando?: Subscription;

  nomeDoTipo = computed(() => this.dados()?.opcoes.find(o => o.tipo === this.tipo())?.nome ?? '');
  nomesDasAreas = computed(() => (this.dados()?.opcoes ?? []).filter(o => this.areas().includes(o.tipo)).map(o => o.nome).join(', '));
  faltamAreas = computed(() => !!this.dados()?.opcoes.find(o => o.tipo === this.tipo())?.pedeAreas && !this.areas().length);
  /** Trocou o tipo e a lista dele ainda não chegou: a lista antiga não pode ser aplicada no tipo novo. */
  emDia = computed(() => { const d = this.dados(); return !!d?.tipo && d.tipo === this.tipo() && this.mesmas(d.areas, this.areas()); });

  especialidades = computed(() => (this.dados()?.especialidades ?? []).map(e => ({ ...e, id: 'e:' + e.nome, agora: this.ajustes()['e:' + e.nome]?.marcada ?? e.marcada })));
  tipos = computed(() => (this.dados()?.tiposConsulta ?? []).map(t => {
    const a = this.ajustes()['t:' + t.nome];
    return { ...t, id: 't:' + t.nome, agora: a?.marcada ?? t.marcada, duracao: a?.duracao === undefined ? t.duracaoMinutos : a.duracao };
  }));

  v = new Validacao<string>(() => Object.fromEntries(this.tipos().filter(t => t.agora).map(t => {
    const m = Number(t.duracao);
    return [t.id, Number.isInteger(m) && m >= 5 && m <= 480 && m % 5 === 0 ? '' : `Informe a duração de ${t.nome}: de 5 a 480 minutos, de 5 em 5.`];
  })));

  /** O resumo do que muda, pela mesma conta de cada linha. */
  mudancas = computed(() => {
    const linhas = [...this.especialidades(), ...this.tipos()];
    return {
      novas: linhas.filter(l => l.situacao === 'nova' && l.agora).length,
      voltam: linhas.filter(l => l.situacao === 'desativada' && l.agora).length,
      saem: linhas.filter(l => l.situacao === 'ativa' && !l.agora).length,
      duracoes: this.tipos().filter(t => t.situacao !== 'nova' && t.agora && Number(t.duracao) !== t.duracaoMinutos).length
    };
  });
  resumo = computed(() => {
    const m = this.mudancas();
    return [
      m.novas && plural(m.novas, 'cadastro novo', 'cadastros novos'), m.voltam && plural(m.voltam, 'reativado', 'reativados'),
      m.saem && plural(m.saem, 'desativado', 'desativados'), m.duracoes && plural(m.duracoes, 'duração ajustada', 'durações ajustadas')
    ].filter(Boolean).join(', ');
  });
  trocouTipo = computed(() => {
    const d = this.dados();
    return !!d && (d.tipoSalvo !== this.tipo() || !this.mesmas(d.areasSalvas, this.areas()));
  });
  sujo = computed(() => this.trocouTipo() || !!this.resumo());
  impedimento = computed(() => !this.sujo() ? '' : this.faltamAreas() ? 'Marque pelo menos uma área que a clínica atende.'
    : !this.emDia() ? 'Espere a lista do tipo escolhido.' : this.v.impedimento());
  temAlteracoes() { return this.sujo(); }

  ngOnInit() { this.carregar(); }

  carregar() {
    this.buscando?.unsubscribe();
    this.erro.set(''); this.carregando.set(true);
    // Na primeira vez não há escolha: vale o que está salvo na clínica.
    this.buscando = this.servico.modelo(this.tipo(), this.areas()).subscribe({
      next: d => { this.receber(d); this.carregando.set(false); },
      error: e => { this.erro.set(erroAo(e, 'abrir o modelo')); this.carregando.set(false); }
    });
  }
  private receber(d: ConferenciaDoModelo) {
    this.dados.set(d);
    this.tipo.set(d.tipo); this.areas.set(d.areas);
    if (!d.tipoSalvo) this.trocando.set(true);
  }

  escolher(e: TipoEscolhido) {
    this.tipo.set(e.tipo); this.areas.set(e.areas);
    this.salvoEm.set(null);
    if (this.faltamAreas()) { this.buscando?.unsubscribe(); this.carregando.set(false); this.erro.set(''); return; }
    this.carregar();
  }

  ajustar(id: string, a: Ajuste) { this.ajustes.update(m => ({ ...m, [id]: { ...m[id], ...a } })); }

  /** O que acontece com a linha ao aplicar: sempre em texto, com ícone. */
  situacao(l: { situacao: SituacaoNoModelo; agora: boolean }): { estado: string; texto: string } {
    if (l.agora) return l.situacao === 'ativa' ? { estado: 'tom_ok', texto: 'Na clínica' }
      : { estado: 'tom_info', texto: l.situacao === 'nova' ? 'Será criado' : 'Será reativado' };
    return l.situacao === 'ativa' ? { estado: 'tom_atencao', texto: 'Será desativado' }
      : { estado: 'tom_neutro', texto: l.situacao === 'nova' ? 'Não usa' : 'Desativado' };
  }

  async descartar() { if (await this.dialogo.confirmar(PERGUNTA_DESCARTAR)) this.desfazer(); }
  private desfazer() {
    const d = this.dados();
    this.ajustes.set({}); this.v.limpar(); this.trocando.set(false);
    this.tipo.set(d?.tipoSalvo ?? null); this.areas.set(d?.areasSalvas ?? []);
    this.carregar();
  }

  aplicar() {
    const tipo = this.tipo();
    if (!tipo || this.salvando() || this.impedimento() || !this.v.conferir()) return;
    this.salvando.set(true);
    const linha = (l: EspecialidadeNaConferencia & { agora: boolean }) => ({ nome: l.nome, marcada: l.agora });
    this.servico.aplicar({
      tipo, areas: this.areas(), especialidades: this.especialidades().map(linha),
      // A linha desmarcada não muda a duração: vai a que já valia.
      tiposConsulta: this.tipos().map(t => ({ ...linha(t), duracaoMinutos: t.agora ? Number(t.duracao) : t.duracaoMinutos }))
    }).subscribe({
      next: r => {
        const feito = this.resumo();
        this.salvando.set(false); this.ajustes.set({}); this.v.limpar(); this.trocando.set(false);
        this.receber(r.conferencia);
        this.salvoEm.set(horaAgora());
        this.toast.sucesso(feito ? `Modelo aplicado: ${feito}.` : 'Tipo de clínica salvo.');
      },
      error: e => { this.salvando.set(false); this.toast.erro(erroAo(e, 'aplicar o modelo')); }
    });
  }

  private mesmas(a: string[], b: string[]) { return a.length === b.length && a.every(x => b.includes(x)); }
}
