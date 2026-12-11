using Npgsql;

namespace Lekplatskartan.Api.Deployment;

internal static class DatabaseConnection
{
    internal const string DirectUrl = "DATABASE_URL_DIRECT";
    internal const string RuntimeUrl = "DATABASE_URL";
    internal const string ExplicitSetting = "ConnectionStrings:Default";

    public static string Setting(IConfiguration config, bool migrateOnly) =>
        migrateOnly && ProductionOptions.Present(config[DirectUrl]) ? DirectUrl :
        ProductionOptions.Present(config.GetConnectionString("Default")) ? ExplicitSetting : RuntimeUrl;

    public static string? Read(IConfiguration config, bool migrateOnly = false)
    {
        var setting = Setting(config, migrateOnly);
        var value = config[setting];
        if (setting == ExplicitSetting)
        {
            return ValidExplicit(value) ? value : null;
        }
        return TryConvertUrl(value, pooled: setting == RuntimeUrl, out var connection) ? connection : null;
    }

    public static string ValidationMessage(string setting) => setting switch
    {
        ExplicitSetting => "ConnectionStrings:Default must be an Npgsql connection string with Host, Database and Username.",
        DirectUrl => "DATABASE_URL_DIRECT must be an unpooled PostgreSQL URI with a host, database, username and supported connection options.",
        _ => "DATABASE_URL must be a PostgreSQL URI with a host, database, username and supported connection options."
    };

    public static bool TryConvertUrl(string? value, bool pooled, out string? connection)
    {
        connection = null;
        if (value is null || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '\\' or '#') ||
            !HasValidEscapes(value) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("postgres" or "postgresql") ||
            uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            uri.Port is 0 or > 65535)
        {
            return false;
        }

        var host = uri.IdnHost;
        if (!pooled && host.TrimEnd('.').EndsWith(".neon.tech", StringComparison.OrdinalIgnoreCase) &&
            host.Split('.', 2)[0].EndsWith("-pooler", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Split escaped components before decoding so encoded separators remain part of the value.
        var userInfo = uri.GetComponents(UriComponents.UserInfo, UriFormat.UriEscaped).Split(':', 2);
        var user = Uri.UnescapeDataString(userInfo[0]);
        var password = userInfo.Length == 2 ? Uri.UnescapeDataString(userInfo[1]) : null;
        var path = uri.GetComponents(UriComponents.Path, UriFormat.UriEscaped);
        var database = Uri.UnescapeDataString(path);
        if (!ProductionOptions.Present(user) || !ProductionOptions.Present(database) || path.Contains('/') ||
            user.Contains('\0') || password?.Contains('\0') == true || database.Contains('\0'))
        {
            return false;
        }

        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = uri.Port == -1 ? 5432 : uri.Port,
            Database = database,
            Username = user,
            Password = password,
            SslMode = SslMode.Require,
            Timeout = 30,
            CommandTimeout = 30
        };

        if (pooled)
        {
            settings.Pooling = true;
            settings.MaxPoolSize = 10;
            settings.NoResetOnClose = true;
            settings.Multiplexing = false;
            settings.MaxAutoPrepare = 0;
            settings.KeepAlive = 0;
            settings.TcpKeepAlive = true;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = parameter.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            if (pair.Length != 2 || !seen.Add(key) ||
                !SetOption(settings, key.ToLowerInvariant(), Uri.UnescapeDataString(pair[1]).ToLowerInvariant()))
            {
                return false;
            }
        }

        connection = settings.ConnectionString;
        return true;
    }

    private static bool SetOption(NpgsqlConnectionStringBuilder settings, string key, string value)
    {
        switch ((key, value))
        {
            case ("sslmode", "disable"): settings.SslMode = SslMode.Disable; break;
            case ("sslmode", "allow"): settings.SslMode = SslMode.Allow; break;
            case ("sslmode", "prefer"): settings.SslMode = SslMode.Prefer; break;
            case ("sslmode", "require"): settings.SslMode = SslMode.Require; break;
            case ("sslmode", "verify-ca"): settings.SslMode = SslMode.VerifyCA; break;
            case ("sslmode", "verify-full"): settings.SslMode = SslMode.VerifyFull; break;
            case ("channel_binding", "disable"): settings.ChannelBinding = ChannelBinding.Disable; break;
            case ("channel_binding", "prefer"): settings.ChannelBinding = ChannelBinding.Prefer; break;
            case ("channel_binding", "require"): settings.ChannelBinding = ChannelBinding.Require; break;
            default: return false;
        }
        return true;
    }

    private static bool HasValidEscapes(string value)
    {
        for (var index = value.IndexOf('%'); index >= 0; index = value.IndexOf('%', index + 3))
        {
            if (index + 2 >= value.Length || !Uri.IsHexDigit(value[index + 1]) || !Uri.IsHexDigit(value[index + 2]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ValidExplicit(string? value)
    {
        if (!ProductionOptions.Present(value))
        {
            return false;
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(value);
            return ProductionOptions.Present(connection.Host) && ProductionOptions.Present(connection.Database) &&
                ProductionOptions.Present(connection.Username) && connection.Port is > 0 and <= 65535;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            return false;
        }
    }
}
