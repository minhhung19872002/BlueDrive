namespace BlueDrive.Domain.Entities;

/// <summary>
/// Feedback a person sends about BlueDrive from inside the app (BlueAdmin contract 11.1, Health › Product feedback). Who sent it is kept
/// only when they allowed administrators to contact them; otherwise the row has no user.
/// </summary>
public class ProductFeedback
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTime SubmittedAt { get; set; }
    /// <summary><c>praise</c>, <c>problem</c> or <c>suggestion</c>.</summary>
    public string Kind { get; set; } = "";
    public int? Rating { get; set; }
    public string Text { get; set; } = "";
    /// <summary>One of <c>ProductFeedbackAreas.All</c>.</summary>
    public string Area { get; set; } = "";
    /// <summary><c>web</c>, <c>desktop</c>, <c>android</c> or <c>ios</c>.</summary>
    public string Platform { get; set; } = "";
    public string? AppVersion { get; set; }
    public bool ContactAllowed { get; set; }
    public Guid? UserId { get; set; }
}

public static class ProductFeedbackAreas
{
    public const int MaxText = 4000;
    public static readonly IReadOnlyList<string> Kinds = ["praise", "problem", "suggestion"];
    public static readonly IReadOnlyList<string> Platforms = ["web", "desktop", "android", "ios"];
    /// <summary>Parts of the product a person can point at (labels: BlueAdminText <c>drive.feedback.area.*</c>, web <c>feedback.areas.*</c>).</summary>
    public static readonly IReadOnlyList<string> All = ["files", "sharing", "office", "sync", "sites", "search", "mobile", "admin", "other"];
}
