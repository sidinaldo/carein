import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ToastServico } from './toast.servico';

/** A pilha de toasts. Fica no shell e nas páginas públicas — qualquer lugar que possa
 *  receber aviso sem clique do usuário. */
@Component({
  selector: 'app-toast',
  standalone: true,
  imports: [RouterLink],
  template: `
    <div class="pilha" role="status" aria-live="polite">
      @for (t of servico.toasts(); track t.id) {
        <div class="toast toast-{{ t.tipo }}">
          <span>
            {{ t.texto }}
            <!-- NEG-XX: o atalho do aviso que pede ação. Clicar leva e fecha. -->
            @if (t.acao; as acao) {
              <a class="acao" [routerLink]="acao.link" [queryParams]="acao.consulta ?? null"
                 (click)="servico.fechar(t.id)">{{ acao.rotulo }}</a>
            }
          </span>
          <button type="button" class="fechar" (click)="servico.fechar(t.id)"
                  aria-label="Fechar aviso">×</button>
        </div>
      }
    </div>
  `,
  styles: [`
    .pilha {
      position: fixed; z-index: 100; right: 20px; bottom: 20px;
      display: flex; flex-direction: column; gap: 8px; max-width: 380px;
    }
    /* no celular, acima da barra de navegação de baixo */
    @media (max-width: 860px) {
      .pilha { left: 12px; right: 12px; max-width: none; bottom: calc(76px + env(safe-area-inset-bottom)); }
    }
    .toast {
      display: flex; align-items: flex-start; gap: 10px;
      padding: 11px 14px; border-radius: 10px; font-size: 14px;
      background: var(--cor-superficie); color: var(--cor-texto);
      border: 1px solid var(--cor-borda);
      box-shadow: 0 8px 24px color-mix(in srgb, var(--cor-sombra) 16%, transparent);
      animation: entra .16s ease-out;
    }
    .toast-sucesso { border-left: 3px solid var(--cor-sucesso); }
    .toast-erro { border-left: 3px solid var(--cor-erro); color: var(--cor-erro); }
    .toast-info { border-left: 3px solid var(--cor-info); }
    .acao { display: block; margin-top: 4px; font-weight: 600; color: var(--cor-primaria-hover); }
    .fechar {
      background: none; border: 0; padding: 0; margin-left: auto;
      color: var(--cor-texto-suave); font-size: 18px; line-height: 1; cursor: pointer;
    }
    @keyframes entra { from { opacity: 0; transform: translateY(6px); } to { opacity: 1; transform: none; } }
  `]
})
export class ToastPilha {
  servico = inject(ToastServico);
}
