/** Configuração de PRODUÇÃO (é o arquivo padrão). O build de desenvolvimento troca este arquivo
 *  pelo environment.development.ts (fileReplacements no angular.json).
 *
 *  Caminho RELATIVO por ora: o endereço de produção do CareIn ainda não existe (bloco 6 sobe a
 *  infraestrutura). Com painel e API no mesmo domínio, `/api` basta; se o painel for para uma CDN,
 *  isto vira a URL absoluta da API e a origem do painel entra em `Cors:Origens`. */
export const environment = {
  producao: true,
  apiBase: '/api'
};
