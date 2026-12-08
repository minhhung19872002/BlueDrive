using BlueDrive.Application.Features.Feedback;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

public sealed record FeedbackBody(string Kind, int? Rating, string Text, string Area, string Platform, string? AppVersion, bool ContactAllowed);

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
}
