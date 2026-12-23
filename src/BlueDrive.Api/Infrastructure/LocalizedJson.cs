using System.Text.Json.Serialization.Metadata;
using BlueDrive.Application.Localization;

namespace BlueDrive.Api.Infrastructure;

/// <summary>Writes the properties marked <see cref="LocalizedAttribute"/> in the language of the request (nothing else reads or keeps JSON this way).</summary>
public static class LocalizedJson
{
    public static void Modify(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object) return;
        foreach (var property in type.Properties)
        {
            if (property.Get is not { } get || property.AttributeProvider?.IsDefined(typeof(LocalizedAttribute), true) != true) continue;
            property.Get = o => get(o) switch
            {
                string text => LabelText.Localize(text),
                List<string> texts => texts.ConvertAll(LabelText.Localize),
                IReadOnlyList<string> texts => texts.Select(LabelText.Localize).ToArray(),
                var other => other,
            };
        }
    }
}
