import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { provideZonelessChangeDetection } from '@angular/core';
import { LgpdPagina } from './lgpd';
import { API } from '../../nucleo/api-base';

/** LGPD no padrão: situação com ícone + texto (nunca só cor), vazio explicado e erro com "Tentar de novo". */
describe('LgpdPagina', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [LgpdPagina],
      providers: [provideZonelessChangeDetection(), provideRouter([{ path: '**', children: [] }]), provideHttpClient(), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  const abrir = () => {
    const f = TestBed.createComponent(LgpdPagina);
    f.detectChanges();
    http.expectOne(`${API}/lgpd/encarregado`).flush({ nome: null, contato: null });
    return f;
  };

  it('prazo vencido aparece como situação com texto, e a data em pt-BR', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush([
      { id: 1, pacienteId: null, nome: 'Maria', contato: null, tipo: 'acesso', detalhe: null, estado: 'aberta', recebidaEm: '2026-12-01 09:00', prazoEm: '2026-12-16', vencida: true, resposta: null }
    ]);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const pilula = el.querySelector('.pilula-situacao')!;
    expect(pilula.textContent).toContain('Prazo vencido');
    expect(pilula.querySelector('svg')).not.toBeNull();
    expect(el.textContent).toContain('16/12/2026');
    expect(el.querySelector('.chip')).toBeNull();
  });

  it('sem pedidos explica e oferece registrar; falha na carga oferece tentar de novo', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush([]);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.estado-vazio')?.textContent).toContain('Nenhum pedido aberto.');

    (el.querySelector('.segmentado button:nth-child(2)') as HTMLButtonElement).click();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush({ erro: 'x' }, { status: 500, statusText: 'Erro' });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.erro-carga button')?.textContent).toContain('Tentar de novo');
  });
});
