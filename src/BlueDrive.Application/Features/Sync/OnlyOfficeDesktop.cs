using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Auth;
using BlueDrive.Application.Security;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace BlueDrive.Application.Features.Sync;

/// <summary>
/// Co-editing from ONLYOFFICE Desktop Editors (spec 13A). BlueDrive Desktop asks for the address of a document; ONLYOFFICE Desktop Editors
/// opens the web editor there, where the person signs in through BlueID like on the web (step B9: no ticket for a local session any more).
/// </summary>
public static class OnlyOfficeDesktop
{
    public const string ProviderId = "bluedrive";
}

public sealed record OnlyOfficeEditorLinkDto(string Url, string BrowserUrl, bool CanEdit);

public sealed record CreateEditorTicketCommand(Guid FileId) : IRequest<OnlyOfficeEditorLinkDto>;

public sealed class CreateEditorTicketHandler(ICurrentUser me, IResourceAuthorizationService auth, IConfiguration config)
    : IRequestHandler<CreateEditorTicketCommand, OnlyOfficeEditorLinkDto>
{
    public async Task<OnlyOfficeEditorLinkDto> Handle(CreateEditorTicketCommand cmd, CancellationToken ct)
    {
        var access = await auth.GetAccessAsync(me.RequireUserId(), ResourceType.File, cmd.FileId, ct);
        if (!access.CanView) throw new NotFoundException("Không tìm thấy tài liệu hoặc bạn không có quyền truy cập.");
        var url = $"{(config["App:PublicBaseUrl"] ?? "").TrimEnd('/')}/files/{cmd.FileId}/edit";
        return new OnlyOfficeEditorLinkDto(url, url, access.CanEdit && !access.WorkspaceLocked);
    }
}
