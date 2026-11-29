using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Sites;
using FluentAssertions;

namespace BlueDrive.UnitTests.Sites;

/// <summary>BlueSite rules that need no database: theme contrast (spec 14.9), addresses (S-107), header / navigation / regional settings.</summary>
public class SiteRulesTests
{
    [Fact]
    public void Every_built_in_theme_reaches_WCAG_AA_contrast()
    {
        foreach (var theme in BuiltInThemes.All)
            theme.Palette.Problems().Should().BeEmpty($"theme {theme.Name} must read at 4.5:1 everywhere");
    }

    [Theory]
    [InlineData("#000000", "#ffffff", 21.0)]
    [InlineData("#ffffff", "#ffffff", 1.0)]
    [InlineData("#767676", "#ffffff", 4.54)]
    public void Contrast_ratio_follows_WCAG(string a, string b, double expected) =>
        ThemePalette.Contrast(a, b).Should().BeApproximately(expected, 0.01);

    [Fact]
    public void A_low_contrast_theme_is_refused()
    {
        var bad = new ThemePalette { Text = "#999999", Background = "#ffffff" };
        bad.Invoking(p => p.Validate()).Should().Throw<AppException>().WithMessage("*4,5:1*");
    }

    [Theory]
    [InlineData("du-an-alpha", null)]
    [InlineData("o'brien.team_1", null)]
    [InlineData("a", "*2 đến 100*")]
    [InlineData(".hidden", "*dấu chấm*")]
    [InlineData("end.", "*dấu chấm*")]
    [InlineData("a..b", "*hai dấu chấm*")]
    [InlineData("Có dấu", "*chữ thường*")]
    [InlineData("admin", "*dành riêng*")]
    public void Site_addresses_follow_the_rules(string alias, string? problem)
    {
        var found = SiteAliases.Problem(alias);
        if (problem is null) found.Should().BeNull();
        else found.Should().Match(problem);
    }

    [Theory]
    [InlineData("Dự án Alpha 2026", "du-an-alpha-2026")]
    [InlineData("  Phòng Kế hoạch & Tài chính ", "phong-ke-hoach-tai-chinh")]
    public void An_address_is_suggested_from_the_name(string title, string alias) => SiteAliases.Suggest(title).Should().Be(alias);

    [Fact]
    public void Header_navigation_and_regional_settings_are_checked()
    {
        new SiteHeader { Layout = "huge" }.Invoking(h => h.Validate()).Should().Throw<AppException>();
        new SiteHeader { Background = new HeaderBackground { Kind = "image" } }.Invoking(h => h.Validate()).Should().Throw<AppException>("an image background needs an image");
        new SiteNavigationSettings { Orientation = "vertical", Style = "mega" }.Invoking(n => n.Validate()).Should().Throw<AppException>();
        new SiteRegional { TimeZone = "Mars/Olympus" }.Invoking(r => r.Validate()).Should().Throw<AppException>();
        new SiteRegional { WorkStart = "18:00", WorkEnd = "08:00" }.Invoking(r => r.Validate()).Should().Throw<AppException>();
        var ok = new SiteRegional { TimeZone = "Asia/Ho_Chi_Minh", Locale = "vi-VN", WorkDays = [5, 1, 1] };
        ok.Validate();
        ok.WorkDays.Should().Equal(1, 5);
        new SiteLanguages { Default = "xx" }.Invoking(l => l.Validate()).Should().Throw<AppException>();
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("//evil.example")]
    public void Navigation_refuses_unsafe_links(string url) =>
        FluentActions.Invoking(() => SiteNavigation.CheckUrl(url)).Should().Throw<AppException>();

    [Theory]
    [InlineData("/sites/news/contents")]
    [InlineData("https://example.com/a?b=c")]
    [InlineData("mailto:team@example.com")]
    public void Navigation_accepts_safe_links(string url) => SiteNavigation.CheckUrl(url).Should().NotBeEmpty();
}
