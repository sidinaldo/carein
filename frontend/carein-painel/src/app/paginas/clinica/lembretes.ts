import { Component, OnInit, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LembretesServico } from '../../nucleo/servicos/lembretes.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AlteracaoLembretes, ConfiguracaoLembretes } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { AcoesFormulario, PERGUNTA_DESCARTAR, horaAgora, mudou } from '../../nucleo/ui/formulario';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { Situacao } from '../../nucleo/ui/situacao';
import { EstadoEnvio } from '../../nucleo/ui/estado-envio';
import { ResumoSecao, resumoDoEnvio } from './resumo-secao';
import { CampoHora } from '../../nucleo/ui/campos-data-hora';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { EstadoModelo } from './estado-modelo';

/** OS LEMBRETES D-1 E H-2 (Fase 3, bloco 2), na tela da clínica. Desligados até a clínica ligar.
 *  Os avisos (sem número, template faltando ou não aprovado) vêm prontos do servidor. */
@Component({
  selector: 'app-lembretes-clinica',
  imports: [FormsModule, CampoHora, AcoesFormulario, Situacao, EstadoEnvio, EstadoModelo, VALIDACAO],
  templateUrl: './lembretes.html',
  styleUrl: './clinica.css'
})
export class LembretesClinica implements OnInit {
  private servico = inject(LembretesServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);

  cfg = signal<ConfiguracaoLembretes | null>(null);
  erro = signal('');
  /** O estado do que está salvo: o menu da Clínica mostra. */
  situacao = output<ResumoSecao>();
  salvando = signal(false);
  salvoEm = signal<string | null>(null);
  private original = signal<ConfiguracaoLembretes | null>(null);
  /** Só os campos que se editam aqui (avisos e listas vêm do servidor). */
  private editavel(c: ConfiguracaoLembretes | null) {
    if (!c) return null;
    const { ativo, vesperaAtivo, duasHorasAtivo, conexaoId, modeloVesperaId, modeloDuasHorasId, janelaInicio, janelaFim } = c;
    return { ativo, vesperaAtivo, duasHorasAtivo, conexaoId, modeloVesperaId, modeloDuasHorasId, janelaInicio, janelaFim };
  }
  /** Ligado no que está SALVO (não no que se marcou agora). */
  ligadoSalvo = computed(() => !!this.original()?.ativo);
  /** Acompanha o interruptor e diz o que vale até salvar. Se sai de fato, quem diz é a situação no topo. */
  ajudaEnvio = computed(() => {
    const ligado = !!this.cfg()?.ativo;
    if (ligado === this.ligadoSalvo()) return ligado ? 'Os lembretes estão ligados.' : 'Os lembretes estão desligados e nenhum sai. Ligue e salve para começar.';
    return ligado ? 'Ligado, mas falta salvar: até lá nenhum lembrete sai.' : 'Desligado, mas falta salvar: até lá os lembretes continuam ligados.';
  });
  situacaoSalva = computed(() => this.original()?.situacao ?? null);
  sujo = computed(() => mudou(this.editavel(this.cfg()), this.editavel(this.original())));
  v = new Validacao<'inicio' | 'fim'>(() => {
    const c = this.cfg();
    if (!c) return {};
    return {
      inicio: c.janelaInicio ? '' : 'Informe a hora em que os lembretes podem começar a sair.',
      fim: !c.janelaFim ? 'Informe até que hora os lembretes podem sair.'
        : c.janelaInicio && c.janelaFim <= c.janelaInicio ? `O fim (${c.janelaFim}) tem de ser depois do início (${c.janelaInicio}). Mude um dos dois.` : ''
    };
  });
  async descartar() {
    if (await this.dialogo.confirmar(PERGUNTA_DESCARTAR)) { this.cfg.set(this.original()); this.v.limpar(); }
  }

  /** O número escolhido na tela, para mostrar a situação dele fora do select (onde sairia cortada). */
  numeroEscolhido = computed(() => { const c = this.cfg(); return c?.conexoes.find(x => x.id === c.conexaoId) ?? null; });
  /** O número escolhido (ou o único conectado) é oficial? Só então os templates aparecem. */
  oficial = computed(() => {
    const c = this.cfg();
    if (!c) return false;
    const conectadas = c.conexoes.filter(x => x.conectada);
    const x = c.conexaoId ? c.conexoes.find(k => k.id === c.conexaoId) : conectadas.length === 1 ? conectadas[0] : undefined;
    return x?.canal === 'cloud_api';
  });

  /** Templates de utilidade do número escolhido (a API recusa os de outra conta). */
  modelos = computed(() => {
    const c = this.cfg();
    if (!c) return [];
    return c.conexaoId ? c.modelos.filter(m => m.conexaoId === c.conexaoId) : c.modelos;
  });

  ngOnInit() {
    this.servico.obter().subscribe({ next: c => { this.cfg.set(c); this.original.set(c); this.situacao.emit(resumoDoEnvio(c, 'Ligados', 'Desligados')); }, error: e => this.erro.set(erroAo(e, 'carregar os lembretes')) });
  }

  campo<K extends keyof AlteracaoLembretes>(k: K, v: AlteracaoLembretes[K]) {
    const c = this.cfg(), o = this.original();
    if (!c) return;
    // Mexer num lado do horário confere o par de novo ao sair: o erro mora no fim.
    if (k === 'janelaInicio') this.v.digitar('fim');
    // Desligar com o horário inválido deixaria o erro num campo que não se edita: volta ao salvo.
    const volta = k === 'ativo' && !v && this.v.invalido() && o ? { janelaInicio: o.janelaInicio, janelaFim: o.janelaFim } : {};
    this.cfg.set({ ...c, ...volta, [k]: v });
  }
  escolhido(id: number | null) { return this.modelos().find(m => m.id === id) ?? null; }

  numero(v: string | number | null) { this.campo('conexaoId', v ? Number(v) : null); }
  modelo(k: 'modeloVesperaId' | 'modeloDuasHorasId', v: string | number | null) { this.campo(k, v ? Number(v) : null); }

  salvar() {
    const c = this.cfg();
    if (!c || this.salvando() || !this.v.conferir()) return;
    this.salvando.set(true);
    this.servico.alterar({
      ativo: c.ativo, vesperaAtivo: c.vesperaAtivo, duasHorasAtivo: c.duasHorasAtivo, conexaoId: c.conexaoId,
      modeloVesperaId: this.oficial() ? c.modeloVesperaId : null, modeloDuasHorasId: this.oficial() ? c.modeloDuasHorasId : null,
      janelaInicio: c.janelaInicio, janelaFim: c.janelaFim
    }).subscribe({
      next: novo => { this.cfg.set(novo); this.original.set(novo); this.situacao.emit(resumoDoEnvio(novo, 'Ligados', 'Desligados')); this.salvoEm.set(horaAgora()); this.salvando.set(false); this.toast.sucesso('Lembretes salvos.'); },
      error: e => { this.toast.erro(erroAo(e, 'salvar os lembretes')); this.salvando.set(false); }
    });
  }
}
