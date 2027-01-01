using BountyHunter.Domain.Entities;
using BountyHunter.Domain.Enums;
using BountyHunter.Domain.Interfaces;
using Dapper;
using Npgsql;

namespace BountyHunter.Infrastructure.Persistence;

public sealed class LeadRepository(NpgsqlDataSource dataSource) : ILeadRepository
{
    private const string SelectColumns = """
        id                  AS Id,
        external_id         AS ExternalId,
        source              AS Source,
        status              AS Status,
        title               AS Title,
        url                 AS Url,
        contact_info        AS ContactInfo,
        raw_content         AS RawContent,
        ai_score            AS AiScore,
        summary_pt          AS SummaryPt,
        pitch_draft         AS PitchDraft,
        follow_up_draft     AS FollowUpDraft,
        telegram_message_id AS TelegramMessageId,
        created_at          AS CreatedAt,
        contacted_at        AS ContactedAt,
        follow_up_due_at    AS FollowUpDueAt
        """;

    public async Task<bool> ExistsByExternalIdAsync(string externalId, CancellationToken ct = default)
    {
        const string sql = "SELECT EXISTS(SELECT 1 FROM leads WHERE external_id = @ExternalId);";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<bool>(new CommandDefinition(sql, new { ExternalId = externalId }, cancellationToken: ct));
    }

