using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BountyHunter.Application.Options;
using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BountyHunter.Infrastructure.External;

public sealed class GroqTriageService : IAiTriageService
{
    public const string HttpClientName = "Groq";
    private const int MaxRetries = 3;

    public static readonly string[] ForbiddenLocalPitchTerms =
    [
        "detectei",
        "tag viewport",
        "meta tag",
        "viewport",
        "HTML",
        "HTTP",
        "HTTPS",
        "SSL",
        "responsividade",
        "PageSpeed",
        "auditoria",
        "protótipo de correção"
    ];

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly BountyHunterOptions _options;
    private readonly ILogger<GroqTriageService> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public GroqTriageService(
        IHttpClientFactory httpClientFactory,
        IOptions<BountyHunterOptions> options,
        ILogger<GroqTriageService> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public async Task<AiTriageResult> TriageRedditPostAsync(
        string title,
        string body,
        string? url,
        string? author,
        IReadOnlyList<string> matchedSignals,
        CancellationToken ct = default)
    {
        var systemPrompt = AppendOfferContext("""
            Você é um estrategista técnico de prospecção freelancer. Avalie o post do Reddit abaixo para um desenvolvedor Full-stack & Automação com stack em:
            - C# / .NET, APIs REST, PostgreSQL
            - Next.js / TypeScript, Landing Pages de alta conversão
            - Bots Telegram / Discord, Scrapers, Automações
            - Integrações de IA / LLM e MVPs SaaS

            Critérios de pontuação (0 a 100):
            - 80-100: escopo técnico claro alinhado à stack, orçamento realista/pago e urgência real.
            - 50-79: escopo razoável mas com detalhes faltando ou stack parcialmente alinhada.
            - 0-49: fora da stack, genérico demais, "equity only", "revenue share", comissão sem fixo ou orçamento abaixo de $100 para apps completos (marcar is_scam_or_lowball = true).

            Responda ESTRITAMENTE em JSON válido com estas chaves:
            {
              "ai_score": 0,
              "is_scam_or_lowball": false,
              "summary_pt": "Resumo direto do escopo, stack pedida e orçamento em até 2 linhas.",
              "pitch_draft": "DM curta (máx 4 linhas) no idioma do post, tom humano e técnico, sem clichês ('I am passionate'), citando um detalhe específico do problema e terminando com 1 pergunta técnica inteligente.",
              "follow_up_draft": "Mensagem educada e ultra-curta (2 linhas) para enviar 48h depois caso não haja resposta."
            }
            """);

        var signalsText = matchedSignals.Count > 0 ? string.Join(", ", matchedSignals) : "nenhum explícito";
        var userPrompt = $"""
            Título: {title}
            Autor: {author ?? "desconhecido"}
            URL: {url ?? "n/a"}
            Sinais técnicos detectados: {signalsText}

            Corpo do post:
            {Truncate(body, 3500)}
            """;

        var json = await SendChatCompletionAsync(systemPrompt, userPrompt, temperature: 0.3, ct);
        return ParseTriageJson(json);
    }

    public async Task<AiTriageResult> GenerateLocalPitchAsync(
        LocalBusinessCandidate business,
        string niche,
        SiteAuditResult audit,
        CancellationToken ct = default)
    {
        var systemPrompt = BuildLocalPitchSystemPrompt(_options.OfferContext);
        var businessPain = DescribeBusinessPain(audit);
        var userPrompt = $"""
            Nicho: {niche}
            Empresa: {business.DisplayName}
            Endereço: {business.FormattedAddress ?? "n/a"}
            Nota Google: {business.Rating.ToString("0.0", CultureInfo.InvariantCulture)} ({business.UserRatingCount} avaliações)
            Link atual no Google: {business.WebsiteUri ?? "sem site próprio"}
            Problema percebido pelo cliente: {businessPain}
            Prioridade estimada: {audit.BaseScore}/100
            """;

        var json = await SendChatCompletionAsync(systemPrompt, userPrompt, temperature: 0.4, ct);
        var parsed = ParseTriageJson(json);

        var finalScore = parsed.AiScore > 0 ? parsed.AiScore : audit.BaseScore;
        return parsed with
        {
            AiScore = Math.Clamp(finalScore, 0, 100),
            IsScamOrLowball = false
        };
    }

    public async Task<string> RegeneratePitchAsync(Lead lead, CancellationToken ct = default)
    {
        var systemPrompt = BuildRegeneratePitchSystemPrompt(lead.Source, _options.OfferContext);
        var contextBlock = lead.Source == LeadSource.GooglePlaces
            ? BuildLocalRegenerateContext(lead)
            : Truncate(lead.RawContent ?? string.Empty, 1500);

        var userPrompt = $"""
            Título: {lead.Title}
            Resumo: {lead.SummaryPt ?? "n/a"}
            Contexto: {contextBlock}
            Rascunho anterior (NÃO repita a mesma abertura nem a mesma estrutura):
            {lead.PitchDraft ?? "n/a"}
            """;

        var json = await SendChatCompletionAsync(systemPrompt, userPrompt, temperature: 0.75, ct);
        return ParsePitchOnlyJson(json);
    }

    public static string DescribeIssueInBusinessTerms(SiteHealthIssue issue) => issue switch
    {
        SiteHealthIssue.NoWebsite => "a empresa ainda não tem um site próprio aparecendo no Google",
        SiteHealthIssue.SocialMediaOnly => "o link no Google leva só para Instagram/Linktree, perdendo quem pesquisa no Google querendo agendar rápido",
        SiteHealthIssue.BrokenHttp => "o site cadastrado no Google não está abrindo / dá erro ao clicar",
        SiteHealthIssue.NoHttps => "o navegador mostra aviso de \"Site não seguro\" ao tentar abrir",
        SiteHealthIssue.NoViewport => "o site fica desconfigurado e ruim de navegar pelo celular",
        SiteHealthIssue.SlowMobile => "o site demora muito para carregar no celular, fazendo clientes desistirem antes de entrar em contato",
        _ => "há oportunidade de melhorar a presença digital para converter mais clientes pelo celular"
    };

    public static string DescribeBusinessPain(SiteAuditResult audit)
    {
        var issues = audit.Issues.Count > 0 ? audit.Issues : [audit.PrimaryIssue];
        var descriptions = issues
            .Select(DescribeIssueInBusinessTerms)
            .Distinct(StringComparer.Ordinal);
        return string.Join("; ", descriptions);
    }

    public static string BuildLocalPitchSystemPrompt(string? offerContext = null)
    {
        var forbidden = string.Join(", ", ForbiddenLocalPitchTerms.Select(t => $"\"{t}\""));
        var basePrompt = $$"""
            Você escreve mensagens de WhatsApp para abordar donos de negócios locais bem avaliados no Google no Brasil.
            Seu objetivo é soar como uma pessoa real que acabou de pesquisar a empresa no Google — nunca como spam, robô ou técnico de TI.

            Regras obrigatórias do pitch_draft:
            - Escreva em português brasileiro natural e respeitoso.
            - Curto: no máximo 3 a 4 linhas.
            - Elogie de passagem a nota e as avaliações reais sem parecer puxa-saco.
            - Fale apenas do impacto prático para o cliente final (nada de jargão técnico).
            - Feche com uma pergunta leve oferecendo mostrar uma prévia rápida sem compromisso.
            - PALAVRAS E EXPRESSÕES PROIBIDAS NO PITCH (NUNCA USE): {{forbidden}}.

            Responda ESTRITAMENTE em JSON válido com estas chaves:
            {
              "ai_score": 0,
              "summary_pt": "Diagnóstico objetivo em 1 linha.",
              "pitch_draft": "Mensagem curta de WhatsApp seguindo todas as regras acima.",
              "follow_up_draft": "Mensagem leve de 2 linhas para retomar 48h depois caso não haja resposta."
            }
            """;

        return AppendOfferContextText(basePrompt, offerContext);
    }

    public static string BuildRegeneratePitchSystemPrompt(LeadSource source, string? offerContext = null)
    {
        if (source == LeadSource.GooglePlaces)
        {
            var forbidden = string.Join(", ", ForbiddenLocalPitchTerms.Select(t => $"\"{t}\""));
            var localPrompt = $$"""
                Você reescreve mensagens curtas de WhatsApp para donos de negócios locais no Brasil.
                Use um ÂNGULO DIFERENTE e mais direto que o rascunho anterior.

                Regras obrigatórias do pitch_draft:
                - Português brasileiro natural, tom de pessoa real que acabou de ver a empresa no Google.
                - Máximo 3 a 4 linhas.
                - Foque no impacto prático para o cliente final e feche com uma pergunta leve oferecendo mostrar uma prévia rápida sem compromisso.
                - Sem clichês, sem parecer puxa-saco e sem repetir a abertura anterior.
                - PALAVRAS E EXPRESSÕES PROIBIDAS NO PITCH (NUNCA USE): {{forbidden}}.

                Responda ESTRITAMENTE em JSON válido:
                {
                  "pitch_draft": "Nova mensagem curta e humana de WhatsApp."
                }
                """;

            return AppendOfferContextText(localPrompt, offerContext);
        }

        var redditPrompt = """
            Você é um copywriter de abordagem direta. Reescreva a mensagem de prospecção do lead abaixo usando um ÂNGULO DIFERENTE e mais conciso que o rascunho anterior (sem clichês, tom humano e direto, máximo 4 linhas).
            Mantenha o idioma original esperado para o lead (inglês se for Reddit em inglês).

            Responda ESTRITAMENTE em JSON válido:
            {
              "pitch_draft": "Nova mensagem curta e persuasiva."
            }
            """;

        return AppendOfferContextText(redditPrompt, offerContext);
    }

    private static string BuildLocalRegenerateContext(Lead lead)
    {
        if (string.IsNullOrWhiteSpace(lead.RawContent))
            return "n/a";

        try
        {
            using var doc = JsonDocument.Parse(lead.RawContent);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Truncate(lead.RawContent, 800);

            var parts = new List<string>();
            if (TryGetPropertyIgnoreCase(root, "niche", out var nicheEl) && nicheEl.ValueKind == JsonValueKind.String)
                parts.Add($"Nicho: {nicheEl.GetString()}");
            if (TryGetPropertyIgnoreCase(root, "DisplayName", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                parts.Add($"Empresa: {nameEl.GetString()}");
            if (TryGetPropertyIgnoreCase(root, "Rating", out var ratingEl) && ratingEl.TryGetDouble(out var rating))
            {
                var count = TryGetPropertyIgnoreCase(root, "UserRatingCount", out var countEl) && countEl.TryGetInt32(out var c) ? c : 0;
                parts.Add($"Nota Google: {rating.ToString("0.0", CultureInfo.InvariantCulture)} ({count} avaliações)");
            }

            if (TryGetPropertyIgnoreCase(root, "Audit", out var auditEl) &&
                auditEl.ValueKind == JsonValueKind.Object &&
                TryGetPropertyIgnoreCase(auditEl, "Issues", out var issuesEl) &&
                issuesEl.ValueKind == JsonValueKind.Array)
            {
                var pains = new List<string>();
                foreach (var item in issuesEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String &&
                        Enum.TryParse<SiteHealthIssue>(item.GetString(), ignoreCase: true, out var parsedIssue))
                    {
                        pains.Add(DescribeIssueInBusinessTerms(parsedIssue));
                    }
                }

                if (pains.Count > 0)
                    parts.Add($"Problema percebido pelo cliente: {string.Join("; ", pains.Distinct(StringComparer.Ordinal))}");
            }

            return parts.Count > 0 ? string.Join("\n", parts) : Truncate(lead.RawContent, 800);
        }
        catch (JsonException)
        {
            return Truncate(lead.RawContent, 800);
        }
    }

    public static AiTriageResult ParseTriageJson(string rawContent)
    {
        var cleaned = ExtractJsonObject(rawContent);
        using var doc = JsonDocument.Parse(cleaned);
        var root = doc.RootElement;

        var score = ReadIntClamped(root, "ai_score", 0, 100);
        var isScam = ReadBool(root, "is_scam_or_lowball");
        var summary = ReadString(root, "summary_pt");
        var pitch = ReadString(root, "pitch_draft");
        var followUp = ReadString(root, "follow_up_draft");

        return new AiTriageResult(score, isScam, summary, pitch, followUp);
    }

    public static string ParsePitchOnlyJson(string rawContent)
    {
        var cleaned = ExtractJsonObject(rawContent);
        using var doc = JsonDocument.Parse(cleaned);
        var pitch = ReadString(doc.RootElement, "pitch_draft");
        return string.IsNullOrWhiteSpace(pitch) ? cleaned.Trim() : pitch;
    }

    public static string ExtractJsonObject(string rawContent)
    {
        if (string.IsNullOrWhiteSpace(rawContent))
            return "{}";

        var text = rawContent.Trim();

        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0)
            {
                text = text[(firstNewline + 1)..];
            }

            var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0)
            {
                text = text[..lastFence];
            }

            text = text.Trim();
        }

