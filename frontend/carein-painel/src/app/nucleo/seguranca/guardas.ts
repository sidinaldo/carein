import { inject } from '@angular/core';
import { CanActivateFn, NavigationEnd, NavigationSkipped, Router } from '@angular/router';
import { catchError, filter, map, of, take } from 'rxjs';
import { AuthServico } from '../servicos/auth.servico';
import { ConexaoServico } from '../servicos/conexao.servico';
import { LgpdServico } from '../servicos/lgpd.servico';
import { ToastServico } from '../toast/toast.servico';
import { Gesto } from '../modelos';

export const SEM_ACESSO = 'Você não tem acesso a essa tela. Se precisar dela, fale com o dono da clínica.';

/** A tela de um gesto: só abre para quem o servidor diz que pode. Quem recusa de verdade é a
 *  política da rota na API. Quem não pode volta para o Início com um aviso do porquê. */
export const guardaGesto = (gesto: Gesto): CanActivateFn => () => {
  if (inject(AuthServico).pode(gesto)) return true;
  const router = inject(Router);
  const toast = inject(ToastServico);
  // Só depois de chegar: pelo endereço direto, o painel ainda está carregando e o tempo do aviso
  // correria sem ninguém ver. Quem já estava no Início não navega (`NavigationSkipped`).
  router.events.pipe(filter(e => e instanceof NavigationEnd || e instanceof NavigationSkipped), take(1))
    .subscribe(() => { if (router.url.startsWith('/inicio')) toast.aviso(SEM_ACESSO); });
  return router.createUrlTree(['/inicio']);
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
  // Volta para a Conexão dizendo o porquê (a tela mostra o aviso), em vez de só trocar de página.
  const barrar = router.createUrlTree(['/conexoes'], { queryParams: { sem: 'modelos' } });
  return conexoes.listar().pipe(
    map(r => r.templatesVisiveis ? true : barrar),
    catchError(() => of(barrar)));
};

/** LGPD: com documento vigente sem aceite, a pessoa vai para o aceite antes de entrar. Quem recusa
 *  de verdade é o filtro da API; aqui só se evita a tela cheia de 403. Falha de rede deixa passar. */
export const guardaAceite: CanActivateFn = () => {
  const router = inject(Router);
  const auth = inject(AuthServico);
  return inject(LgpdServico).pendencias().pipe(
    map(p => p.pendentes.length ? router.createUrlTree(['/aceite']) : true),
    // Se a falha foi a sessão encerrada, não abre a casca nem por um instante.
    catchError(() => of(auth.autenticado() ? true : router.createUrlTree(['/entrar']))));
};
