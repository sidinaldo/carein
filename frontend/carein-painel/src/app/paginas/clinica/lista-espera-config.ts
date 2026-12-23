import { Component, OnInit, computed, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ListaEsperaServico } from '../../nucleo/servicos/lista-espera.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AlteracaoListaEspera, ConfiguracaoListaEspera } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { AcoesFormulario, PERGUNTA_DESCARTAR, horaAgora, mudou } from '../../nucleo/ui/formulario';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { Situacao } from '../../nucleo/ui/situacao';
import { EstadoEnvio } from '../../nucleo/ui/estado-envio';
import { avisoFaixa } from '../../nucleo/ui/texto';
import { VALIDACAO, Validacao } from '../../nucleo/ui/validacao';
import { EstadoModelo } from './estado-modelo';
import { ResumoSecao, resumoDoEnvio } from './resumo-secao';

/** A LISTA DE ESPERA na tela da clínica (Fase 3, bloco 4): ligar, prazo para responder, número e
 *  template do número oficial. Desligada até a clínica ligar; os avisos vêm do servidor. */
@Component({
  selector: 'app-lista-espera-clinica',
  imports: [FormsModule, RouterLink, AcoesFormulario, Situacao, EstadoEnvio, EstadoModelo, VALIDACAO],
  templateUrl: './lista-espera-config.html',
  styleUrl: './clinica.css'
})
export class ListaEsperaClinica implements OnInit {
  private servico = inject(ListaEsperaServico);
  private toast = inject(ToastServico);
  private dialogo = inject(DialogoServico);

  cfg = signal<ConfiguracaoListaEspera | null>(null);
  erro = signal('');
  /** O estado do que está salvo: o menu da Clínica mostra. */
  situacao = output<ResumoSecao>();
  salvando = signal(false);
  salvoEm = signal<string | null>(null);
  private original = signal<ConfiguracaoListaEspera | null>(null);
  /** Só os campos que se editam aqui (avisos e listas vêm do servidor). */
  private editavel(c: ConfiguracaoListaEspera | null) {
    if (!c) return null;
    const { ativo, prazoMinutos, conexaoId, modeloId } = c;
    return { ativo, prazoMinutos: `${prazoMinutos ?? ''}`, conexaoId, modeloId };
  }
  /** Ligado no que está SALVO (não no que se marcou agora). */
  ligadoSalvo = computed(() => !!this.original()?.ativo);
  situacaoSalva = computed(() => this.original()?.situacao ?? null);
  sujo = computed(() => mudou(this.editavel(this.cfg()), this.editavel(this.original())));
  v = new Validacao<'prazo'>(() => ({ prazo: this.cfg() ? avisoFaixa(this.cfg()!.prazoMinutos, 10, 1440, 'minutos') : '' }));
  escolhido(id: number | null) { return this.modelos().find(m => m.id === id) ?? null; }
  async descartar() {
    if (await this.dialogo.confirmar(PERGUNTA_DESCARTAR)) { this.cfg.set(this.original()); this.v.limpar(); }
  }

  /** O número escolhido na tela, para mostrar a situação dele fora do select (onde sairia cortada). */
  numeroEscolhido = computed(() => { const c = this.cfg(); return c?.conexoes.find(x => x.id === c.conexaoId) ?? null; });
  oficial = computed(() => {
    const c = this.cfg();
    if (!c) return false;
    const conectadas = c.conexoes.filter(x => x.conectada);
    const x = c.conexaoId ? c.conexoes.find(k => k.id === c.conexaoId) : conectadas.length === 1 ? conectadas[0] : undefined;
    return x?.canal === 'cloud_api';
  });

  modelos = computed(() => {
    const c = this.cfg();
    if (!c) return [];
    return c.conexaoId ? c.modelos.filter(m => m.conexaoId === c.conexaoId) : c.modelos;
  });

  ngOnInit() {
    this.servico.configuracao().subscribe({ next: c => { this.cfg.set(c); this.original.set(c); this.situacao.emit(resumoDoEnvio(c, 'Oferecendo vagas', 'Desligada')); }, error: e => this.erro.set(erroAo(e, 'carregar a lista de espera')) });
  }

  campo<K extends keyof AlteracaoListaEspera>(k: K, v: AlteracaoListaEspera[K]) {
    const c = this.cfg(), o = this.original();
    if (!c) return;
    // Desligar com o prazo inválido deixaria o erro num campo que não se edita: volta ao salvo.
    const volta = k === 'ativo' && !v && this.v.invalido() && o ? { prazoMinutos: o.prazoMinutos } : {};
    this.cfg.set({ ...c, ...volta, [k]: v });
  }

  numero(v: string | number | null) { this.campo('conexaoId', v ? Number(v) : null); }
  modelo(v: string | number | null) { this.campo('modeloId', v ? Number(v) : null); }

  salvar() {
    const c = this.cfg();
    if (!c || this.salvando() || !this.v.conferir()) return;
    this.salvando.set(true);
    this.servico.configurar({
      ativo: c.ativo, prazoMinutos: Number(c.prazoMinutos), conexaoId: c.conexaoId, modeloId: this.oficial() ? c.modeloId : null
    }).subscribe({
      next: novo => { this.cfg.set(novo); this.original.set(novo); this.situacao.emit(resumoDoEnvio(novo, 'Oferecendo vagas', 'Desligada')); this.salvoEm.set(horaAgora()); this.salvando.set(false); this.toast.sucesso('Lista de espera salva.'); },
      error: e => { this.toast.erro(erroAo(e, 'salvar a lista de espera')); this.salvando.set(false); }
    });
  }
}
