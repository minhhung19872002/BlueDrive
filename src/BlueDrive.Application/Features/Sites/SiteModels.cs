using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Enums;

namespace BlueDrive.Application.Features.Sites;

// Shapes of the site's jsonb settings (header, footer, regional, languages) and their rules (spec 6.1.1, 6.1.7; S-103, S-104, S-115).

public static class SiteJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static T Read<T>(string? json) where T : new()
    {
        if (string.IsNullOrWhiteSpace(json)) return new T();
        try { return JsonSerializer.Deserialize<T>(json, Options) ?? new T(); }
        catch (JsonException) { return new T(); }
    }

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
}

/// <summary>Header (S-103): four layouts, a background (theme colour or image with overlay and focal point), title shown or not, navigation style.</summary>
public sealed class SiteHeader
{
    public static readonly string[] Layouts = ["minimal", "compact", "standard", "extended"];
    public string Layout { get; set; } = "compact";
    public HeaderBackground Background { get; set; } = new();
    public bool HideTitle { get; set; }
    public SiteNavigationSettings Navigation { get; set; } = new();

    public void Validate()
    {
        if (!Layouts.Contains(Layout)) throw new AppException("Bố cục đầu trang không hợp lệ (minimal, compact, standard, extended).");
        Background.Validate();
        Navigation.Validate();
    }
}

public sealed class HeaderBackground
{
    public static readonly string[] Kinds = ["none", "theme", "image"];
    public static readonly string[] ThemeColors = ["neutral", "soft", "strong", "primary"];
    public string Kind { get; set; } = "none";
    public string ThemeColor { get; set; } = "neutral";
    public Guid? ImageFileId { get; set; }
    /// <summary>Darkening overlay on the image, 0–100 %.</summary>
    public int Overlay { get; set; } = 40;
    /// <summary>Focal point of the image (0–100 % from the left / top).</summary>
    public int FocalX { get; set; } = 50;
    public int FocalY { get; set; } = 50;

    public void Validate()
    {
        if (!Kinds.Contains(Kind)) throw new AppException("Kiểu nền đầu trang không hợp lệ.");
        if (!ThemeColors.Contains(ThemeColor)) throw new AppException("Màu nền đầu trang không hợp lệ.");
        if (Kind == "image" && ImageFileId is null) throw new AppException("Chọn ảnh nền cho đầu trang.");
        if (Overlay is < 0 or > 100 || FocalX is < 0 or > 100 || FocalY is < 0 or > 100) throw new AppException("Độ phủ và điểm lấy nét phải từ 0 đến 100.");
    }
}

/// <summary>Site navigation (S-704): horizontal or vertical (quick launch), cascading or mega menu.</summary>
public sealed class SiteNavigationSettings
{
    public string Orientation { get; set; } = "horizontal";
    public string Style { get; set; } = "cascading";
    public bool Hidden { get; set; }

    public void Validate()
    {
        if (Orientation is not ("horizontal" or "vertical")) throw new AppException("Hướng điều hướng phải là horizontal hoặc vertical.");
        if (Style is not ("cascading" or "mega")) throw new AppException("Kiểu menu phải là cascading hoặc mega.");
        if (Orientation == "vertical" && Style == "mega") throw new AppException("Menu lớn chỉ dùng với điều hướng ngang.");
    }
}

/// <summary>Footer (S-104, communication sites): simple (one level) or extended (two levels), up to eight columns, a name and a logo.</summary>
public sealed class SiteFooter
{
    public bool Enabled { get; set; }
    public string Layout { get; set; } = "simple";
    public string? DisplayName { get; set; }
    public Guid? LogoFileId { get; set; }

    public void Validate()
    {
        if (Layout is not ("simple" or "extended")) throw new AppException("Bố cục chân trang phải là simple hoặc extended.");
        if (DisplayName is { Length: > 100 }) throw new AppException("Tên chân trang tối đa 100 ký tự.");
    }
}

