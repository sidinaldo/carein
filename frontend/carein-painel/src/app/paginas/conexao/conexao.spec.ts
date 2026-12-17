import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Conexao } from './conexao';
import { Conexao as ConexaoModel, Conexoes } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A tela só desenha o que o servidor manda: as regras do plano sempre à vista, o oficial só com a
 *  chave do operador, o "Só recebe" e o atalho de templates só quando o servidor diz. */
describe('Conexao (tela de WhatsApp da clínica)', () => {
  let http: HttpTestingController;

  function numero(p: Partial<ConexaoModel> = {}): ConexaoModel {
    return {
      id: 1, nome: 'Recepção', canal: 'evolution', status: 'nao_criada', numero: null, numeroAnterior: null,
      perfilNome: null, perfilFotoUrl: null, conectadoEm: null, desconectadoEm: null, conversas: 0,
      podeRemover: true, motivoNaoRemove: null, phoneNumberId: null, wabaId: null, tokenConfigurado: false,
      appSecretConfigurado: false, verifyToken: null, webhookVerificadoEm: null, viaMeta: false,
      soRecebe: false, meta: null, coexistencia: false, importacao: null, ...p
    };
  }

  function lista(p: Partial<Conexoes> = {}): Conexoes {
    return {
      itens: [], oficialLiberado: false, templatesVisiveis: false, cadastroMeta: null, avisoOficial: null,
      limite: 5, emUso: 0, podeAdicionar: true, ...p
    };
  }

  async function abrirCom(r: Conexoes): Promise<HTMLElement> {
    const f = TestBed.createComponent(Conexao);
    f.detectChanges();
    http.expectOne(`${API}/conexoes`).flush(r);
    http.expectOne(`${API}/conexoes/conferir`).flush(r);
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Conexao],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('mostra as duas regras do plano', async () => {
    const el = await abrirCom(lista());
    const regras = el.querySelector('.regras')!.textContent!;
    expect(regras).toContain('O canal escolhido na criação não troca depois');
    expect(regras).toContain('o histórico do celular não vem para o CareIn');
  });

  it('sem a chave do operador, não oferece o oficial', async () => {
    const el = await abrirCom(lista({ oficialLiberado: false }));
    expect(el.querySelector('.canais')).toBeNull();
    expect(el.textContent).toContain('O WhatsApp oficial é liberado pela equipe do CareIn');
  });

  it('com a chave, oferece os dois canais', async () => {
    const el = await abrirCom(lista({ oficialLiberado: true }));
    expect(el.querySelectorAll('.canais .canal').length).toBe(2);
  });

  it('número oficial com a chave desligada aparece como "Só recebe", com o aviso do servidor', async () => {
    const el = await abrirCom(lista({
      itens: [numero({ canal: 'cloud_api', status: 'conectado', soRecebe: true })],
      avisoOficial: 'O WhatsApp oficial não está liberado: o número recebe, mas não envia.'
    }));
    expect(el.textContent).toContain('Só recebe');
    expect(el.querySelector('.aviso-oficial-desligado')!.textContent).toContain('recebe, mas não envia');
  });

  it('número com conversa: o Apagar fica desligado com o motivo do servidor', async () => {
    const el = await abrirCom(lista({
      itens: [numero({ podeRemover: false, motivoNaoRemove: 'Desconecte em vez de apagar.' })]
    }));
    const apagar = Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find(b => b.textContent!.trim() === 'Apagar')!;
    expect(apagar.disabled).toBeTrue();
    expect(apagar.title).toBe('Desconecte em vez de apagar.');
  });

  it('aviso crítico da Meta aparece e o "Entendi" marca como lido', async () => {
    const f = TestBed.createComponent(Conexao);
    f.detectChanges();
    const r = lista({
      itens: [numero({
        canal: 'cloud_api', status: 'conectado',
        meta: {
          qualidade: 'Alta', qualidadeTom: 'ok', limite: '1.000', conta: 'Ativa', contaTom: 'ok',
          motivo: null, atualizadaEm: null, alerta: 'A Meta restringiu a conta'
        }
      })]
    });
    http.expectOne(`${API}/conexoes`).flush(r);
    http.expectOne(`${API}/conexoes/conferir`).flush(r);
    await f.whenStable();
    f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    expect(el.querySelector('.alerta-meta')!.textContent).toContain('A Meta restringiu a conta');

    (el.querySelector('.alerta-meta button') as HTMLButtonElement).click();
    http.expectOne(`${API}/conexoes/1/eventos/lidos`).flush(null);
    http.expectOne(`${API}/conexoes`).flush(lista());
  });

  it('sem vaga, mostra o teto e esconde o formulário de novo número', async () => {
    const el = await abrirCom(lista({ itens: [numero()], limite: 1, emUso: 1, podeAdicionar: false }));
    expect(el.querySelector('.contagem')!.textContent).toContain('1 de 1 número');
    expect(el.querySelector('.sem-vaga')!.textContent).toContain('Fale com o suporte do CareIn');
    expect(el.querySelector('#nome')).toBeNull();
  });

  it('o atalho de templates só existe quando o servidor diz', async () => {
    const oficial = numero({ canal: 'cloud_api', status: 'conectado' });
    const f = TestBed.createComponent(Conexao);
    f.detectChanges();
    const r = lista({ itens: [oficial], oficialLiberado: true, templatesVisiveis: false });
    http.expectOne(`${API}/conexoes`).flush(r);
    http.expectOne(`${API}/conexoes/conferir`).flush(r);
    f.componentInstance.abrir(oficial);
    await f.whenStable();
    f.detectChanges();
    expect((f.nativeElement as HTMLElement).querySelector('a[href="/modelos"]')).toBeNull();
  });
});
