# SPEC.md — BountyHunter (Radar de Freelas & Garimpo Local em C#)

## 1. Visão Geral do Projeto
Construir um sistema backend autônomo em **C# (.NET 10 LTS)** que monitora oportunidades de trabalho freelancer em tempo real (**Demanda Quente**) e prospecta negócios locais com falhas digitais sob demanda (**Garimpo Local**), filtrando e pontuando cada lead com IA (Groq) e despachando alertas acionáveis com rascunhos de abordagem via **Telegram Bot**.

> Nota: Originalmente rascunhado em .NET 9; ajustado para **.NET 10 LTS (`net10.0`)** conforme runtime disponível localmente e imagem `10.0-alpine`.

### Regra Inegociável de Segurança e Operação
- O sistema **NUNCA** envia mensagens, e-mails ou propostas automaticamente para terceiros.
- O fluxo é estritamente *Human-in-the-Loop*: o bot coleta, audita, pontua, escreve o rascunho e notifica o operador no Telegram com o link direto (Reddit ou `wa.me`).

---

## 2. Stack Tecnológica Obrigatória
- **Runtime:** .NET 10 LTS (`Microsoft.NET.Sdk.Web` — Minimal API para `/health` + `BackgroundService` para workers).
- **Arquitetura:** Clean Architecture enxuta em 4 projetos (`Domain`, `Application`, `Infrastructure`, `Host`).
- **Banco de Dados:** PostgreSQL com acesso via **Dapper** + **Npgsql** (sem Entity Framework).
- **Migrations:** Scripts SQL idempotentes (`CREATE TABLE IF NOT EXISTS`) executados automaticamente no startup via serviço `DatabaseInitializer`.
- **LLM / Triagem:** API da **Groq** (compatível com OpenAI `/openai/v1/chat/completions`, modelo configurável via env, padrão `llama-3.3-70b-versatile`) com `response_format: { "type": "json_object" }`.
- **Interface de Controle:** `Telegram.Bot` (Long Polling em `BackgroundService`).
- **Coleta Reddit:** `System.ServiceModel.Syndication` + `IHttpClientFactory` (consumindo feeds `.rss` públicos com `User-Agent` customizado).
- **Coleta Local:** Google Places API (New) (`POST https://places.googleapis.com/v1/places:searchText`) + Google PageSpeed Insights API (gratuita) + auditoria HTTP nativa.

---

## 3. Estrutura de Pastas e Solution

```text
BountyHunter.sln
├── src/
│   ├── BountyHunter.Domain/
│   │   ├── Entities/
│   │   │   ├── Lead.cs
│   │   │   ├── LeadStats.cs
│   │   │   ├── AiTriageResult.cs
│   │   │   ├── LocalBusinessCandidate.cs
│   │   │   └── SiteAuditResult.cs
│   │   ├── Enums/
│   │   │   ├── LeadSource.cs          # RedditRss, GooglePlaces
│   │   │   ├── LeadStatus.cs          # New, Contacted, FollowUpSent, Won, Ignored, Lost
│   │   │   └── SiteHealthIssue.cs     # NoWebsite, SocialMediaOnly, BrokenHttp, NoHttps, SlowMobile, NoViewport, Healthy
│   │   └── Interfaces/
│   │       ├── ILeadRepository.cs
│   │       ├── IAiTriageService.cs
│   │       ├── ISiteAuditorService.cs
│   │       ├── IGooglePlacesService.cs
│   │       └── INotifierService.cs
│   ├── BountyHunter.Application/
│   │   ├── DTOs/
│   │   │   ├── RawRedditPost.cs
│   │   │   ├── RawLocalBusiness.cs
│   │   │   ├── AiTriageResponse.cs
│   │   │   └── HuntSummary.cs
│   │   ├── Interfaces/
│   │   │   └── IRedditRssCollector.cs
│   │   ├── Options/
│   │   │   └── BountyHunterOptions.cs
│   │   ├── Services/
│   │   │   ├── RedditPostFilter.cs
│   │   │   └── PhoneNumberNormalizer.cs
│   │   └── UseCases/
│   │       ├── ProcessRedditFeedsUseCase.cs
│   │       ├── HuntLocalBusinessesUseCase.cs
│   │       ├── RegeneratePitchUseCase.cs
│   │       └── ProcessFollowUpsUseCase.cs
│   ├── BountyHunter.Infrastructure/
│   │   ├── Persistence/
│   │   │   ├── ConnectionStringNormalizer.cs
│   │   │   ├── DatabaseInitializer.cs
│   │   │   └── LeadRepository.cs
│   │   ├── External/
│   │   │   ├── RedditRssCollector.cs
│   │   │   ├── GooglePlacesClient.cs
│   │   │   ├── SiteAuditorService.cs
│   │   │   └── GroqTriageService.cs
│   │   └── Telegram/
│   │       ├── TelegramCardFormatter.cs
│   │       ├── TelegramNotifierService.cs
│   │       └── TelegramBotBackgroundService.cs
│   └── BountyHunter.Host/
│       ├── Configuration/
│       │   └── DotEnvLoader.cs
│       ├── Workers/
│       │   ├── RedditPollingWorker.cs
│       │   └── FollowUpReminderWorker.cs
│       ├── Program.cs
│       └── appsettings.json
├── tests/
│   └── BountyHunter.Tests/
├── .env.example
├── Dockerfile
└── README.md
```

