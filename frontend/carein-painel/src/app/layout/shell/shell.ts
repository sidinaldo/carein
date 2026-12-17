import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastPilha } from '../../nucleo/toast/toast';
import { PlanoServico } from '../../nucleo/servicos/plano.servico';
import { Gesto } from '../../nucleo/modelos';

/** Os gestos que dão algum item no grupo "Configuração" do menu. */
export const GESTOS_DE_CONFIGURACAO: readonly Gesto[] = [
  'gerenciar_equipe', 'gerenciar_conexoes', 'gerenciar_modelos', 'gerenciar_grade',
  'gerenciar_cadastros', 'ver_pacientes', 'configurar_clinica'
];

const ROTULO_PAPEL: Record<string, string> = { dono: 'Dono', medico: 'Profissional', recepcionista: 'Recepção' };

/** A casca do painel, no padrão do shell do Nexora: topo com a clínica e quem está logado, o menu
 *  do trabalho do dia em ordem de uso, a configuração separada por último, e o Sair no rodapé fixo. */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ToastPilha],
  templateUrl: './shell.html',
  styleUrl: './shell.css'
})
export class Shell implements OnInit, OnDestroy {
  auth = inject(AuthServico);
  conexoes = inject(ConexaoServico);
  aoVivo = inject(AoVivoServico);
  private plano = inject(PlanoServico);
  /** Faixa do plano (só para o dono): piloto acabando, vencido ou em atraso. O texto é do servidor. */
  avisoPlano = signal<{ texto: string; ruim: boolean } | null>(null);

  /** O grupo "Configuração" aparece se houver pelo menos UM item nele: cada link pede o seu gesto. */
  temConfiguracao = computed(() =>
    GESTOS_DE_CONFIGURACAO.some(g => this.auth.pode(g)));

  /** O quadrado do topo: as iniciais da clínica (duas primeiras palavras que contam). */
  iniciais = computed(() => {
    const palavras = (this.auth.usuario()?.clinica?.nome ?? '')
      .split(/\s+/).filter(p => p.length > 2 || /^[A-ZÀ-Ý]/.test(p))
      .filter(p => !/^(de|da|do|das|dos|e)$/i.test(p));
    return palavras.slice(0, 2).map(p => p[0]).join('').toUpperCase() || 'C';
  });

  rotuloPapel = computed(() => ROTULO_PAPEL[this.auth.usuario()?.papel ?? ''] ?? '');

  ngOnInit() {
    // Confere a sessão (e o estado do oficial, que o operador muda sem novo login) e, para o dono,
    // se o item Templates existe. Falhas aqui não derrubam o menu.
    this.auth.atualizar().subscribe({ error: () => { } });
    if (this.auth.pode('gerenciar_conexoes') || this.auth.pode('gerenciar_modelos')) this.conexoes.listar().subscribe({ error: () => { } });
    // Agenda e conversas ao vivo para quem tem uma das duas.
    if (this.auth.pode('ver_agenda') || this.auth.pode('atender_conversas')) this.aoVivo.iniciar();
    if (this.auth.pode('configurar_clinica'))
      this.plano.obter().subscribe({
        next: p => this.avisoPlano.set(p.resumo.avisar && p.aviso
          ? { texto: p.aviso, ruim: !p.resumo.enviaAutomatico || p.resumo.estado === 'em_atraso' } : null),
        error: () => { }
      });
  }

  ngOnDestroy() { this.aoVivo.parar(); }
}
