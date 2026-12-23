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

/** OS LEMBRETES D-1 E H-2 (Fase 3, bloco 2), na tela da clínica. Desligados até a clínica ligar.
 *  Os avisos (sem número, template faltando ou não aprovado) vêm prontos do servidor. */
@Component({
  selector: 'app-lembretes-clinica',
  imports: [FormsModule, CampoHora, AcoesFormulario, Situacao, EstadoEnvio],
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
  situacaoSalva = computed(() => this.original()?.situacao ?? null);
  sujo = computed(() => mudou(this.editavel(this.cfg()), this.editavel(this.original())));
  async descartar() {
    if (await this.dialogo.confirmar(PERGUNTA_DESCARTAR)) this.cfg.set(this.original());
  }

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
    const c = this.cfg();
    if (c) this.cfg.set({ ...c, [k]: v });
  }

  numero(v: string | number | null) { this.campo('conexaoId', v ? Number(v) : null); }
  modelo(k: 'modeloVesperaId' | 'modeloDuasHorasId', v: string | number | null) { this.campo(k, v ? Number(v) : null); }

  status(s: string) { return s === 'aprovado' ? 'aprovado' : s === 'enviado' ? 'em revisão na Meta' : s; }

  salvar() {
    const c = this.cfg();
    if (!c || this.salvando()) return;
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
