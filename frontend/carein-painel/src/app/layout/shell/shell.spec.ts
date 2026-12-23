import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Subject } from 'rxjs';
import { API } from '../../nucleo/api-base';
import { provideRouter } from '@angular/router';
import { Shell } from './shell';
import { AuthServico } from '../../nucleo/servicos/auth.servico';
import { AoVivoServico } from '../../nucleo/servicos/ao-vivo.servico';

/** O menu agrupado: cada grupo só com o que a pessoa pode, e a gaveta do celular fecha com Escape. */
describe('Casca do painel', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: AoVivoServico, useValue: { iniciar() { }, parar() { }, agenda$: new Subject(), conversas$: new Subject(), reconectou$: new Subject() } }]
    });
  });

  async function abrir(gestos: string[]) {
    TestBed.inject(AuthServico).usuario.set({ id: 1, nome: 'Rita Nunes', email: 'r@x', papel: 'recepcionista', permissoes: gestos } as never);
    const f = TestBed.createComponent(Shell);
    f.detectChanges(); await f.whenStable(); f.detectChanges();
    return f;
  }
  const grupos = (el: HTMLElement) => [...el.querySelectorAll('.lateral .grupo-nome')].map(e => e.textContent?.trim());
  const itens = (el: HTMLElement) => [...el.querySelectorAll('.lateral .grupo a')].map(e => e.textContent?.trim());

  it('recepção vê Dia e Pacientes; grupo sem item não aparece', async () => {
    const f = await abrir(['ver_agenda', 'agendar', 'ver_pacientes', 'atender_conversas']);
    const el: HTMLElement = f.nativeElement;
    expect(grupos(el)).toEqual(['Dia', 'Pacientes', 'Conta']);
    expect(itens(el)).toEqual(['Início', 'Agenda', 'Sala de espera', 'Conversas', 'Pacientes', 'Lista de espera', 'LGPD']);
    // a barra de baixo do celular leva o Dia, com o nome curto que cabe numa linha
    expect([...el.querySelectorAll('.barra-baixo a')].map(a => a.textContent?.trim())).toEqual(['Início', 'Agenda', 'Sala', 'Conversas']);
  });

  it('o menu conta só o que pede ação: conversas aguardando e pacientes na sala', async () => {
    const f = await abrir(['ver_agenda', 'agendar', 'ver_pacientes', 'atender_conversas']);
    const http = TestBed.inject(HttpTestingController);
    http.match(`${API}/menu/contadores`).forEach(r => r.flush({ conversas: 3, sala: 0 }));
    f.detectChanges();
    const el: HTMLElement = f.nativeElement;
    const conv = [...el.querySelectorAll('.lateral .grupo a')].find(a => a.textContent?.includes('Conversas'))!;
    expect(conv.querySelector('.contador-menu')?.textContent?.trim()).toBe('3');
    expect(conv.querySelector('.contador-menu')?.getAttribute('aria-label')).toBe('3 conversas aguardando resposta');
    // Sala com zero: nenhum número.
    const sala = [...el.querySelectorAll('.lateral .grupo a')].find(a => a.textContent?.includes('Sala de espera'))!;
    expect(sala.querySelector('.contador-menu')).toBeNull();
    f.componentInstance.ngOnDestroy();
  });

  it('? mostra os atalhos; / e M não agem dentro de um campo de texto', async () => {
    const f = await abrir(['ver_agenda', 'agendar', 'ver_pacientes']);
    const el: HTMLElement = f.nativeElement;
    document.dispatchEvent(new KeyboardEvent('keydown', { key: '?' })); f.detectChanges();
    expect(el.querySelector('.janela-atalhos')?.textContent).toContain('Marcar consulta');
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); f.detectChanges();
    expect(el.querySelector('.janela-atalhos')).toBeNull();
    const campo = document.createElement('input'); document.body.appendChild(campo);
    const ev = new KeyboardEvent('keydown', { key: 'm', bubbles: true, cancelable: true });
    campo.dispatchEvent(ev);
    expect(ev.defaultPrevented).toBeFalse();
    campo.remove();
    f.componentInstance.ngOnDestroy();
  });

  it('dono vê Gestão, WhatsApp e o Plano em Conta', async () => {
    const f = await abrir(['ver_agenda', 'ver_pacientes', 'gerenciar_cadastros', 'gerenciar_grade', 'gerenciar_equipe', 'configurar_clinica', 'gerenciar_conexoes']);
    const el: HTMLElement = f.nativeElement;
    expect(grupos(el)).toEqual(['Dia', 'Pacientes', 'Gestão', 'WhatsApp', 'Conta']);
    expect(itens(el)).toContain('Plano');
    expect(itens(el)).toContain('Conexão');
  });

  it('a gaveta abre pelo Menu e fecha com Escape', async () => {
    const f = await abrir(['ver_agenda']);
    const el: HTMLElement = f.nativeElement;
    (el.querySelector('.barra-baixo button') as HTMLButtonElement).click();
    f.detectChanges();
    expect(el.querySelector('.gaveta')).not.toBeNull();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    f.detectChanges();
    expect(el.querySelector('.gaveta')).toBeNull();
  });

  it('menu mais alto que a tela: avisa que continua, some no fim e deixa o rodapé fora da rolagem', async () => {
    const f = await abrir(['ver_agenda', 'agendar', 'ver_pacientes', 'gerenciar_cadastros', 'gerenciar_grade', 'gerenciar_equipe', 'configurar_clinica', 'gerenciar_conexoes']);
    const el: HTMLElement = f.nativeElement, lista = el.querySelector<HTMLElement>('.lateral .grupos')!;
    document.body.appendChild(el);
    const lateral = el.querySelector<HTMLElement>('.lateral')!;
    const medir = async (altura: string) => {
      lateral.style.cssText = `display:flex;height:${altura}`;
      lista.dispatchEvent(new Event('scroll')); await f.whenStable(); f.detectChanges();
    };
    await medir('320px');
    expect(lista.classList).toContain('tem-abaixo');
    expect(el.querySelector('.lateral .mais-menu')).not.toBeNull();
    expect(lista.getBoundingClientRect().bottom).toBeLessThanOrEqual(el.querySelector('.lateral .rodape')!.getBoundingClientRect().top);
    lista.scrollTop = lista.scrollHeight;
    await medir('320px');
    expect(el.querySelector('.lateral .mais-menu')).toBeNull();
    await medir('1200px');
    expect(lista.classList).not.toContain('tem-abaixo');
    el.remove(); f.componentInstance.ngOnDestroy();
  });
});
