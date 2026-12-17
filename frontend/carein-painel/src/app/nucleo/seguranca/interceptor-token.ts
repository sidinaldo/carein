import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthServico } from '../servicos/auth.servico';

/** Anexa o token e trata o 401 (sessão vencida): derruba a sessão e manda para o login.
 *
 *  O login não leva token: mandar um token velho faria a API recusar por expiração, e o 401 de
 *  senha errada é resposta de FORMULÁRIO, não de sessão. */
export const interceptorToken: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthServico);
  const router = inject(Router);

  const ehPublico = req.url.includes('/auth/login');
  const token = ehPublico ? null : auth.token;
  const requisicao = token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req;

  return next(requisicao).pipe(
    catchError((e: HttpErrorResponse) => {
      if (e.status === 401 && !ehPublico) {
        auth.limpar();
        router.navigate(['/entrar']);
      }
      return throwError(() => e);
    })
  );
};
