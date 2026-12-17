# CareIn — Fase 0 pronta para começar (esqueleto seguro)

Preparado a partir do plano em `~/workspace/your_files/carein-plano-construcao.md`
e do mapa `~/workspace/your_files/salutem-mapa-reaproveitamento-nexora.md`.
Objetivo da fase: dois tenants de teste isolados, auth funcionando e suíte verde —
nada de regra clínica ainda.

## Ordem de construção

1. **Solution nova** `CareIn.Api / CareIn.Core / CareIn.Infra` (.NET 10), sem
   referenciar o Nexora. Copiar só a estrutura e os `.csproj` como modelo.
2. **Postgres + EF Core**: `CareInDbContext` próprio e enxuto (o do Nexora, ~249 KB,
   serve só de padrão — não transplantar). Migrations versionadas desde o início.
3. **Contexto de clínica**: `IContextoEmpresa` adaptado → `IContextoClinica`
   (lê `ClinicaId` dos claims), `HasQueryFilter` em toda entidade de tenant.
   Regra de bolso do Nexora: fora de requisição autenticada (webhook/job) o tenant
   vale 0 e o filtro devolve vazio em silêncio — nesses pontos, `IgnoreQueryFilters()`
   **mais** `Where` explícito por clínica.
4. **Entidades mínimas da fase**: `Clinica`, `Usuario` (papéis: dono/admin, médico,
   recepcionista), `Sessao`/refresh se o padrão do Nexora for mantido.
5. **Auth**: JWT + hash de senha/política de login copiados do Nexora
   (`CifraSegredos` para segredos em repouso — chave nova, do CareIn, nunca a do Nexora),
   rate limiting, `FiltroRegraDeNegocio` para erro padronizado.
6. **Fila em segundo plano** adaptada do Nexora (vai sustentar os lembretes na Fase 3)
   + health check.
7. **Auditoria/trilha**: tabela de eventos de acesso (clínica, usuário, ação, quando) —
   desde já, porque prontuário na Fase 4 depende disso.
8. **Deploy mínimo**: Docker/compose a partir do `deploy/` do Nexora, **sem copiar
   segredos**; backup verificado uma vez (restaurar num banco vazio e conferir).

## Testes que nascem com a fase (critério de merge)

- Clínica A não lê dado da clínica B — nem por listagem, nem por ID direto (IDOR).
- Usuário sem clínica no token não enxerga nada (filtro devolve vazio, sem erro silencioso em produção: logar o caso).
- Login com senha errada conta contra o rate limit; login correto emite claims com `ClinicaId` e papel.
- Um teste de integração sobe o contexto de duas clínicas no mesmo `DbContext` e prova o isolamento.

## Padrões já valendo nesta fase

- Monólito modular, Core sem framework; DTO por endpoint, entidade nunca vaza para a API.
- Sem repositório genérico: EF direto nos serviços de aplicação.
- Nomes em português no domínio, enum como texto minúsculo no banco, horário sempre com fuso da clínica.

## Sai pronto quando

- [ ] Dois tenants de teste isolados provados em teste automatizado
- [ ] Login/JWT/rate-limit funcionando
- [ ] Deploy sobe do zero e backup restaura
- [ ] Suíte verde

## Decisão que destrava a Fase 1 (não a Fase 0)

App da Meta próprio do CareIn para o embedded signup: a revisão da Meta leva tempo,
então se o botão "Conectar com a Meta" precisar estar no piloto, o cadastro do app
começa em paralelo já na semana 1 — não bloqueia a Fase 0.
