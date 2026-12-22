using BlueDrive.Application.Features.Access;
using BlueDrive.Domain.Entities;
using FluentAssertions;

namespace BlueDrive.UnitTests.Security;

/// <summary>OD-187: what counts as sensitive content, and what only looks like it. The numbers are published test numbers or made up.</summary>
public class ContentDetectorTests
{
    [Theory]
    [InlineData("credit_card", "Thẻ 4111 1111 1111 1111 hết hạn 12/28", 1)]
    [InlineData("credit_card", "4111-1111-1111-1111 123", 1)] // with its security code
    [InlineData("credit_card", "378282246310005 và 5555555555554444", 2)]
    [InlineData("credit_card", "4111 1111 1111 1112", 0)] // wrong check digit
    [InlineData("credit_card", "Mã đơn 1234567890123456", 0)]
    [InlineData("iban", "IBAN: GB82 WEST 1234 5698 7654 32.", 1)]
    [InlineData("iban", "GB82 WEST 1234 5698 7654 33", 0)]
    [InlineData("vn_citizen_id", "Số CCCD: 001 099 123 456, cấp tại Hà Nội", 1)]
    [InlineData("vn_citizen_id", "Căn cước công dân 079203001234", 1)]
    [InlineData("vn_citizen_id", "Số vận đơn 079203001234", 0)] // nothing says it is an identity number
    [InlineData("vn_citizen_id", "CCCD 099203001234", 0)] // no such province
    [InlineData("vn_tax_code", "MST: 0300588569", 1)]
    [InlineData("vn_tax_code", "Mã số thuế 0300588560", 0)]
    [InlineData("vn_social_insurance", "Sổ BHXH số 0123456789", 1)]
    [InlineData("passport", "Hộ chiếu C1234567", 1)]
    [InlineData("passport", "Phòng C1234567", 0)]
    [InlineData("us_ssn", "SSN 219-09-9999", 1)]
    [InlineData("us_ssn", "000-12-3456 666-12-3456 2026-12-22", 0)]
    [InlineData("phone", "0966 123 456, +84912345678, 0912.345.678", 3)]
    [InlineData("email", "an@example.com; AN@example.com; binh.le@mail.example.vn", 2)]
    [InlineData("nothing_known", "4111 1111 1111 1111", 0)]
    public void Values_are_counted_once_and_only_when_they_can_be_real(string kind, string text, int expected) =>
        ContentDetectors.Count(kind, ContentDetectors.Fold(text), 1000).Should().Be(expected);

    [Fact]
    public void Phrases_match_whole_words_without_accents()
    {
        var text = ContentDetectors.Fold("Bảng LƯƠNG tháng 12. Chất lượng tốt.");
        ContentDetectors.ContainsPhrase(text, "bảng lương").Should().BeTrue();
        ContentDetectors.ContainsPhrase(text, "luong thang").Should().BeTrue();
        ContentDetectors.ContainsPhrase(text, "at luong").Should().BeFalse();
        ContentDetectors.ContainsPhrase(text, "  ").Should().BeFalse();
    }

    [Fact]
    public void A_label_needs_enough_values_of_one_kind_or_one_phrase()
    {
        var label = new SensitivityLabel { AutoDetectors = ["phone", "email"], AutoKeywords = ["bảng lương"], AutoMinCount = 2 };
        AutoLabeler.Match(label, ContentDetectors.Fold("0966123456 và an@example.com")).Should().BeEmpty("one of each is not two of a kind");
        AutoLabeler.Match(label, ContentDetectors.Fold("0966123456, 0912345678")).Should().Equal(new Dictionary<string, int> { ["phone"] = 2 });
        AutoLabeler.Match(label, ContentDetectors.Fold("Bảng lương")).Should().ContainKey("keywords");
    }

    [Fact]
    public void A_long_document_is_read_quickly()
    {
        var text = ContentDetectors.Fold(string.Concat(Enumerable.Repeat("0123 4567 8901 a1b2 c3d4 e5f6 aa12 bb34 @x.y 09-12-", 4000)))[..200_000];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var kind in ContentDetectors.Names) ContentDetectors.Count(kind, text, 1000);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }
}
