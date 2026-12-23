import { Component, OnInit, inject, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { PainelTv } from '../../nucleo/modelos';
import { LinkTvCampo } from '../../nucleo/ui/link-tv';
import { TrazerParaVista } from '../../nucleo/ui/trazer-para-vista';
import { erroAo } from '../../nucleo/erros';

/** OS PAINÉIS DE TV na tela da clínica (Fase 4, bloco 2): cada painel ligado mostra o endereço; revogar
 *  apaga a TV na próxima leitura (até 10 s). */
@Component({
  selector: 'app-paineis-tv',
  imports: [FormsModule, LinkTvCampo, TrazerParaVista],
  templateUrl: './paineis-tv.html',
  styleUrls: ['./clinica.css', './paineis-tv.css']
})
export class PaineisTvClinica implements OnInit {
  private servico = inject(TvServico);
  private toast = inject(ToastServico);

  paineis = signal<PainelTv[]>([]);
  nome = signal('TV da recepção');
  /** Token de cada painel ligado; nulo = painel antigo, sem endereço guardado. */
  tokens = signal<Record<number, string | null>>({});
  erro = signal('');
  carregado = signal(false);
  /** Quantas TVs estão ligadas: o menu da Clínica mostra. */
  ligadas = output<number>();
  /** Revogar desliga a TV de vez: pede confirmação. */
  revogando = signal<number | null>(null);

  ngOnInit() { this.carregar(); }
  carregar() {
    forkJoin([this.servico.listar(), this.servico.links()]).subscribe({
      next: ([p, l]) => { this.tokens.set(Object.fromEntries(l.map(x => [x.id, x.token]))); this.paineis.set(p); this.carregado.set(true); this.erro.set(''); this.ligadas.emit(p.filter(x => x.ativo).length); },
      error: e => this.erro.set(erroAo(e, 'carregar os painéis de TV'))
    });
  }
  criar() {
    this.servico.criar(this.nome()).subscribe({
      next: () => { this.toast.sucesso('Painel criado. Abra o endereço no navegador da TV.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'criar a TV'))
    });
  }
  revogar(p: PainelTv) {
    this.servico.revogar(p.id).subscribe({
      next: () => { this.toast.sucesso(`${p.nome} desligado.`); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'desligar a TV'))
    });
  }
}
