using Lekplatskartan.Api.Deployment;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Lekplatskartan.Api.Tests;

public sealed class DatabaseConnectionTests
{
    [Theory]
    [InlineData("require", SslMode.Require, "require", ChannelBinding.Require)]
    [InlineData("verify-full", SslMode.VerifyFull, "prefer", ChannelBinding.Prefer)]
    [InlineData("verify-ca", SslMode.VerifyCA, "disable", ChannelBinding.Disable)]
    public void Converts_escaped_credentials_and_supported_options(
        string sslMode, SslMode expectedSsl, string channelBinding, ChannelBinding expectedBinding)
    {
        var url = $"postgresql://example%40user:p%3Bass%3A%40%2F%22%27%25%3F%23+%C3%A5@ep-test-pooler.example.test/example%20db?sslmode={sslMode}&channel_binding={channelBinding}";
        Assert.True(DatabaseConnection.TryConvertUrl(url, pooled: true, out var value));
        var connection = new NpgsqlConnectionStringBuilder(value);
        Assert.Equal("example@user", connection.Username);
        Assert.Equal("p;ass:@/\"'%?#+å", connection.Password);
        Assert.Equal("example db", connection.Database);
        Assert.Equal("ep-test-pooler.example.test", connection.Host);
        Assert.Equal(5432, connection.Port);
        Assert.Equal(expectedSsl, connection.SslMode);
        Assert.Equal(expectedBinding, connection.ChannelBinding);
        Assert.True(connection.Pooling);
        Assert.Equal(10, connection.MaxPoolSize);
        Assert.True(connection.NoResetOnClose);
        Assert.False(connection.Multiplexing);
        Assert.Equal(0, connection.MaxAutoPrepare);
        Assert.Equal(30, connection.Timeout);
        Assert.Equal(30, connection.CommandTimeout);
        Assert.Equal(0, connection.KeepAlive);
        Assert.True(connection.TcpKeepAlive);
    }

    [Fact]
    public void Direct_url_defaults_to_tls_and_preserves_a_custom_port()
    {
        Assert.True(DatabaseConnection.TryConvertUrl("postgres://user@db.example.test:5433/app", pooled: false, out var value));
        var connection = new NpgsqlConnectionStringBuilder(value);
        Assert.Equal(SslMode.Require, connection.SslMode);
        Assert.Equal(5433, connection.Port);
        Assert.False(connection.NoResetOnClose);
    }

    [Theory]
    [InlineData("http://user@db.example.test/app")]
    [InlineData("postgresql://db.example.test/app")]
    [InlineData("postgresql://user@db.example.test")]
    [InlineData("postgresql://user@db.example.test:0/app")]
    [InlineData("postgresql://user:example%zz@db.example.test/app")]
    [InlineData("postgresql://user:example%00@db.example.test/app")]
    [InlineData("postgresql://user@db.example.test/app?host=other.example.test")]
    [InlineData("postgresql://user@db.example.test/app?sslmode=require&sslmode=disable")]
    [InlineData("postgresql://user@db.example.test/app?channel_binding=invalid")]
    public void Rejects_unsafe_or_unsupported_urls(string url)
    {
        Assert.False(DatabaseConnection.TryConvertUrl(url, pooled: true, out var value));
        Assert.Null(value);
    }

    [Fact]
    public void Runtime_and_release_use_their_own_precedence()
    {
        const string explicitConnection = "Host=explicit.example.test;Database=app;Username=user";
        var config = new ConfigurationManager
        {
            ["ConnectionStrings:Default"] = explicitConnection,
            ["DATABASE_URL"] = "postgresql://user@ep-test-pooler.example.test/app",
            ["DATABASE_URL_DIRECT"] = "postgresql://user@ep-test.example.test/app"
        };

        static string? ReadHost(IConfiguration config, bool migrateOnly = false) =>
            new NpgsqlConnectionStringBuilder(DatabaseConnection.Read(config, migrateOnly)).Host;

        Assert.Equal(explicitConnection, DatabaseConnection.Read(config));
        Assert.Equal("ep-test.example.test", ReadHost(config, migrateOnly: true));
        config["DATABASE_URL_DIRECT"] = "invalid";
        Assert.Null(DatabaseConnection.Read(config, migrateOnly: true));
        config["DATABASE_URL_DIRECT"] = "postgresql://user@ep-test-pooler.eu-central-1.aws.neon.tech/app";
        Assert.Null(DatabaseConnection.Read(config, migrateOnly: true));
        Assert.Equal(explicitConnection, DatabaseConnection.Read(config));

        config["DATABASE_URL_DIRECT"] = null;
        Assert.Equal(explicitConnection, DatabaseConnection.Read(config, migrateOnly: true));
        config["ConnectionStrings:Default"] = null;
        Assert.Equal("ep-test-pooler.example.test", ReadHost(config));
        Assert.Equal("ep-test-pooler.example.test", ReadHost(config, migrateOnly: true));
    }
}
