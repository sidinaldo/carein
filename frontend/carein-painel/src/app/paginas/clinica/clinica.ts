import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClinicaServico } from '../../nucleo/servicos/equipe.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { DadosClinica, Onboarding } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { LembretesClinica } from './lembretes';
import { ListaEsperaClinica } from './lista-espera-config';
import { PaineisTvClinica } from './paineis-tv';
import { PlanoClinica } from './plano';
import { Situacao } from '../../nucleo/ui/situacao';

/** OS DADOS DA CLÍNICA e os primeiros passos (Fase 2, bloco 1). Só o dono abre. O endereço do
 *  portal (slug) não se edita aqui. Os passos vêm do servidor, derivados do estado real. */
@Component({
  selector: 'app-clinica',
  imports: [FormsModule, LembretesClinica, ListaEsperaClinica, PaineisTvClinica, PlanoClinica, Situacao],
  templateUrl: './clinica.html',
  styleUrl: './clinica.css'
})
export class ClinicaPagina implements OnInit {
  private servico = inject(ClinicaServico);
  private auth = inject(AuthServico);
  private toast = inject(ToastServico);

  dados = signal<DadosClinica | null>(null);
  passos = signal<Onboarding | null>(null);
  erro = signal('');
  salvando = signal(false);

  readonly fusos = ['America/Fortaleza', 'America/Recife', 'America/Bahia', 'America/Sao_Paulo', 'America/Belem',
    'America/Manaus', 'America/Cuiaba', 'America/Campo_Grande', 'America/Porto_Velho', 'America/Boa_Vista',
    'America/Rio_Branco', 'America/Noronha'];

  ngOnInit() {
    this.carregar();
    this.carregarPassos();
  }

  carregar() {
    this.erro.set('');
    this.servico.obter().subscribe({ next: d => this.dados.set(d), error: e => this.erro.set(erroAo(e, 'carregar a clínica')) });
  }

  linkPortal(slug: string) { return `${location.origin}/agendar/${slug}`; }

  feitos(p: Onboarding) { return p.passos.filter(s => s.feito).length; }
  /** Atalho do índice: rola até a seção sem trocar de rota. */
  ir(ev: Event, id: string) {
    ev.preventDefault();
    document.getElementById(id)?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'start' });
  }

  carregarPassos() { this.servico.primeirosPassos().subscribe({ next: p => this.passos.set(p), error: () => { } }); }

  campo<K extends keyof DadosClinica>(k: K, v: DadosClinica[K]) {
    const d = this.dados();
    if (d) this.dados.set({ ...d, [k]: v });
  }

  salvar() {
    const d = this.dados();
    if (!d) return;
    this.salvando.set(true);
    this.servico.alterar({ nome: d.nome, fusoHorario: d.fusoHorario, telefone: d.telefone, emailContato: d.emailContato, endereco: d.endereco,
      antecedenciaMinimaMinutos: Number(d.antecedenciaMinimaMinutos) || 0,
      portalAtivo: !!d.portalAtivo, portalExigeAprovacao: !!d.portalExigeAprovacao, portalDiasAFrente: Number(d.portalDiasAFrente) || 30 })
      .subscribe({
        next: novo => {
          this.dados.set(novo); this.salvando.set(false); this.toast.sucesso('Dados da clínica salvos.');
          this.carregarPassos(); this.auth.atualizar().subscribe({ error: () => { } });
        },
        error: e => { this.toast.erro(erroAo(e, 'salvar os dados da clínica')); this.salvando.set(false); }
      });
  }
}
