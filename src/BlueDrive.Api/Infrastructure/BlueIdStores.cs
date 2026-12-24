using System.Security.Claims;
using BlueID.AspNetCore;
using Npgsql;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// BlueID revocations shared by every API node (docs/chuyen-sang-blueid.md 3.4; the stack has no Valkey): rows of
/// <c>blueid_revocations</c>. Every request checks its token, so each node keeps the table in memory and reads what was recorded since at most
/// once a second — a revocation recorded on another node takes effect here within about a second, well inside BlueID's 5 s target.
/// Person and session revocations are kept <see cref="Retention"/> (contract 7.5, 1.69: longer than a web session nobody uses stays
/// valid, <see cref="BlueIdSettings.WebSessionLifetime"/>, or a revoked person could come back with the old cookie); a suspended or deleted tenant stays until <c>tenant.resumed</c>. The rules of BlueID docs/11 7 "IBlueIdRevocations" (1.20): a person's
/// tokens issued at or before <c>toe</c>, every token of a session, every token of a tenant; never weakened by an older event.
/// </summary>
public sealed class PgBlueIdRevocations(NpgsqlDataSource dataSource, TimeProvider clock) : IBlueIdRevocations
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(31);

    private static readonly TimeSpan ReloadEvery = TimeSpan.FromSeconds(1);
    /// <summary>The whole table again now and then: what is past its retention leaves the memory.</summary>
    private static readonly TimeSpan ReloadAllEvery = TimeSpan.FromMinutes(10);
    /// <param name="LoadedAt">By the application's clock.</param>
    /// <param name="ReadAt">By the database's clock, which also writes <c>recorded_at</c>.</param>
    private sealed record Snapshot(Dictionary<string, Revocation> Users, Dictionary<string, Revocation> Sessions, Dictionary<string, Revocation> Tenants,
        DateTimeOffset LoadedAt, DateTimeOffset AllLoadedAt, DateTime ReadAt);

    private volatile Snapshot? _snapshot;
    private readonly SemaphoreSlim _reload = new(1, 1);

    public async Task RevokeUserAsync(string tid, string sub, DateTimeOffset toe, string reason, CancellationToken ct)
    {
        // A later revocation of the same person wins; an older one arriving late changes nothing.
        await ExecAsync("""
            INSERT INTO blueid_revocations (kind, key, reason, toe, recorded_at) VALUES ('user', @key, @reason, @toe, now())
            ON CONFLICT (kind, key) DO UPDATE SET reason = EXCLUDED.reason, toe = EXCLUDED.toe, recorded_at = EXCLUDED.recorded_at WHERE blueid_revocations.toe <= EXCLUDED.toe
            """, ct, ("key", sub), ("reason", reason), ("toe", toe.UtcDateTime));
        // The phones signed in before it get no more notifications (OD-172).
        if (Guid.TryParse(sub, out var person))
            await ExecAsync("DELETE FROM push_devices WHERE user_id = @person AND last_seen_at <= @toe", ct, ("person", person), ("toe", toe.UtcDateTime));
        await TrimAsync(ct);
    }

    public async Task RevokeSessionsAsync(IEnumerable<string> sids, DateTimeOffset toe, string reason, CancellationToken ct)
    {
        foreach (var sid in sids.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal))
        {
            await ExecAsync("""
                INSERT INTO blueid_revocations (kind, key, reason, toe, recorded_at) VALUES ('session', @key, @reason, @toe, now())
                ON CONFLICT (kind, key) DO UPDATE SET reason = EXCLUDED.reason, toe = EXCLUDED.toe, recorded_at = EXCLUDED.recorded_at WHERE blueid_revocations.toe <= EXCLUDED.toe
                """, ct, ("key", sid), ("reason", reason), ("toe", toe.UtcDateTime));
            await ExecAsync("DELETE FROM push_devices WHERE session_id = @key", ct, ("key", sid));
        }
        await TrimAsync(ct);
    }

    public Task SuspendTenantAsync(string tid, DateTimeOffset toe, CancellationToken ct) => ExecAsync("""
        INSERT INTO blueid_revocations (kind, key, reason, toe, recorded_at) VALUES ('tenant', @key, 'tenant_suspended', @toe, now())
        ON CONFLICT (kind, key) DO UPDATE SET toe = EXCLUDED.toe, recorded_at = EXCLUDED.recorded_at WHERE blueid_revocations.toe <= EXCLUDED.toe
        """, ct, ("key", tid), ("toe", toe.UtcDateTime));

    public Task ResumeTenantAsync(string tid, CancellationToken ct) =>
        ExecAsync("DELETE FROM blueid_revocations WHERE kind = 'tenant' AND key = @key", ct, ("key", tid));

    public async Task<Revocation?> CheckAsync(ClaimsPrincipal token, CancellationToken ct)
    {
        var s = await CurrentAsync(ct);
        if (token.FindFirst("tid")?.Value is { } tid && s.Tenants.TryGetValue(tid, out var tenant)) return tenant;
        if (token.FindFirst("sid")?.Value is { } sid && s.Sessions.TryGetValue(sid, out var session)) return session;
        // A person's revocation covers what was issued up to the event (contract 7.5): a sign-in after it is good again.
        if (token.FindFirst("sub")?.Value is { } sub && s.Users.TryGetValue(sub, out var user)
            && long.TryParse(token.FindFirst("iat")?.Value, out var iat) && DateTimeOffset.FromUnixTimeSeconds(iat) <= user.Toe)
            return user;
        return null;
    }

    private async ValueTask<Snapshot> CurrentAsync(CancellationToken ct)
    {
        var s = _snapshot;
        if (s is not null && clock.GetUtcNow() - s.LoadedAt < ReloadEvery) return s;
        // One reload at a time; the others keep the last snapshot (they never wait, except for the very first load).
        if (s is not null && !await _reload.WaitAsync(0, ct)) return s;
        if (s is null) await _reload.WaitAsync(ct);
        try
        {
            if (_snapshot is { } fresh && clock.GetUtcNow() - fresh.LoadedAt < ReloadEvery) return fresh;
            return _snapshot = await LoadAsync(_snapshot, ct);
        }
        finally
        {
            _reload.Release();
        }
    }

    private async Task<Snapshot> LoadAsync(Snapshot? last, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (last is not null && now - last.AllLoadedAt >= ReloadAllEvery) last = null;
        // The tenants whole every time (few, and one that is resumed goes away); people and sessions only what is new. The ten seconds
        // before the last read again: a row may become visible after a later one.
        await using var cmd = dataSource.CreateCommand(last is null
            ? "SELECT now(); SELECT kind, key, reason, toe FROM blueid_revocations WHERE kind = 'tenant' OR toe >= @since"
            : "SELECT now(); SELECT kind, key, reason, toe FROM blueid_revocations WHERE kind = 'tenant' OR recorded_at >= @since");
        cmd.Parameters.AddWithValue("since", last is null ? (now - Retention).UtcDateTime : last.ReadAt.AddSeconds(-10));
        // Requests read the last snapshot meanwhile: its dictionaries are copied before the first change.
        Dictionary<string, Revocation> users = last?.Users ?? new(StringComparer.Ordinal), sessions = last?.Sessions ?? new(StringComparer.Ordinal);
        var tenants = new Dictionary<string, Revocation>(StringComparer.Ordinal);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var readAt = r.GetDateTime(0);
        await r.NextResultAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var (kind, key) = (r.GetString(0), r.GetString(1));
            var rev = new Revocation(r.GetString(2), new DateTimeOffset(DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc)));
            if (kind == "user") Put(ref users, last?.Users, key, rev);
            else if (kind == "session") Put(ref sessions, last?.Sessions, key, rev);
            else tenants[key] = rev;
        }
        return new Snapshot(users, sessions, tenants, now, last?.AllLoadedAt ?? now, readAt);

        static void Put(ref Dictionary<string, Revocation> into, Dictionary<string, Revocation>? shared, string key, Revocation rev)
        {
            if (into.TryGetValue(key, out var known) && known.Toe == rev.Toe && known.Reason == rev.Reason) return;
            if (ReferenceEquals(into, shared)) into = new(into, StringComparer.Ordinal);
            into[key] = rev;
        }
    }

    private async Task ExecAsync(string sql, CancellationToken ct, params (string Name, object Value)[] args)
    {
        await using var cmd = dataSource.CreateCommand(sql);
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        await cmd.ExecuteNonQueryAsync(ct);
        _snapshot = null; // this node sees its own write at once
    }

    private DateTimeOffset _trimmedAt;

    private async Task TrimAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now - _trimmedAt < TimeSpan.FromMinutes(5)) return;
        _trimmedAt = now;
        await using var cmd = dataSource.CreateCommand("DELETE FROM blueid_revocations WHERE kind <> 'tenant' AND toe < @before");
        cmd.Parameters.AddWithValue("before", (now - Retention).UtcDateTime);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>
