using System.Globalization;
using BlueDrive.Domain.Entities;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace BlueDrive.Infrastructure.Media;

/// <summary>EXIF of a photo (OD-147): date taken, camera and GPS position, stored on the file when it is processed.</summary>
public static class PhotoMetadata
{
    public static void Apply(StoredFile file, string path)
    {
        IReadOnlyList<MetadataExtractor.Directory> dirs;
        try
        {
            dirs = ImageMetadataReader.ReadMetadata(path);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or ArgumentException or NotSupportedException)
        {
            return;
        }
        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        file.TakenAt = Taken(sub, ExifDirectoryBase.TagDateTimeOriginal) ?? Taken(sub, ExifDirectoryBase.TagDateTimeDigitized) ?? Taken(ifd0, ExifDirectoryBase.TagDateTime);
        var make = Clean(ifd0?.GetDescription(ExifDirectoryBase.TagMake));
        var model = Clean(ifd0?.GetDescription(ExifDirectoryBase.TagModel));
        // Most models already start with the maker ("Canon EOS R6"); "Apple" + "iPhone 15" reads better joined.
        file.Camera = model is null ? make : make is null || model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}";
        if (file.Camera is { Length: > 200 }) file.Camera = file.Camera[..200];
        var gps = dirs.OfType<GpsDirectory>().FirstOrDefault()?.GetGeoLocation();
        if (gps is { } g && !g.IsZero && double.IsFinite(g.Latitude) && double.IsFinite(g.Longitude) && Math.Abs(g.Latitude) <= 90 && Math.Abs(g.Longitude) <= 180)
            (file.Latitude, file.Longitude) = (Math.Round(g.Latitude, 6), Math.Round(g.Longitude, 6));
        else (file.Latitude, file.Longitude) = (null, null);
    }

    private static DateTime? Taken(MetadataExtractor.Directory? dir, int tag)
    {
        var text = dir?.GetString(tag)?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        // EXIF writes "yyyy:MM:dd HH:mm:ss" in the camera's local time, with no zone: stored as that clock and shown as written.
        return DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year > 1900
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;
    }

    private static string? Clean(string? s)
    {
        s = s?.Replace("\0", "").Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }
}
