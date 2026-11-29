namespace BlueDrive.Application.Abstractions;

/// <summary>Products sold apart on the BlueDrive platform (spec BlueSite 0.3).</summary>
public static class Products
{
    /// <summary>BlueSite: sites, pages, news, lists, portal ("site.*" licence in BlueID).</summary>
    public const string Sites = "site";
}

/// <summary>
/// The one place that answers "is this person licensed for this product?" (spec BlueSite 0.3, Z4). Today it reads system settings
/// (the organisation switch and the licensed groups); with BlueID it reads the "lic" claim. Nothing else checks a licence.
/// </summary>
public interface IProductEntitlements
{
    Task<bool> HasAsync(string product, Guid userId, CancellationToken ct = default);
}