/// <summary>Fonts of a site (SP-025): a built-in package, and/or fonts of the organisation's asset libraries for headings and text.</summary>
public sealed class SiteFonts
{
    /// <summary>Known to the web app too (siteFonts.ts), which holds the font families; all are fonts of the devices, with Vietnamese letters.</summary>
    public static readonly string[] Packages = ["default", "serif_headings", "serif", "modern", "classic", "wide", "technical"];
    public static readonly string[] Extensions = ["woff2", "woff", "ttf", "otf"];
    public string Package { get; set; } = "default";
    public Guid? HeadingFileId { get; set; }
    public Guid? BodyFileId { get; set; }

    public void Validate()
    {
        if (!Packages.Contains(Package)) throw new AppException("Bộ phông chữ không hợp lệ.");
    }
}

/// <summary>The fonts a site shows; an address is null when the viewer may not open the font file (the package's font is used).</summary>
public sealed record SiteFontsDto(string Package, Guid? HeadingFileId, Guid? BodyFileId, string? HeadingUrl, string? BodyUrl);

/// <summary>Regional settings (S-115): time zone, locale (date and number formats), first day of week, work week and hours, 12/24 h.</summary>
public sealed class SiteRegional
{
    public string TimeZone { get; set; } = "UTC";
    public string Locale { get; set; } = "en-US";
    /// <summary>0 = Sunday … 6 = Saturday.</summary>
    public int FirstDayOfWeek { get; set; } = 1;
    public List<int> WorkDays { get; set; } = [1, 2, 3, 4, 5];
    public string WorkStart { get; set; } = "08:00";
    public string WorkEnd { get; set; } = "17:00";
    public bool Time24 { get; set; } = true;

    private static readonly Regex Hour = new(@"^([01]\d|2[0-3]):[0-5]\d$", RegexOptions.Compiled);

    public void Validate()
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _)) throw new AppException($"Múi giờ \"{TimeZone}\" không hợp lệ (dùng tên IANA, ví dụ Asia/Ho_Chi_Minh).");
        try { _ = System.Globalization.CultureInfo.GetCultureInfo(Locale, predefinedOnly: true); }
        catch (System.Globalization.CultureNotFoundException) { throw new AppException($"Ngôn ngữ định dạng \"{Locale}\" không hợp lệ."); }
        if (FirstDayOfWeek is < 0 or > 6 || WorkDays.Any(d => d is < 0 or > 6)) throw new AppException("Ngày trong tuần phải từ 0 (Chủ nhật) đến 6.");
        if (!Hour.IsMatch(WorkStart) || !Hour.IsMatch(WorkEnd) || string.CompareOrdinal(WorkStart, WorkEnd) >= 0)
            throw new AppException("Giờ làm việc phải dạng HH:mm và giờ bắt đầu trước giờ kết thúc.");
        WorkDays = WorkDays.Distinct().Order().ToList();
    }
}

/// <summary>Languages of the site (spec 6.2.8): the default language and the languages pages can be translated into.</summary>
public sealed class SiteLanguages
{
    public static readonly string[] Supported = ["en", "vi", "fr", "de", "es", "it", "pt", "ja", "ko", "zh", "th", "id", "ms", "ar", "he", "ru"];
    public string Default { get; set; } = "en";
    public List<string> Translations { get; set; } = [];
    /// <summary>The site's title in its translation languages (S-208, like SharePoint's multilingual site title); the site's own title otherwise.</summary>
    public Dictionary<string, string> Titles { get; set; } = [];

