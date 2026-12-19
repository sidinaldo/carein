import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Modelos } from './modelos';
import { API } from '../../nucleo/api-base';
import { ModeloMensagem, ModelosDaClinica } from '../../nucleo/modelos';

describe('Modelos de mensagem', () => {
  let http: HttpTestingController;

  const modelo: ModeloMensagem = {
    id: 1, nome: 'lembrete_da_consulta', categoria: 'utility', idioma: 'pt_BR', corpo: 'Olá {{1}}, até {{2}}.', variaveis: ['nome', 'hora'],
    status: 'aprovado', statusRotulo: 'Aprovado', statusTom: 'ok', motivoRejeicao: null, qualidade: null, qualidadeTom: null,
    atualizadoEm: '2026-12-18T19:51:00Z', podeEditar: true, podeSubmeter: true, podeAtualizar: false, podeExcluir: true, usadoPor: null,
    titulo: 'Lembrete da consulta', previa: 'Olá Maria, até 14:30.'
  } as ModeloMensagem;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Modelos],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function abrir() {
    const f = TestBed.createComponent(Modelos);
    f.detectChanges();
    const r: ModelosDaClinica = {
      escolherConta: false, variaveisPermitidas: ['nome', 'clinica', 'hora'],
      contas: [{ wabaId: 'w1', rotulo: 'Conta da Meta …6677', numeros: [], semNumero: false, aviso: null, modelos: [modelo] }],
      exemplos: { nome: 'Maria', clinica: 'Clínica Sol', hora: '14:30', data: 'seg 21/12', data_e_hora: 'seg 21/12 às 14:30' }
    } as unknown as ModelosDaClinica;
    http.expectOne(`${API}/modelos`).flush(r);
    await f.whenStable(); f.detectChanges();
    return f;
  }

  it('mostra o nome legível e a prévia como o paciente recebe, sem {{1}} cru', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.titulo-modelo')?.textContent).toContain('Lembrete da consulta');
    expect(el.querySelector('.balao-previa')?.textContent).toContain('Olá Maria, até 14:30.');
    expect(el.querySelector('.modelos')?.textContent).not.toContain('{{');
    expect(el.querySelector('.nome-meta')?.textContent).toContain('lembrete_da_consulta');
  });

  it('o rascunho ganha prévia ao vivo com os exemplos do servidor', async () => {
    const f = await abrir();
    const c = f.componentInstance;
    c.novo();
    c.corpo.set('Oi {{nome}}, a {{clinica}} espera você às {{hora}}.');
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('form .balao-previa')?.textContent)
      .toContain('Oi Maria, a Clínica Sol espera você às 14:30.');
  });

  it('rascunho sem {{hora}}: a data de exemplo já sai com a hora, no futuro e legível', async () => {
    const f = await abrir();
    const c = f.componentInstance;
    expect(c.preencher('Sua consulta das {{data}} vai atrasar.')).toBe('Sua consulta das seg 21/12 às 14:30 vai atrasar.');
    expect(c.preencher('Até {{data}} às {{hora}}.')).toBe('Até seg 21/12 às 14:30.');
  });

  it('template aprovado: testar no meu WhatsApp com máscara, aviso no campo e envio', async () => {
    localStorage.removeItem('carein.numeroTeste');
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const botao = [...el.querySelectorAll('button')].find(b => b.textContent!.includes('Testar no meu WhatsApp')) as HTMLButtonElement;
    botao.click(); await f.whenStable(); f.detectChanges();
    const c = f.componentInstance;
    c.digitarNumeroTeste('849888'); c.enviarTeste(modelo); await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.testar-modelo .erro-campo')!.textContent).toContain('10 ou 11 números');
    http.expectNone(`${API}/modelos/1/testar`);
    c.digitarNumeroTeste('84988887777');
    expect(c.numeroTeste()).toBe('(84) 98888-7777');
    c.enviarTeste(modelo);
    const req = http.expectOne(`${API}/modelos/1/testar`);
    expect(req.request.body).toEqual({ telefone: '(84) 98888-7777' });
    req.flush({ para: '(84) 98888-7777', texto: 'Olá Maria' });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.testar-modelo')).toBeNull();
    expect(localStorage.getItem('carein.numeroTeste')).toBe('(84) 98888-7777');
    localStorage.removeItem('carein.numeroTeste');
  });
});
