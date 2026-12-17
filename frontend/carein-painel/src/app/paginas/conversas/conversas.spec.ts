import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Conversas } from './conversas';
import { ConversaAberta, ConversaResumo, EnvioDaConversa, MensagemDaConversa } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A caixa só desenha a regra que o servidor manda: texto livre quando pode, o motivo e os templates
 *  quando não pode, e a mensagem que não saiu marcada com o motivo. */
describe('Conversas (caixa da recepção)', () => {
  let http: HttpTestingController;

  const resumo: ConversaResumo = {
    id: 7, conexaoId: 1, conexaoNome: 'Oficial', canal: 'cloud_api', telefone: '5584988887777',
    telefoneFormatado: '(84) 98888-7777', nomePerfil: 'Maria Souza', ultimaMensagemEm: '2026-12-17T10:00:00Z',
    ultimaMensagemDirecao: 'entrada', ultimaMensagemPrevia: 'Posso remarcar?', naoLidas: 0,
    aguardandoDesde: '2026-12-17T10:00:00Z', optOut: false
  };

  function mensagem(p: Partial<MensagemDaConversa>): MensagemDaConversa {
    return {
      id: 1, direcao: 'entrada', texto: 'Posso remarcar?', quando: '2026-12-17T10:00:00Z', situacao: 'recebida',
      erro: null, origem: null, enviadaPor: null, modelo: null, midia: null, historico: false, editadaEm: null, ...p
    };
  }

  async function abrir(envio: EnvioDaConversa, mensagens: MensagemDaConversa[] = [mensagem({})]): Promise<HTMLElement> {
    const f = TestBed.createComponent(Conversas);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo], pagina: 1, temMais: false });
    await f.whenStable();
    f.detectChanges();
    (f.nativeElement.querySelector('.item') as HTMLButtonElement).click();
    const aberta: ConversaAberta = { conversa: resumo, envio, mensagens, temAnteriores: false };
    http.expectOne(`${API}/conversas/7`).flush(aberta);
    await f.whenStable();
    f.detectChanges();
    f.componentInstance.ngOnDestroy();
    return f.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Conversas],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('com texto livre liberado, mostra a caixa de resposta', async () => {
    const el = await abrir({ textoLivre: true, motivo: null, janela: null, modelos: [] });
    expect(el.querySelector('textarea[name="texto"]')).not.toBeNull();
    expect(el.querySelector('.aviso-envio')).toBeNull();
  });

  it('com a janela fechada, mostra o motivo do servidor e os templates, sem caixa de texto', async () => {
    const el = await abrir({
      textoLivre: false, motivo: 'A janela de 24h do WhatsApp fechou.', janela: null,
      modelos: [{ id: 3, nome: 'retorno_contato', previa: 'Olá Maria' }]
    });
    expect(el.querySelector('textarea[name="texto"]')).toBeNull();
    expect(el.querySelector('.aviso-envio')?.textContent).toContain('A janela de 24h do WhatsApp fechou.');
    expect(el.querySelector('select')?.textContent).toContain('retorno_contato');
  });

  it('a mensagem que não saiu aparece marcada, com o motivo', async () => {
    const el = await abrir({ textoLivre: true, motivo: null, janela: null, modelos: [] }, [
      mensagem({ id: 2, direcao: 'saida', texto: 'Lembrete', situacao: 'nao_saiu', origem: 'automatica',
        erro: 'O paciente pediu para não receber mensagens automáticas neste número.' })
    ]);
    const balao = el.querySelector('.balao.saida')!;
    expect(balao.classList).toContain('problema');
    expect(balao.textContent).toContain('Não saiu');
    expect(balao.textContent).toContain('pediu para não receber');
  });
});
