import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ConversaAberta, PaginaConversas, ResultadoEnvio } from '../modelos';

/** A caixa de conversas da recepção (`api/conversas`). A regra de envio é do servidor. */
@Injectable({ providedIn: 'root' })
export class ConversaServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/conversas`;

  /** `busca`: nome (do perfil ou do paciente com o número) ou pedaço do telefone. */
  listar(pagina = 1, busca = ''): Observable<PaginaConversas> {
    const params: Record<string, string | number> = { pagina };
    if (busca.trim()) params['busca'] = busca.trim();
    return this.http.get<PaginaConversas>(this.base, { params });
  }

  abrir(id: number, antes?: number): Observable<ConversaAberta> {
    return this.http.get<ConversaAberta>(`${this.base}/${id}`, antes ? { params: { antes } } : {});
  }

  marcarLida(id: number): Observable<void> {
    return this.http.post<void>(`${this.base}/${id}/lida`, {});
  }

  enviarTexto(id: number, texto: string): Observable<ResultadoEnvio> {
    return this.http.post<ResultadoEnvio>(`${this.base}/${id}/mensagens`, { texto });
  }

  enviarModelo(id: number, modeloId: number): Observable<ResultadoEnvio> {
    return this.http.post<ResultadoEnvio>(`${this.base}/${id}/modelo`, { modeloId });
  }

  /** Multipart: o arquivo e a legenda. A API confere tipo (pelo conteúdo), tamanho e janela. */
  enviarAnexo(id: number, arquivo: File, legenda: string): Observable<ResultadoEnvio> {
    const f = new FormData();
    f.append('arquivo', arquivo, arquivo.name);
    if (legenda.trim()) f.append('legenda', legenda.trim());
    return this.http.post<ResultadoEnvio>(`${this.base}/${id}/anexos`, f);
  }

  alterarOptOut(id: number, ativo: boolean, motivo?: string): Observable<void> {
    return this.http.put<void>(`${this.base}/${id}/opt-out`, { ativo, motivo: motivo ?? null });
  }

  /** O anexo vem com o token (o interceptor põe), como blob: nunca há URL pública. */
  baixarMidia(mensagemId: number): Observable<Blob> {
    return this.http.get(`${API}/midias/${mensagemId}`, { responseType: 'blob' });
  }
}