---

## 4. Schema do Banco de Dados (PostgreSQL)

```sql
CREATE TABLE IF NOT EXISTS leads (
    id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    external_id         VARCHAR(255) NOT NULL UNIQUE, -- Reddit Post ID ou Google Place ID
    source              VARCHAR(32) NOT NULL,         -- 'RedditRss' | 'GooglePlaces'
    status              VARCHAR(32) NOT NULL DEFAULT 'New',
    title               VARCHAR(300) NOT NULL,
    url                 TEXT,                         -- Link do post ou Google Maps URI
    contact_info        TEXT,                         -- Telefone/WhatsApp formatado (E.164) ou autor Reddit
    raw_content         TEXT,                         -- Corpo do post ou JSON resumido do local + auditoria
    ai_score            INT NOT NULL DEFAULT 0,       -- 0 a 100
    summary_pt          TEXT,
    pitch_draft         TEXT,
    follow_up_draft     TEXT,
    telegram_message_id BIGINT,
    created_at          TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    contacted_at        TIMESTAMPTZ,
    follow_up_due_at    TIMESTAMPTZ
);

CREATE INDEX IF NOT EXISTS idx_leads_external_id ON leads(external_id);
CREATE INDEX IF NOT EXISTS idx_leads_followup ON leads(status, follow_up_due_at)
    WHERE status = 'Contacted' AND follow_up_due_at IS NOT NULL;
```

---

## 5. Regras de Negócio & Motor de Conversão

### 5.1. Módulo A — Demanda Quente (Reddit RSS Worker)
- **Intervalo:** A cada 5 minutos (configurável via `REDDIT_POLL_INTERVAL_MINUTES`).
- **Fontes padrão (configuráveis via `REDDIT_FEEDS`):**
  - `https://www.reddit.com/r/forhire/new/.rss`
  - `https://www.reddit.com/r/freelance_forhire/new/.rss`
  - `https://www.reddit.com/r/HIRING/new/.rss`
- **Pré-filtro determinístico (antes de gastar token na IA):**
  1. Ignorar se `external_id` já existir na tabela `leads`.
  2. Aceitar APENAS posts cujo título contenha `[Hiring]` (case-insensitive) e NÃO contenha `[For Hire]`.
  3. Ignorar posts com mais de 4 horas de publicação.
  4. Descartar imediatamente se o título contiver palavras-chave fora do escopo (`video editor`, `thumbnail`, `onlyfans`, `chatter`, `voice actor`, `tiktok`, `ugc`, `logo design`).
  5. Priorizar posts contendo sinais de software/automação (`developer`, `backend`, `frontend`, `api`, `bot`, `automation`, `scraper`, `website`, `landing page`, `nextjs`, `c#`, `.net`, `postgres`, `saas`, `mvp`, `telegram`, `discord`, `ai`).
- **Corte de Qualidade:** Salvar o lead no banco (para evitar reprocessamento), mas **só enviar alerta no Telegram se `ai_score >= MIN_ALERT_SCORE` (padrão 70) e `is_scam_or_lowball == false`**.