        var firstBrace = text.IndexOf('{');
        var lastBrace = text.LastIndexOf('}');
        if (firstBrace >= 0 && lastBrace > firstBrace)
        {
            return text[firstBrace..(lastBrace + 1)];
        }

        return text;
    }

    private async Task<string> SendChatCompletionAsync(
        string systemPrompt,
        string userPrompt,
        double temperature,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.GroqApiKey))
        {
            throw new InvalidOperationException("GROQ_API_KEY não configurada.");
        }

        var client = _httpClientFactory.CreateClient(HttpClientName);
        var payload = JsonSerializer.Serialize(new
        {
            model = _options.GroqModel,
            temperature,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        });

        Exception? lastError = null;

        for (var attempt = 0; attempt <= MaxRetries; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions")
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.GroqApiKey);

                using var response = await client.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    var responseBody = await response.Content.ReadAsStringAsync(ct);
                    return ExtractAssistantContent(responseBody);
                }

                if (ShouldRetry(response.StatusCode) && attempt < MaxRetries)
                {
                    var wait = ComputeRetryDelay(response, attempt);
                    _logger.LogWarning(
                        "Groq retornou HTTP {StatusCode} (tentativa {Attempt}/{Max}). Aguardando {Delay}s.",
                        (int)response.StatusCode, attempt + 1, MaxRetries + 1, wait.TotalSeconds);
                    await _delayAsync(wait, ct);
                    continue;
                }

                var errorBody = await response.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException(
                    $"Groq API falhou com HTTP {(int)response.StatusCode}: {Truncate(errorBody, 400)}",
                    null,
                    response.StatusCode);
            }
            catch (HttpRequestException ex) when (attempt < MaxRetries && (ex.StatusCode is null || ShouldRetry(ex.StatusCode.Value)))
            {
                lastError = ex;
                var wait = TimeSpan.FromSeconds(Math.Pow(2, attempt));
                _logger.LogWarning(ex, "Erro transitório na Groq (tentativa {Attempt}/{Max}). Aguardando {Delay}s.",
                    attempt + 1, MaxRetries + 1, wait.TotalSeconds);
                await _delayAsync(wait, ct);
            }
        }

        throw lastError ?? new InvalidOperationException("Falha inesperada ao consultar a API da Groq.");
    }

    private string AppendOfferContext(string basePrompt) =>
        AppendOfferContextText(basePrompt, _options.OfferContext);

    private static string AppendOfferContextText(string basePrompt, string? offerContext)
    {
        if (string.IsNullOrWhiteSpace(offerContext))
            return basePrompt;

        return $"{basePrompt}\n\nContexto comercial da oferta do operador (use para afinar argumentos sem parecer robótico):\n{offerContext}";
    }

    private static string ExtractAssistantContent(string responseBody)
    {
        using var doc = JsonDocument.Parse(responseBody);
        var choices = doc.RootElement.GetProperty("choices");
        if (choices.GetArrayLength() == 0)
            return "{}";

        return choices[0].GetProperty("message").GetProperty("content").GetString() ?? "{}";
    }

    private static bool ShouldRetry(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private static TimeSpan ComputeRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
        {
            return delta > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : delta;
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
            {
                return diff > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : diff;
            }
        }

        return TimeSpan.FromSeconds(Math.Pow(2, attempt));
    }

    private static int ReadIntClamped(JsonElement root, string propertyName, int min, int max)
    {
        if (!TryGetPropertyIgnoreCase(root, propertyName, out var prop))
            return min;

        var raw = prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetInt32(out var i) => i,
            JsonValueKind.Number when prop.TryGetDouble(out var d) => (int)Math.Round(d),
            JsonValueKind.String when int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) => s,
            JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sd) => (int)Math.Round(sd),
            _ => min
        };

        return Math.Clamp(raw, min, max);
    }

    private static bool ReadBool(JsonElement root, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(root, propertyName, out var prop))
            return false;

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(prop.GetString(), out var b) => b,
            _ => false
        };
    }

    private static string ReadString(JsonElement root, string propertyName)
    {
        if (!TryGetPropertyIgnoreCase(root, propertyName, out var prop))
            return string.Empty;

        return prop.ValueKind == JsonValueKind.String ? prop.GetString()?.Trim() ?? string.Empty : prop.ToString().Trim();
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement root, string name, out JsonElement value)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty(name, out value))
                return true;

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
