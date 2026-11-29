using System.Globalization;
using System.Text.Json;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Common;

namespace BlueDrive.Application.Features.Sites;

/// <summary>
/// A theme's colours (S-102). Every colour of a site goes through these tokens (spec 14.9); the pairs read together must reach the WCAG AA
/// contrast of 4.5:1 — checked by machine on every built-in theme (unit test) and on every theme an administrator saves.
/// </summary>
public sealed class ThemePalette
{
    /// <summary>Main colour: buttons, links, the header's "strong" background.</summary>
    public string Primary { get; set; } = "#0f6cbd";
    /// <summary>Text on <see cref="Primary"/>.</summary>
    public string OnPrimary { get; set; } = "#ffffff";
    public string Accent { get; set; } = "#c50f1f";
    public string Background { get; set; } = "#ffffff";
    public string Text { get; set; } = "#242424";
    /// <summary>Light tint used for the "soft" header and section backgrounds; <see cref="Text"/> is read on it.</summary>
    public string Soft { get; set; } = "#ebf3fc";
    /// <summary>Grey surface (the "neutral" background); <see cref="Text"/> is read on it.</summary>
    public string Neutral { get; set; } = "#f5f5f5";
    public string Link { get; set; } = "#0f6cbd";

    public static readonly (string Name, Func<ThemePalette, string> Fore, Func<ThemePalette, string> Back)[] Pairs =
    [
        ("text/background", p => p.Text, p => p.Background),
        ("onPrimary/primary", p => p.OnPrimary, p => p.Primary),
        ("text/soft", p => p.Text, p => p.Soft),
        ("text/neutral", p => p.Text, p => p.Neutral),
        ("link/background", p => p.Link, p => p.Background),
    ];

    public const double MinContrast = 4.5;

    /// <summary>Pairs below <see cref="MinContrast"/> with their ratio; colours must be #rrggbb.</summary>
    public IReadOnlyList<(string Pair, double Ratio)> Problems()
    {
        var list = new List<(string, double)>();
        foreach (var (name, fore, back) in Pairs)
        {
            var ratio = Contrast(fore(this), back(this));
            if (ratio < MinContrast) list.Add((name, Math.Round(ratio, 2)));
        }
        return list;
    }

    public void Validate()
    {
        foreach (var c in new[] { Primary, OnPrimary, Accent, Background, Text, Soft, Neutral, Link })
            if (!IsHex(c)) throw new AppException($"Màu \"{c}\" phải ở dạng #rrggbb.");
        var bad = Problems();
        if (bad.Count > 0)
            throw new AppException("Độ tương phản chưa đạt 4,5:1 (WCAG AA): " + string.Join(", ", bad.Select(b => $"{b.Pair} = {b.Ratio.ToString(CultureInfo.InvariantCulture)}")) + ".");
    }

    private static bool IsHex(string c) => c.Length == 7 && c[0] == '#' && c[1..].All(Uri.IsHexDigit);

    /// <summary>WCAG 2.1 contrast ratio of two #rrggbb colours.</summary>
    public static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        static double Channel(int v)
        {
            var c = v / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        var r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber);
        var g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber);
        var b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber);
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, SiteJson.Options);
}

/// <summary>Built-in themes (own palettes, not Microsoft's). Their ids are fixed: sites refer to them.</summary>
public static class BuiltInThemes
{
    public sealed record Theme(Guid Id, string Name, bool IsDark, ThemePalette Palette);

    private static Guid Id(string name) => StableGuid.From(StableGuid.Tenant, "theme:" + name);

    public static readonly Guid Default = Id("ocean");

    public static readonly IReadOnlyList<Theme> All =
    [
        new(Id("ocean"), "Ocean", false, new ThemePalette()),
        new(Id("teal"), "Teal", false, new ThemePalette
        {
            Primary = "#006b6b", OnPrimary = "#ffffff", Accent = "#b4009e", Background = "#ffffff", Text = "#1f2a2a", Soft = "#e3f4f4", Neutral = "#f3f6f6", Link = "#006b6b",
        }),
        new(Id("forest"), "Forest", false, new ThemePalette
        {
            Primary = "#2e6b1f", OnPrimary = "#ffffff", Accent = "#8a5a00", Background = "#ffffff", Text = "#1f261c", Soft = "#eaf4e4", Neutral = "#f4f6f2", Link = "#2e6b1f",
        }),
        new(Id("sunset"), "Sunset", false, new ThemePalette
        {
            Primary = "#b03a00", OnPrimary = "#ffffff", Accent = "#0f5fa8", Background = "#ffffff", Text = "#2b1d16", Soft = "#fdeee5", Neutral = "#f7f4f2", Link = "#a33600",
        }),
        new(Id("ruby"), "Ruby", false, new ThemePalette
        {
            Primary = "#a4262c", OnPrimary = "#ffffff", Accent = "#5c2e91", Background = "#ffffff", Text = "#2a1a1b", Soft = "#fbe9ea", Neutral = "#f7f3f3", Link = "#a4262c",
        }),
        new(Id("violet"), "Violet", false, new ThemePalette
        {
            Primary = "#5c2e91", OnPrimary = "#ffffff", Accent = "#c239b3", Background = "#ffffff", Text = "#221a2b", Soft = "#f1eaf9", Neutral = "#f6f4f8", Link = "#5c2e91",
        }),
        new(Id("slate"), "Slate", false, new ThemePalette
        {
            Primary = "#3b4a5a", OnPrimary = "#ffffff", Accent = "#0f6cbd", Background = "#ffffff", Text = "#1e2329", Soft = "#edf1f5", Neutral = "#f4f5f7", Link = "#2b5c8a",
        }),
        new(Id("night"), "Night", true, new ThemePalette
        {
            Primary = "#4fa3f7", OnPrimary = "#0b1724", Accent = "#ff8c8c", Background = "#141a22", Text = "#e8edf3", Soft = "#1e2a38", Neutral = "#1b2129", Link = "#7cbcff",
        }),
    ];

    public static Theme? Find(Guid id) => All.FirstOrDefault(t => t.Id == id);
}
