import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { PlanoClinica } from './plano';
import { PlanoDaClinica, VendaDePlanos } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';
import { provideRouter } from '@angular/router';

/** O cartão do plano mostra o que o servidor decide: estado, aviso e se há o que pagar. */
describe('Plano da clínica', () => {
  let http: HttpTestingController;
  let fixture: { whenStable(): Promise<unknown>; detectChanges(): void };
  afterEach(() => http.verify());

  async function abrir(p: PlanoDaClinica) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(PlanoClinica);
    f.detectChanges();
    http.expectOne(`${API}/plano`).flush(p);
    await f.whenStable(); f.detectChanges();
    http.match(`${API}/plano/venda`).forEach(r => r.flush(venda));
    await f.whenStable();
    fixture = f;
    return f.nativeElement as HTMLElement;
  }

  let venda: VendaDePlanos = { podePedir: true, planos: [], pedido: null };
  beforeEach(() => { venda = { podePedir: true, planos: [], pedido: null }; });

  const base: PlanoDaClinica = {
    resumo: { plano: 'Piloto', codigo: 'piloto', gratuito: true, estado: 'piloto_vencido', venceEm: '2027-03-31', enviaAutomatico: false, avisar: true },
    descricao: null, precoMensalCentavos: null, whatsappOficial: false, limiteConexoes: 5, podePagar: false,
    aviso: 'O piloto terminou. Lembretes pararam.', cobrancas: [], documentoCobranca: null, assinado: false, limiteProfissionais: null, profissionaisAtivos: 1,
    profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null, precoAnualParcelaCentavos: null, valorMensalCentavos: null, valorContratadoCentavos: null,
    precoAnualProfissionalAdicionalCentavos: null, valorParcelaAnualCentavos: null, valorAnualAVistaCentavos: null, periodicidade: 'mensal',
    uso: { numeros: 3, limiteNumeros: 5, numerosOficiais: 0, oficialLiberado: false, oficialTexto: 'Desligado: o WhatsApp oficial não faz parte do seu plano.',
      lembretes: 'parados', lembretesTexto: 'Bloqueados pelo plano: lembretes não saem até regularizar.', aoAcabar: null }
  };

  it('piloto encerrado: mostra o aviso do servidor, automático parado e nada a pagar', async () => {
    const el = await abrir(base);
    expect(el.textContent).toContain('Piloto encerrado');
    expect(el.textContent).toContain('O piloto terminou.');
    expect(el.textContent).toContain('31/03/2027');
    expect(el.textContent).toContain('Bloqueados pelo plano');
    expect(el.textContent).toContain('3 de 5');
    expect(el.textContent).toContain('Cabem mais 2 números.');
    expect(el.textContent).not.toContain('Assinar plano');
  });

  it('no piloto: mostra os planos à venda, pede com confirmação e pode cancelar', async () => {
    const opcao = { descricao: null, valorParcelaAnualCentavos: null, whatsappOficial: false, limiteConexoes: 1, profissionaisIncluidos: null, precoProfissionalAdicionalCentavos: null };
    venda.planos = [{ ...opcao, id: 2, nome: 'Consultório', valorMensalCentavos: 14900, limiteProfissionais: 2, cabe: false, motivo: 'Vai até 2 profissionais ativos, e a clínica tem 4.' },
      { ...opcao, id: 3, nome: 'Clínica', valorMensalCentavos: 24900, limiteProfissionais: null, cabe: true, motivo: null }];
    const el = await abrir(base);
    const clicar = async (t: string) => { [...el.querySelectorAll('button')].find(b => b.textContent!.trim() === t)!.click(); await fixture.whenStable(); };
    expect(el.textContent).toContain('a clínica tem 4');
    expect([...el.querySelectorAll('button')].filter(b => b.textContent!.trim() === 'Quero contratar').length).toBe(1);
    await clicar('Quero contratar');
    http.expectNone(r => r.method === 'POST');
    await clicar('Enviar pedido');
    const r = http.expectOne(`${API}/plano/pedido`);
    expect(r.request.body).toEqual({ planoId: 3, observacao: null });
    r.flush({ ...venda, pedido: { planoId: 3, plano: 'Clínica', situacao: 'pendente', criadoEm: '2026-12-23 09:00', resposta: null } });
    await fixture.whenStable();
    expect(el.textContent).toContain('Pedido do plano Clínica enviado em 23/12/2026');
    expect(el.textContent).not.toContain('Quero contratar');
    await clicar('Cancelar pedido');
    http.expectOne(x => x.method === 'DELETE' && x.url === `${API}/plano/pedido`).flush(venda);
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
    expect(el.textContent).toContain('5 incluídos no preço, 2 adicionais');
    expect(el.textContent).toMatch(/\+R\$\s?29,00 por profissional adicional/);
    expect(el.textContent).toMatch(/R\$\s?307,00/);
    expect(el.textContent).toMatch(/Anual: 12x de R\$\s?212,00/);
  });

  it('anual: oferece 12x e à vista com os valores do servidor e simula o cancelamento antes de cancelar', async () => {
    const assinadoAnual: PlanoDaClinica = { ...base, resumo: { ...base.resumo, plano: 'Clínica', codigo: 'clinica', gratuito: false, estado: 'em_dia', enviaAutomatico: true, avisar: false },
      precoMensalCentavos: 24900, valorMensalCentavos: 24900, precoAnualParcelaCentavos: 21200, valorParcelaAnualCentavos: 21200, valorAnualAVistaCentavos: 254400,
      assinado: true, periodicidade: 'anual_12x', documentoCobranca: '529.982.247-25', aviso: null };
    const el = await abrir(assinadoAnual);
    expect(el.textContent).toContain('Assinatura anual em 12x ativa');
    (Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes('Cancelar assinatura')) as HTMLButtonElement).click();
    http.expectOne(r => r.method === 'GET' && r.url === `${API}/plano/cancelamento`).flush({ periodicidade: 'anual_12x', mesesUsados: 3,
      valorCheioCentavos: 74700, valorPagoCentavos: 63600, cobrarCentavos: 11100, devolverCentavos: 0, usaAte: '2027-03-20', cancelado: false });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('20/03/2027');
    expect(el.textContent).toMatch(/perde o desconto de 3 meses usados: uma cobrança de R\$\s?111,00/);
    (Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes('Confirmar cancelamento')) as HTMLButtonElement).click();
    http.expectOne(r => r.method === 'POST' && r.url === `${API}/plano/cancelamento`).flush({ periodicidade: 'anual_12x', mesesUsados: 3,
      valorCheioCentavos: 74700, valorPagoCentavos: 63600, cobrarCentavos: 11100, devolverCentavos: 0, usaAte: '2027-03-20', cancelado: true });
    http.expectOne(`${API}/plano`).flush({ ...assinadoAnual, assinado: false });
  });

  it('assinar no anual à vista mostra as três formas e manda a escolhida', async () => {
    const el = await abrir({ ...base, resumo: { ...base.resumo, plano: 'Clínica', codigo: 'clinica', gratuito: false, estado: 'vencido', enviaAutomatico: false, avisar: false },
      precoMensalCentavos: 24900, valorMensalCentavos: 24900, precoAnualParcelaCentavos: 21200, valorParcelaAnualCentavos: 21200, valorAnualAVistaCentavos: 254400,
      podePagar: true, documentoCobranca: '529.982.247-25', aviso: null });
    expect(el.textContent).toMatch(/Anual em 12x de R\$\s?212,00/);
    expect(el.textContent).toMatch(/Anual à vista: R\$\s?2\.544,00/);
    (el.querySelector('input[value=anual_a_vista]') as HTMLInputElement).click();
    (Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes('Assinar plano')) as HTMLButtonElement).click();
    const ass = http.expectOne(`${API}/plano/assinatura`);
    expect(ass.request.body).toEqual({ periodicidade: 'anual_a_vista' });
    ass.flush(null);
    http.expectOne(`${API}/plano`).flush({ ...base });
  });

  it('lembretes desligados na clínica: não diz "saindo" e leva à aba Lembretes', async () => {
    const el = await abrir({ ...base, resumo: { ...base.resumo, estado: 'piloto', enviaAutomatico: true, avisar: false }, aviso: null,
      uso: { ...base.uso!, lembretes: 'desligados', lembretesTexto: 'O plano permite, mas os lembretes estão desligados na clínica.',
        aoAcabar: 'Quando o piloto terminar, em 31/03/2027, lembretes param.' } });
    expect(el.textContent).toContain('Desligados na clínica');
    expect(el.textContent).not.toContain('Saindo');
    expect(el.querySelector('a[href="/clinica?aba=lembretes"]')?.textContent).toContain('Ligar os lembretes');
    expect(el.textContent).toContain('Quando o piloto terminar, em 31/03/2027');
  });

  it('número desconectado: nem o oficial nem os lembretes aparecem como "Ligado", e o link leva à Conexão', async () => {
    const parado = (texto: string) => ({ codigo: 'nao_envia', tom: 'perigo', texto, curto: texto, causa: 'número desconectado', acao: 'Reconectar o número', rota: '/conexoes' });
    const el = await abrir({ ...base, resumo: { ...base.resumo, estado: 'piloto', enviaAutomatico: true, avisar: false }, aviso: null,
      uso: { ...base.uso!, numerosOficiais: 1, oficialLiberado: true, lembretes: 'nao_enviando', lembretesTexto: 'Nada sai agora: número desconectado.',
        oficialSituacao: parado('Ligado, mas não enviando: número desconectado'), lembretesSituacao: parado('Ligados, mas não enviando: número desconectado') } });
    const estados = Array.from(el.querySelectorAll('app-estado-envio')).map(e => e.querySelector('.pilula-situacao')!.textContent!.trim());
    expect(estados).toEqual(['Ligado, mas não enviando: número desconectado', 'Ligados, mas não enviando: número desconectado']);
  });

  it('mostra os profissionais ativos contra o limite do plano', async () => {
    const el = await abrir({ ...base, limiteProfissionais: 2, profissionaisAtivos: 3 });
    expect(el.textContent).toContain('3 de 2');
    expect(el.textContent).toContain('Acima do plano');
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
    const ass = http.expectOne(`${API}/plano/assinatura`);
    expect(ass.request.body).toEqual({ periodicidade: 'mensal' });
    ass.flush({ id: 1, valorCentavos: 19900, situacao: 'pendente', criadaEm: '2026-12-17 10:00', pagaEm: null,
      urlPagamento: 'https://sandbox.asaas.com/i/pay_1', venceEm: '2026-12-20' });
    expect(window.open).toHaveBeenCalledWith('https://sandbox.asaas.com/i/pay_1', '_blank', 'noopener');
    http.expectOne(`${API}/plano`).flush({ ...pago, podePagar: false, assinado: true, documentoCobranca: '11.222.333/0001-81',
      cobrancas: [{ id: 1, valorCentavos: 19900, situacao: 'pendente', criadaEm: '2026-12-17 10:00', pagaEm: null, urlPagamento: 'https://sandbox.asaas.com/i/pay_1', venceEm: '2026-12-20' }] });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('Assinatura mensal ativa em nome de 11.222.333/0001-81');
    expect(el.textContent).toContain('20/12/2026');
    expect(el.textContent).not.toContain('Assinar plano');
  });
  const anualVista: PlanoDaClinica = { ...base, resumo: { ...base.resumo, plano: 'Clínica', codigo: 'clinica', gratuito: false, estado: 'em_dia', enviaAutomatico: true, avisar: false },
    precoMensalCentavos: 24900, valorMensalCentavos: 24900, precoAnualParcelaCentavos: 21200, valorParcelaAnualCentavos: 21200, valorAnualAVistaCentavos: 254400,
    assinado: true, periodicidade: 'anual_a_vista', documentoCobranca: '529.982.247-25', aviso: null,
    planoId: 2, cicloFim: '2027-12-16', renovacaoCancelada: false, trocaParaMensalEm: null, creditoCentavos: 0 };
  const botao = (el: HTMLElement, texto: string) =>
    Array.from(el.querySelectorAll('button')).find(b => b.textContent?.includes(texto)) as HTMLButtonElement;

  it('anual: mostra a renovação automática e "não renovar" pede confirmação antes de chamar o servidor', async () => {
    const el = await abrir({ ...anualVista, creditoCentavos: 27500 });
    expect(el.textContent).toContain('vai até 16/12/2027 e renova sozinho por mais 12 meses');
    expect(el.textContent).toMatch(/Crédito de R\$\s?275,00/);
    botao(el, 'Não renovar').click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('nada é apagado');
    expect(el.textContent).toMatch(/crédito de R\$\s?275,00 é devolvido/);
    http.expectNone(`${API}/plano/renovacao`);
    botao(el, 'Confirmar').click();
    http.expectOne(r => r.method === 'DELETE' && r.url === `${API}/plano/renovacao`).flush({ ...anualVista, renovacaoCancelada: true });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('não será renovado');
    expect(botao(el, 'Não renovar')).toBeUndefined();
  });

  it('anual: passar para o mensal fica agendado para o dia seguinte ao fim do ano', async () => {
    const el = await abrir(anualVista);
    botao(el, 'Passar para o mensal').click();
    await fixture.whenStable(); fixture.detectChanges();
    botao(el, 'Confirmar').click();
    const r = http.expectOne(r => r.method === 'PUT' && r.url === `${API}/plano/periodicidade`);
    expect(r.request.body).toEqual({ periodicidade: 'mensal' });
    r.flush({ ...anualVista, trocaParaMensalEm: '2027-12-17' });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/a partir de 17\/12\/2027 passa para o mensal \(R\$\s?249,00 por mês\)/);
  });

  it('upgrade: lista os planos maiores do servidor, mostra a diferença e só troca depois de confirmar', async () => {
    const el = await abrir({ ...anualVista, resumo: { ...anualVista.resumo, plano: 'Consultório', codigo: 'consultorio' }, planoId: 1 });
    botao(el, 'Mudar para um plano maior').click();
    http.expectOne(`${API}/plano/upgrades`).flush([{ id: 2, nome: 'Clínica', descricao: null, porMesCentavos: 21200, diferencaMesCentavos: 8500,
      meses: 8, diferencaCentavos: 68000, whatsappOficial: true, limiteConexoes: 3, limiteProfissionais: null }]);
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/Clínica · R\$\s?212,00 por parcela do anual/);
    botao(el, 'Mudar para Clínica').click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/8 meses que faltam.*uma cobrança de R\$\s?680,00/);
    botao(el, 'Confirmar troca').click();
    const r = http.expectOne(r => r.method === 'PUT' && r.url === `${API}/plano/troca`);
    expect(r.request.body).toEqual({ planoId: 2 });
    r.flush(anualVista);
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('Mudar para um plano maior');
  });
  const mensalAssinado: PlanoDaClinica = { ...anualVista, periodicidade: 'mensal', cicloFim: null, valorContratadoCentavos: 24900,
    resumo: { ...anualVista.resumo, venceEm: '2027-01-16' } };

  it('mensal: passar para o anual mostra os dois valores e começa no próximo vencimento, sem proporcional', async () => {
    const el = await abrir(mensalAssinado);
    botao(el, 'Passar para o anual').click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/Anual em 12x de R\$\s?212,00/);
    expect(el.textContent).toMatch(/Anual à vista: R\$\s?2\.544,00/);
    expect(el.textContent).toContain('não há cobrança proporcional');
    (el.querySelector('input[name=paraAnual][value=anual_a_vista]') as HTMLInputElement).click();
    await fixture.whenStable(); fixture.detectChanges();
    botao(el, 'Confirmar').click();
    const r = http.expectOne(r => r.method === 'PUT' && r.url === `${API}/plano/periodicidade`);
    expect(r.request.body).toEqual({ periodicidade: 'anual_a_vista' });
    r.flush({ ...mensalAssinado, proximaPeriodicidade: 'anual_a_vista', trocaDePeriodicidadeEm: '2027-01-17', proximoValorCentavos: 254400 });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/A partir de 17\/01\/2027 a clínica passa para o anual à vista: R\$\s?2\.544,00 à vista, pelo ano/);
  });

  it('downgrade: mostra preço e data, recusa o que não cabe com o motivo e agenda só depois de confirmar', async () => {
    const el = await abrir(mensalAssinado);
    botao(el, 'Mudar para um plano menor').click();
    http.expectOne(`${API}/plano/downgrades`).flush([
      { id: 1, nome: 'Consultório', descricao: null, valorCentavos: 14900, forma: 'mensal', valeEm: '2027-01-17', cabe: true, motivo: null,
        whatsappOficial: false, limiteConexoes: 1, limiteProfissionais: 2 },
      { id: 3, nome: 'Mini', descricao: null, valorCentavos: 9900, forma: 'mensal', valeEm: '2027-01-17', cabe: false,
        motivo: 'O plano Mini vai até 1 profissionais ativos; hoje são 2.', whatsappOficial: false, limiteConexoes: 1, limiteProfissionais: 1 }]);
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('hoje são 2');
    expect(botao(el, 'Agendar Mini')).toBeUndefined();
    botao(el, 'Agendar Consultório').click();
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/Vale a partir de 17\/01\/2027.*R\$\s?149,00 por mês.*dá para desfazer/);
    http.expectNone(`${API}/plano/troca`);
    botao(el, 'Agendar troca').click();
    const r = http.expectOne(r => r.method === 'PUT' && r.url === `${API}/plano/troca`);
    expect(r.request.body).toEqual({ planoId: 1 });
    r.flush({ ...mensalAssinado, planoAgendado: 'Consultório', planoAgendadoEm: '2027-01-17', planoAgendadoValorCentavos: 14900 });
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toMatch(/Plano Consultório agendado para 17\/01\/2027: R\$\s?149,00 por mês/);
    botao(el, 'Desfazer a troca').click();
    http.expectOne(r => r.method === 'DELETE' && r.url === `${API}/plano/troca`).flush(mensalAssinado);
    await fixture.whenStable(); fixture.detectChanges();
    expect(el.textContent).toContain('Mudar para um plano menor');
  });

  it('vencimento e o efeito ficam em destaque no topo, com quantos dias faltam', async () => {
    const d = new Date(); d.setDate(d.getDate() + 5);
    const iso = `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
    const el = await abrir({ ...base, resumo: { ...base.resumo, estado: 'piloto', venceEm: iso, avisar: false }, aviso: null,
      uso: { ...base.uso!, aoAcabar: 'Os lembretes param; nada é apagado.' } });
    const destaque = el.querySelector('.vence-destaque')!;
    expect(destaque.classList).toContain('perto');
    expect(destaque.textContent).toContain('Piloto até');
    expect(destaque.textContent).toContain('faltam 5 dias');
    expect(destaque.textContent).toContain('Quando acabar: Os lembretes param; nada é apagado.');
    const vencido = await (async () => { TestBed.resetTestingModule(); return abrir(base); })();
    expect(vencido.querySelector('.vence-destaque')!.classList).toContain('ruim');
    expect(vencido.querySelector('.vence-destaque')!.textContent).toContain('O piloto terminou.');
  });
});
