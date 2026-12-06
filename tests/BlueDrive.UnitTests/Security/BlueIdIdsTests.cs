using BlueDrive.Application.Abstractions;
using FluentAssertions;
using Xunit;

namespace BlueDrive.UnitTests.Security;

/// <summary>R14 (contract docs/05 section 1 rule 4): BlueID identifiers are opaque strings compared whole; BlueDrive keeps them as uuid only
/// when the Guid writes back exactly the string BlueID sent, and refuses any other form instead of normalising it.</summary>
public class BlueIdIdsTests
{
    [Fact]
    public void The_form_BlueID_sends_reads_back_unchanged()
    {
        const string sub = "01a24853-ccb9-79e0-aff5-9edb3a248a8d";
        BlueIdIds.TryParse(sub, out var id).Should().BeTrue();
        id.ToString().Should().Be(sub, "what is written back and compared is the string BlueID sent");
        Tenancy.FromBlueId(sub).Should().Be(id);
    }

    [Theory]
    [InlineData("01A24853-CCB9-79E0-AFF5-9EDB3A248A8D")] // another case: a different string for BlueID
    [InlineData("01a24853ccb979e0aff59edb3a248a8d")]     // no hyphens
    [InlineData("{01a24853-ccb9-79e0-aff5-9edb3a248a8d}")]
    [InlineData(" 01a24853-ccb9-79e0-aff5-9edb3a248a8d")]
    [InlineData("user-42")]                              // not a uuid at all
    [InlineData("")]
    [InlineData(null)]
    public void Any_other_form_is_refused_not_normalised(string? value)
    {
        BlueIdIds.TryParse(value, out var id).Should().BeFalse();
        id.Should().Be(Guid.Empty);
        Tenancy.FromBlueId(value).Should().BeNull();
    }
}
