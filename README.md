# CareIn

API .NET 10 (monólito modular) + PostgreSQL. Fase 0: esqueleto seguro — clínicas isoladas,
login/JWT/papéis, rate limit, trilha de acesso, fila em segundo plano, health check, deploy com
backup que restaura.

```
src/CareIn.Core    domínio, contratos e regra (sem framework)
src/CareIn.Infra   EF Core/Postgres, migrations, serviços
src/CareIn.Api     ASP.NET Core: auth, rotas, rate limit, erro padronizado
tests/CareIn.Tests xUnit contra Postgres real (isolamento, IDOR, login, rate limit)
deploy/            Docker Compose de produção, backup e scripts
```

## Rodar em dev

Pré-requisitos: .NET SDK 10, PostgreSQL 16+ local.

```bash
dotnet tool restore

# Segredos de dev (ficam fora do git)
dotnet user-secrets set "ConnectionStrings:CareIn" "Host=localhost;Database=carein_dev;Username=postgres;Password=SUA_SENHA" --project src/CareIn.Api
dotnet user-secrets set "Jwt:Chave" "$(openssl rand -hex 32)" --project src/CareIn.Api
dotnet user-secrets set "Segredos:ChaveCifra" "$(openssl rand -base64 32)" --project src/CareIn.Api
dotnet user-secrets set "Cadastro:ChaveAdministracao" "uma-chave-local" --project src/CareIn.Api

# Banco
set CAREIN_CONN=Host=localhost;Database=carein_dev;Username=postgres;Password=SUA_SENHA   # PowerShell: $env:CAREIN_CONN="..."
dotnet ef database update --project src/CareIn.Infra --startup-project src/CareIn.Infra

dotnet run --project src/CareIn.Api          # http://localhost:5080
```

`src/CareIn.Api/CareIn.Api.http` tem os pedidos de exemplo (criar clínica, login, equipe).

## Testes

```bash
# Usa o banco carein_teste (é APAGADO e recriado a cada execução).
# Padrão: Host=localhost;Username=postgres;Password=postgres. Para mudar:
set CAREIN_TESTE_CONN=Host=localhost;Port=5432;Database=carein_teste;Username=postgres;Password=SUA_SENHA
dotnet test
```

## Rotas da Fase 0

| rota | quem |
|---|---|
| `POST /api/auth/login` | anônimo, 5/min por IP |
| `GET /api/auth/eu` | logado |
| `GET /api/equipe`, `GET /api/equipe/{id}` | logado (só a própria clínica) |
| `POST /api/equipe`, `PUT /api/equipe/{id}/papel` | dono |
| `GET /api/trilha` | dono |
| `POST /api/admin/clinicas` | chave `X-Chave-Admin`, 3/h por IP |
| `GET /health` | anônimo |

## Migration nova

```bash
dotnet ef migrations add NomeDaMudanca --project src/CareIn.Infra --startup-project src/CareIn.Infra --output-dir Persistencia/Migrations
```

Deploy: ver `deploy/README.md`.