/// Events already handled, shared by every API node: <c>jti</c> kept 7 days (contract 7.1) and the highest <c>bid_seq</c> of each subject
/// (never lowered, one step with GREATEST) — the rules of BlueID docs/11 7 "IBlueIdEventStore". The package has no distributed lock
/// (docs/11 7, R13): one event may reach the handlers on two nodes, so BlueDrive's handler is idempotent.
/// </summary>
public sealed class PgBlueIdEventStore(NpgsqlDataSource dataSource, TimeProvider clock) : IBlueIdEventStore
{
    private DateTimeOffset _trimmedAt;

    public async Task<bool> SeenAsync(string jti, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("SELECT EXISTS (SELECT 1 FROM blueid_seen_events WHERE jti = @jti)");
        cmd.Parameters.AddWithValue("jti", jti);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<long> LastSeqAsync(string subjectType, string subjectId, CancellationToken ct)
    {
        await using var cmd = dataSource.CreateCommand("SELECT seq FROM blueid_subject_seqs WHERE subject_type = @t AND subject_id = @id");
        cmd.Parameters.AddWithValue("t", subjectType);
        cmd.Parameters.AddWithValue("id", subjectId);
        return await cmd.ExecuteScalarAsync(ct) is long seq ? seq : 0;
    }

    public async Task MarkAsync(string jti, string subjectType, string subjectId, long seq, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var batch = dataSource.CreateBatch();
        batch.BatchCommands.Add(Command("INSERT INTO blueid_seen_events (jti, received_at) VALUES (@jti, @at) ON CONFLICT (jti) DO NOTHING",
            ("jti", jti), ("at", now.UtcDateTime)));
        batch.BatchCommands.Add(Command("""
            INSERT INTO blueid_subject_seqs (subject_type, subject_id, seq) VALUES (@t, @id, @seq)
            ON CONFLICT (subject_type, subject_id) DO UPDATE SET seq = GREATEST(blueid_subject_seqs.seq, EXCLUDED.seq)
            """, ("t", subjectType), ("id", subjectId), ("seq", seq)));
        if (now - _trimmedAt > TimeSpan.FromHours(1))
        {
            _trimmedAt = now;
            batch.BatchCommands.Add(Command("DELETE FROM blueid_seen_events WHERE received_at < @before", ("before", now.AddDays(-7).UtcDateTime)));
        }
        await batch.ExecuteNonQueryAsync(ct);
    }

    private static NpgsqlBatchCommand Command(string sql, params (string Name, object Value)[] args)
    {
        var c = new NpgsqlBatchCommand(sql);
        foreach (var (name, value) in args) c.Parameters.AddWithValue(name, value);
        return c;
    }
}
