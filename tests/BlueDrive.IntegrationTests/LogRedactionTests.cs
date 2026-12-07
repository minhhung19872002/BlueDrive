using BlueDrive.Api.Infrastructure;
using FluentAssertions;

namespace BlueDrive.IntegrationTests;

/// <summary>Request logs keep the route but never the bearer secret in a share link, public form or signed download path.</summary>
public class LogRedactionTests
{
    [Theory]
    [InlineData("/s/AbC123secret", "/s/***")]
    [InlineData("/forms/f0rmT0ken", "/forms/***")]
    [InlineData("/api/v1/public/s/AbC123secret", "/api/v1/public/s/***")]
    [InlineData("/api/v1/public/s/AbC123secret/items/42/content", "/api/v1/public/s/***/items/42/content")]
    [InlineData("/api/v1/content/eyJhbGciOi.payload.sig", "/api/v1/content/***")]
    [InlineData("/api/v1/list-forms/f0rmT0ken/submit", "/api/v1/list-forms/***/submit")]
    [InlineData("/API/V1/Content/Secret", "/API/V1/Content/***")]
    [InlineData("/api/v1/office/public-config/AbC123secret", "/api/v1/office/public-config/***")]
    public void Secrets_in_the_path_are_masked(string path, string logged) => LogRedaction.Path(path).Should().Be(logged);

    [Theory]
    [InlineData("/api/v1/files/0198c2c4-0000-7000-8000-000000000001")]
    [InlineData("/api/v1/public/sites")]
    [InlineData("/api/v1/contents")]
    [InlineData("/sites/hr/s/page")]
    [InlineData("/s")]
    [InlineData("")]
    public void Other_paths_are_logged_as_they_are(string path) => LogRedaction.Path(path).Should().Be(path);
}
