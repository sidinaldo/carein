import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { LembretesClinica } from './lembretes';
import { ConfiguracaoLembretes } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** Os lembretes na tela da clínica: os avisos vêm do servidor; templates só no número oficial. */
describe('Lembretes da clínica', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  function cfg(p: Partial<ConfiguracaoLembretes> = {}): ConfiguracaoLembretes {
    return {
      ativo: true, vesperaAtivo: true, duasHorasAtivo: true, conexaoId: null, modeloVesperaId: null, modeloDuasHorasId: null,
      janelaInicio: '08:00', janelaFim: '20:00',
      conexoes: [{ id: 1, nome: 'Recepção', canal: 'evolution', conectada: true }, { id: 2, nome: 'Oficial', canal: 'cloud_api', conectada: false }],
      modelos: [{ id: 9, conexaoId: 2, nome: 'lembrete_consulta', status: 'aprovado', corpo: 'Olá {{nome}}' }],
      avisos: [], ...p
    };
  }

  async function abrir(c: ConfiguracaoLembretes) {
    const f = TestBed.createComponent(LembretesClinica);
    f.detectChanges();
    http.expectOne(`${API}/lembretes/configuracao`).flush(c);
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('mostra os avisos do servidor e, no QR, não oferece template', async () => {
    const f = await abrir(cfg({ avisos: ['Nenhum número de WhatsApp conectado: os lembretes não saem.'] }));
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('.avisos')?.textContent).toContain('Nenhum número');
    expect(el.querySelector('#lmv')).toBeNull();
  });

  it('ligados com o número desconectado: o topo diz que não envia, e não "Ligados"', async () => {
    const f = await abrir(cfg({ situacao: { codigo: 'nao_envia', tom: 'perigo', texto: 'Ligados, mas não enviando: número desconectado',
      curto: 'Ligados, mas sem enviar', causa: 'número desconectado', acao: 'Reconectar o número', rota: '/conexoes' } }));
    expect((f.nativeElement as HTMLElement).querySelector('.cartao-topo')!.textContent).toContain('Ligados, mas não enviando: número desconectado');
  });

  it('no número oficial oferece os templates dele e salva a escolha', async () => {
    const f = await abrir(cfg({ conexaoId: 2 }));
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('#lmv')?.textContent).toContain('lembrete_consulta (aprovado)');

    f.componentInstance.modelo('modeloVesperaId', '9');
    f.componentInstance.salvar();
    const req = http.expectOne(`${API}/lembretes/configuracao`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body.modeloVesperaId).toBe(9);
    expect(req.request.body.conexaoId).toBe(2);
    req.flush(cfg({ conexaoId: 2, modeloVesperaId: 9 }));
  });

  it('trocando para o QR, os templates não vão no pedido', async () => {
    const f = await abrir(cfg({ conexaoId: 2, modeloVesperaId: 9 }));
    f.componentInstance.numero('1');
    f.componentInstance.salvar();
    const req = http.expectOne(`${API}/lembretes/configuracao`);
    expect(req.request.body.conexaoId).toBe(1);
    expect(req.request.body.modeloVesperaId).toBeNull();
    req.flush(cfg({ conexaoId: 1 }));
  });
});
