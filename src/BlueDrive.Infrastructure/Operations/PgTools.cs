using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace BlueDrive.Infrastructure.Operations;

/// <summary>Database dump / restore used by backups (pg_dump custom format, pg_restore --clean).</summary>
public interface IPgTools
{
    Task DumpAsync(string path, CancellationToken ct);
    Task RestoreAsync(string path, CancellationToken ct);
}

/// <summary>Runs the pg_dump / pg_restore binaries installed next to the worker (deploy/worker image).</summary>
public sealed class ProcessPgTools(IOptions<BackupOptions> options, IConfiguration config, ILogger<ProcessPgTools> logger) : IPgTools
{
    public async Task DumpAsync(string path, CancellationToken ct)
    {
        var (code, err) = await RunAsync(options.Value.PgDump, ["-Fc", "--no-owner", "-f", path], ct);
        if (code != 0) throw new IOException($"pg_dump lỗi: {err}");
    }

    public async Task RestoreAsync(string path, CancellationToken ct)
    {
        // pg_restore --clean reports harmless errors (objects that did not exist yet) with a non-zero exit code.
        var (code, err) = await RunAsync(options.Value.PgRestore, ["--clean", "--if-exists", "--no-owner", path], ct);
        if (code != 0) logger.LogWarning("pg_restore cảnh báo: {Err}", err);
    }

    private Task<(int Code, string Error)> RunAsync(string exe, string[] extra, CancellationToken ct)
    {
        var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("Default"));
        string[] args = ["-h", cs.Host ?? "localhost", "-p", cs.Port.ToString(), "-U", cs.Username ?? "", "-d", cs.Database ?? "", .. extra];
        return BoundedProcess.RunAsync(exe, args, new Dictionary<string, string> { ["PGPASSWORD"] = cs.Password ?? "" },
            TimeSpan.FromMinutes(Math.Max(1, options.Value.PgTimeoutMinutes)), ct);
    }
}

/// <summary>
/// An external tool with a time limit: a dump or restore stuck on a lock or a dead network would otherwise hold a worker of the
/// maintenance queue for ever and stop every later backup. Past the limit, or when the job is cancelled, the whole process tree is
/// killed; the limit surfaces as <see cref="TimeoutException"/> so the backup is marked failed and the administrators alerted.
/// </summary>
public static class BoundedProcess
{
    public static async Task<(int Code, string Error)> RunAsync(string exe, IEnumerable<string> args, IReadOnlyDictionary<string, string>? env,
        TimeSpan limit, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) psi.Environment[k] = v;
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Không chạy được {exe}.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            var stdout = p.StandardOutput.ReadToEndAsync(timeout.Token);
            var err = await p.StandardError.ReadToEndAsync(timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
            await stdout;
            return (p.ExitCode, err.Trim());
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already exited */ }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"{Path.GetFileName(exe)} chạy quá {limit.TotalMinutes:0} phút, đã dừng.");
        }
    }
}
