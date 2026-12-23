using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Settings;
using MediatR;

namespace BlueDrive.Application.Features.Pages;

// SP-092: pictures from the web in the image picker. The words typed leave the organisation, so an administrator turns it on
// (SettingKeys.SitesWebImages). Only works nobody holds rights in (public domain, CC0) are offered; the picture chosen is copied into the site.

/// <param name="Id">The picture's id at the source.</param>
public sealed record WebImage(long Id, string Title, string? Creator, string License, string PageUrl, int Width, int Height, string ThumbnailUrl);

/// <param name="Next">Offset of the next page; null = no more.</param>
public sealed record WebImageResults(IReadOnlyList<WebImage> Items, int? Next);

public sealed record WebImageContent(byte[] Bytes, string ContentType);

public interface IWebImageSource
{
    /// <summary>Null when the source does not answer.</summary>
    Task<WebImageResults?> SearchAsync(string text, int offset, CancellationToken ct);

    /// <summary>A small picture by its address (addresses of the source only).</summary>
    Task<WebImageContent?> ThumbnailAsync(string url, CancellationToken ct);

    /// <summary>The picture itself, at most 1920 pixels wide.</summary>
    Task<WebImageContent?> ImageAsync(long id, CancellationToken ct);
}

public sealed record WebImagesEnabledQuery : IRequest<bool>;

public sealed record SearchWebImagesQuery(string? Text, int Offset = 0) : IRequest<WebImageResults>;

public sealed record GetWebImageThumbnailQuery(string Url) : IRequest<WebImageContent>;

public sealed record GetWebImageQuery(long Id) : IRequest<WebImageContent>;

public sealed class WebImageHandlers(IWebImageSource source, ISettingsService settings, ICurrentUser me)
    : IRequestHandler<WebImagesEnabledQuery, bool>, IRequestHandler<SearchWebImagesQuery, WebImageResults>,
      IRequestHandler<GetWebImageThumbnailQuery, WebImageContent>, IRequestHandler<GetWebImageQuery, WebImageContent>
{
    public Task<bool> Handle(WebImagesEnabledQuery q, CancellationToken ct) => settings.GetAsync(SettingKeys.SitesWebImages, false, ct);

    public async Task<WebImageResults> Handle(SearchWebImagesQuery q, CancellationToken ct)
    {
        await DemandAsync(ct);
        var text = q.Text?.Trim() ?? "";
        if (text.Length is 0 or > 100) throw new AppException("Từ khoá tìm ảnh dài từ 1 đến 100 ký tự.");
        return await source.SearchAsync(text, Math.Clamp(q.Offset, 0, 1000), ct) ?? throw Unavailable();
    }

    public async Task<WebImageContent> Handle(GetWebImageThumbnailQuery q, CancellationToken ct)
    {
        await DemandAsync(ct);
        return await source.ThumbnailAsync(q.Url, ct) ?? throw new NotFoundException();
    }

    public async Task<WebImageContent> Handle(GetWebImageQuery q, CancellationToken ct)
    {
        await DemandAsync(ct);
        return await source.ImageAsync(q.Id, ct) ?? throw Unavailable();
    }

    private static AppException Unavailable() => new("Nguồn ảnh trên web đang không trả lời. Hãy thử lại sau ít phút.", 503);

    private async Task DemandAsync(CancellationToken ct)
    {
        me.RequireUserId();
        if (!await settings.GetAsync(SettingKeys.SitesWebImages, false, ct)) throw new ForbiddenException("Quản trị viên chưa bật tìm ảnh trên web.");
    }
}
