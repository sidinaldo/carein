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
  let fixture: { whenStable(): Promise<unknown>; detectChanges(): void };
  afterEach(() => http.verify());

  async function abrir(p: PlanoDaClinica) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(PlanoClinica);
    f.detectChanges();
    http.expectOne(`${API}/plano`).flush(p);
    await f.whenStable(); f.detectChanges();
    fixture = f;
    return f.nativeElement as HTMLElement;
  }

  const base: PlanoDaClinica = {
    resumo: { plano: 'Piloto', codigo: 'piloto', gratuito: true, estado: 'piloto_vencido', venceEm: '2027-03-31', enviaAutomatico: false, avisar: true },
    descricao: null, precoMensalCentavos: null, whatsappOficial: false, limiteConexoes: 5, podePagar: false,
    aviso: 'O piloto terminou. Lembretes pararam.', cobrancas: [], documentoCobranca: null, assinado: false, limiteProfissionais: null, profissionaisAtivos: 1,
    profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null, precoAnualParcelaCentavos: null, valorMensalCentavos: null, valorContratadoCentavos: null
  };

  it('piloto encerrado: mostra o aviso do servidor, automático parado e nada a pagar', async () => {
    const el = await abrir(base);
    expect(el.textContent).toContain('Piloto encerrado');
    expect(el.textContent).toContain('O piloto terminou.');
    expect(el.textContent).toContain('31/03/2027');
    expect(el.textContent).toContain('parados');
    expect(el.textContent).not.toContain('Assinar plano');
  });

  it('plano pago com cobrança ligada: botão de pagar e valor em reais', async () => {
    const el = await abrir({ ...base, resumo: { ...base.resumo, plano: 'Essencial', codigo: 'essencial', gratuito: false, estado: 'em_dia', enviaAutomatico: true, avisar: false },
      precoMensalCentavos: 19900, valorMensalCentavos: 19900, podePagar: true, aviso: null });
    expect(el.textContent).toContain('Assinar plano');
    expect(el.textContent).toContain('Pix, boleto ou cartão');
    expect(el.textContent).toMatch(/R\$\s?199,00/);
  });

  it('Clínica: profissionais incluídos, adicional e mensalidade calculada pelo servidor, e o anual', async () => {
    const el = await abrir({ ...base, resumo: { ...base.resumo, plano: 'Clínica', codigo: 'clinica', gratuito: false, estado: 'em_dia', enviaAutomatico: true, avisar: false },
      precoMensalCentavos: 24900, profissionaisIncluidos: 5, precoProfissionalAdicionalCentavos: 2900, precoAnualParcelaCentavos: 21200,
      profissionaisAtivos: 7, valorMensalCentavos: 30700, aviso: null });
    expect(el.textContent).toContain('7 (5 incluídos no preço)');
    expect(el.textContent).toMatch(/\+R\$\s?29,00 por profissional adicional/);
    expect(el.textContent).toMatch(/R\$\s?307,00/);
    expect(el.textContent).toMatch(/Anual: 12x de R\$\s?212,00/);
  });

  it('mostra os profissionais ativos contra o limite do plano', async () => {
    const el = await abrir({ ...base, limiteProfissionais: 2, profissionaisAtivos: 3 });
    expect(el.textContent).toContain('3 de 2');
    expect(el.textContent).toContain('acima do plano');
  });

  it('assinar: grava o CPF/CNPJ, assina no servidor e mostra o vencimento da mensalidade', async () => {
    const pago: PlanoDaClinica = { ...base, resumo: { ...base.resumo, plano: 'Essencial', codigo: 'essencial', gratuito: false, estado: 'vencido', enviaAutomatico: false, avisar: false },
      precoMensalCentavos: 19900, valorMensalCentavos: 19900, podePagar: true, aviso: null };
    const el = await abrir(pago);
    spyOn(window, 'open');
    const input = el.querySelector('#pdoc') as HTMLInputElement;
    input.value = '11.222.333/0001-81'; input.dispatchEvent(new Event('input'));
    await new Promise(r => setTimeout(r));
    (Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes('Assinar plano')) as HTMLButtonElement).click();
    const doc = http.expectOne(`${API}/plano/documento-cobranca`);
    expect(doc.request.body).toEqual({ documento: '11.222.333/0001-81' });
    doc.flush(null);
    http.expectOne(`${API}/plano/assinatura`).flush({ id: 1, valorCentavos: 19900, situacao: 'pendente', criadaEm: '2026-12-17 10:00', pagaEm: null,
      urlPagamento: 'https://sandbox.asaas.com/i/pay_1', venceEm: '2026-12-20' });
    expect(window.open).toHaveBeenCalledWith('https://sandbox.asaas.com/i/pay_1', '_blank', 'noopener');
    http.expectOne(`${API}/plano`).flush({ ...pago, podePagar: false, assinado: true, documentoCobranca: '11.222.333/0001-81',
      cobrancas: [{ id: 1, valorCentavos: 19900, situacao: 'pendente', criadaEm: '2026-12-17 10:00', pagaEm: null, urlPagamento: 'https://sandbox.asaas.com/i/pay_1', venceEm: '2026-12-20' }] });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('Assinatura mensal ativa em nome de 11.222.333/0001-81');
    expect(el.textContent).toContain('20/12/2026');
    expect(el.textContent).not.toContain('Assinar plano');
  });
});
