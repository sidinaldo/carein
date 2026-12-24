import { guardaAlteracoes } from './nucleo/ui/formulario';
import { Routes } from '@angular/router';
import { guardaAceite, guardaAutenticado, guardaDono, guardaGesto, guardaRecepcao, guardaTemplates } from './nucleo/seguranca/guardas';

export const routes: Routes = [
  { path: 'entrar', loadComponent: () => import('./paginas/login/login').then(m => m.Login) },
  // O link do convite: público, o token vem no FRAGMENTO (#...), que o navegador nunca manda a servidor.
  { path: 'convite', loadComponent: () => import('./paginas/convite/convite').then(m => m.AceitarConvite) },
  { path: 'nova-senha', loadComponent: () => import('./paginas/nova-senha/nova-senha').then(m => m.NovaSenha) },
  // O portal do paciente: público, sem menu, a clínica vem do endereço.
  // A TV da sala de espera: pública, sem menu; o token do painel vem no FRAGMENTO (#t=...).
  // LGPD: termos e privacidade são públicos; o aceite pede sessão, mas fica fora do menu.
  { path: 'termos', data: { tipo: 'termos_uso' }, loadComponent: () => import('./paginas/legal/documento').then(m => m.DocumentoPublico) },
  { path: 'privacidade', data: { tipo: 'politica_privacidade' }, loadComponent: () => import('./paginas/legal/documento').then(m => m.DocumentoPublico) },
  { path: 'aceite', canActivate: [guardaAutenticado], loadComponent: () => import('./paginas/legal/aceite').then(m => m.AceiteLegalPagina) },
  { path: 'operador', loadComponent: () => import('./paginas/operador/operador').then(m => m.OperadorPagina) },
  { path: 'tv', loadComponent: () => import('./paginas/tv/tv').then(m => m.TelaTvPagina) },
  { path: 'agendar/:slug', loadComponent: () => import('./paginas/portal/portal').then(m => m.Portal) },
  {
    path: '',
    canActivate: [guardaAutenticado, guardaAceite],
    loadComponent: () => import('./layout/shell/shell').then(m => m.Shell),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'inicio' },
      { path: 'inicio', loadComponent: () => import('./paginas/painel/painel').then(m => m.Painel) },
      {
        path: 'conversas', canActivate: [guardaRecepcao],
        loadComponent: () => import('./paginas/conversas/conversas').then(m => m.Conversas)
      },
      {
        path: 'conexoes', canActivate: [guardaDono],
        loadComponent: () => import('./paginas/conexao/conexao').then(m => m.Conexao)
      },
      {
        path: 'equipe', canActivate: [guardaGesto('gerenciar_equipe')],
        loadComponent: () => import('./paginas/equipe/equipe').then(m => m.Equipe)
      },
      { path: 'minha-conta', loadComponent: () => import('./paginas/minha-conta/minha-conta').then(m => m.MinhaConta) },
      {
        path: 'acessos', canActivate: [guardaGesto('ver_trilha')],
        loadComponent: () => import('./paginas/acessos/acessos').then(m => m.Acessos)
      },
      {
        path: 'plano', canActivate: [guardaGesto('configurar_clinica')],
        loadComponent: () => import('./paginas/plano/plano-pagina').then(m => m.PlanoPagina)
      },
      {
        path: 'clinica', canActivate: [guardaGesto('configurar_clinica')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/clinica/clinica').then(m => m.ClinicaPagina)
      },
      {
        path: 'implantacao', canActivate: [guardaGesto('configurar_clinica')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/implantacao/implantacao').then(m => m.ImplantacaoPagina)
      },
      {
        path: 'modelo-da-clinica', canActivate: [guardaGesto('configurar_clinica')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/modelo-clinica/modelo-clinica').then(m => m.ModeloClinicaPagina)
      },
      {
        path: 'cadastros', canActivate: [guardaGesto('gerenciar_cadastros')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/cadastros/cadastros').then(m => m.Cadastros)
      },
      {
        path: 'agenda', canActivate: [guardaGesto('ver_agenda')],
        loadComponent: () => import('./paginas/agenda/agenda').then(m => m.Agenda)
      },
      {
        path: 'sala-de-espera', canActivate: [guardaGesto('ver_agenda')],
        loadComponent: () => import('./paginas/sala-de-espera/sala-de-espera').then(m => m.SalaDeEsperaPagina)
      },
      {
        path: 'privacidade-lgpd', canActivate: [guardaGesto('ver_pacientes')],
        loadComponent: () => import('./paginas/lgpd/lgpd').then(m => m.LgpdPagina)
      },
      {
        path: 'pacientes/:id/prontuario', canActivate: [guardaGesto('ler_prontuario')],
        loadComponent: () => import('./paginas/prontuario/prontuario').then(m => m.ProntuarioPagina)
      },
      {
        path: 'importar-agenda', canActivate: [guardaGesto('configurar_clinica')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/importar-agenda/importar-agenda-pagina').then(m => m.ImportarAgendaPagina)
      },
      {
        path: 'importar-contatos', canActivate: [guardaGesto('configurar_clinica')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/importar-contatos/importar-contatos-pagina').then(m => m.ImportarContatosPagina)
      },
      {
        path: 'pacientes', canActivate: [guardaGesto('ver_pacientes')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/pacientes/pacientes').then(m => m.Pacientes)
      },
      {
        path: 'lista-espera', canActivate: [guardaGesto('agendar')],
        loadComponent: () => import('./paginas/lista-espera/lista-espera').then(m => m.ListaEsperaPagina)
      },
      {
        path: 'grade', canActivate: [guardaGesto('gerenciar_grade')], canDeactivate: [guardaAlteracoes],
        loadComponent: () => import('./paginas/grade/grade').then(m => m.GradePagina)
      },
      {
        path: 'modelos', canActivate: [guardaGesto('gerenciar_modelos'), guardaTemplates],
        loadComponent: () => import('./paginas/modelos/modelos').then(m => m.Modelos)
      }
    ]
  },
  { path: '**', redirectTo: '' }
];
