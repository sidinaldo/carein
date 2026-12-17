import { Component, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastPilha } from '../../nucleo/toast/toast';
import { PlanoServico } from '../../nucleo/servicos/plano.servico';

/** A casca do painel: menu lateral e a área da página. Reduzida do shell do Nexora ao que a Fase 1
 *  tem: as conexões de WhatsApp (dono) e, só quando o servidor diz, os templates. As outras telas
 *  entram nas próximas fases. */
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
