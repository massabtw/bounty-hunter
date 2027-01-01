using Npgsql;

namespace BountyHunter.Infrastructure.Persistence;

public static class ConnectionStringNormalizer
{
    public static string Normalize(string rawConnectionString)
    {
        if (string.IsNullOrWhiteSpace(rawConnectionString))
            return string.Empty;

        var trimmed = rawConnectionString.Trim();
        if (!trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        var uri = new Uri(trimmed);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = uri.AbsolutePath.TrimStart('/')
        };

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            var separatorIndex = uri.UserInfo.IndexOf(':');
            if (separatorIndex >= 0)
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo[..separatorIndex]);
                builder.Password = Uri.UnescapeDataString(uri.UserInfo[(separatorIndex + 1)..]);
            }
            else
            {
                builder.Username = Uri.UnescapeDataString(uri.UserInfo);
            }
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            var pairs = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in pairs)
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0)
                    continue;

                var key = Uri.UnescapeDataString(pair[..eq]).ToLowerInvariant();
                var value = Uri.UnescapeDataString(pair[(eq + 1)..]);

                if (key == "sslmode")
                {
                    builder.SslMode = ParseSslMode(value);
                }
                else if (key == "channel_binding")
                {
                    if (Enum.TryParse<ChannelBinding>(value, ignoreCase: true, out var cb))
                        builder.ChannelBinding = cb;
                }
                else if (key == "timeout" && int.TryParse(value, out var timeout))
                {
                    builder.Timeout = timeout;
                }
            }
        }

        return builder.ConnectionString;
    }

    private static SslMode ParseSslMode(string value) => value.ToLowerInvariant() switch
    {
        "disable" => SslMode.Disable,
        "allow" => SslMode.Allow,
        "prefer" => SslMode.Prefer,
        "require" => SslMode.Require,
        "verify-ca" => SslMode.VerifyCA,
        "verify-full" => SslMode.VerifyFull,
        _ => SslMode.Require
    };
}
