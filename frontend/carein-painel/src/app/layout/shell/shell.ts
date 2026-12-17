import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { ConexaoServico } from '../../nucleo/servicos/conexao.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';
import { ToastPilha } from '../../nucleo/toast/toast';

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

  ngOnInit() {
    // Confere a sessão (e o estado do oficial, que o operador muda sem novo login) e, para o dono,
    // se o item Templates existe. Falhas aqui não derrubam o menu.
    this.auth.atualizar().subscribe({ error: () => { } });
    if (this.auth.pode('gerenciar_conexoes') || this.auth.pode('gerenciar_modelos')) this.conexoes.listar().subscribe({ error: () => { } });
    // Agenda e conversas ao vivo para quem tem uma das duas.
    if (this.auth.pode('ver_agenda') || this.auth.pode('atender_conversas')) this.aoVivo.iniciar();
  }

  ngOnDestroy() { this.aoVivo.parar(); }
}
