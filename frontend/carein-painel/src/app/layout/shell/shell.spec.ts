import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { Shell } from './shell';
import { CHAVE_USUARIO } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';

/** O menu no padrão do Nexora: o trabalho do dia primeiro, a configuração separada por último, e o
 *  grupo de configuração só existe se a pessoa tiver algum gesto dele. */
describe('Menu lateral', () => {

  function montar(papel: string, permissoes: string[]) {
    localStorage.setItem(CHAVE_USUARIO, JSON.stringify({
      id: 1, nome: 'Dona Demo', email: 'd@x', papel, clinica: { nome: 'Clínica Demo' }, permissoes
    }));
    const f = TestBed.createComponent(Shell);
    f.detectChanges();
    return f.nativeElement as HTMLElement;
  }

  const rotulos = (el: HTMLElement, sel: string) =>
    Array.from(el.querySelectorAll(sel)).map(a => a.textContent!.trim());

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AoVivoServico, useValue: { iniciar: () => { }, parar: () => { } } }
      ]
    });
  });
  afterEach(() => localStorage.clear());

  it('o dono vê o dia primeiro e a configuração por último, com a clínica fechando a lista', () => {
    const el = montar('dono', ['ver_agenda', 'atender_conversas', 'ver_pacientes', 'agendar', 'gerenciar_equipe',
      'gerenciar_conexoes', 'gerenciar_grade', 'gerenciar_cadastros', 'configurar_clinica']);
    const meio = el.querySelector('.meio')!;
    const listas = meio.querySelectorAll('ul');
    expect(rotulos(listas[0] as HTMLElement, 'a')).toEqual(
      ['Fila do dia', 'Agenda', 'Sala de espera', 'Conversas', 'Pacientes', 'Lista de espera']);
    expect(el.querySelector('.separador')?.textContent).toContain('Configuração');
    const config = rotulos(listas[1] as HTMLElement, 'a');
    expect(config[0]).toBe('Equipe');
    expect(config[config.length - 1]).toBe('Clínica e plano');
    expect(el.querySelector('.topo-lateral')!.textContent).toContain('Clínica Demo');
    expect(el.querySelector('.iniciais')!.textContent).toBe('CD');
    expect(el.querySelector('.rodape .sair')).not.toBeNull();
  });

  it('sem nenhum gesto de configuração, o grupo não aparece', () => {
    const el = montar('medico', ['ver_agenda']);
    expect(el.querySelector('.separador')).toBeNull();
    expect(rotulos(el, '.meio a')).toEqual(['Fila do dia', 'Agenda', 'Sala de espera']);
    expect(el.querySelector('.usuario')!.textContent).toContain('Profissional');
  });
});
