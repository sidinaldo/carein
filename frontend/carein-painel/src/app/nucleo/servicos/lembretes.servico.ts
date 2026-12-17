import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { AlteracaoLembretes, ConfiguracaoLembretes } from '../modelos';

/** A configuração dos lembretes (`api/lembretes/configuracao`): só quem configura a clínica. */
@Injectable({ providedIn: 'root' })
export class LembretesServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/lembretes/configuracao`;

  obter(): Observable<ConfiguracaoLembretes> { return this.http.get<ConfiguracaoLembretes>(this.base); }
  alterar(a: AlteracaoLembretes): Observable<ConfiguracaoLembretes> { return this.http.put<ConfiguracaoLembretes>(this.base, a); }
}
