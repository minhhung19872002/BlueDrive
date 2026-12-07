namespace BlueDrive.Application.Common;

/// <summary>SQL functions usable in LINQ queries (mapped in AppDbContext).</summary>
public static class DbFn
{
    /// <summary>Maps to f_unaccent(text): lowercase + strip Vietnamese diacritics.</summary>
    public static string Unaccent(string? input) => throw new NotSupportedException("Chỉ dùng trong truy vấn LINQ tới CSDL.");

    /// <summary>Maps to jsonb_extract_path_text(json, key): the text of one top-level key of a jsonb column (null when missing).</summary>
    public static string? JsonText(string json, string key) => throw new NotSupportedException("Chỉ dùng trong truy vấn LINQ tới CSDL.");
}
