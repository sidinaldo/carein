import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { TvServico } from '../../nucleo/servicos/tv.servico';
import { ToastServico } from '../../nucleo/toast/toast.servico';
import { PainelTv } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';

/** OS PAINÉIS DE TV na tela da clínica (Fase 4, bloco 2): criar mostra o endereço UMA vez; revogar
 *  apaga a TV na próxima leitura (até 10 s). */
@Component({
  selector: 'app-paineis-tv',
  imports: [FormsModule],
  templateUrl: './paineis-tv.html',
  styleUrls: ['./clinica.css', './paineis-tv.css']
})
export class PaineisTvClinica implements OnInit {
  private servico = inject(TvServico);
  private toast = inject(ToastServico);

  paineis = signal<PainelTv[]>([]);
  nome = signal('TV da recepção');
  link = signal<string | null>(null);
  erro = signal('');
  /** Revogar desliga a TV de vez: pede confirmação. */
  revogando = signal<number | null>(null);

  ngOnInit() { this.carregar(); }
  carregar() {
    this.servico.listar().subscribe({ next: p => this.paineis.set(p), error: e => this.erro.set(erroAo(e, 'carregar os painéis de TV')) });
  }
  criar() {
    this.servico.criar(this.nome()).subscribe({
      next: c => { this.link.set(`${location.origin}/tv#t=${c.token}`); this.toast.sucesso('Painel criado. Copie o endereço agora: ele não aparece de novo.'); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'criar o painel'))
    });
  }
  copiar() { const l = this.link(); if (l) navigator.clipboard?.writeText(l).then(() => this.toast.sucesso('Endereço copiado.'), () => { }); }
  revogar(p: PainelTv) {
    this.servico.revogar(p.id).subscribe({
      next: () => { this.toast.sucesso(`${p.nome} desligado.`); this.carregar(); },
      error: e => this.toast.erro(erroAo(e, 'revogar o painel'))
    });
  }
}
