using BlueDrive.Api.Infrastructure;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Pages;
using Microsoft.AspNetCore.Mvc;

namespace BlueDrive.Api.Controllers;

/// <summary>Pictures from the web for the image picker (SP-092). The browser only talks to this server.</summary>
[Route("api/v1/web-images")]
[RequiresProduct(Products.Sites)]
public class WebImagesController : ApiControllerBase
{
    [HttpGet("status")]
    public async Task<IActionResult> Status() => Ok(new { enabled = await Mediator.Send(new WebImagesEnabledQuery()) });

    [HttpGet]
    public Task<WebImageResults> Search([FromQuery] string? text, [FromQuery] int offset = 0) => Mediator.Send(new SearchWebImagesQuery(text, offset));

    [HttpGet("thumbnail")]
    public async Task<IActionResult> Thumbnail([FromQuery] string url)
    {
        var image = await Mediator.Send(new GetWebImageThumbnailQuery(url));
        Response.Headers.CacheControl = "private, max-age=86400";
        return File(image.Bytes, image.ContentType);
    }

    [HttpGet("{id:long}/content")]
    public async Task<IActionResult> Image(long id)
    {
        var image = await Mediator.Send(new GetWebImageQuery(id));
        return File(image.Bytes, image.ContentType);
    }
}