    public async Task<Guid?> InsertAsync(Lead lead, CancellationToken ct = default)
    {
        const string sql = """
            INSERT INTO leads (
                external_id,
                source,
                status,
                title,
                url,
                contact_info,
                raw_content,
                ai_score,
                summary_pt,
                pitch_draft,
                follow_up_draft,
                telegram_message_id,
                created_at
            )
            VALUES (
                @ExternalId,
                @Source,
                @Status,
                @Title,
                @Url,
                @ContactInfo,
                @RawContent,
                @AiScore,
                @SummaryPt,
                @PitchDraft,
                @FollowUpDraft,
                @TelegramMessageId,
                @CreatedAt
            )
            ON CONFLICT (external_id) DO NOTHING
            RETURNING id;
            """;

        var title = lead.Title.Length > 300 ? lead.Title[..300] : lead.Title;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var insertedId = await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            sql,
            new
            {
                lead.ExternalId,
                Source = lead.Source.ToString(),
                Status = lead.Status.ToString(),
                Title = title,
                lead.Url,
                lead.ContactInfo,
                lead.RawContent,
                lead.AiScore,
                lead.SummaryPt,
                lead.PitchDraft,
                lead.FollowUpDraft,
                lead.TelegramMessageId,
                CreatedAt = lead.CreatedAt == default ? DateTimeOffset.UtcNow : lead.CreatedAt
            },
            cancellationToken: ct));

        if (insertedId.HasValue)
        {
            lead.Id = insertedId.Value;
        }

        return insertedId;
    }

    public async Task<Lead?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var sql = $"SELECT {SelectColumns} FROM leads WHERE id = @Id;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<LeadRow>(new CommandDefinition(sql, new { Id = id }, cancellationToken: ct));
        return row?.ToEntity();
    }

    public async Task UpdateTelegramMessageIdAsync(Guid id, long messageId, CancellationToken ct = default)
    {
        const string sql = "UPDATE leads SET telegram_message_id = @MessageId WHERE id = @Id;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, MessageId = messageId }, cancellationToken: ct));
    }

    public async Task MarkContactedAsync(Guid id, DateTimeOffset contactedAt, DateTimeOffset followUpDueAt, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE leads
            SET status = @Status,
                contacted_at = @ContactedAt,
                follow_up_due_at = @FollowUpDueAt
            WHERE id = @Id;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                Id = id,
                Status = LeadStatus.Contacted.ToString(),
                ContactedAt = contactedAt,
                FollowUpDueAt = followUpDueAt
            },
            cancellationToken: ct));
    }

    public async Task UpdateStatusAsync(Guid id, LeadStatus status, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE leads
            SET status = @Status,
                follow_up_due_at = CASE WHEN @Status IN ('Won', 'Ignored', 'Lost') THEN NULL ELSE follow_up_due_at END
            WHERE id = @Id;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, Status = status.ToString() }, cancellationToken: ct));
    }

    public async Task SnoozeFollowUpAsync(Guid id, DateTimeOffset newDueAt, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE leads
            SET status = @Status,
                follow_up_due_at = @NewDueAt
            WHERE id = @Id;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { Id = id, Status = LeadStatus.Contacted.ToString(), NewDueAt = newDueAt },
            cancellationToken: ct));
    }

    public async Task UpdatePitchDraftAsync(Guid id, string pitchDraft, CancellationToken ct = default)
    {
        const string sql = "UPDATE leads SET pitch_draft = @PitchDraft WHERE id = @Id;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(sql, new { Id = id, PitchDraft = pitchDraft }, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<Lead>> GetDueFollowUpsAsync(DateTimeOffset asOfUtc, CancellationToken ct = default)
    {
        var sql = $"""
            SELECT {SelectColumns}
            FROM leads
            WHERE status = 'Contacted'
              AND follow_up_due_at IS NOT NULL
              AND follow_up_due_at <= @AsOfUtc
            ORDER BY follow_up_due_at ASC;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<LeadRow>(new CommandDefinition(sql, new { AsOfUtc = asOfUtc }, cancellationToken: ct));
        return rows.Select(r => r.ToEntity()).ToList();
    }

    public async Task<IReadOnlyList<string>> GetAllExternalIdsAsync(CancellationToken ct = default)
    {
        const string sql = "SELECT external_id FROM leads;";
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var ids = await conn.QueryAsync<string>(new CommandDefinition(sql, cancellationToken: ct));
        return ids.ToList();
    }

    public async Task<DateTimeOffset?> GetNextFollowUpDueAtAsync(CancellationToken ct = default)
    {
        const string sql = """
            SELECT MIN(follow_up_due_at)
            FROM leads
            WHERE status = 'Contacted'
              AND follow_up_due_at IS NOT NULL;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<DateTimeOffset?>(new CommandDefinition(sql, cancellationToken: ct));
    }

    public async Task<LeadStats> GetStatsAsync(DateTimeOffset sinceUtc, CancellationToken ct = default)
    {
        const string sql = """
            SELECT
                COUNT(*) FILTER (WHERE created_at >= @SinceUtc)::INT AS FoundLast7Days,
                COUNT(*) FILTER (WHERE status IN ('Contacted', 'FollowUpSent', 'Won', 'Lost'))::INT AS Contacted,
                COUNT(*) FILTER (WHERE status = 'Contacted' AND follow_up_due_at IS NOT NULL)::INT AS PendingFollowUps,
                COUNT(*) FILTER (WHERE status = 'Won')::INT AS Won,
                COUNT(*) FILTER (WHERE status = 'Lost')::INT AS Lost
            FROM leads;
            """;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleAsync<StatsRow>(new CommandDefinition(sql, new { SinceUtc = sinceUtc }, cancellationToken: ct));
        return new LeadStats(row.FoundLast7Days, row.Contacted, row.PendingFollowUps, row.Won, row.Lost);
    }

    public async Task<bool> CheckConnectivityAsync(CancellationToken ct = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var result = await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1;", cancellationToken: ct));
        return result == 1;
    }

    private sealed class LeadRow
    {
        public Guid Id { get; init; }
        public string ExternalId { get; init; } = string.Empty;
        public string Source { get; init; } = nameof(LeadSource.RedditRss);
        public string Status { get; init; } = nameof(LeadStatus.New);
        public string Title { get; init; } = string.Empty;
        public string? Url { get; init; }
        public string? ContactInfo { get; init; }
        public string? RawContent { get; init; }
        public int AiScore { get; init; }
        public string? SummaryPt { get; init; }
        public string? PitchDraft { get; init; }
        public string? FollowUpDraft { get; init; }
        public long? TelegramMessageId { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? ContactedAt { get; init; }
        public DateTimeOffset? FollowUpDueAt { get; init; }

        public Lead ToEntity() => new()
        {
            Id = Id,
            ExternalId = ExternalId,
            Source = Enum.TryParse<LeadSource>(Source, ignoreCase: true, out var src) ? src : LeadSource.RedditRss,
            Status = Enum.TryParse<LeadStatus>(Status, ignoreCase: true, out var st) ? st : LeadStatus.New,
            Title = Title,
            Url = Url,
            ContactInfo = ContactInfo,
            RawContent = RawContent,
            AiScore = AiScore,
            SummaryPt = SummaryPt,
            PitchDraft = PitchDraft,
            FollowUpDraft = FollowUpDraft,
            TelegramMessageId = TelegramMessageId,
            CreatedAt = CreatedAt,
            ContactedAt = ContactedAt,
            FollowUpDueAt = FollowUpDueAt
        };
    }

    private sealed class StatsRow
    {
        public int FoundLast7Days { get; init; }
        public int Contacted { get; init; }
        public int PendingFollowUps { get; init; }
        public int Won { get; init; }
        public int Lost { get; init; }
    }
}
