/** Configuração de DESENVOLVIMENTO. A porta tem que bater com o launchSettings.json da API
 *  (perfil "http": http://localhost:5080). A origem http://localhost:4200 já está em
 *  `Cors:Origens` no appsettings da API. */
export const environment = {
  producao: false,
  apiBase: 'http://localhost:5080/api'
};
