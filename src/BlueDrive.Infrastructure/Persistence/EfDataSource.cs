using Npgsql;

namespace BlueDrive.Infrastructure.Persistence;

/// <summary>
/// The connection pool of the EF context, apart from the shared <see cref="NpgsqlDataSource"/> (which also serves the realtime LISTEN
/// connection). EF takes a connection for each query and Npgsql resets it with DISCARD ALL every time by default (500-user k6 run on
/// 5 million items: ~18 resets per request, 115 requests/s with the database saturated). The application keeps no session state (only
/// transaction-scoped settings and advisory locks), so EF's connections are not reset: 153 requests/s on the same machine.
/// <para>
/// "Max Auto Prepare=50" in the connection string also keeps frequent statements prepared per connection (264 requests/s), but a
/// prepared statement fails ("cached plan must not change result type") after the schema changes underneath it — a database restore or
/// DDL run outside the application while the API runs — until the API restarts. It is left to the operator (docs/huong-dan-quan-tri.md).
/// </para>
/// </summary>
public sealed record EfDataSource(NpgsqlDataSource Value)
{
    /// <summary>A setting given in the connection string wins (an operator can turn it back off).</summary>
    public static string Tune(string connectionString)
    {
        var b = new NpgsqlConnectionStringBuilder(connectionString);
        var given = connectionString.ToLowerInvariant();
        if (!given.Contains("no reset on close") && !given.Contains("noresetonclose")) b.NoResetOnClose = true;
        return b.ConnectionString;
    }
}
