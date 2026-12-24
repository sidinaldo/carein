import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { ModeloClinicaPagina } from './modelo-clinica';
import { ConferenciaDoModelo } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** O modelo da clínica: cada linha diz o que vai acontecer, e só vai ao servidor o que a pessoa escolheu. */
describe('Modelo da clínica', () => {
  let http: HttpTestingController;
  const opcoes = [
    { tipo: 'odontologia', nome: 'Odontologia', descricao: '', pedeAreas: false, ehArea: true },
    { tipo: 'nutricao', nome: 'Nutrição', descricao: '', pedeAreas: false, ehArea: true },
    { tipo: 'multiprofissional', nome: 'Multiprofissional', descricao: '', pedeAreas: true, ehArea: false }
  ];
  const odonto: ConferenciaDoModelo = {
    tipoSalvo: 'odontologia', areasSalvas: [], tipo: 'odontologia', areas: [], opcoes,
    especialidades: [{ nome: 'Ortodontia', situacao: 'ativa', marcada: true }, { nome: 'Endodontia', situacao: 'desativada', marcada: false }],
    tiposConsulta: [{ nome: 'Limpeza', situacao: 'ativa', marcada: true, duracaoMinutos: 40, duracaoSugerida: 40 }], foraDoModelo: ['Periodontia']
  };
  const vazia: ConferenciaDoModelo = { tipoSalvo: null, areasSalvas: [], tipo: null, areas: [], opcoes, especialidades: [], tiposConsulta: [], foraDoModelo: [] };

  const pedido = () => http.expectOne(r => r.url === `${API}/implantacao/modelo` && r.method === 'GET');
  async function abrir(d: ConferenciaDoModelo) {
    TestBed.configureTestingModule({ providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(ModeloClinicaPagina);
    f.detectChanges(); pedido().flush(d); await f.whenStable(); f.detectChanges();
    const el = f.nativeElement as HTMLElement;
    const marcar = async (id: string) => { el.querySelector<HTMLInputElement>('#' + id)!.click(); await f.whenStable(); f.detectChanges(); };
    const salvar = () => el.querySelector<HTMLButtonElement>('app-acoes-formulario button[type=submit]')!;
    const linha = (id: string) => el.querySelector('#' + id)!.closest('li')!.textContent!;
    return { f, el, marcar, salvar, linha };
  }
  afterEach(() => http.verify());

  it('abre com o que a clínica usa, diz o que muda em cada linha e manda só as escolhas', async () => {
    const { f, el, marcar, salvar, linha } = await abrir(odonto);
    expect(salvar().disabled).toBeTrue();
    expect(el.textContent).toContain('fora deste modelo: Periodontia');
    expect(linha('esp-0')).toContain('Na clínica');
    await marcar('esp-0'); await marcar('esp-1');
    expect(linha('esp-0')).toContain('Será desativado');
    expect(linha('esp-1')).toContain('Será reativado');
    const dur = el.querySelector<HTMLInputElement>('#dur-0')!;
    dur.value = '45'; dur.dispatchEvent(new Event('input')); await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.resumo-modelo')!.textContent).toContain('1 reativado, 1 desativado, 1 duração ajustada');
    expect(f.componentInstance.temAlteracoes()).toBeTrue();
    salvar().click();
    const r = http.expectOne(q => q.method === 'PUT');
    expect(r.request.body).toEqual({ tipo: 'odontologia', areas: [], especialidades: [{ nome: 'Ortodontia', marcada: false }, { nome: 'Endodontia', marcada: true }],
      tiposConsulta: [{ nome: 'Limpeza', marcada: true, duracaoMinutos: 45 }] });
    r.flush({ criados: 0, reativados: 1, desativados: 1, duracoesAlteradas: 1, conferencia: { ...odonto,
      especialidades: [{ nome: 'Ortodontia', situacao: 'desativada', marcada: false }, { nome: 'Endodontia', situacao: 'ativa', marcada: true }],
      tiposConsulta: [{ ...odonto.tiposConsulta[0], duracaoMinutos: 45 }] } });
    await f.whenStable(); f.detectChanges();
    expect(f.componentInstance.temAlteracoes()).toBeFalse();
    expect(linha('esp-1')).toContain('Na clínica');
  });

  it('duração fora da regra: erro no campo e botão desabilitado com o motivo', async () => {
    const { f, el, marcar, salvar } = await abrir(odonto);
    const dur = el.querySelector<HTMLInputElement>('#dur-0')!;
    dur.value = '7'; dur.dispatchEvent(new Event('input')); dur.dispatchEvent(new FocusEvent('focusout', { bubbles: true })); await f.whenStable(); f.detectChanges();
    expect(el.querySelector('app-erro-campo')!.textContent).toContain('de 5 em 5');
    expect(salvar().disabled).toBeTrue();
    // Desmarcada, a duração errada não impede nada.
    await marcar('tc-0');
    expect(salvar().disabled).toBeFalse();
  });

  it('clínica sem tipo: escolhe, confere e só então aplica; multiprofissional pede a área', async () => {
    const { f, el, marcar, salvar } = await abrir(vazia);
    expect(el.textContent).toContain('Escolha o tipo para ver o modelo');
    await marcar('tipo-multiprofissional');
    expect(el.textContent).toContain('Marque as áreas que a clínica atende');
    http.expectNone(r => r.url.includes('implantacao'));
    await marcar('area-nutricao');
    const p = pedido();
    expect(p.request.params.get('tipo')).toBe('multiprofissional');
    expect(p.request.params.getAll('areas')).toEqual(['nutricao']);
    p.flush({ ...vazia, tipo: 'multiprofissional', areas: ['nutricao'], especialidades: [{ nome: 'Nutrição clínica', situacao: 'nova', marcada: true }] });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('.resumo-modelo')!.textContent).toContain('1 cadastro novo');
    expect(salvar().disabled).toBeFalse();
  });

  it('trocar de tipo rápido: vale a última escolha, e a lista antiga não é aplicada no tipo novo', async () => {
    const { f, el, marcar } = await abrir(vazia);
    await marcar('tipo-odontologia'); const primeiro = pedido();
    await marcar('tipo-nutricao'); const segundo = pedido();
    expect(primeiro.cancelled).toBeTrue();
    expect(el.querySelector('form')).toBeNull();
    segundo.flush({ ...vazia, tipo: 'nutricao', especialidades: [{ nome: 'Nutrição clínica', situacao: 'nova', marcada: true }] });
    await f.whenStable(); f.detectChanges();
    expect(el.querySelector('form')!.textContent).toContain('Nutrição clínica');
  });
});
