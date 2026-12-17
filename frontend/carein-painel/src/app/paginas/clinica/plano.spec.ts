import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PlanoClinica } from './plano';
import { PlanoDaClinica } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** O cartão do plano mostra o que o servidor decide: estado, aviso e se há o que pagar. */
describe('Plano da clínica', () => {
  let http: HttpTestingController;
  afterEach(() => http.verify());

  async function abrir(p: PlanoDaClinica) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(PlanoClinica);
    f.detectChanges();
    http.expectOne(`${API}/plano`).flush(p);
    await f.whenStable(); f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  const base: PlanoDaClinica = {
    resumo: { plano: 'Piloto', codigo: 'piloto', gratuito: true, estado: 'piloto_vencido', venceEm: '2027-03-31', enviaAutomatico: false, avisar: true },
    descricao: null, precoMensalCentavos: null, whatsappOficial: false, limiteConexoes: 5, podePagar: false,
    aviso: 'O piloto terminou. Lembretes pararam.', cobrancas: []
  };

  it('piloto encerrado: mostra o aviso do servidor, automático parado e nada a pagar', async () => {
    const el = await abrir(base);
    expect(el.textContent).toContain('Piloto encerrado');
    expect(el.textContent).toContain('O piloto terminou.');
    expect(el.textContent).toContain('31/03/2027');
    expect(el.textContent).toContain('parados');
    expect(el.textContent).not.toContain('Pagar mensalidade');
  });

  it('plano pago com cobrança ligada: botão de pagar e valor em reais', async () => {
    const el = await abrir({ ...base, resumo: { ...base.resumo, plano: 'Essencial', codigo: 'essencial', gratuito: false, estado: 'em_dia', enviaAutomatico: true, avisar: false },
      precoMensalCentavos: 19900, podePagar: true, aviso: null });
    expect(el.textContent).toContain('Pagar mensalidade');
    expect(el.textContent).toMatch(/R\$\s?199,00/);
  });
});
