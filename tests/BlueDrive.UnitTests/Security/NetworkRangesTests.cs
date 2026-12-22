using System.Net;
using BlueDrive.Application.Security;
using FluentAssertions;

namespace BlueDrive.UnitTests.Security;

public class NetworkRangesTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7", true)]
    [InlineData("203.0.113.7", "203.0.113.8", false)]
    [InlineData("203.0.113.7/24", "203.0.113.200", true)]
    [InlineData("203.0.113.0/25", "203.0.113.128", false)]
    [InlineData("10.0.0.0/8", "::ffff:10.1.2.3", true)]
    [InlineData("2001:db8::/33", "2001:db8:7fff::1", true)]
    [InlineData("2001:db8::/33", "2001:db8:8000::1", false)]
    [InlineData("0.0.0.0/0", "::1", false)]
    public void An_address_is_in_a_range(string range, string address, bool expected) =>
        NetworkRanges.Contains([range], IPAddress.Parse(address)).Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData("office")]
    [InlineData("10")]
    [InlineData("203.0.113.0/33")]
    [InlineData("203.0.113.0/-1")]
    [InlineData("203.0.113.0/24/1")]
    public void What_is_no_range_is_refused(string text) => NetworkRanges.TryParse(text, out _, out _).Should().BeFalse();

    [Fact]
    public void An_unknown_address_is_nowhere() => NetworkRanges.Contains(["0.0.0.0/0"], null).Should().BeFalse();
}
