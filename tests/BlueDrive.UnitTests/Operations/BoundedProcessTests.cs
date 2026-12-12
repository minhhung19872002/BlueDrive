using BlueDrive.Infrastructure.Operations;
using FluentAssertions;

namespace BlueDrive.UnitTests.Operations;

/// <summary>Review B5 (docs/review/2026-11-04-concurrency-resource-review.md): pg_dump / pg_restore run with a time limit.</summary>
public class BoundedProcessTests
{
    private static (string Exe, string[] Args) Sleep(int seconds) => OperatingSystem.IsWindows()
        ? ("powershell", ["-NoProfile", "-Command", $"Start-Sleep -Seconds {seconds}"])
        : ("sleep", [seconds.ToString()]);

    [Fact]
    public async Task A_process_past_its_limit_is_killed_and_reported_as_a_timeout()
    {
        var (exe, args) = Sleep(60);
        var started = DateTime.UtcNow;
        var run = () => BoundedProcess.RunAsync(exe, args, null, TimeSpan.FromSeconds(2), CancellationToken.None);
        await run.Should().ThrowAsync<TimeoutException>();
        (DateTime.UtcNow - started).Should().BeLessThan(TimeSpan.FromSeconds(30), "the process is killed, not waited for");
    }

    [Fact]
    public async Task Cancelling_the_job_still_cancels()
    {
        var (exe, args) = Sleep(60);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var run = () => BoundedProcess.RunAsync(exe, args, null, TimeSpan.FromHours(1), cts.Token);
        await run.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_process_within_its_limit_returns_its_exit_code()
    {
        var (exe, args) = Sleep(0);
        (await BoundedProcess.RunAsync(exe, args, null, TimeSpan.FromMinutes(1), CancellationToken.None)).Code.Should().Be(0);
    }
}
