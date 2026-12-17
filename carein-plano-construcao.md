# CareIn — plano de construção (C#)

Data: 2026-12-16
Produto: CareIn, SaaS anti-falta para clínica particular pequena (1–5 profissionais, sem convênio no início).
Endereço: `carein.softioconsultoria.com.br` (portal: `/agendar/<slug-da-clinica>`).
Base: código e modelo de WhatsApp do Nexora copiados/adaptados (ver mapa de reaproveitamento), regras clínicas do Salutem atual como referência. Nada de referenciar o Nexora nem compartilhar banco.

## Princípios

1. Piloto antes de paridade: nenhuma funcionalidade entra só porque o Salutem Node tinha.
2. Isolamento entre clínicas desde o primeiro commit, com teste automatizado.
3. WhatsApp canal duplo igual ao Nexora: cada número escolhe QR (Evolution) ou oficial (Meta) ao conectar e nunca troca.
4. LGPD mínima antes da primeira clínica real, não depois.
5. Medir falta antes/depois no piloto — é a prova de venda.

## Stack

- Backend: ASP.NET Core .NET 10, monólito modular Api/Core/Infra (padrão Nexora).
- Banco: PostgreSQL + EF Core, filtro global por clínica; avaliar RLS como segunda camada.
- Tempo real: SignalR (recepção, check-in, painel de TV).
- Jobs: fila em segundo plano do Nexora adaptada (lembretes com retry e envio único).
- WhatsApp: Evolution API em container separado + Meta Cloud API direta, atrás de `IClienteWhatsApp`.
- Frontend: casca Angular 20 do Nexora (auth, conexão WhatsApp, templates); telas clínicas novas.
- Deploy: Docker/compose e backup a partir do `deploy/` do Nexora, segredos próprios.

## Padrões de arquitetura e desenvolvimento

Diretriz do Sidinaldo (2026-12-16): construir com padrões de arquitetura e desenvolvimento — sem cerimônia que atrase o piloto.

### Arquitetura
- **Monólito modular**: um deploy só, módulos por domínio (Clínica, Agenda, Pacientes, Prontuário, WhatsApp, Planos, Recepção) com fronteira clara; microserviço só se um módulo provar necessidade.
- **Camadas Api/Core/Infra** (padrão Nexora): Core sem dependência de framework nem de banco; Infra implementa Core; Api só expõe HTTP/SignalR e compõe tudo (composition root no `Program.cs`).
- **Ports & adapters nas bordas**: WhatsApp atrás de `IClienteWhatsApp`, e-mail, armazenamento e cobrança atrás de interfaces próprias. Trocar Evolution, provedor de e-mail ou gateway de pagamento não toca regra clínica.
- **Domínio rico onde importa**: agenda/slots/reserva com regras na entidade/serviço de domínio (não em controller); CRUD simples continua simples, sem DDD de fachada.
- **Multi-tenant por desenho**: `ClinicaId` em toda entidade de tenant, filtro global no EF, contexto vindo dos claims; webhook/job resolve a clínica explicitamente. RLS no Postgres como segunda camada quando o piloto validar.
- **Outbox transacional** para lembretes e mensagens: grava junto com a mudança de estado, envia depois com retry e envio único. Nada de "salvou mas não avisou".
- **Idempotência** em webhook (Evolution/Meta) e em reserva pública: mesmo evento duas vezes, um efeito só.
- **Eventos de domínio internos** para efeitos colaterais (consulta cancelada → oferece vaga à lista de espera), sem fila externa no início.

### Desenvolvimento
- **Contrato primeiro**: DTO de entrada/saída por endpoint, validação na borda, erro de negócio padronizado (padrão `FiltroRegraDeNegocio` do Nexora). Entidade nunca vaza para a API.
- **Sem repositório genérico**: EF Core direto nos serviços de aplicação, com consultas nomeadas por caso de uso; repositório só onde houver regra de acesso repetida.
- **Migrações versionadas** e reversíveis; seed só de desenvolvimento, nunca de demonstração em produção.
- **Testes em três níveis**: unidade para regra (slots, janela de 24h, telefone), integração para isolamento entre clínicas, reserva concorrente e webhooks, e um teste ponta a ponta do ciclo marcar → confirmar → check-in. Suíte verde é critério de merge.
- **Segurança por padrão**: segredo fora do código e cifrado no banco quando é da clínica, download de documento sempre autenticado, trilha de acesso ao prontuário, rate limit em endpoint público, LGPD mínima como requisito de fase.
- **Observabilidade**: log estruturado com clínica/usuário, health check, métrica de lembrete enviado/falho. Se a clínica ligar, dá para responder o que aconteceu.
- **Convenções do Nexora mantidas**: nomes em português no domínio, enum como texto minúsculo no banco, horário sempre com fuso da clínica, telefone canonicalizado num lugar só.
- **Anti-padrões proibidos**: serviço gigante acumulando regra (o erro dos arquivos de 60–140 KB), lógica em controller, `IgnoreQueryFilters` sem `Where` por clínica, copiar código do Nexora sem ler, funcionalidade fora do escopo do piloto.

## Fases

