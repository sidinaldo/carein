import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthServico } from '../servicos/auth.servico';
import { ConexaoServico } from '../servicos/conexao.servico';
import { Gesto } from '../modelos';

/** A tela de um gesto: só abre para quem o servidor diz que pode. Quem recusa de verdade é a
 *  política da rota na API. */
export const guardaGesto = (gesto: Gesto): CanActivateFn => () => {
  const auth = inject(AuthServico);
  return auth.pode(gesto) ? true : inject(Router).createUrlTree(['/inicio']);
};

/** Sem sessão, não entra. */
export const guardaAutenticado: CanActivateFn = () => {
  const auth = inject(AuthServico);
  return auth.autenticado() ? true : inject(Router).createUrlTree(['/entrar']);
};

/** Telas do dono (conexões). Defesa em profundidade: quem recusa de verdade é a política
 *  `SoDono` da rota na API; aqui a tela só não abre para quem levaria 403. */
export const guardaDono: CanActivateFn = guardaGesto('gerenciar_conexoes');

/** A caixa de conversas: quem atende (dono e recepcionista). Quem recusa de verdade é a política
 *  `Recepcao` da API. */
export const guardaRecepcao: CanActivateFn = guardaGesto('atender_conversas');

/** A tela de templates só existe quando o SERVIDOR diz (`templatesVisiveis`: oficial liberado pelo
 *  operador e um número oficial). Link salvo numa clínica sem ela volta para as conexões. */
export const guardaTemplates: CanActivateFn = () => {
  const conexoes = inject(ConexaoServico);
  const router = inject(Router);
  const barrar = router.createUrlTree(['/conexoes']);
  return conexoes.listar().pipe(
    map(r => r.templatesVisiveis ? true : barrar),
    catchError(() => of(barrar)));
};
