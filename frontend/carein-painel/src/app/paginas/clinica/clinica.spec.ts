import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ClinicaPagina } from './clinica';
import { DadosClinica, Onboarding } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A tela da clínica em abas: fuso legível, antecedência em opções, Salvar só com mudança e a
 *  pendência que leva ao campo. */
describe('Clínica em abas', () => {
  let http: HttpTestingController;

  const dados: DadosClinica = {
    id: 1, nome: 'Clínica Demo', slug: 'clinica-demo', fusoHorario: 'America/Fortaleza', telefone: null, emailContato: null,
    endereco: null, antecedenciaMinimaMinutos: 60, portalAtivo: true, portalExigeAprovacao: false, portalDiasAFrente: 30, travaChamada: false
  };
  const passos: Onboarding = {
    concluido: false, passos: [
      { codigo: 'dados_clinica', titulo: 'Preencher o telefone de contato da clínica', feito: false },
      { codigo: 'equipe', titulo: 'Convidar a equipe', feito: true }
    ]
  };

  async function abrir() {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(ClinicaPagina);
    f.detectChanges();
    http.expectOne(`${API}/clinica`).flush(dados);
    http.expectOne(`${API}/clinica/primeiros-passos`).flush(passos);
    http.expectOne(`${API}/lembretes/configuracao`).flush({ ativo: true });
    http.expectOne(`${API}/lista-espera/configuracao`).flush({ ativo: false });
    http.expectOne(`${API}/paineis-tv`).flush([{ id: 1, ativo: true }, { id: 2, ativo: false }]);
    await f.whenStable(); f.detectChanges();
    return f;
  }
  afterEach(() => http.verify());

  it('mostra o fuso pelo nome da cidade, a antecedência em opções e o Salvar apagado sem mudança', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const fuso = el.querySelector('#kfuso') as HTMLSelectElement;
    expect(fuso.selectedOptions[0]?.textContent?.trim()).toBe('Fortaleza (UTC-3)');
    expect(el.querySelector('.opcoes-antecedencia')).toBeNull();
    await f.componentInstance.trocarAba('agenda-online');
    await f.whenStable(); f.detectChanges();
    const opcoes = Array.from(el.querySelectorAll('.opcoes-antecedencia [role=radio]'));
    expect(opcoes.map(o => o.textContent?.trim())).toEqual(['Até em cima da hora', '30 min', '1 hora', '2 horas', '1 dia']);
    expect(opcoes.find(o => o.getAttribute('aria-checked') === 'true')?.textContent?.trim()).toBe('1 hora');
    const salvar = el.querySelector('app-acoes-formulario button[type=submit]') as HTMLButtonElement;
    expect(salvar.disabled).toBeTrue();
    expect(el.textContent).toContain('Nada alterado');

    (opcoes[4] as HTMLButtonElement).click();
    await f.whenStable(); f.detectChanges();
    expect(salvar.disabled).toBeFalse();
    expect(el.textContent).toContain('Alterações não salvas');
    expect(f.componentInstance.temAlteracoes()).toBeTrue();
  });

  it('primeiros passos numa linha ("1 de 2" + o que falta), e a ação põe o foco no campo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    document.body.appendChild(el);
    const linha = el.querySelector('.passos-linha')!.textContent!.replace(/\s+/g, ' ');
    expect(linha).toContain('1 de 2');
    expect(linha).toContain('Falta: Preencher o telefone');
    expect(el.textContent).not.toContain('Convidar a equipe');
    const botao = Array.from(el.querySelectorAll('.passos-linha button')).find(b => b.textContent?.includes('Preencher o telefone')) as HTMLButtonElement;
    botao.click();
    await new Promise(r => setTimeout(r, 120));
    expect(document.activeElement?.id).toBe('ktel');
    el.remove();
  });

  it('abas com teclado e Agenda online com o link do portal', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const abas = Array.from(el.querySelectorAll('[role=tab]')).map(a => a.querySelector('.aba-nome')?.textContent?.trim());
    expect(abas).toEqual(['Dados', 'Agenda online', 'Lembretes', 'Lista de espera', 'Sala de espera', 'TV da sala']);
    await f.componentInstance.trocarAba('agenda-online');
    await f.whenStable(); f.detectChanges();
    expect((el.querySelector('.campo-link input') as HTMLInputElement).value).toContain('/agendar/clinica-demo');
    expect((el.querySelector('#kdias') as HTMLInputElement)).not.toBeNull();
  });

  it('o menu mostra o estado salvo de cada seção, e não o que ainda não foi salvo', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const estados = () => Array.from(el.querySelectorAll('.aba-estado')).map(a => a.textContent?.trim());
    const salvos = ['Falta o telefone', 'Ligada', 'Ligados', 'Desligada', 'Trava desligada', '1 ligada'];
    expect(estados()).toEqual(salvos);
    f.componentInstance.campo('portalAtivo', false);
    f.componentInstance.digitarTelefone('8432224455');
    await f.whenStable(); f.detectChanges();
    expect(estados()).toEqual(salvos);
    expect(el.querySelector('.previa')!.textContent).toContain('(84) 3222-4455');
  });

  it('trava da chamada: vem desligada, liga na aba Sala de espera e vai no PUT', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    await f.componentInstance.trocarAba('sala-espera');
    await f.whenStable(); f.detectChanges(); await f.whenStable();
    const caixa = el.querySelector('input[name=travaChamada]') as HTMLInputElement;
    expect(caixa.checked).toBeFalse();
    caixa.click(); await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.temAlteracoes()).toBeTrue();
    (el.querySelector('app-acoes-formulario button[type=submit]') as HTMLButtonElement).click();
    const put = http.expectOne(r => r.method === 'PUT' && r.url === `${API}/clinica`);
    expect(put.request.body.travaChamada).toBeTrue();
    put.flush({ ...dados, travaChamada: true });
    http.expectOne(`${API}/clinica/primeiros-passos`).flush(passos);
    http.match(() => true);
    expect(f.componentInstance.temAlteracoes()).toBeFalse();
  });

  it('preencher ou apagar um campo que estava vazio habilita o Salvar', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const salvar = el.querySelector('app-acoes-formulario button[type=submit]') as HTMLButtonElement;
    for (const id of ['ktel', 'kemail', 'kend']) {
      const campo = el.querySelector('#' + id) as HTMLInputElement;
      const digitar = async (v: string) => { campo.value = v; campo.dispatchEvent(new Event('input')); await f.whenStable(); f.detectChanges(); };
      await digitar(id === 'kemail' ? 'contato@clinica.com' : '8432224455');
      expect(salvar.disabled).withContext(id).toBeFalse();
      await digitar('');
      expect(salvar.disabled).withContext(id + ' vazio de novo').toBeTrue();
    }
  });

  it('telefone não mostra dígito além do que vale', async () => {
    const f = await abrir();
    const campo = (f.nativeElement as HTMLElement).querySelector('#ktel') as HTMLInputElement;
    for (const v of ['84942819686', '(84) 94281-968666666']) {
      campo.value = v; campo.dispatchEvent(new Event('input')); await f.whenStable(); f.detectChanges();
      expect(campo.value).toBe('(84) 94281-9686');
    }
  });

  it('telefone ganha máscara ao digitar e aviso no campo quando falta número', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement;
    const c = f.componentInstance;
    c.digitarTelefone('84988887777'); await f.whenStable(); f.detectChanges();
    expect(c.dados()!.telefone).toBe('(84) 98888-7777');
    c.digitarTelefone('843222'); c.vDados.tocar('telefone'); await f.whenStable(); f.detectChanges();
    expect(c.dados()!.telefone).toBe('(84) 3222');
    const tel = el.querySelector('#ktel')!;
    expect(tel.getAttribute('aria-invalid')).toBe('true');
    expect(el.querySelector('[role=alert]')!.textContent).toContain('fixo com 8 dígitos');
    expect(el.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBeTrue();
    c.digitarTelefone('8432224455'); await f.whenStable(); f.detectChanges();
    expect(el.querySelector('[role=alert]')).toBeNull();
    expect(el.querySelector<HTMLButtonElement>('button[type=submit]')!.disabled).toBeFalse();
  });

  it('dias à frente vazio ou fora da faixa não salva, e a guia acompanha a aprovação e o liga/desliga', async () => {
    const f = await abrir();
    const el = f.nativeElement as HTMLElement, c = f.componentInstance;
    await c.trocarAba('agenda-online'); await f.whenStable();
    const salvar = el.querySelector<HTMLButtonElement>('app-acoes-formulario button[type=submit]')!, guia = () => el.querySelector('.guia')!.textContent!;
    for (const v of ['', '0', '121']) {
      c.campo('portalDiasAFrente', v as never); await f.whenStable();
      expect(salvar.disabled).withContext(v).toBeTrue();
      expect(el.querySelector('.motivo-desabilitado')!.textContent).toContain('de 1 a 120 dias');
    }
    expect(guia()).toContain('Vale na hora, sem aprovação');
    expect(guia()).toContain('Não há captcha');
    c.campo('portalExigeAprovacao', true); await f.whenStable();
    expect(guia()).toContain('Aguarda a aprovação da recepção');
    c.campo('portalAtivo', false); await f.whenStable();
    expect(guia()).toContain('Agenda online indisponível');
    expect(salvar.disabled).toBeFalse();
    expect([...el.querySelectorAll('.chave-estado')].map(x => x.textContent)).toEqual(['Desligada', 'Ligada']);
  });
});
