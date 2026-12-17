# CareIn

SaaS anti-falta para clínica particular pequena. Plano em `carein-plano-construcao.md`; fase atual
em `carein-fase0-checklist.md`. As decisões de construção são do Muse; aqui se implementa.

## Regras que valem em todo código

- **Isolamento entre clínicas.** Toda entidade de tenant implementa `IPertenceAClinica`. O
  `CareInDbContext` aplica o filtro global e a guarda de escrita por convenção. Fora de requisição
  autenticada (login, webhook, job) a clínica vale 0 e o filtro devolve vazio: use
  `IgnoreQueryFilters()` **mais** `Where` explícito por clínica, ou `ContextoDeFundo.Assumir`.
- **Tabela filha aponta para `(id, clinica_id)`** do pai (chave alternativa), para o banco recusar
  referência cruzada entre clínicas.
- **Regra de negócio no backend.** O front só renderiza o que a API manda.
- **DTO por endpoint**; entidade nunca sai pela API. Sem repositório genérico: EF direto nos serviços.
- **Nomes em português** no domínio. Enum como texto minúsculo no banco, com CHECK. Horário em UTC
  no banco e convertido pelo fuso da clínica (`HorarioDaClinica`).
- **Toda rota exige login** (FallbackPolicy). Rota `[AllowAnonymous]` precisa de `[EnableRateLimiting]`.
- **Recusa esperada** = `RegraDeNegocioException` / `NaoEncontradoException`; sai como `{ "erro": "..." }`.
  Id de outra clínica = 404, igual a inexistente.
- **Testes contra Postgres real**, nunca in-memory. Schema só por migration.
- Nada do Nexora é referenciado nem compartilhado (banco, segredos, instâncias).
