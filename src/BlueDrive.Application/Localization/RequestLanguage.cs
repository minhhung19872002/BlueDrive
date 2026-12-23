namespace BlueDrive.Application.Localization;

/// <summary>
/// The language of the request being answered: English unless <c>Accept-Language</c> starts with <c>vi</c>. The API sets it once per request;
/// background work has none and writes English.
/// </summary>
public static class RequestLanguage
{
    private static readonly AsyncLocal<bool> Current = new();

    public static bool Vietnamese { get => Current.Value; set => Current.Value = value; }
}