### Fase 0 — Esqueleto seguro (semana 1)
- Solution CareIn.Api/Core/Infra, Postgres, migrations.
- Contexto de clínica + `HasQueryFilter`, auth JWT, papéis (dono/admin, médico, recepcionista), rate limiting.
- Testes de isolamento: clínica A não lê nem escreve dado da clínica B, inclusive via ID direto.
- Deploy mínimo com backup verificado.
- Pronto quando: dois tenants de teste isolados e suíte verde.

### Fase 1 — Canal WhatsApp (semanas 1–2)
- Copiar núcleo do Nexora: interface, roteador, clientes Evolution e Cloud API, webhooks, janela de 24h, templates, coexistência, cifra de segredos, canonicalização de telefone, com testes.
- Adaptar onboarding de número (ServicoConexoes com cirurgia): conectar por QR e por Meta, reconectar, remover.
- Evolution própria do CareIn, rede privada, webhook com segredo, retenção curta de mídia.
- Decisão pendente: app da Meta próprio do CareIn para embedded signup (revisão da Meta leva tempo — começar cedo) ou modo avançado no piloto.
- Pronto quando: número de teste envia e recebe pelos dois canais e a resposta cai na conversa certa.

### Fase 2 — Núcleo clínico (semanas 2–4)
- Clínica, usuários/convites, profissionais, especialidades.
- Grade semanal, bloqueios, tipos de consulta com duração, motor de slots.
- Reserva transacional anti-duplo-agendamento (constraint no banco + transação), cancelar, remarcar, retorno.
- Pacientes (a partir de Contato, com campos clínicos separados e acesso restrito).
- Agenda visual da recepção.
- Pronto quando: recepcionista monta a semana, marca, remarca e cancela sem conflito de horário, com teste de concorrência.

### Fase 3 — Portal e confirmação (semanas 4–5)
- Portal público `/agendar/<slug>`: especialidade → profissional → horário → dados, com rate-limit e sem expor paciente.
- Lembretes D-1 e H-2 com outbox, retry longo e envio único; no canal oficial, template de utilidade aprovado (nome, clínica, profissional, data, hora — sem diagnóstico nem motivo).
- Paciente confirma, cancela ou remarca respondendo no WhatsApp; agenda atualiza sozinha.
- Lista de espera: vaga liberada é oferecida ao próximo, com prazo de resposta.
- Pronto quando: consulta marcada no portal se confirma sozinha e a vaga de cancelamento é reaproveitada em teste ponta a ponta.

### Fase 4 — Recepção e prontuário simples (semanas 5–6)
- Check-in e painel de TV com token próprio, sem nome completo exposto.
- Prontuário simples: anamnese e evolução cifradas, trilha de acesso, retenção de 20 anos, exportação. Sem IA nesta fase.
- LGPD mínima: termos, privacidade, consentimento/opt-out, contrato operador/controlador.
- Planos e cobrança pelo mecanismo do Nexora (catálogo novo; WhatsApp oficial como recurso de plano). Preço de piloto a testar: R$ 149–249 por clínica/mês, após medir custo de mensagem.
- Pronto quando: clínica fictícia completa o ciclo marcar → confirmar → check-in → atender → retorno.

### Fase 5 — Piloto (semanas 6–8)
- 1–3 clínicas particulares de Natal, implantação presencial.
- Medir: taxa de falta antes/depois, confirmações, vagas reaproveitadas, tempo de recepção.
- Suporte direto e correção rápida; nenhuma funcionalidade nova sem dor repetida no piloto.
- Pronto quando: número de falta do piloto conhecido e decisão de abrir venda ou ajustar.

Estimativa total: 5–8 semanas em tempo integral até o piloto, coerente com a avaliação de 2026-12-16. Fundação e WhatsApp são dias de adaptação; o trabalho real é o núcleo clínico novo.

## Fora da primeira versão

Campanhas, tickets genéricos, chatbot com IA (começar com fluxo determinístico), anamnese com IA, financeiro completo, TISS/convênio, teleconsulta, importação em massa, API pública. Entram só com demanda do piloto pagante.

## Riscos e cuidados

- Serviço gigante do Nexora copiado sem ler importa regra de CRM: extrair, não transplantar.
- Fora de requisição autenticada (webhook, job) o tenant vale 0 e o filtro devolve vazio em silêncio: usar `IgnoreQueryFilters()` + `Where` por clínica nesses pontos.
- Canal QR continua não oficial (risco de banimento): oferecer oficial com coexistência como caminho recomendado para a recepção.
- Segredos, chaves e instâncias Evolution são do CareIn; nada reaproveitado do Nexora.
- Nome: CareIn escolhido em 2026-12-16; INPI viável nas classes 9/42 na triagem, mas registro, domínio defensivo e Instagram ainda pendentes de aprovação.

## Decisões pendentes do Sidinaldo

1. App da Meta próprio do CareIn já, ou piloto só com QR + modo avançado?
2. Prontuário simples na Fase 4 ou só depois do piloto?
3. Preço do piloto e se cobra dos pilotos ou troca por depoimento/medida.
4. Registrar domínio/Instagram/INPI agora ou após o piloto validar.
