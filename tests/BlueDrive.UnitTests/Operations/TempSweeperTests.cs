using BlueDrive.Infrastructure.Storage;
using FluentAssertions;

namespace BlueDrive.UnitTests.Operations;

/// <summary>Review B7: temporary copies left behind by a killed process are removed after a day; fresh ones stay.</summary>
public class TempSweeperTests
{
    [Fact]
    public void Old_temporary_files_and_empty_folders_go_fresh_ones_stay()
    {
        var root = Path.Combine(Path.GetTempPath(), "sweep-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "mp-old"));
            var old = Path.Combine(root, "proc-old.mp4");
            var nested = Path.Combine(root, "mp-old", "part");
            var fresh = Path.Combine(root, "t-fresh");
            foreach (var p in new[] { old, nested, fresh }) File.WriteAllText(p, "x");
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(old, now.AddDays(-2));
            File.SetLastWriteTimeUtc(nested, now.AddDays(-2));
            Directory.SetLastWriteTimeUtc(Path.Combine(root, "mp-old"), now.AddDays(-2));

            TempSweeper.Sweep(root, TempSweeper.DefaultAge, now).Should().Be(2);
            File.Exists(fresh).Should().BeTrue();
            File.Exists(old).Should().BeFalse();
            // Emptying the folder just touched it: it goes on a later round, once it is old too.
            Directory.Exists(Path.Combine(root, "mp-old")).Should().BeTrue();
            TempSweeper.Sweep(root, TempSweeper.DefaultAge, now.AddDays(2)).Should().Be(1, "by then the fresh file is old as well");
            Directory.Exists(Path.Combine(root, "mp-old")).Should().BeFalse();
            TempSweeper.Sweep(Path.Combine(root, "missing"), TempSweeper.DefaultAge, now).Should().Be(0);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
