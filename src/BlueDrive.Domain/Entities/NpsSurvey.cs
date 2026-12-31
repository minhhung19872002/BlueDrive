namespace BlueDrive.Domain.Entities;

/// <summary>
/// One answer to "Would you recommend BlueDrive?" (BlueAdmin contract 10.5). Nobody can tell whose it is: no person, only the day, and a
/// random id (a version 7 one would carry the time).
/// </summary>
public class NpsAnswer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>UTC day.</summary>
    public DateOnly AnsweredOn { get; set; }
    /// <summary>0–10.</summary>
    public int Score { get; set; }
    /// <summary>One of <see cref="ProductFeedbackAreas.All"/>, or null when the person named none.</summary>
    public string? Area { get; set; }
}

/// <summary>When a person started using BlueDrive's web app and was last asked — never what they answered.</summary>
public class NpsPerson
{
    /// <summary>Not asked during the first days of use, nor again before this many days have passed (contract 10.5).</summary>
    public const int FirstDays = 14, DaysBetween = 90;
    /// <summary>How long after being asked an answer still counts (the card was left open).</summary>
    public const int DaysToAnswer = 7;

    public Guid UserId { get; set; }
    public DateOnly FirstSeenOn { get; set; }
    public DateOnly? AskedOn { get; set; }
    public bool Answered { get; set; }
}
