import {
  ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners, provideZonelessChangeDetection
} from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { registerLocaleData } from '@angular/common';
import ptBr from '@angular/common/locales/pt';
import { routes } from './app.routes';
import { interceptorToken } from './nucleo/seguranca/interceptor-token';

// Datas em dd/MM/aaaa. Sem isto o DatePipe formata em MM/dd.
registerLocaleData(ptBr);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideZonelessChangeDetection(),
    provideRouter(routes),
    provideHttpClient(withInterceptors([interceptorToken])),
    { provide: LOCALE_ID, useValue: 'pt-BR' }
  ]
};
