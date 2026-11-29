using BlueDrive.Application.Features.Search;
using FluentAssertions;
using Xunit;

namespace BlueDrive.UnitTests.Sites;

/// <summary>BlueSite Phase 7: tokens of the unified search (spec 6.8 multilingual rules).</summary>
public class SearchTokensTests
{
    [Fact]
    public void Latin_text_is_unaccented_and_case_folded() =>
        SearchText.Tokens("Báo Cáo QUÝ 2025, Hà Nội").Should().Equal("bao", "cao", "quy", "2025", "ha", "noi");

    [Fact]
    public void Unspaced_scripts_become_bigrams_and_mixed_words_are_split() =>
        SearchText.Tokens("東京都 abc東京").Should().Equal("東京", "京都", "abc", "東京");

    [Fact]
    public void A_single_unspaced_character_stays_whole_and_the_limit_applies()
    {
        SearchText.Tokens("東").Should().Equal("東");
        SearchText.Tokens("a b c d e", 3).Should().HaveCount(3);
    }

    [Fact]
    public void Snippets_mark_matches_on_the_original_text_and_encode_html()
    {
        var s = UnifiedSearchHandlers.Snippet("<b>Kế hoạch</b> báo cáo quý", SearchText.Tokens("bao cao"));
        s.Should().Contain("<mark>báo</mark> <mark>cáo</mark>").And.Contain("&lt;b&gt;");
        UnifiedSearchHandlers.Snippet(new string('x', 500) + " báo cáo", ["bao"]).Should().StartWith("…");
    }
}
