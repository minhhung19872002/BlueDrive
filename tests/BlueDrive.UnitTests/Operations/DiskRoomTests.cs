using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Monitoring;
using FluentAssertions;

namespace BlueDrive.UnitTests.Operations;

/// <summary>Review B2: an upload that would eat into the disk's reserve is refused with 507 before any byte is taken.</summary>
public class DiskRoomTests
{
    private sealed class Disk(long free, long reserve) : IDiskInfo
    {
        public long FreeBytes() => free;
        public long TotalBytes() => free * 2;
        public long ReserveBytes() => reserve;
    }

    [Fact]
    public void An_upload_within_the_free_space_above_the_reserve_passes() => DiskRoom.Ensure(new Disk(10_000, 2_000), 8_000);

    [Fact]
    public void An_upload_eating_into_the_reserve_is_refused_with_507()
    {
        var act = () => DiskRoom.Ensure(new Disk(10_000, 2_000), 8_001);
        act.Should().Throw<AppException>().Which.StatusCode.Should().Be(507);
    }

    [Fact]
    public void An_unknown_free_space_does_not_block() => DiskRoom.Ensure(new Disk(-1, 2_000), long.MaxValue / 4);
}
