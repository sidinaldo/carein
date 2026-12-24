import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ImportarContatos } from './importar-contatos';
import { ConferenciaDeContatos, ContatoConferido, LinhaContato, TelaDeContatos } from '../../nucleo/modelos';
import { DialogoServico } from '../../nucleo/ui/dialogo';
import { API } from '../../nucleo/api-base';

/** Importar contatos: nada vem decidido, nada é gravado com erro, e desfazer diz antes o que acontece. */
describe('Importar contatos', () => {
  let http: HttpTestingController;
  const B = `${API}/contatos`;
  const tela = (t: Partial<TelaDeContatos> = {}): TelaDeContatos => ({
    dddSugerido: '84', maxContatos: 3000, importacoes: [],
    origens: [{ codigo: 'cadastro_da_clinica', nome: 'Cadastro da própria clínica', aceitaTodos: true }, { codigo: 'outra', nome: 'Outra origem', aceitaTodos: false }], ...t
  });
  const linha = (nome: string, l: Partial<LinhaContato> = {}): LinhaContato => ({ nome, telefone: '98888-7777', dataNascimento: null, cpf: null, email: null, lembrete: null, incluir: true, ...l });
  const conferido = (l: LinhaContato, c: Partial<ContatoConferido> = {}): ContatoConferido =>
    ({ numero: 1, linha: l, situacao: 'novo', telefone: '(84) 98888-7777', erros: {}, avisos: [], recebeLembrete: null, semLembretePorque: null, ...c });
  const conferencia = (linhas: ContatoConferido[]): ConferenciaDeContatos => {
    const n = (s: string) => linhas.filter(l => l.linha.incluir && l.situacao === s).length;
    return { linhas, novos: n('novo'), jaCadastrados: n('ja_cadastrado'), repetidos: n('repetido'), comErro: n('com_erro'), recebem: n('novo'), naoRecebem: 0, colunasIgnoradas: [] };
  };
  const depois = (ms: number) => new Promise(r => setTimeout(r, ms));

  async function abrir(t = tela()) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(ImportarContatos);
    const pronto = async () => { await f.whenStable(); f.detectChanges(); };
    f.detectChanges(); http.expectOne(B).flush(t); await pronto();
    const el = f.nativeElement as HTMLElement;
    const botao = (texto: string) => [...el.querySelectorAll('button')].find(b => b.textContent!.trim().startsWith(texto))!;
    /** Responde a conferência que a mudança agendou. */
    const conferir = async (...linhas: ContatoConferido[]) => {
      await depois(500);
      const r = http.expectOne(`${B}/conferir`);
      r.flush(conferencia(linhas)); await pronto();
      return r.request.body;
    };
    const colar = async (...linhas: LinhaContato[]) => {
      f.componentInstance.ler('x');
      http.expectOne(`${B}/ler`).flush(conferencia(linhas.map(l => conferido(l)))); await pronto();
    };
    return { f, c: f.componentInstance, el, pronto, botao, conferir, colar };
  }
  afterEach(() => http?.verify());

  it('com erro não importa e diz por quê; desmarcado o erro, pede origem, regra e confirmação antes de importar', async () => {
    const { f, c, el, pronto, botao, conferir, colar } = await abrir();
    const ana = linha('Ana'), ruim = linha('Beto', { telefone: '123' });
    await colar(ana, ruim);
    expect((await conferir(conferido(ana), conferido(ruim, { situacao: 'com_erro', erros: { telefone: 'Número incompleto.' } }))).dddPadrao).toBe('84');
    expect(el.textContent).toContain('Número incompleto.');
    expect(el.textContent).toContain('corrija ou desmarque 1 contato');
    expect(botao('Importar').disabled).toBeTrue();
    c.importar();   // travado: não sai pedido nenhum

    botao('Desmarcar os que têm erro').click(); await pronto();
    const fora = { ...ruim, incluir: false };
    const corpo = await conferir(conferido(ana), conferido(fora, { situacao: 'com_erro' }));
    expect(corpo.linhas.map((l: LinhaContato) => l.incluir)).toEqual([true, false]);
    expect(corpo.linhas[0].id).toBeUndefined();
    expect(c.impedimento()).toContain('de onde vêm');
    c.mudarOrigem('cadastro_da_clinica');
    expect(c.impedimento()).toContain('quem pode receber');
    c.mudarRegra('todos'); await conferir(conferido(ana, { recebeLembrete: true }), conferido(fora));
    expect(c.impedimento()).toContain('confirmação');
    c.confirmo.set(true); await pronto();
    expect(botao('Importar 1 contato').disabled).toBeFalse();

    let salvou = 0; c.salvou.subscribe(() => salvou++);
    c.importar();
    const r = http.expectOne(`${B}/importar`);
    expect(r.request.body).toEqual(jasmine.objectContaining({ origem: 'cadastro_da_clinica', regra: 'todos', confirmo: true, fonte: 'Lista colada' }));
    r.flush({ importacaoId: 1, criados: 1, jaCadastrados: 0, repetidos: 0, recebem: 1 });
    http.expectOne(B).flush(tela()); await pronto();
    expect(el.querySelector('.feito')!.textContent).toContain('Nenhuma mensagem foi enviada');
    expect([salvou, c.temAlteracoes(), c.origem(), c.confirmo()]).toEqual([1, false, '', false]);
    f.destroy();
  });

  it('a agenda vem desmarcada; marcar vale para o filtro, não para a lista inteira', async () => {
    const { c, el, pronto, conferir, colar } = await abrir();
    const ls = ['Ana Paciente', 'Bia Paciente', 'Pizzaria'].map(n => linha(n, { incluir: false }));
    await colar(...ls); await conferir(...ls.map(l => conferido(l)));
    expect(el.textContent).toContain('ninguém vem marcado');
    // A base pode ter milhares: origem, regra e confirmação se respondem sem rolar a lista.
    const antes = el.querySelector('.declaracao')!.compareDocumentPosition(el.querySelector('.contatos')!);
    expect(antes & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(c.impedimento()).toContain('marque ao menos um');
    c.procurar('paciente'); await pronto();
    el.querySelector<HTMLInputElement>('.selecao input')!.click(); await pronto();
    expect(c.linhas().map(l => l.incluir)).toEqual([true, true, false]);
    await conferir(...c.linhas().map(l => conferido(l)));
  });

  it('origem que não é da clínica não aceita "todos": a escolha feita antes é desfeita', async () => {
    const { c, el, pronto, conferir, colar } = await abrir();
    await colar(linha('Ana')); await conferir(conferido(linha('Ana')));
    c.mudarRegra('todos'); c.mudarOrigem('outra'); await pronto();
    expect(c.regra()).toBe('');
    expect(el.querySelector<HTMLInputElement>('input[value=todos]')!.disabled).toBeTrue();
    expect(el.querySelector('#ic-detalhe')).not.toBeNull();
    await conferir(conferido(linha('Ana')));
  });

  it('desfazer mostra quantos saem e quantos ficam, e só desfaz com o sim', async () => {
    const { c, el, pronto, botao } = await abrir(tela({ importacoes: [{ id: 5, quando: '2026-12-24T14:00', por: 'Dona', origem: 'Cadastro da própria clínica', fonte: 'base.xlsx', regra: 'x', criados: 3, desfeitaEm: null, desfeitaPor: null, apagados: null }] }));
    const perguntar = spyOn(TestBed.inject(DialogoServico), 'confirmar').and.resolveTo(false);
    const efeito = { apagar: 2, manter: 1, motivos: ['1 já tem consulta'] };
    botao('Desfazer').click(); http.expectOne(`${B}/importacoes/5/desfazer`).flush(efeito); await depois(0); await pronto();
    expect(perguntar.calls.mostRecent().args[0].texto).toBe('2 pacientes saem do cadastro. 1 fica no cadastro: 1 já tem consulta.');
    expect(c.desfazendo()).toBeNull();
    perguntar.and.resolveTo(true);
    botao('Desfazer').click(); http.expectOne(`${B}/importacoes/5/desfazer`).flush(efeito); await depois(0);
    const r = http.expectOne(`${B}/importacoes/5/desfazer`);
    expect(r.request.method).toBe('POST');
    r.flush(efeito); http.expectOne(B).flush(tela()); await pronto();
    expect(el.textContent).not.toContain('base.xlsx');
  });
});
