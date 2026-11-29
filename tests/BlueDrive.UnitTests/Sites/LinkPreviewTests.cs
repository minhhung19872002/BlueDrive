using System.Net;
using BlueDrive.Infrastructure.Content;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>News links (spec 6.5.1): the server never fetches internal addresses (SSRF).</summary>
public class LinkPreviewTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.1.1", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("::1", true)]
    [InlineData("fd00::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("2606:4700:4700::1111", false)]
    public void Internal_addresses_are_refused(string ip, bool refused) => LinkPreviewService.IsInternal(IPAddress.Parse(ip)).Should().Be(refused);
}
