using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Features.Storage;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

/// <summary>What a picture shows (OD-142); the labels come with the file's details.</summary>
[Route("api/v1/files/{fileId:guid}/picture-labels")]
public class PictureLabelsController : ApiControllerBase
{
    [HttpDelete("{code}")]
    public async Task<IActionResult> Remove(Guid fileId, string code)
    {
        await Mediator.Send(new RemovePictureLabelCommand(fileId, code));
        return NoContent();
    }
}
