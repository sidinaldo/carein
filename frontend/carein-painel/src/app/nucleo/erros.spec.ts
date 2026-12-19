import { erroAo } from './erros';

describe('erroAo', () => {
  it('usa a frase do servidor quando ela vem', () => {
    expect(erroAo({ status: 403, error: { erro: 'O WhatsApp oficial é liberado pela equipe do CareIn.' } }, 'criar o número'))
      .toBe('O WhatsApp oficial é liberado pela equipe do CareIn.');
  });

  it('sem frase, diz o que falhou', () => {
    expect(erroAo({ status: 0 }, 'criar o número')).toContain('o servidor do CareIn não respondeu');
    expect(erroAo({ status: 0 }, 'criar o número')).not.toContain('internet');
    expect(erroAo({ status: 403 }, 'criar o número')).toBe('Você não tem permissão para criar o número.');
  });
});
