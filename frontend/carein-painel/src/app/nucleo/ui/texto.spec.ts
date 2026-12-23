import { avisoCpf, avisoDocumento, avisoTelefone, quandoBr } from './texto';

/** As frases junto do campo seguem a mesma regra do servidor (CPF/CNPJ com dígito verificador). */
describe('Dia e hora', () => {
  it('um formato só, com o ano apenas quando não é o atual', () => {
    expect(quandoBr('2026-12-24T10:30', 2026)).toBe('Qui, 24/12 às 10:30');
    expect(quandoBr('2027-01-04 08:00', 2026)).toBe('Seg, 04/01/2027 às 08:00');
    expect(quandoBr('2026-12-24', 2026)).toBe('Qui, 24/12');
  });
});

describe('Avisos de campo', () => {
  it('CPF: vazio e válido não avisam; tamanho e dígito errados avisam', () => {
    expect(avisoCpf('')).toBe('');
    expect(avisoCpf('529.982.247-25')).toBe('');
    expect(avisoCpf('529.982.247-26')).toContain('CPF inválido');
    expect(avisoCpf('5299822')).toContain('11 números');
    expect(avisoCpf('111.111.111-11')).toContain('CPF inválido');
  });
  it('CPF ou CNPJ de quem paga', () => {
    expect(avisoDocumento('11.222.333/0001-81')).toBe('');
    expect(avisoDocumento('11.222.333/0001-82')).toContain('CNPJ inválido');
    expect(avisoDocumento('529.982.247-25')).toBe('');
    expect(avisoDocumento('123')).toContain('CPF (11 números) ou o CNPJ (14 números)');
  });
  it('telefone continua pedindo DDD', () => {
    expect(avisoTelefone('(84) 98888-7777')).toBe('');
    expect(avisoTelefone('98888-7777')).toContain('DDD');
  });
});
