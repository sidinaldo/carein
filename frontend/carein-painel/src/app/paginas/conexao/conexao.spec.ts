import { ComponentFixture, TestBed } from '@angular/core/testing';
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
  let fixture: ComponentFixture<Conexao>;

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
    fixture = f;
    f.detectChanges();
    http.expectOne(`${API}/conexoes`).flush(r);
    http.expectOne(`${API}/conexoes/conferir`).flush(r);
    await f.whenStable();
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  /** O formulário de número novo só existe depois do clique em "Novo número". */
  async function abrirNovo(el: HTMLElement) {
    (el.querySelector('.acoes .btn') as HTMLButtonElement).click();
    await fixture.whenStable(); fixture.detectChanges();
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
    await abrirNovo(el);
    expect(el.querySelector('.canais')).toBeNull();
    expect(el.textContent).toContain('O WhatsApp oficial é liberado pela equipe do CareIn');
  });

  it('com a chave, oferece os dois canais', async () => {
    const el = await abrirCom(lista({ oficialLiberado: true }));
    await abrirNovo(el);
    expect(el.querySelectorAll('.canais .canal').length).toBe(2);
  });

  it('abre na lista; o formulário vem em painel só no "Novo número" e Escape fecha', async () => {
    const el = await abrirCom(lista({ itens: [numero()] }));
    expect(el.querySelector('#nome')).toBeNull();
    await abrirNovo(el);
    expect(el.querySelector('.painel-novo #nome')).not.toBeNull();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.querySelector('.painel-novo')).toBeNull();
  });

  it('número oficial com a chave desligada aparece como "Só recebe", com o aviso do servidor', async () => {
    const el = await abrirCom(lista({
      itens: [numero({ canal: 'cloud_api', status: 'conectado', soRecebe: true })],
      avisoOficial: 'O WhatsApp oficial não está liberado: o número recebe, mas não envia.'
    }));
    expect(el.textContent).toContain('só recebe');
    expect(el.querySelector('.aviso-oficial-desligado')!.textContent).toContain('recebe, mas não envia');
  });

  it('número com conversa: sem botão Apagar, e o motivo do servidor fica escrito na linha', async () => {
    const el = await abrirCom(lista({
      itens: [numero({ podeRemover: false, motivoNaoRemove: 'Desconecte em vez de apagar.' })]
    }));
    const apagar = Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find(b => b.textContent!.trim() === 'Apagar');
    expect(apagar).toBeUndefined();
    expect(el.querySelector('.conexoes')!.textContent).toContain('Desconecte em vez de apagar.');
  });

  it('apagar pede confirmação na linha antes de chamar o servidor', async () => {
    const el = await abrirCom(lista({ itens: [numero({ podeRemover: true })] }));
    const botao = (t: string, raiz: ParentNode = el) =>
      Array.from(raiz.querySelectorAll<HTMLButtonElement>('button')).find(b => b.textContent!.trim() === t)!;
    botao('Apagar').click();
    await fixture.whenStable(); fixture.detectChanges();
    const caixa = el.querySelector('.conexoes .confirmar')!;
    expect(caixa).toBeTruthy();
    http.expectNone(r => r.method === 'DELETE');
    botao('Voltar', caixa).click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.querySelector('.conexoes .confirmar')).toBeNull();
  });

  it('número que o provedor recusou mostra o motivo na própria linha, e os outros seguem normais', async () => {
    const el = await abrirCom(lista({
      itens: [
        numero({ id: 1, nome: 'Ruim', status: 'conectado', meta: { qualidade: 'Alta', qualidadeTom: 'ok', limite: '1.000', conta: 'Ativa', contaTom: 'ok', motivo: null, atualizadaEm: null, alerta: null }, problema: 'Ela venceu. Reconecte o número.',
          situacao: { codigo: 'reconectar', tom: 'perigo', texto: 'Precisa reconectar', explicacao: 'Ela venceu. Reconecte o número.', envia: false, verificadaEm: '2026-12-23T18:05:00' } }),
        numero({ id: 2, nome: 'Bom', status: 'conectado' })
      ]
    }));
    const linhas = el.querySelectorAll('.conexoes li');
    expect(linhas[0].textContent).not.toContain('token');
    expect(linhas[1].textContent).not.toContain('Precisa reconectar');
    // Selo da linha e aviso dizem o MESMO estado, com o próximo passo.
    expect(linhas[0].querySelector('.saude')!.textContent).toContain('Precisa reconectar');
    expect(linhas[0].querySelector('.alerta-meta')!.textContent).toContain('Ela venceu. Reconecte o número.');
    expect(linhas[0].textContent).toContain('Reconectar número');
    expect(linhas[0].textContent).toContain('Última verificação em 23/12 às 18:05');
    expect(linhas[0].textContent).not.toContain('Funcionando');
    expect(linhas[0].textContent).not.toContain('Conectado');
    expect(linhas[0].textContent).not.toContain('Qualidade');
  });

  it('número oficial que a Meta não aceita mais diz o que houve e leva a refazer a conexão', async () => {
    const el = await abrirCom(lista({ itens: [numero({ canal: 'cloud_api', status: 'desconectado', situacao: {
      codigo: 'desconectado', tom: 'perigo', texto: 'Desconectado: mensagens não saem', explicacao: 'A conexão venceu ou foi retirada. Reconecte o número.', envia: false, verificadaEm: null } })] }));
    const linha = el.querySelector('.conexoes li')!;
    expect(linha.querySelector('.alerta-meta')!.textContent).toContain('A conexão venceu ou foi retirada');
    expect(linha.textContent).toContain('Reconectar número');
    expect(linha.textContent).not.toContain('Funcionando');
  });

  it('o canal não se anuncia como "Conectado" quando o número não está conectado', async () => {
    const el = await abrirCom(lista({ itens: [numero({ status: 'desconectado', numero: null })] }));
    const linha = el.querySelector('.conexoes li')!;
    expect(linha.textContent).toContain('Desconectado');
    expect(linha.textContent).toContain('QR Code');
    expect(linha.innerHTML).not.toContain('Conectado pelo QR Code');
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

  it('saúde em uma frase e "Reconectar" de um toque no número que caiu', async () => {
    const el = await abrirCom(lista({ itens: [
      numero({ id: 1, nome: 'Recepção', status: 'conectado', numero: '5584988887777' }),
      numero({ id: 2, nome: 'Segundo', status: 'desconectado', numero: '5584977776666' })] }));
    const linhas = el.querySelectorAll('ul.conexoes > li');
    expect(linhas[0].querySelector('.saude')!.textContent).toContain('Funcionando');
    expect(linhas[0].textContent).not.toContain('Reconectar');
    expect(linhas[1].querySelector('.saude')!.textContent).toContain('Desconectado: mensagens não saem');
    const botao = [...linhas[1].querySelectorAll('button')].find(b => b.textContent!.trim() === 'Reconectar') as HTMLButtonElement;
    botao.click();
    const req = http.expectOne(r => r.url === `${API}/conexoes/2/conectar`);
    expect(req.request.method).toBe('POST');
    expect(fixture.componentInstance.abertaId()).toBe(2);
    fixture.destroy();
  });
});