### 5.2. Módulo B — Garimpo Local (Google Places + Auditoria)
- **Gatilho:** Comando manual no Telegram: `/garimpar <nicho> | <bairro ou cidade>`.
- **Chamada Google Places API (New):**
  - Endpoint: `POST https://places.googleapis.com/v1/places:searchText`
  - Header obrigatório `X-Goog-FieldMask`:
    `places.id,places.displayName,places.formattedAddress,places.nationalPhoneNumber,places.websiteUri,places.rating,places.userRatingCount,places.googleMapsUri`
- **Filtro de Poder Aquisitivo:**
  - Configurável via `LOCAL_MIN_RATING` (padrão `4.3`) e `LOCAL_MIN_REVIEWS` (padrão `25`).
  - Descartar se `place.id` já existir na tabela `leads`.
- **Auditoria Automática (`SiteAuditorService`):**
  1. Se `websiteUri` for nulo/vazio → Issue: `NoWebsite` (+45 pts base).
  2. Se `websiteUri` apontar para `instagram.com`, `facebook.com`, `linktr.ee`, `wa.me`, `bit.ly` ou `bio.site` → Issue: `SocialMediaOnly` (+40 pts base).
  3. Se possuir domínio próprio:
     - Fazer `GET` com timeout de 8 segundos.
     - Se falhar conexão, SSL inválido ou status >= 400 → Issue: `BrokenHttp` (+50 pts base).
     - Se URL não usar `https://` → Issue: `NoHttps` (+30 pts base).
     - Checar no HTML retornado se falta `<meta name="viewport"` → Issue: `NoViewport` (+25 pts base).
     - Consultar Mobile Performance Score no PageSpeed Insights. Se `< 55` → Issue: `SlowMobile` (+25 pts base).
  4. Se o site estiver saudável (`Healthy`), descartar o lead (não gastar token nem poluir o Telegram).
- **Normalização de WhatsApp:** Limpar caracteres não numéricos de `nationalPhoneNumber`, prefixar `55` se necessário e montar link direto `https://wa.me/{numero}` no card do Telegram.

### 5.3. Módulo C — Loop de Follow-up (48h)
- Worker roda a cada 30 minutos buscando registros onde `status = 'Contacted'` e `follow_up_due_at <= NOW()`.
- Dispara alerta no Telegram com o nome/título do lead, link original e o `follow_up_draft` pronto para copiar, alterando o status para `FollowUpSent` e anexando botões: `💰 Fechado`, `⏳ Lembrar em +3 dias`, `❌ Perdido`.

---

## 6. Contratos da IA (Groq JSON Mode)

### Prompt — Triagem de Demanda Quente (Reddit)
```json
{
  "ai_score": 0,
  "is_scam_or_lowball": false,
  "summary_pt": "Resumo direto do escopo, stack pedida e orçamento em até 2 linhas.",
  "pitch_draft": "DM curta (máx 4 linhas) no idioma do post, tom humano e técnico, sem clichês, citando um detalhe específico do problema e terminando com 1 pergunta técnica inteligente.",
  "follow_up_draft": "Mensagem educada e ultra-curta (2 linhas) para enviar 48h depois caso não haja resposta."
}
```

### Prompt — Pitch de Garimpo Local
```json
{
  "ai_score": 0,
  "summary_pt": "Diagnóstico técnico objetivo em 1 linha.",
  "pitch_draft": "Mensagem curta de WhatsApp (máx 4 linhas) em português natural, respeitoso e sem tom de vendedor chato. Deve elogiar a reputação real (nota e avaliações), citar objetivamente o problema encontrado na auditoria e oferecer enviar um protótipo/diagnóstico rápido sem compromisso.",
  "follow_up_draft": "Mensagem leve de 2 linhas para enviar 48h depois."
}
```

Suporta variável opcional `OFFER_CONTEXT` para calibrar a oferta comercial nos prompts sem recompilar.

---

## 7. Comandos e Interface do Telegram Bot
- Validação rigorosa `chat.Id == TELEGRAM_ALLOWED_CHAT_ID`.
- Tópicos opcionais `TELEGRAM_TOPIC_HOT_ID` e `TELEGRAM_TOPIC_LOCAL_ID`.
- Comandos: `/start`, `/help`, `/garimpar <nicho> | <local>`, `/stats`.
- Botões inline (lead): `✅ Abordado`, `🔄 Novo Pitch`, `🗑️ Ignorar`.
- Botões inline (follow-up): `💰 Fechado`, `⏳ Lembrar em +3 dias`, `❌ Perdido`.
