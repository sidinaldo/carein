import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthServico } from '../servicos/auth.servico';

/** Anexa o token e trata o 401 (sessão encerrada ou vencida): apaga a sessão deste navegador e
 *  manda para o login com o motivo que o servidor deu.
 *
 *  O login não leva token: mandar um token velho faria a API recusar por expiração, e o 401 de
 *  senha errada é resposta de FORMULÁRIO, não de sessão. */
export const interceptorToken: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthServico);
  const router = inject(Router);

  // O portal público nunca leva token: a clínica dele vem do endereço, não de quem está logado.
  const ehPortal = req.url.includes('/api/portal/');
  // A área do operador usa a chave dele (X-Chave-Admin), nunca o token de quem está logado na clínica;
  // e o 401 dela é "chave errada", não sessão vencida.
  const ehOperador = req.url.includes('/api/admin/');
  const ehPublico = ehPortal || ehOperador || req.url.includes('/auth/login')
    // Os links de convite e de nova senha: quem abre é outra pessoa, não quem está logado neste navegador.
    || req.url.includes('/api/convite/') || req.url.includes('/api/nova-senha/') || req.url.includes('/api/tv/');
  const token = ehPublico ? null : auth.token;
  const requisicao = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(requisicao).pipe(
    catchError((e: HttpErrorResponse) => {
      // Só quando o token recusado ainda é o deste navegador: a resposta atrasada de um token antigo não
      // derruba quem já entrou de novo em outra aba.
      if (e.status === 401 && !ehPublico && !req.url.includes('/auth/sair') && token === auth.token)
        auth.encerrar(typeof e.error?.erro === 'string' ? e.error.erro : 'Sua sessão foi encerrada. Entre de novo.');
      // LGPD: versão nova dos termos publicada no meio da sessão. A API recusa tudo até o aceite.
      if (e.status === 403 && e.error?.aceitePendente === true) router.navigate(['/aceite']);
      return throwError(() => e);
    })
  );
};
