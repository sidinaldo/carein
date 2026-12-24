import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ConferenciaDeContatos, ContatosImportados, EfeitoDeDesfazer, PedidoDeContatos, TelaDeContatos } from '../modelos';

/** Importar a base de pacientes. Ler e conferir não gravam; importar não envia mensagem. */
@Injectable({ providedIn: 'root' })
export class ContatosServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/contatos`;

  tela(): Observable<TelaDeContatos> { return this.http.get<TelaDeContatos>(this.base); }
  ler(origem: File | string, ddd: string): Observable<ConferenciaDeContatos> {
    const f = new FormData();
    if (typeof origem === 'string') f.append('texto', origem); else f.append('arquivo', origem, origem.name);
    if (ddd) f.append('dddPadrao', ddd);
    return this.http.post<ConferenciaDeContatos>(`${this.base}/ler`, f);
  }
  conferir(p: PedidoDeContatos): Observable<ConferenciaDeContatos> { return this.http.post<ConferenciaDeContatos>(`${this.base}/conferir`, p); }
  importar(p: PedidoDeContatos): Observable<ContatosImportados> { return this.http.post<ContatosImportados>(`${this.base}/importar`, p); }
  efeito(id: number): Observable<EfeitoDeDesfazer> { return this.http.get<EfeitoDeDesfazer>(`${this.base}/importacoes/${id}/desfazer`); }
  desfazer(id: number): Observable<EfeitoDeDesfazer> { return this.http.post<EfeitoDeDesfazer>(`${this.base}/importacoes/${id}/desfazer`, null); }
}
