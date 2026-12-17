// Karma do painel: Chrome sem tela. Em CI (e no contêiner) o Chrome roda sem sandbox.
// `CHROME_BIN` aponta o Chromium quando não há Chrome instalado.
const JANELA = '--window-size=1440,960';
const CI = ['--no-sandbox', '--disable-gpu', '--disable-dev-shm-usage'];

module.exports = function (config) {
  config.set({
    frameworks: ['jasmine'],
    plugins: [
      require('karma-jasmine'),
      require('karma-chrome-launcher'),
      require('karma-jasmine-html-reporter')
    ],
    reporters: ['progress'],
    browsers: ['ChromeHeadlessDesktop'],
    customLaunchers: {
      ChromeHeadlessDesktop: { base: 'ChromeHeadless', flags: [JANELA] },
      ChromeHeadlessCI: { base: 'ChromeHeadless', flags: [JANELA, ...CI] }
    }
  });
};
