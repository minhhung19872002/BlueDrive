using BlueDrive.Application.Features.Feedback;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record FeedbackBody(string Kind, int? Rating, string Text, string Area, string Platform, string? AppVersion, bool ContactAllowed);

public sealed record NpsBody(int Score, string? Area, string? Comment);

/// <summary>Feedback about the product, sent from inside the app; administrators read it in BlueAdmin (contract 11.1).</summary>
[Route("api/v1/feedback")]
public class FeedbackController : ApiControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Submit(FeedbackBody body)
    {
        var id = await Mediator.Send(new SubmitFeedbackCommand(body.Kind, body.Rating, body.Text, body.Area, body.Platform, body.AppVersion, body.ContactAllowed));
        return Ok(new { id });
    }

    /// <summary>The "would you recommend BlueDrive" survey (contract 10.5): whether to show it now. A yes counts as asked.</summary>
    [HttpPost("nps/ask")]
    public async Task<IActionResult> AskNps() => Ok(new { ask = await Mediator.Send(new AskNpsCommand()) });

    [HttpPost("nps")]
    public async Task<IActionResult> AnswerNps(NpsBody body)
    {
        await Mediator.Send(new AnswerNpsCommand(body.Score, body.Area, body.Comment));
        return NoContent();
    }
}
