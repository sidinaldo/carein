import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API } from '../api-base';
import { ConviteGerado, ConviteParaAceitar, DadosClinica, LinkNovaSenhaGerado, MembroEquipe, NovaSenhaParaCriar, Onboarding, PapelExplicado, PermissoesDoMembro } from '../modelos';

/** A equipe (`api/equipe`, só o dono) e o aceite do convite (`api/convite`, anônimo). */
@Injectable({ providedIn: 'root' })
export class EquipeServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/equipe`;

  listar(): Observable<MembroEquipe[]> { return this.http.get<MembroEquipe[]>(this.base); }
  papeis(): Observable<PapelExplicado[]> { return this.http.get<PapelExplicado[]>(`${this.base}/papeis`); }
  convidar(nome: string, email: string, papel: string): Observable<ConviteGerado> {
    return this.http.post<ConviteGerado>(`${this.base}/convites`, { nome, email, papel });
  }
  renovarConvite(id: number): Observable<ConviteGerado> { return this.http.post<ConviteGerado>(`${this.base}/${id}/convite`, {}); }
  mudarPapel(id: number, papel: string): Observable<MembroEquipe> { return this.http.put<MembroEquipe>(`${this.base}/${id}/papel`, { papel }); }
  alterarAtivo(id: number, ativo: boolean): Observable<MembroEquipe> { return this.http.put<MembroEquipe>(`${this.base}/${id}/ativo`, { ativo }); }
  permissoes(id: number): Observable<PermissoesDoMembro> { return this.http.get<PermissoesDoMembro>(`${this.base}/${id}/permissoes`); }
  alterarPermissao(id: number, permissao: string, concedida: boolean | null): Observable<PermissoesDoMembro> {
    return this.http.put<PermissoesDoMembro>(`${this.base}/${id}/permissoes`, { permissao, concedida });
  }

  /** O link para quem esqueceu a senha: uso único, prazo curto. */
  gerarNovaSenha(id: number): Observable<LinkNovaSenhaGerado> { return this.http.post<LinkNovaSenhaGerado>(`${this.base}/${id}/nova-senha`, {}); }
  consultarNovaSenha(token: string): Observable<NovaSenhaParaCriar> {
    return this.http.post<NovaSenhaParaCriar>(`${API}/nova-senha/consultar`, { token });
  }
  criarNovaSenha(token: string, senha: string): Observable<void> {
    return this.http.post<void>(`${API}/nova-senha/criar`, { token, senha });
  }

  consultarConvite(token: string): Observable<ConviteParaAceitar> {
    return this.http.post<ConviteParaAceitar>(`${API}/convite/consultar`, { token });
  }
  aceitarConvite(token: string, senha: string): Observable<void> {
    return this.http.post<void>(`${API}/convite/aceitar`, { token, senha });
  }
}

/** A clínica do token (`api/clinica`). */
@Injectable({ providedIn: 'root' })
export class ClinicaServico {
  private http = inject(HttpClient);
  private readonly base = `${API}/clinica`;

  obter(): Observable<DadosClinica> { return this.http.get<DadosClinica>(this.base); }
  alterar(d: Omit<DadosClinica, 'id' | 'slug' | 'tipoNome'>): Observable<DadosClinica> { return this.http.put<DadosClinica>(this.base, d); }
  primeirosPassos(): Observable<Onboarding> { return this.http.get<Onboarding>(`${this.base}/primeiros-passos`); }
}

/** Os nomes dos gestos e papéis para gente. */
export const NOMES_GESTOS: Record<string, string> = {
  configurar_clinica: 'Configurar a clínica', gerenciar_equipe: 'Gerenciar a equipe', ver_trilha: 'Ver o histórico de acessos',
  gerenciar_conexoes: 'Gerenciar os números de WhatsApp', gerenciar_modelos: 'Gerenciar modelos de mensagem',
  atender_conversas: 'Atender conversas', gerenciar_cadastros: 'Cadastrar profissionais e tipos de consulta',
  gerenciar_grade: 'Montar grade e bloqueios', ver_agenda: 'Ver a agenda', agendar: 'Marcar, remarcar e cancelar',
  forcar_encaixe: 'Marcar encaixe', ver_pacientes: 'Ver pacientes', gerenciar_pacientes: 'Cadastrar e editar pacientes',
  ler_prontuario: 'Ler o prontuário', escrever_prontuario: 'Escrever no prontuário'
};
export const NOMES_PAPEIS: Record<string, string> = { dono: 'Dono', recepcionista: 'Recepção', medico: 'Médico' };
