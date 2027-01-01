using Dapper;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BountyHunter.Infrastructure.Persistence;

public sealed class DatabaseInitializer(NpgsqlDataSource dataSource, ILogger<DatabaseInitializer> logger)
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS leads (
            id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
            external_id         VARCHAR(255) NOT NULL UNIQUE,
            source              VARCHAR(32) NOT NULL,
            status              VARCHAR(32) NOT NULL DEFAULT 'New',
            title               VARCHAR(300) NOT NULL,
            url                 TEXT,
            contact_info        TEXT,
            raw_content         TEXT,
            ai_score            INT NOT NULL DEFAULT 0,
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
        """;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        try
        {
            await connection.ExecuteAsync(new CommandDefinition("CREATE EXTENSION IF NOT EXISTS pgcrypto;", cancellationToken: ct));
        }
        catch (PostgresException ex)
        {
            logger.LogDebug(ex, "Ignorando CREATE EXTENSION pgcrypto (provavelmente restrito ou não necessário no PostgreSQL 13+).");
        }

        await connection.ExecuteAsync(new CommandDefinition(SchemaSql, cancellationToken: ct));
        logger.LogInformation("Schema PostgreSQL verificado/inicializado com sucesso.");
    }
}
