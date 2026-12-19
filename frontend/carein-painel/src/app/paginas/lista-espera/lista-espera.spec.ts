import { TestBed } from '@angular/core/testing';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ListaEsperaPagina } from './lista-espera';
import { ListaEspera } from '../../nucleo/modelos';
import { API } from '../../nucleo/api-base';

/** A lista de espera: a fila e as vagas vêm prontas do servidor; a tela inclui, tira e oferece. */
describe('Lista de espera', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { http?.verify(); http = undefined as never; });

  function lista(p: Partial<ListaEspera> = {}): ListaEspera {
    return {
      ativa: true,
      entradas: [
        { id: 1, posicao: 1, pacienteId: 10, paciente: 'Paulo Reis', telefone: '(84) 98888-6666', profissionalId: 3, profissional: 'Dra. Lia',
          especialidadeId: null, especialidade: null, dias: [1, 3], turno: 'manha', estado: 'aguardando', observacao: null,
          desde: '2026-12-17T10:00', consultaId: null },
        { id: 2, posicao: 2, pacienteId: 11, paciente: 'Rita Dias', telefone: '(84) 98888-5555', profissionalId: null, profissional: null,
          especialidadeId: 4, especialidade: 'Pediatria', dias: [], turno: 'qualquer', estado: 'aguardando', observacao: null,
          desde: '2026-12-17T10:05', consultaId: null }
      ],
      vagas: [
        { id: 7, profissionalId: 3, profissional: 'Dra. Lia', inicio: '2026-12-24T09:00', fim: '2026-12-24T09:30', estado: 'aberta', consultaId: null,
          ofertas: [{ id: 5, entradaId: 9, paciente: 'Ivo Neto', estado: 'nao_saiu', origem: 'automatica', prazo: '2026-12-17T11:00',
            motivo: 'O paciente pediu para não receber mensagens automáticas.', quando: '2026-12-17T10:00', por: null }] }
      ],
      ...p
    };
  }

  async function abrir(l: ListaEspera) {
    const f = TestBed.createComponent(ListaEsperaPagina);
    f.detectChanges();
    http.expectOne(`${API}/lista-espera`).flush(l);
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([]);
    await f.whenStable();
    f.detectChanges();
    return f;
  }

  it('mostra a fila com a preferência, as vagas e quem ligar', async () => {
    const f = await abrir(lista());
    const el: HTMLElement = f.nativeElement;
    expect(el.querySelector('tbody')?.textContent).toContain('seg, qua · manhã');
    expect(el.querySelector('tbody')?.textContent).toContain('qualquer Pediatria');
    expect(el.querySelector('.ligar')?.textContent).toContain('Ivo Neto');
    expect(el.querySelector('.vaga')?.textContent).toContain('qui 24/12 09:00');
  });

  it('avisa quando a lista está desligada', async () => {
    const f = await abrir(lista({ ativa: false, vagas: [] }));
    expect((f.nativeElement as HTMLElement).querySelector('.aviso-faixa')?.textContent).toContain('desligada');
  });

  it('inclui com os dias marcados e oferece a vaga a quem a recepção escolher', async () => {
    const f = await abrir(lista());
    const c = f.componentInstance;
    c.novo();
    c.escolherPaciente({ id: 12, nome: 'Bia Luz', telefone: '(84) 98888-1111', dataNascimento: null, ativo: true });
    c.campo('profissionalId', 3);
    c.alternarDia(5);
    c.campo('turno', 'tarde');
    c.salvar();
    const req = http.expectOne(r => r.method === 'POST' && r.url === `${API}/lista-espera`);
    expect(req.request.body).toEqual({ pacienteId: 12, profissionalId: 3, especialidadeId: null, dias: [5], turno: 'tarde', observacao: null });
    req.flush({});
    http.expectOne(`${API}/lista-espera`).flush(lista());

    c.escolher(7, '2');
    c.ofertar(c.lista()!.vagas[0]);
    const o = http.expectOne(`${API}/lista-espera/vagas/7/ofertar`);
    expect(o.request.body).toEqual({ entradaId: 2 });
    o.flush(lista().vagas[0]);
    http.expectOne(`${API}/lista-espera`).flush(lista());
  });

  it('vindo da conversa com ?paciente=, abre a inclusão com o paciente já escolhido', async () => {
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: convertToParamMap({ paciente: '31' }) } } }]
    });
    http = TestBed.inject(HttpTestingController);
    const f = TestBed.createComponent(ListaEsperaPagina);
    f.detectChanges();
    http.expectOne(`${API}/lista-espera`).flush(lista());
    http.expectOne(r => r.url === `${API}/profissionais`).flush([]);
    http.expectOne(r => r.url === `${API}/especialidades`).flush([]);
    http.expectOne(`${API}/pacientes/31`).flush({
      paciente: { id: 31, nome: 'Maria Souza', telefone: '(84) 98888-7777', email: null, dataNascimento: null, cpf: null,
        observacao: null, ativo: true, criadoEm: '2026-12-01T10:00' },
      consultas: [], conversas: null
    });
    await f.whenStable();
    f.detectChanges();
    expect(f.componentInstance.form()?.paciente?.nome).toBe('Maria Souza');
  });
});
