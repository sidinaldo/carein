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

  it('sem pedidos explica e aponta o único Registrar pedido; falha na carga oferece tentar de novo', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush([]);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.estado-vazio')?.textContent).toContain('Nenhum pedido aberto.');
    const registrar = [...el.querySelectorAll('button')].filter(b => b.textContent?.trim() === 'Registrar pedido');
    expect(registrar.length).toBe(1);
    expect(registrar[0].classList.contains('btn-neutro')).toBeFalse();

    (el.querySelector('.segmentado button:nth-child(2)') as HTMLButtonElement).click();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush({ erro: 'x' }, { status: 500, statusText: 'Erro' });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.erro-carga button')?.textContent).toContain('Tentar de novo');
  });

  it('encarregado vazio avisa a falta', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush([]);
    await f.whenStable(); f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('.aviso-falta')?.textContent).toContain('Falta indicar o responsável pelos dados');
  });

  it('modal Registrar pedido: prazo do servidor, WhatsApp com máscara, erro no campo e Escape fecha', async () => {
    const f = abrir();
    http.expectOne(r => r.url === `${API}/lgpd/solicitacoes`).flush([]);
    await f.whenStable(); f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    (el.querySelector('.cabecalho-pagina .btn') as HTMLButtonElement).click();
    f.detectChanges();
    http.expectOne(`${API}/lgpd/solicitacoes/prazo`).flush({ dias: 15, responderAte: '2027-01-04 19:22' });
    await f.whenStable(); f.detectChanges();
    const modal = el.querySelector('[role=dialog]') as HTMLElement;
    expect(modal).not.toBeNull();
    expect(modal.querySelector('.prazo-novo')?.textContent).toContain('seg 04/01/2027');

    const contato = modal.querySelector('#p-contato') as HTMLInputElement;
    contato.value = '8498888'; contato.dispatchEvent(new Event('input'));
    f.detectChanges(); await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.novo()!.contato).toBe('(84) 9888-8');

    expect((modal.querySelector('button[type=submit]') as HTMLButtonElement).disabled).toBeTrue();
    expect(modal.querySelector('.motivo-desabilitado')?.textContent).toContain('Informe o nome');
    contato.dispatchEvent(new FocusEvent('focusout', { bubbles: true })); await f.whenStable(); f.detectChanges();
    expect(modal.querySelector('[role=alert]')?.textContent).toContain('DDD');
    http.expectNone(`${API}/lgpd/solicitacoes`);

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    f.detectChanges();
    expect(el.querySelector('[role=dialog]')).toBeNull();
  });
});
