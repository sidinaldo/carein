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

## Dados de teste (clínica de demonstração)

Cria uma clínica cheia para testar as telas, no banco de DEV (recusa banco chamado `carein` ou com
`prod` no nome, e nunca apaga nada; se o endereço já existe, recusa e pede outro `--slug`):

```bash
dotnet run --project tools/CareIn.DadosDeTeste -- --conexao "Host=localhost;Database=carein_dev;Username=postgres;Password=SUA_SENHA"
# ou com CAREIN_CONN definida. Opções: --slug, --senha, --dias-passados, --dias-futuros, --semente, --ajuda
```

O que entra: equipe com login (dono, 2 recepcionistas, 3 médicos e um convite pendente; senha
`demo-carein-123`, e-mails `*@clinicademo.local`), 5 especialidades, 4 profissionais com grade,
tipos de consulta, feriados nacionais do ano e do próximo, bloqueios (reunião semanal, férias,
dedetização), uma exceção de grade, 46 pacientes, ~30 dias de histórico (atendidas, faltas,
cancelamentos, confirmações pelo WhatsApp, retornos indicados), a agenda de hoje com sala de espera e
atraso, ~3 semanas à frente (confirmadas, canceladas, remarcadas) e a lista de espera. O passado é
gravado direto pelo EF (a regra não marca no passado); o resto passa pelos serviços de verdade.
Para encher uma clínica que já existe (sem apagar nem mudar o que ela tem), use
`--clinica-do-usuario <email do dono>`: acrescenta especialidades, tipos e profissionais que faltam
(até o limite do plano), grade só para quem não tem, pacientes, agenda sem sobrepor consultas e lista de espera.
Conversas de WhatsApp fictícias: `--conversas 1000` (com `--clinica-do-usuario <email> --so-conversas`, só elas).
São só gravadas, como se já tivessem acontecido (nada é enviado), no primeiro número cadastrado da
clínica, com telefones `(84) 9000x-xxxx`, que não existem; metade vira paciente sem consulta.
Ficam de fora: lembretes enviados e prontuário.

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
