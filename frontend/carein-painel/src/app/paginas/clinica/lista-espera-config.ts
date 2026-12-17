import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ListaEsperaServico } from '../../nucleo/servicos/lista-espera.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { AlteracaoListaEspera, ConfiguracaoListaEspera } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

/** A LISTA DE ESPERA na tela da clínica (Fase 3, bloco 4): ligar, prazo para responder, número e
 *  template do número oficial. Desligada até a clínica ligar; os avisos vêm do servidor. */
@Component({
  selector: 'app-lista-espera-clinica',
  imports: [FormsModule],
  templateUrl: './lista-espera-config.html',
  styleUrl: '../equipe/equipe.css'
})
export class ListaEsperaClinica implements OnInit {
  private servico = inject(ListaEsperaServico);
  private toast = inject(ToastServico);

  cfg = signal<ConfiguracaoListaEspera | null>(null);
  erro = signal('');
  salvando = signal(false);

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
    this.servico.configuracao().subscribe({ next: c => this.cfg.set(c), error: e => this.erro.set(erroAo(e, 'carregar a lista de espera')) });
  }

  campo<K extends keyof AlteracaoListaEspera>(k: K, v: AlteracaoListaEspera[K]) {
    const c = this.cfg();
    if (c) this.cfg.set({ ...c, [k]: v });
  }

  numero(v: string | number | null) { this.campo('conexaoId', v ? Number(v) : null); }
  modelo(v: string | number | null) { this.campo('modeloId', v ? Number(v) : null); }
  status(s: string) { return s === 'aprovado' ? 'aprovado' : s === 'enviado' ? 'em revisão na Meta' : s; }

  salvar() {
    const c = this.cfg();
    if (!c) return;
    this.salvando.set(true);
    this.servico.configurar({
      ativo: c.ativo, prazoMinutos: Number(c.prazoMinutos), conexaoId: c.conexaoId, modeloId: this.oficial() ? c.modeloId : null
    }).subscribe({
      next: novo => { this.cfg.set(novo); this.salvando.set(false); this.toast.sucesso('Lista de espera salva.'); },
      error: e => { this.toast.erro(erroAo(e, 'salvar a lista de espera')); this.salvando.set(false); }
    });
  }
}