    public void Validate()
    {
        if (!Supported.Contains(Default)) throw new AppException($"Ngôn ngữ \"{Default}\" chưa được hỗ trợ.");
        var bad = Translations.FirstOrDefault(l => !Supported.Contains(l));
        if (bad is not null) throw new AppException($"Ngôn ngữ \"{bad}\" chưa được hỗ trợ.");
        Translations = Translations.Where(l => l != Default).Distinct().ToList();
        var titles = new Dictionary<string, string>();
        foreach (var (language, raw) in Titles ?? [])
        {
            var title = new string((raw ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (title.Length == 0) continue;
            if (!Translations.Contains(language)) throw new AppException($"Tên site bằng \"{language}\" cần ngôn ngữ đó trong các ngôn ngữ dịch của site.");
            if (title.Length > 255) throw new AppException("Tên site tối đa 255 ký tự.");
            titles[language] = title;
        }
        Titles = titles;
    }

    public static bool IsRightToLeft(string language) => language is "ar" or "he";
}

/// <summary>Site addresses (S-107): /sites/{alias}.</summary>
public static partial class SiteAliases
{
    /// <summary>Paths of the BlueSite app itself.</summary>
    public static readonly string[] Reserved = ["new", "admin", "directory", "search", "requests", "home", "api", "me", "hub", "hubs", "start"];

    [GeneratedRegex(@"^[a-z0-9_\-'.]+$")]
    private static partial Regex Allowed();

    /// <summary>Lower case, spaces and other characters turned into dashes, accents removed (a suggestion from the site name).</summary>
    public static string Suggest(string title)
    {
        var s = TextUtil.Unaccent(title).ToLowerInvariant();
        s = new string(s.Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-').ToArray());
        while (s.Contains("--")) s = s.Replace("--", "-");
        s = s.Trim('-', '.');
        return s.Length > 60 ? s[..60].Trim('-') : s;
    }

    /// <summary>Null when the alias is acceptable; otherwise why not (Vietnamese).</summary>
    public static string? Problem(string alias)
    {
        if (alias.Length is < 2 or > 100) return "Địa chỉ site dài từ 2 đến 100 ký tự.";
        if (!Allowed().IsMatch(alias)) return "Địa chỉ site chỉ gồm chữ thường không dấu, chữ số và các ký tự _ - ' .";
        if (alias.StartsWith('.') || alias.EndsWith('.')) return "Địa chỉ site không được bắt đầu hoặc kết thúc bằng dấu chấm.";
        if (alias.Contains("..")) return "Địa chỉ site không được có hai dấu chấm liền nhau.";
        if (Reserved.Contains(alias)) return "Địa chỉ này dành riêng cho hệ thống.";
        return null;
    }

    public static string Normalize(string alias) => alias.Trim().ToLowerInvariant();
}

public sealed record SiteRights(bool Manage, bool Design, bool EditPages, bool ManageLists, bool ViewAnalytics, bool ManagePermissions, bool Administer);

public sealed record ThemeDto(Guid Id, string Name, JsonElement Palette, bool IsDark, bool Hidden, bool IsBuiltIn);

public sealed record NavigationNodeDto(Guid Id, string Title, JsonElement TitleTranslations, string? Url, NavigationTargetKind TargetKind, Guid? TargetId,
    bool OpenInNewTab, IReadOnlyList<Guid> Audiences, IReadOnlyList<NavigationNodeDto> Children);

public sealed record SiteDto(
    Guid Id, Guid SpaceId, string Alias, string Title, string? Description, SiteType Type, SitePrivacy Privacy, SpaceStatus Status, SiteLockState LockState,
    bool IsHub, Guid? HubId, bool IsHomeSite, bool IsOrgNewsSite, Guid? HomePageId, Guid? LogoFileId, ThemeDto Theme, JsonElement Header, JsonElement Footer,
    JsonElement Regional, JsonElement Languages, Guid? ClassificationLabelId, string? TemplateCode, long UsedBytes, long QuotaBytes, DateTime CreatedAt,
    SiteRights Rights, bool Following, IReadOnlyList<NavigationNodeDto> Navigation, IReadOnlyList<NavigationNodeDto> FooterNavigation, Guid PagesLibraryId,
    Guid? AssetsLibraryId, string? LogoUrl = null, string? HeaderImageUrl = null, string? FooterLogoUrl = null, HubInfoDto? Hub = null, SiteFontsDto? Fonts = null,
    Guid? NavigationTermSetId = null, bool IsPersonal = false);

public sealed record SiteCardDto(Guid Id, string Alias, string Title, string? Description, SiteType Type, Guid? LogoFileId, JsonElement ThemePalette,
    bool IsHub, Guid? HubId, DateTime CreatedAt, DateTime? LastVisitedAt, bool Following, string? LogoUrl = null);
