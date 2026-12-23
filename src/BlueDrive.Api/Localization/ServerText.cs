using System.Reflection;
using System.Text.Json;
using BlueDrive.Application.Localization;

namespace BlueDrive.Api.Localization;

/// <summary>
/// Messages the API sends back (ProblemDetails title, detail and field errors) in the language of the request. The code writes them in
/// Vietnamese; <c>ServerText.en.json</c> maps each Vietnamese message — or message template, with <c>{0}</c>, <c>{1}</c>… where the code
/// interpolates a value — to English. English is the default: only a request whose <c>Accept-Language</c> starts with <c>vi</c> keeps the
/// Vietnamese text. A message missing from the catalogue is sent as written (the unit test <c>ServerTextCatalogueTests</c> keeps it complete).
/// </summary>
public static class ServerText
{
    private static readonly Lazy<TextCatalogue> English = new(Load);

    /// <summary>Sets the language of the current request (called once, before the exception handler).</summary>
    public static void UseLanguageOf(HttpContext ctx) => RequestLanguage.Vietnamese = IsVietnamese(ctx.Request.Headers.AcceptLanguage.ToString());

    public static bool IsVietnamese(string acceptLanguage)
    {
        var first = acceptLanguage.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        return first.StartsWith("vi", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The message in the current request's language.</summary>
    public static string Localize(string message) => RequestLanguage.Vietnamese || string.IsNullOrEmpty(message) ? message : ToEnglish(message);

    /// <summary>English of a Vietnamese message: an exact entry, else the first template whose fixed text matches (its values translated too).</summary>
    public static string ToEnglish(string message) => English.Value.Find(message) ?? message;

    /// <summary>Every Vietnamese message the catalogue knows (for the completeness test).</summary>
    public static IReadOnlyCollection<string> Known => English.Value.Known;

    private static TextCatalogue Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BlueDrive.Api.Localization.ServerText.en.json")
            ?? throw new InvalidOperationException("ServerText.en.json is not embedded.");
        return new TextCatalogue(JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? []);
    }
}
