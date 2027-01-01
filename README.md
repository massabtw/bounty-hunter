# BountyHunter — Radar de Freelas & Garimpo Local (.NET 10 LTS)

Sistema backend autônomo em **C# (.NET 10)** desenhado para **conversão comercial** em modo estritamente *Human-in-the-Loop* (o bot **nunca** envia mensagens diretamente a terceiros).

## Arquitetura
Clean Architecture enxuta em 4 projetos + suíte xUnit:
- `src/BountyHunter.Domain` — Entidades (`Lead`, `SiteAuditResult`, `LeadStats`), enums e interfaces.
- `src/BountyHunter.Application` — Opções, DTOs, filtros determinísticos (`RedditPostFilter`, `PhoneNumberNormalizer`) e casos de uso (`ProcessRedditFeedsUseCase`, `HuntLocalBusinessesUseCase`, `RegeneratePitchUseCase`, `ProcessFollowUpsUseCase`).
- `src/BountyHunter.Infrastructure` — PostgreSQL (Dapper + Npgsql + migrations automáticas), Groq (JSON mode + retry 429), Reddit RSS, Serper.dev Places API, auditoria HTTP/PageSpeed opcional e Telegram Bot.
- `src/BountyHunter.Host` — Minimal API (`/health`) + `BackgroundService` workers (`TelegramBotBackgroundService`, `RedditPollingWorker`, `FollowUpReminderWorker`).
- `tests/BountyHunter.Tests` — Testes unitários cobrindo filtros, auditoria, Groq, normalização, formatação Telegram e casos de uso.

---

## Como configurar as chaves gratuitas (custo R$ 0/mês)

1. **PostgreSQL (Neon ou Supabase)**
   - Crie um banco gratuito no [Neon](https://neon.tech) ou [Supabase](https://supabase.com).
   - Copie a connection string (`postgres://...` ou `Host=...;Database=...`) para `DATABASE_URL`. O `ConnectionStringNormalizer` aceita ambos os formatos.
   - As tabelas e índices são criados automaticamente no startup pelo `DatabaseInitializer`.

2. **Groq API (Triagem & Rascunhos)**
   - Crie uma conta gratuita em [console.groq.com](https://console.groq.com) e gere uma API key.
   - Preencha `GROQ_API_KEY` (modelo padrão: `llama-3.3-70b-versatile`).

3. **Telegram Bot**
   - Fale com [@BotFather](https://t.me/BotFather) → `/newbot` → copie o token para `TELEGRAM_BOT_TOKEN`.
   - Descubra seu Chat ID (ex: `@userinfobot` ou ID de um supergrupo privado com tópicos habilitados) e preencha `TELEGRAM_ALLOWED_CHAT_ID`.
   - Opcional: para separar em tópicos num supergrupo privado, preencha `TELEGRAM_TOPIC_HOT_ID` e `TELEGRAM_TOPIC_LOCAL_ID` com os IDs das threads.

4. **Serper.dev (`Places API`) & PageSpeed opcional**
   - Crie uma conta gratuita em [serper.dev](https://serper.dev) (2.500 buscas gratuitas sem cartão de crédito) e copie a chave para `SERPER_API_KEY`.
   - `PAGESPEED_API_KEY` é opcional: quando vazia, o `SiteAuditorService` pula a chamada ao PageSpeed (evitando rate-limit anônimo) e executa normalmente as auditorias nativas (`NoWebsite`, `SocialMediaOnly`, `BrokenHttp`, `NoHttps`, `NoViewport`).

5. **Proteção de cota gratuita do Neon (Sleep Protection)**
   - No startup, o `InMemoryLeadStateCache` carrega os `external_id` existentes e a próxima data `NextFollowUpDueAt`.
   - O `RedditPollingWorker` filtra e deduplica 100% em memória antes de abrir conexão com o Neon ou chamar a Groq.
   - O `FollowUpReminderWorker` só consulta o banco quando `NextFollowUpDueAt <= Agora`.

---

## Como rodar localmente

```powershell
Copy-Item .env.example .env
# Preencha as chaves no .env

dotnet run --project src/BountyHunter.Host
```

Endpoint de saúde: `http://localhost:8080/health` (ou porta exibida pelo Kestrel).

## Como rodar com Docker

```powershell
docker build -t bountyhunter:local .
docker run -d --name bountyhunter --env-file .env -p 8080:8080 bountyhunter:local
```

---

## Comandos do Telegram

- `/start` ou `/help` — Exibe ajuda, status dos workers e limiares ativos.
- `/garimpar <nicho> | <bairro ou cidade>` — Dispara busca na Serper.dev Places + auditoria automática (ex.: `/garimpar clinica odontologica | batel curitiba`).
- `/stats` — Funil rápido (Encontrados 7d, Abordados, Follow-ups pendentes, Fechados e Perdidos).

### Botões Inline
- **No card do lead:** `✅ Abordado` (agenda follow-up em 48h), `🔄 Novo Pitch`, `🗑️ Ignorar`.
- **No lembrete de 48h:** `💰 Fechado`, `⏳ Lembrar em +3 dias`, `❌ Perdido`.

---

## Calibrando sua oferta comercial

Você pode ajustar os argumentos de venda da Groq sem recompilar usando a variável `OFFER_CONTEXT` no `.env`, por exemplo:

```env
OFFER_CONTEXT="Vendo Landing Pages rápidas com botão WhatsApp (R$ 1.200 a R$ 2.500) entregues em 7 dias, com foco em conversão mobile."
```

---

## Testes

```powershell
dotnet test BountyHunter.sln -c Release
```
