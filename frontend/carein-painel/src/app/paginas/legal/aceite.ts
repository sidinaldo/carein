import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { LgpdServico } from '../../nucleo/servicos/lgpd.servico';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { DocumentoLegal } from '../../nucleo/modelos';
import { erroAo } from '../../nucleo/erros';
import { paragrafos } from './documento';
import { dataBr } from '../../nucleo/ui/texto';

const NOMES: Record<string, string> = {
  termos_uso: 'Termos de uso', politica_privacidade: 'Política de privacidade', contrato_operador: 'Contrato de tratamento de dados (operador e controlador)'
};

/** O ACEITE (LGPD): o que falta aceitar vem do servidor, cada documento com a sua caixa. Aceito, volta
 *  para o sistema. O registro (versão, data, IP) é feito na API. */
@Component({
  selector: 'app-aceite-legal',
  templateUrl: './aceite.html',
  styleUrl: './aceite.css'
})
export class AceiteLegalPagina implements OnInit {
  private servico = inject(LgpdServico);
  private router = inject(Router);
  auth = inject(AuthServico);

  pendentes = signal<DocumentoLegal[]>([]);
  marcados = signal<Set<number>>(new Set());
  erro = signal('');
  enviando = signal(false);
  carregado = signal(false);
  todos = computed(() => this.pendentes().length > 0 && this.pendentes().every(d => this.marcados().has(d.id)));
  paragrafos = paragrafos;
  br = dataBr;

  ngOnInit() { this.carregar(); }
  carregar() {
    this.erro.set('');
    this.servico.pendencias().subscribe({
      next: p => { this.pendentes.set(p.pendentes); this.carregado.set(true); if (!p.pendentes.length) this.router.navigate(['/inicio']); },
      error: e => this.erro.set(erroAo(e, 'carregar os documentos'))
    });
  }
  nome(tipo: string) { return NOMES[tipo] ?? tipo; }
  marcar(id: number, v: boolean) {
    const s = new Set(this.marcados());
    if (v) s.add(id); else s.delete(id);
    this.marcados.set(s);
  }
  aceitar() {
    this.enviando.set(true);
    this.servico.aceitar([...this.marcados()]).subscribe({
      next: () => this.router.navigate(['/inicio']),
      error: e => { this.enviando.set(false); this.erro.set(erroAo(e, 'registrar o aceite')); }
    });
  }
}
