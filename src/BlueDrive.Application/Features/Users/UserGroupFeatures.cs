using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Users;

public sealed record UserGroupDto(Guid Id, string Name, string? Description, int MemberCount, DateTime CreatedAt);

public sealed record UserGroupDetailDto(Guid Id, string Name, string? Description, IReadOnlyList<UserLookupDto> Members);

public sealed record ListUserGroupsQuery : PageQuery, IRequest<PagedResult<UserGroupDto>>;

public sealed class ListUserGroupsHandler(IAppDbContext db) : IRequestHandler<ListUserGroupsQuery, PagedResult<UserGroupDto>>
{
    public Task<PagedResult<UserGroupDto>> Handle(ListUserGroupsQuery q, CancellationToken ct)
    {
        var query = db.UserGroups.AsNoTracking().Where(g => g.RemovedAt == null);
        if (!string.IsNullOrWhiteSpace(q.Q))
        {
            var term = TextUtil.Unaccent(q.Q.Trim());
            query = query.Where(g => DbFn.Unaccent(g.Name).Contains(term) || (g.Description != null && DbFn.Unaccent(g.Description).Contains(term)));
        }
        return query.OrderBy(g => g.Name).Select(g => new UserGroupDto(g.Id, g.Name, g.Description, g.Members.Count, g.CreatedAt)).ToPagedAsync(q, ct);
    }
}

public sealed record GetUserGroupQuery(Guid Id) : IRequest<UserGroupDetailDto>;

public sealed class GetUserGroupHandler(IAppDbContext db) : IRequestHandler<GetUserGroupQuery, UserGroupDetailDto>
{
    public async Task<UserGroupDetailDto> Handle(GetUserGroupQuery q, CancellationToken ct)
    {
        var g = await db.UserGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct) ?? throw new NotFoundException("Không tìm thấy nhóm người dùng.");
        var members = await db.UserGroupMembers.Where(m => m.GroupId == q.Id).OrderBy(m => m.User!.FullName)
            .Select(m => new UserLookupDto(m.UserId, m.User!.Username, m.User.FullName, m.User.Organization != null ? m.User.Organization.Name : null, m.User.AvatarFileId))
            .ToListAsync(ct);
        return new UserGroupDetailDto(g.Id, g.Name, g.Description, members);
    }
}

