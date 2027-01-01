using BountyHunter.Infrastructure.Persistence;
using Npgsql;

namespace BountyHunter.Tests;

public sealed class ConnectionStringNormalizerTests
{
    [Fact]
    public void Normalize_ConvertsPostgresUriFromNeon()
    {
        const string uri = "postgres://admin:p%40ssword@ep-cool-host.neon.tech:5432/bountyhunter?sslmode=require";

        var normalized = ConnectionStringNormalizer.Normalize(uri);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        Assert.Equal("ep-cool-host.neon.tech", builder.Host);
        Assert.Equal(5432, builder.Port);
        Assert.Equal("bountyhunter", builder.Database);
        Assert.Equal("admin", builder.Username);
        Assert.Equal("p@ssword", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Normalize_HandlesNeonChannelBindingRequire()
    {
        const string uri = "postgresql://neondb_owner:secret123@ep-sample-pooler.c-2.sa-east-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require";

        var normalized = ConnectionStringNormalizer.Normalize(uri);
        var builder = new NpgsqlConnectionStringBuilder(normalized);

        Assert.Equal("ep-sample-pooler.c-2.sa-east-1.aws.neon.tech", builder.Host);
        Assert.Equal("neondb", builder.Database);
        Assert.Equal("neondb_owner", builder.Username);
        Assert.Equal("secret123", builder.Password);
        Assert.Equal(SslMode.Require, builder.SslMode);
        Assert.Equal(ChannelBinding.Require, builder.ChannelBinding);
    }

    [Fact]
    public void Normalize_PreservesStandardNpgsqlConnectionString()
    {
        const string raw = "Host=localhost;Database=bountyhunter;Username=postgres;Password=secret;";

        var normalized = ConnectionStringNormalizer.Normalize(raw);

        Assert.Equal(raw, normalized);
    }
}
