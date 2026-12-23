/** As medidas únicas de campo, título e modal vêm do styles.css: nenhuma tela define as suas. */
describe('Medidas únicas', () => {
  let host: HTMLElement;
  beforeEach(() => { host = document.createElement('div'); document.body.appendChild(host); });
  afterEach(() => host.remove());

  const estilo = (html: string, seletor: string) => {
    host.innerHTML = html;
    return getComputedStyle(host.querySelector(seletor)!);
  };

  it('campo de uma linha tem 44px, e a caixa de marcar não estica', () => {
    for (const campo of ['<input>', '<input type="search">', '<input type="email">', '<select></select>']) {
      expect(estilo(campo, 'input, select').minHeight).withContext(campo).toBe('44px');
    }
    expect(estilo('<input type="checkbox">', 'input').minHeight).not.toBe('44px');
    expect(estilo('<input type="file" class="so-leitor">', 'input').minHeight).toBe('0px');
  });

  it('título de card tem 16px, seja h2 ou texto forte', () => {
    expect(estilo('<div class="cartao-topo"><h2>Título</h2></div>', 'h2').fontSize).toBe('16px');
    expect(estilo('<div class="cartao-topo"><strong>Título</strong></div>', 'strong').fontSize).toBe('16px');
  });

  it('título de aviso e de painel tem 20px', () => {
    expect(estilo('<div class="dialogo"><h2>Título</h2></div>', 'h2').fontSize).toBe('20px');
    expect(estilo('<div class="painel-lateral-topo"><h2>Título</h2></div>', 'h2').fontSize).toBe('20px');
  });
});
