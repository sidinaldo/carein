import { Routes } from '@angular/router';
import { guardaAutenticado, guardaDono, guardaRecepcao, guardaTemplates } from './nucleo/seguranca/guardas';

export const routes: Routes = [
  { path: 'entrar', loadComponent: () => import('./paginas/login/login').then(m => m.Login) },
  {
    path: '',
    canActivate: [guardaAutenticado],
    loadComponent: () => import('./layout/shell/shell').then(m => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'inicio' },
      { path: 'inicio', loadComponent: () => import('./paginas/inicio').then(m => m.Inicio) },
      {
        path: 'conversas', canActivate: [guardaRecepcao],
        loadComponent: () => import('./paginas/conversas/conversas').then(m => m.Conversas)
      },
      {
        path: 'conexoes', canActivate: [guardaDono],
        loadComponent: () => import('./paginas/conexao/conexao').then(m => m.Conexao)
      },
      {
        path: 'modelos', canActivate: [guardaDono, guardaTemplates],
        loadComponent: () => import('./paginas/modelos/modelos').then(m => m.Modelos)
      }
    ]
  },
  { path: '**', redirectTo: '' }
];
