import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Conversas } from './conversas';
import { AgendaNaConversa, ConversaAberta, ConversaResumo, EnvioDaConversa, MensagemDaConversa } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';
import { AuthServico } from '../../nucleo/servicos/auth.servico';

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
    const f = await abrirFixture(envio, mensagens);
    f.componentInstance.ngOnDestroy();
    return f.nativeElement as HTMLElement;
  }

  async function abrirFixture(envio: EnvioDaConversa, mensagens: MensagemDaConversa[] = [mensagem({})], agenda?: AgendaNaConversa[] | null) {
    const f = TestBed.createComponent(Conversas);
    f.detectChanges();
    http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo], pagina: 1, temMais: false });
    await f.whenStable();
    f.detectChanges();
    (f.nativeElement.querySelector('.item') as HTMLButtonElement).click();
    const aberta: ConversaAberta = { conversa: resumo, envio, mensagens, temAnteriores: false, agenda };
    http.expectOne(`${API}/conversas/7`).flush(aberta);
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [Conversas],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('mensagens automáticas: a dica acompanha a caixa, e a caixa volta se não gravar', async () => {
    const f = await abrirFixture({ textoLivre: true, motivo: null, janela: null, modelos: [] });
    f.componentInstance.ngOnDestroy();
    const rotulo = f.nativeElement.querySelector('.opt-out') as HTMLLabelElement, caixa = rotulo.querySelector('input')!;
    const responder = async (ok: boolean) => {
      caixa.click();
      const r = http.expectOne(x => x.url.startsWith(`${API}/conversas/7/`));
      if (ok) r.flush(null); else r.flush({ erro: 'Fora do ar.' }, { status: 500, statusText: 'Erro' });
      await f.whenStable(); f.detectChanges();
    };
    expect(rotulo.title).toContain('Marque se o paciente pedir');
    await responder(false);
    expect(caixa.checked).toBeFalse();
    expect(rotulo.title).toContain('Marque se o paciente pedir');
    await responder(true);
    expect(caixa.checked).toBeTrue();
    expect(rotulo.title).toContain('O paciente pediu');
  });

  it('com texto livre liberado, mostra a caixa de resposta', async () => {
    const el = await abrir({ textoLivre: true, motivo: null, janela: null, modelos: [] });
    expect(el.querySelector('textarea[name="texto"]')).not.toBeNull();
    expect(el.querySelector('.aviso-envio')).toBeNull();
  });

  it('no oficial, avisa antes de a janela de 24 h fechar (fora do aviso, nada)', async () => {
    const fecha = new Date(Date.now() + 75 * 60_000).toISOString();
    let el = await abrir({ textoLivre: true, motivo: null, janela: { avisoEm: new Date(Date.now() - 60_000).toISOString(), fechaEm: fecha, bloqueia: true }, modelos: [] });
    expect(el.querySelector('.aviso-janela')?.textContent).toContain('fecha às');
    expect(el.querySelector('.aviso-janela')?.textContent).toContain('em 1 h 15');
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [Conversas], providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    el = await abrir({ textoLivre: true, motivo: null, janela: { avisoEm: new Date(Date.now() + 3_600_000).toISOString(), fechaEm: fecha, bloqueia: true }, modelos: [] });
    expect(el.querySelector('.aviso-janela')).toBeNull();
  });

  it('o rascunho fica guardado por conversa: sair e voltar não apaga', async () => {
    sessionStorage.removeItem('carein.rascunhos');
    const f = await abrirFixture({ textoLivre: true, motivo: null, janela: null, modelos: [] });
    const area = f.nativeElement.querySelector('textarea[name="texto"]') as HTMLTextAreaElement;
    area.value = 'Oi, posso confirmar'; area.dispatchEvent(new Event('input'));
    f.componentInstance.ngOnDestroy();
    expect(JSON.parse(sessionStorage.getItem('carein.rascunhos')!)['7']).toBe('Oi, posso confirmar');
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({ imports: [Conversas], providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
    http = TestBed.inject(HttpTestingController);
    const g = await abrirFixture({ textoLivre: true, motivo: null, janela: null, modelos: [] });
    expect(g.componentInstance.texto()).toBe('Oi, posso confirmar');
    g.componentInstance.ngOnDestroy();
    sessionStorage.removeItem('carein.rascunhos');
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

  it('os filtros nomeados mostram só as não lidas ou só quem aguarda resposta, com o próximo passo quando vazio', async () => {
    const f = TestBed.createComponent(Conversas);
    f.detectChanges();
    const lida = { ...resumo, id: 8, nomePerfil: 'Bia', naoLidas: 0, aguardandoDesde: null };
    const naoLida = { ...resumo, id: 9, nomePerfil: 'Caio', naoLidas: 2, aguardandoDesde: null };
    http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo, lida, naoLida], pagina: 1, temMais: false });
    await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const botao = (t: string) => [...el.querySelectorAll<HTMLButtonElement>('.segmentado button')].find(b => b.textContent!.includes(t))!;
    const nomes = () => [...el.querySelectorAll('.item .nome')].map(n => n.textContent!.trim());

    botao('Não lidas').click(); f.detectChanges();
    expect(nomes()).toEqual(['Caio']);
    expect(el.querySelector('.item .contador')?.textContent).toContain('2 mensagens não lidas');
    botao('A responder').click(); f.detectChanges();
    expect(nomes()).toEqual(['Maria Souza']);
    expect(botao('A responder').getAttribute('aria-pressed')).toBe('true');
    expect(botao('A responder').textContent).toContain('(1)');

    f.componentInstance.lista.set([lida]); f.detectChanges();
    expect(el.querySelector('.estado-vazio')?.textContent).toContain('Ninguém aguardando resposta');
    f.componentInstance.ngOnDestroy();
  });

  describe('busca, espera e a conversa de abertura', () => {
    it('busca por nome ou telefone no servidor e explica quando não acha', async () => {
      const f = TestBed.createComponent(Conversas);
      f.detectChanges();
      http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo], pagina: 1, temMais: false });
      const c = f.componentInstance;
      jasmine.clock().install();
      try {
        c.buscar('988'); c.buscar('9888');
        jasmine.clock().tick(310);
      } finally { jasmine.clock().uninstall(); }
      const r = http.expectOne(x => x.url === `${API}/conversas`);
      expect(r.request.params.get('busca')).toBe('9888');
      r.flush({ itens: [], pagina: 1, temMais: false, aguardando: 1, aguardandoMaisAntiga: 7 });
      await f.whenStable(); f.detectChanges();
      const el = f.nativeElement as HTMLElement;
      expect(el.querySelector('.lista .estado-vazio')?.textContent).toContain('Nenhuma conversa com “9888”');
      c.ngOnDestroy();
    });

    it('aberta com ?busca= (WhatsApp da lista de espera) busca o telefone e abre a única conversa', async () => {
      const rota = TestBed.inject(ActivatedRoute);
      spyOnProperty(rota.snapshot, 'queryParamMap').and.returnValue(convertToParamMap({ busca: '(84) 98888-7777' }));
      const f = TestBed.createComponent(Conversas);
      f.detectChanges();
      const r = http.expectOne(x => x.url === `${API}/conversas`);
      expect(r.request.params.get('busca')).toBe('(84) 98888-7777');
      r.flush({ itens: [resumo], pagina: 1, temMais: false });
      http.expectOne(`${API}/conversas/7`).flush({ conversa: resumo, envio: { textoLivre: true, motivo: null, janela: null, modelos: [] },
        mensagens: [mensagem({})], temAnteriores: false } as ConversaAberta);
      expect(f.componentInstance.abertaId()).toBe(7);
      f.componentInstance.ngOnDestroy();
    });

    it('diz há quanto tempo o paciente espera e sobe o tom depois de 30 min', () => {
      const f = TestBed.createComponent(Conversas);
      const c = f.componentInstance;
      const agora = Date.parse('2026-12-19T15:00:00Z');
      c.agora.set(agora);
      const ha = (min: number) => new Date(agora - min * 60_000).toISOString();
      expect(c.aguardandoHa(ha(0))).toBe('Aguardando agora');
      expect(c.aguardandoHa(ha(25))).toBe('Aguardando há 25 min');
      expect(c.aguardandoHa(ha(150))).toBe('Aguardando há 2 h');
      expect(c.aguardandoHa(ha(60 * 24))).toBe('Aguardando há 1 dia');
      expect(c.aguardandoHa(ha(60 * 50))).toBe('Aguardando há 2 dias');
      expect(c.esperaLonga(ha(25))).toBeFalse();
      expect(c.esperaLonga(ha(30))).toBeTrue();
    });

    it('no computador, abre direto na conversa que espera há mais tempo', async () => {
      spyOn(window, 'matchMedia').and.returnValue({ matches: true } as MediaQueryList);
      const f = TestBed.createComponent(Conversas);
      f.detectChanges();
      const outra = { ...resumo, id: 8, nomePerfil: 'Bia', aguardandoDesde: null };
      http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [outra, resumo], pagina: 1, temMais: false, aguardando: 1, aguardandoMaisAntiga: 7 });
      http.expectOne(`${API}/conversas/7`).flush({ conversa: resumo, envio: { textoLivre: true, motivo: null, janela: null, modelos: [] },
        mensagens: [mensagem({})], temAnteriores: false } as ConversaAberta);
      await f.whenStable(); f.detectChanges();
      expect(f.componentInstance.abertaId()).toBe(7);
      f.componentInstance.ngOnDestroy();
    });

    it('sem conversa aberta, o painel diz quem aguarda e leva a quem espera há mais tempo', async () => {
      spyOn(window, 'matchMedia').and.returnValue({ matches: false } as MediaQueryList);
      const f = TestBed.createComponent(Conversas);
      f.detectChanges();
      http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo], pagina: 1, temMais: false, aguardando: 3, aguardandoMaisAntiga: 7 });
      await f.whenStable(); f.detectChanges();
      const el = f.nativeElement as HTMLElement;
      const painel = el.querySelector('.estado-vazio.inicial')!;
      expect(painel.textContent).toContain('3 pacientes aguardando resposta');
      expect(painel.textContent).toContain('Maria Souza');
      (painel.querySelector('.btn-primario') as HTMLButtonElement).click();
      http.expectOne(`${API}/conversas/7`).flush({ conversa: resumo, envio: { textoLivre: true, motivo: null, janela: null, modelos: [] },
        mensagens: [mensagem({})], temAnteriores: false } as ConversaAberta);
      expect(f.componentInstance.abertaId()).toBe(7);
      f.componentInstance.ngOnDestroy();
    });
  });

  it('separa as mensagens por dia', async () => {
    const el = await abrir({ textoLivre: true, motivo: null, janela: null, modelos: [] }, [
      mensagem({ id: 1, quando: '2026-12-10T13:00:00Z' }),
      mensagem({ id: 2, quando: '2026-12-10T14:00:00Z' }),
      mensagem({ id: 3, quando: new Date().toISOString() })
    ]);
    const dias = [...el.querySelectorAll('.separador-dia')].map(d => d.textContent!.trim());
    expect(dias).toEqual(['10/12/2026', 'Hoje']);
  });

  describe('a consulta de quem escreve', () => {
    const livre: EnvioDaConversa = { textoLivre: true, motivo: null, janela: null, modelos: [] };
    const daqui3 = new Date(); daqui3.setDate(daqui3.getDate() + 3);
    const dia = `${daqui3.getFullYear()}-${String(daqui3.getMonth() + 1).padStart(2, '0')}-${String(daqui3.getDate()).padStart(2, '0')}`;
    const maria: AgendaNaConversa = {
      pacienteId: 31, nome: 'Maria Souza', naListaDeEspera: false,
      proxima: { id: 501, inicio: `${dia}T10:00`, fim: `${dia}T10:30`, profissionalNome: 'Dra. Carla Mendes', estado: 'agendada', encaixe: false },
      acoes: { confirmar: true, remarcar: true, marcar: false, listaDeEspera: true }
    };

    it('mostra a próxima consulta e só as ações que a API liberou', async () => {
      const f = await abrirFixture(livre, undefined, [maria]);
      const el = f.nativeElement as HTMLElement;
      const faixa = el.querySelector('.agenda-conversa')!;
      expect(faixa.textContent).toContain('Próxima consulta');
      expect(faixa.textContent).toContain('às 10:00');
      expect(faixa.textContent).toContain('Dra. Carla Mendes');
      expect(faixa.textContent).toContain('Agendada');
      const acoes = [...faixa.querySelectorAll('.agenda-acoes .btn')].map(b => b.textContent!.trim());
      expect(acoes).toEqual(['Confirmar', 'Remarcar', 'Lista de espera']);
      const remarcar = [...faixa.querySelectorAll<HTMLAnchorElement>('a')].find(a => a.textContent!.includes('Remarcar'))!;
      expect(remarcar.getAttribute('href')).toBe(`/agenda?data=${dia}&consulta=501`);
      const lista = [...faixa.querySelectorAll<HTMLAnchorElement>('a')].find(a => a.textContent!.includes('Lista de espera'))!;
      expect(lista.getAttribute('href')).toBe('/lista-espera?paciente=31');
      f.componentInstance.ngOnDestroy();
    });

    it('sem consulta marcada oferece marcar; já na lista, não oferece de novo', async () => {
      const f = await abrirFixture(livre, undefined, [{
        ...maria, proxima: null, naListaDeEspera: true, acoes: { confirmar: false, remarcar: false, marcar: true, listaDeEspera: false }
      }]);
      const faixa = (f.nativeElement as HTMLElement).querySelector('.agenda-conversa')!;
      expect(faixa.textContent).toContain('Nenhuma consulta marcada');
      expect(faixa.textContent).toContain('Na lista de espera');
      const acoes = [...faixa.querySelectorAll('.agenda-acoes .btn')].map(b => b.textContent!.trim());
      expect(acoes).toEqual(['Marcar consulta']);
      expect(faixa.querySelector('a')!.getAttribute('href')).toBe('/agenda?marcar=1&paciente=31');
      f.componentInstance.ngOnDestroy();
    });

    it('confirmar muda a consulta e relê a conversa, sem perder o que estava escrito', async () => {
      const f = await abrirFixture(livre, undefined, [maria]);
      f.componentInstance.texto.set('Até quinta!');
      (f.nativeElement.querySelector('.agenda-acoes button') as HTMLButtonElement).click();
      const req = http.expectOne(`${API}/consultas/501/estado`);
      expect(req.request.body).toEqual({ estado: 'confirmada', motivo: null });
      req.flush({});
      http.expectOne(`${API}/conversas/7`).flush({ conversa: resumo, envio: livre, mensagens: [], temAnteriores: false,
        agenda: [{ ...maria, proxima: { ...maria.proxima!, estado: 'confirmada' }, acoes: { ...maria.acoes, confirmar: false } }] });
      await f.whenStable(); f.detectChanges();
      const faixa = (f.nativeElement as HTMLElement).querySelector('.agenda-conversa')!;
      expect(faixa.textContent).toContain('Confirmada');
      expect([...faixa.querySelectorAll('.agenda-acoes .btn')].map(b => b.textContent!.trim())).toEqual(['Remarcar', 'Lista de espera']);
      expect(f.componentInstance.texto()).toBe('Até quinta!');
      f.componentInstance.ngOnDestroy();
    });

    it('quem não vê a agenda não vê a faixa', async () => {
      const f = await abrirFixture(livre, undefined, null);
      expect((f.nativeElement as HTMLElement).querySelector('.agenda-conversa')).toBeNull();
      f.componentInstance.ngOnDestroy();
    });
  });

  describe('a ficha rápida sobre a conversa', () => {
    const livre: EnvioDaConversa = { textoLivre: true, motivo: null, janela: null, modelos: [] };
    const agenda: AgendaNaConversa = {
      pacienteId: 31, nome: 'Maria Souza', naListaDeEspera: false,
      proxima: { id: 501, inicio: '2099-01-05T10:00', fim: '2099-01-05T10:30', profissionalNome: 'Dra. Carla Mendes', estado: 'agendada', encaixe: false },
      acoes: { confirmar: true, remarcar: true, marcar: false, listaDeEspera: true }
    };
    const detalhe = {
      paciente: { id: 31, nome: 'Maria Souza', telefone: '(84) 98888-7777', email: null, dataNascimento: null, cpf: null,
        observacao: 'Prefere ligação à tarde.', ativo: true, criadoEm: '2026-01-01T10:00' },
      consultas: [
        { id: 501, inicio: '2099-01-05T10:00', profissionalNome: 'Dra. Carla Mendes', estado: 'agendada', encaixe: false },
        { id: 400, inicio: '2026-11-03T09:00', profissionalNome: 'Dra. Carla Mendes', estado: 'faltou', encaixe: false },
        { id: 300, inicio: '2026-10-01T09:00', profissionalNome: 'Dr. Bruno Lima', estado: 'atendida', encaixe: false }
      ],
      conversas: []
    };

    async function abrirComFicha() {
      TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita', email: 'r@x', papel: 'recepcionista',
        permissoes: ['ver_pacientes', 'atender_conversas', 'agendar', 'ver_agenda'] } as never);
      const f = await abrirFixture(livre, undefined, [agenda]);
      f.componentInstance.aberta.update(a => a && ({ ...a, conversa: { ...a.conversa, pacientes: [{ id: 31, nome: 'Maria Souza' }] } }));
      f.detectChanges();
      f.componentInstance.texto.set('Pode ser às 15h?');
      const botao = (f.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('button.paciente-link')!;
      botao.focus();
      botao.click();
      http.expectOne(`${API}/pacientes/31`).flush(detalhe);
      await f.whenStable(); f.detectChanges();
      return { f, botao };
    }

    it('mostra telefone, próxima consulta, últimas consultas com as faltas e a observação, sem sair da conversa', async () => {
      const { f } = await abrirComFicha();
      const el = f.nativeElement as HTMLElement;
      const painel = el.querySelector('.ficha-rapida')!;
      expect(painel.querySelector('h2')!.textContent).toContain('Maria Souza');
      expect(painel.textContent).toContain('(84) 98888-7777');
      expect(painel.textContent).toContain('Dra. Carla Mendes');
      expect(painel.textContent).toContain('1 falta nas últimas 2 consultas');
      expect(painel.querySelectorAll('.ficha-ultimas li').length).toBe(2);
      expect(painel.textContent).toContain('Prefere ligação à tarde.');
      expect([...painel.querySelectorAll('.agenda-acoes .btn')].map(b => b.textContent!.trim())).toEqual(['Confirmar', 'Remarcar', 'Lista de espera']);
      expect(painel.querySelector('.ficha-rodape a')!.getAttribute('href')).toBe('/pacientes?id=31');
      // A conversa continua lá atrás, com o rascunho.
      expect(el.querySelector('.mensagens')).not.toBeNull();
      expect(f.componentInstance.texto()).toBe('Pode ser às 15h?');
      f.componentInstance.ngOnDestroy();
    });

    it('Escape fecha, devolve o foco ao botão da ficha e mantém o rascunho', async () => {
      const { f, botao } = await abrirComFicha();
      await new Promise(r => setTimeout(r));
      expect(document.activeElement?.id).toBe('ficha-titulo');
      document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
      f.detectChanges();
      await new Promise(r => setTimeout(r));
      expect((f.nativeElement as HTMLElement).querySelector('.ficha-rapida')).toBeNull();
      expect(document.activeElement).toBe(botao);
      expect(f.componentInstance.texto()).toBe('Pode ser às 15h?');
      f.componentInstance.ngOnDestroy();
    });
  });

  describe('anexo: foto, PDF e áudio', () => {
    const regra = { pode: true, motivo: null, limiteBytes: 16 * 1024 * 1024, limiteFotoBytes: null, tetoLegenda: 1024,
      aceitos: ['image/jpeg', 'image/png', 'application/pdf', 'audio/mpeg', 'audio/ogg', 'audio/mp4', 'audio/amr'] };
    const livre: EnvioDaConversa = { textoLivre: true, motivo: null, janela: null, modelos: [], anexo: regra };

    function escolher(el: HTMLElement, arquivo: File) {
      const input = el.querySelector<HTMLInputElement>('.anexar input[type=file]')!;
      const dt = new DataTransfer(); dt.items.add(arquivo);
      input.files = dt.files;
      input.dispatchEvent(new Event('change'));
    }

    it('mostra a prévia antes de enviar e envia arquivo e legenda; o texto escrito fica', async () => {
      const f = await abrirFixture(livre);
      const el = f.nativeElement as HTMLElement;
      expect(el.querySelector('#dica-envio')!.textContent).toContain('Foto (JPG ou PNG), PDF ou áudio, até 16 MB');
      f.componentInstance.texto.set('Segue o pedido');
      escolher(el, new File(['%PDF-1.4'], 'pedido.pdf', { type: 'application/pdf' }));
      f.detectChanges();
      const previa = el.querySelector('.previa-anexo')!;
      expect(previa.textContent).toContain('pedido.pdf');
      expect(previa.textContent).toContain('não entra no prontuário');
      f.componentInstance.legenda.set('Pedido de exame');
      (previa.querySelector('.previa-acoes .btn') as HTMLButtonElement).click();
      const req = http.expectOne(`${API}/conversas/7/anexos`);
      const corpo = req.request.body as FormData;
      expect((corpo.get('arquivo') as File).name).toBe('pedido.pdf');
      expect(corpo.get('legenda')).toBe('Pedido de exame');
      req.flush({ mensagemId: 9, resultado: 'enviada', erro: null });
      http.expectOne(`${API}/conversas/7`).flush({ conversa: resumo, envio: livre, mensagens: [], temAnteriores: false });
      http.expectOne(r => r.url === `${API}/conversas`).flush({ itens: [resumo], pagina: 1, temMais: false });
      await f.whenStable(); f.detectChanges();
      expect(el.querySelector('.previa-anexo')).toBeNull();
      expect(f.componentInstance.texto()).toBe('Segue o pedido');
      f.componentInstance.ngOnDestroy();
    });

    it('tipo e tamanho fora do permitido são explicados sem tentar enviar', async () => {
      const f = await abrirFixture({ ...livre, anexo: { ...regra, limiteFotoBytes: 10 } });
      const el = f.nativeElement as HTMLElement;
      escolher(el, new File(['x'], 'planilha.xlsx', { type: 'application/vnd.ms-excel' }));
      f.detectChanges();
      expect(el.querySelector('.erro-anexo')!.textContent).toContain('"planilha.xlsx" não sai pela conversa');
      escolher(el, new File(['12345678901234'], 'foto.jpg', { type: 'image/jpeg' }));
      f.detectChanges();
      expect(el.querySelector('.erro-anexo')!.textContent).toContain('diminua a foto ou mande como PDF');
      expect(el.querySelector('.previa-anexo')).toBeNull();
      f.componentInstance.ngOnDestroy();
    });

    it('a recusa da API aparece com a frase dela e o anexo continua escolhido', async () => {
      const f = await abrirFixture(livre);
      const el = f.nativeElement as HTMLElement;
      escolher(el, new File(['x'], 'exame.pdf', { type: 'application/pdf' }));
      f.detectChanges();
      (el.querySelector('.previa-acoes .btn') as HTMLButtonElement).click();
      http.expectOne(`${API}/conversas/7/anexos`).flush({ erro: 'Este arquivo não sai pela conversa.' }, { status: 400, statusText: 'Bad Request' });
      f.detectChanges();
      expect(el.querySelector('.erro-anexo')!.textContent).toContain('Este arquivo não sai pela conversa.');
      expect(el.querySelector('.previa-anexo')).not.toBeNull();
      f.componentInstance.ngOnDestroy();
    });

    it('fora da janela do oficial, avisa antes e não oferece anexar', async () => {
      const f = await abrirFixture({ textoLivre: false, motivo: 'A janela de 24h do WhatsApp fechou.', janela: null, modelos: [],
        anexo: { ...regra, pode: false, motivo: 'Pela API oficial não sai anexo até o paciente escrever de novo.' } });
      const el = f.nativeElement as HTMLElement;
      expect(el.querySelector('.anexar')).toBeNull();
      expect(el.querySelector('.aviso-anexo')!.textContent).toContain('não sai anexo');
      f.componentInstance.ngOnDestroy();
    });

    it('o anexo recebido mostra tipo, nome e tamanho', async () => {
      const el = await abrir(livre, [mensagem({ texto: null, midia: { tipo: 'documento', nome: 'exame.pdf', estado: 'baixada',
        mime: 'application/pdf', tamanhoBytes: 2048, motivo: null, expiraEm: null, podeBaixar: true } })]);
      const anexo = el.querySelector('.anexo')!;
      expect(anexo.textContent).toContain('Documento');
      expect(anexo.textContent).toContain('exame.pdf');
      expect(anexo.textContent).toContain('2 KB');
    });
  });
});
