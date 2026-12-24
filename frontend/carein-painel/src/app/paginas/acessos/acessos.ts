import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Acesso, PessoaDoHistorico } from '../../nucleo/modelos';
import { AcessosServico } from '../../nucleo/servicos/acessos.servico';
import { Situacao } from '../../nucleo/ui/situacao';
import { erroAo } from '../../nucleo/erros';

/** O HISTÓRICO DE ACESSOS: quem entrou, quando, de que navegador e IP, e como a sessão acabou; e as
 *  tentativas que não entraram. A frase de cada situação vem pronta do servidor. */
@Component({
  selector: 'app-acessos',
  imports: [DatePipe, FormsModule, RouterLink, Situacao],
  templateUrl: './acessos.html',
  styleUrl: './acessos.css'
})
export class Acessos implements OnInit {
  private servico = inject(AcessosServico);

  acessos = signal<Acesso[]>([]);
  pessoas = signal<PessoaDoHistorico[]>([]);
  pessoa = signal<number | null>(null);
  temMais = signal(false);
  carregando = signal(true);
  erro = signal('');
  private pagina = 1;

  ngOnInit() { this.carregar(1); }

  filtrar(id: number | null) { this.pessoa.set(id); this.carregar(1); }
  tentarDeNovo() { this.carregar(this.pagina); }
  mais() { this.carregar(this.pagina + 1); }

  private carregar(pagina: number) {
    const pessoa = this.pessoa();
    this.pagina = pagina;
    this.carregando.set(true);
    this.erro.set('');
    if (pagina === 1) this.acessos.set([]);
    this.servico.historico(pagina, pessoa).subscribe({
      next: h => {
        if (pessoa !== this.pessoa()) return; // trocou o filtro enquanto carregava
        // Um acesso novo empurra a lista: a página seguinte pode repetir linha que já está na tela.
        const ja = new Set(this.acessos().map(a => a.id));
        this.acessos.update(a => [...a, ...h.acessos.filter(x => !ja.has(x.id))]);
        this.pessoas.set(h.pessoas);
        this.temMais.set(h.temMais);
        this.carregando.set(false);
      },
      error: e => { this.erro.set(erroAo(e, 'carregar o histórico de acessos')); this.carregando.set(false); }
    });
  }

  tom(a: Acesso) {
    if (a.situacao === 'aberta') return 'tom_ok';
    if (['senha_errada', 'bloqueado', 'desativado'].includes(a.situacao)) return 'tom_atencao';
    return ['outro_login', 'link_gerado', 'link_usado'].includes(a.situacao) ? 'tom_info' : 'tom_neutro';
  }

  /** Os endereços do próprio computador só aparecem quando o CareIn roda nele. */
  ip(a: Acesso) { return !a.ip ? 'Não informado' : ['::1', '127.0.0.1'].includes(a.ip) ? `${a.ip} (acesso local)` : a.ip; }
}
