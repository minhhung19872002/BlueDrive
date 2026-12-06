using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Domain.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Pages;

// Phase 11 (spec 6.2.6, decision Z7 changed on 2026-12-06): several people edit a page together in real time.
// The editors share a Yjs document (CRDT, built in the browser); the server keeps its update log per page so a joining editor catches up,
// numbers the updates (one counter per page) and forwards them to the page's SignalR group. The server never reads the updates: what
// readers, versions and search use is still the working copy the editors auto-save (checked and cleaned by IPageStore, as before).
// docs/00-quyet-dinh-ky-thuat-bluesite.md section 56.

public sealed record PageLiveUpdateDto(int Seq, string Data);

/// <param name="Content">The working copy: the first editor of a new generation builds the shared document from it (the same way in every
/// browser, so two editors starting at once make the same document).</param>
public sealed record PageLiveStateDto(int Epoch, int Seq, string Title, JsonElement Content, IReadOnlyList<PageLiveUpdateDto> Updates);

/// <param name="Compact">The log is long: the caller should send its whole state to replace it (<see cref="CompactPageLiveCommand"/>).</param>
public sealed record PageLivePushDto(int Seq, bool Compact);

public sealed record JoinPageLiveCommand(Guid Id) : IRequest<PageLiveStateDto>;

/// <param name="Data">A Yjs update, base64.</param>
/// <param name="Origin">The sending editor (a random id of the browser tab): it skips its own updates when they come back.</param>
public sealed record PushPageLiveCommand(Guid Id, int Epoch, string Data, string? Origin) : IRequest<PageLivePushDto>;

public sealed record PullPageLiveQuery(Guid Id, int Epoch, int After) : IRequest<IReadOnlyList<PageLiveUpdateDto>>;

/// <summary>Replaces the updates up to <paramref name="UpTo"/> with one state that contains them all.</summary>
public sealed record CompactPageLiveCommand(Guid Id, int Epoch, int UpTo, string Data) : IRequest<Unit>;

/// <summary>Who is here and where their cursor is (y-protocols awareness, base64): forwarded, never stored.</summary>
public sealed record PageAwarenessCommand(Guid Id, int Epoch, string Data, string? Origin) : IRequest<Unit>;

/// <summary>The live session log of a page: generations, numbering, catching up, restarting.</summary>
public sealed class PageLiveSessions(IAppDbContext db, IUserNotifier notify, TimeProvider clock)
{
    /// <summary>Largest update accepted (a pasted table or a long text is a few hundred KB at most).</summary>
    public const int MaxUpdateBytes = 2 * 1024 * 1024;
    /// <summary>Largest awareness message (a name, a colour, a cursor).</summary>
    public const int MaxAwarenessBytes = 4 * 1024;
    /// <summary>Updates up to this size travel inside the realtime message (PostgreSQL NOTIFY carries at most 8000 bytes); larger ones are fetched.</summary>
    public const int InlineChars = 4000;
    /// <summary>Above this many updates in the log, editors are asked to compact it.</summary>
    public const int CompactAfter = 400;

    public static string Group(Guid pageId) => $"page:{pageId}";

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>A sign of life of the session (the page list shows someone is editing).</summary>
    public async Task TouchAsync(Guid pageId, Guid userId, CancellationToken ct)
    {
        var now = Now;
        await db.Pages.Where(p => p.Id == pageId).ExecuteUpdateAsync(u => u.SetProperty(p => p.CheckedOutBy, userId).SetProperty(p => p.CheckedOutAt, now), ct);
    }

    /// <summary>
    /// Joins the session. A quiet session (no sign of life for <see cref="IPageStore.LockLifetime"/>) whose log is all in the working copy
    /// starts a new generation from the working copy: the log does not grow forever and edits made outside it are not lost.
    /// </summary>
    public async Task<PageLiveStateDto> JoinAsync(Page page, Guid userId, CancellationToken ct)
    {
        var quiet = page.CheckedOutAt is not { } at || at < Now - IPageStore.LockLifetime;
        if (quiet && page.LiveSeq > 0 && page.LiveSavedSeq >= page.LiveSeq) await RestartAsync(page, null, ct);
        await TouchAsync(page.Id, userId, ct);
        var updates = await db.PageLiveUpdates.AsNoTracking().Where(u => u.PageId == page.Id && u.Epoch == page.LiveEpoch)
            .OrderBy(u => u.Seq).Select(u => new { u.Seq, u.Data }).ToListAsync(ct);
        return new PageLiveStateDto(page.LiveEpoch, updates.Count == 0 ? 0 : updates[^1].Seq, page.Title,
            JsonSerializer.SerializeToElement(PageContent.Parse(page.Content)), updates.Select(u => new PageLiveUpdateDto(u.Seq, Convert.ToBase64String(u.Data))).ToList());
    }

    public async Task<PageLivePushDto> PushAsync(Guid pageId, int epoch, byte[] data, Guid userId, string? origin, CancellationToken ct)
    {
        if (data.Length == 0 || data.Length > MaxUpdateBytes) throw new AppException("Thay đổi quá lớn.", 413);
        // One UPDATE numbers the change: two editors pushing at once get two numbers; an old generation gets none.
        var seq = await db.Database.SqlQueryRaw<int>(
                "UPDATE pages.pages SET live_seq = live_seq + 1, checked_out_by = {3}, checked_out_at = {4} WHERE tenant_id = {1} AND id = {0} AND live_epoch = {2} RETURNING live_seq AS \"Value\"",
                pageId, db.TenantId, epoch, userId, Now)
            .ToListAsync(ct);
        if (seq.Count == 0) throw Restarted();
        db.PageLiveUpdates.Add(new PageLiveUpdate { PageId = pageId, Epoch = epoch, Seq = seq[0], Data = data, UserId = userId, CreatedAt = Now });
        await db.SaveChangesAsync(ct);
        var b64 = Convert.ToBase64String(data);
        await notify.BroadcastToGroupAsync(Group(pageId), "pageUpdate",
            new { pageId, epoch, seq = seq[0], data = b64.Length <= InlineChars ? b64 : null, origin }, ct);
        var count = await db.PageLiveUpdates.CountAsync(u => u.PageId == pageId && u.Epoch == epoch, ct);
        return new PageLivePushDto(seq[0], count > CompactAfter);
    }

    public async Task<IReadOnlyList<PageLiveUpdateDto>> PullAsync(Page page, int epoch, int after, CancellationToken ct)
    {
        if (epoch != page.LiveEpoch) throw Restarted();
        return await db.PageLiveUpdates.AsNoTracking().Where(u => u.PageId == page.Id && u.Epoch == epoch && u.Seq > after).OrderBy(u => u.Seq)
            .Select(u => new PageLiveUpdateDto(u.Seq, Convert.ToBase64String(u.Data))).ToListAsync(ct);
    }

    public async Task CompactAsync(Page page, int epoch, int upTo, byte[] state, CancellationToken ct)
    {
        if (state.Length == 0 || state.Length > MaxUpdateBytes * 8) throw new AppException("Trạng thái quá lớn.", 413);
        if (epoch != page.LiveEpoch) throw Restarted();
        if (upTo < 1 || upTo > page.LiveSeq) throw new AppException("Số thay đổi không hợp lệ.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The state replaces the updates it contains and keeps the number of the last one; later updates stay as they are.
        await db.PageLiveUpdates.Where(u => u.PageId == page.Id && u.Epoch == epoch && u.Seq <= upTo).ExecuteDeleteAsync(ct);
        db.PageLiveUpdates.Add(new PageLiveUpdate { PageId = page.Id, Epoch = epoch, Seq = upTo, Data = state, CreatedAt = Now });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AwarenessAsync(Guid pageId, int epoch, string data, string? origin, CancellationToken ct)
    {
        if (data.Length > MaxAwarenessBytes) throw new AppException("Thông tin hiện diện quá lớn.", 413);
        await notify.BroadcastToGroupAsync(Group(pageId), "pageAwareness", new { pageId, epoch, data, origin }, ct);
    }

    /// <summary>
    /// The working copy changed outside the session (discard, version restored) or the session was quiet: a new generation. Editors still
    /// connected are told to join again (their next push would be refused anyway).
    /// </summary>
    public async Task RestartAsync(Page page, Guid? by, CancellationToken ct)
    {
        // Two restarts at once write the same next generation: harmless, both clear the same log.
        page.LiveEpoch++;
        page.LiveSeq = 0;
        page.LiveSavedSeq = 0;
        await db.SaveChangesAsync(ct);
        await db.PageLiveUpdates.Where(u => u.PageId == page.Id && u.Epoch < page.LiveEpoch).ExecuteDeleteAsync(ct);
        await notify.BroadcastToGroupAsync(Group(page.Id), "pageReset", new { pageId = page.Id, epoch = page.LiveEpoch, by }, ct);
    }

    /// <summary>An auto-save that contains the updates up to <paramref name="seq"/> of <paramref name="epoch"/>.</summary>
    public async Task SavedAsync(Guid pageId, int epoch, int seq, CancellationToken ct) =>
        await db.Pages.Where(p => p.Id == pageId && p.LiveEpoch == epoch && p.LiveSavedSeq < seq && p.LiveSeq >= seq)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.LiveSavedSeq, seq), ct);

    private static ConflictException Restarted() => new("Phiên soạn chung đã bắt đầu lại; đang tải lại trang.");
}

public sealed class PageLiveHandlers(PageAccess access, PageLiveSessions live) :
    IRequestHandler<JoinPageLiveCommand, PageLiveStateDto>, IRequestHandler<PushPageLiveCommand, PageLivePushDto>,
    IRequestHandler<PullPageLiveQuery, IReadOnlyList<PageLiveUpdateDto>>, IRequestHandler<CompactPageLiveCommand, Unit>,
    IRequestHandler<PageAwarenessCommand, Unit>
{
    private async Task<Page> EditableAsync(Guid id, CancellationToken ct)
    {
        var (page, _) = await access.LoadAsync(id, ct);
        await access.DemandEditAsync(page, ct);
        return page;
    }

    private static string? Origin(string? origin) => origin is { Length: > 0 and <= 64 } ? origin : null;

    private static byte[] Decode(string data)
    {
        try { return Convert.FromBase64String(data); }
        catch (FormatException) { throw new AppException("Dữ liệu thay đổi không hợp lệ."); }
    }

    public async Task<PageLiveStateDto> Handle(JoinPageLiveCommand cmd, CancellationToken ct) => await live.JoinAsync(await EditableAsync(cmd.Id, ct), access.UserId, ct);

    // Every update is checked against the editor's rights now (the decision cache makes it cheap): a person whose rights are taken away
    // during the session cannot change the page any more.
    public async Task<PageLivePushDto> Handle(PushPageLiveCommand cmd, CancellationToken ct)
    {
        var page = await EditableAsync(cmd.Id, ct);
        return await live.PushAsync(page.Id, cmd.Epoch, Decode(cmd.Data), access.UserId, Origin(cmd.Origin), ct);
    }

    public async Task<IReadOnlyList<PageLiveUpdateDto>> Handle(PullPageLiveQuery q, CancellationToken ct) => await live.PullAsync(await EditableAsync(q.Id, ct), q.Epoch, q.After, ct);

    public async Task<Unit> Handle(CompactPageLiveCommand cmd, CancellationToken ct)
    {
        await live.CompactAsync(await EditableAsync(cmd.Id, ct), cmd.Epoch, cmd.UpTo, Decode(cmd.Data), ct);
        return Unit.Value;
    }

    public async Task<Unit> Handle(PageAwarenessCommand cmd, CancellationToken ct)
    {
        var page = await EditableAsync(cmd.Id, ct);
        await live.AwarenessAsync(page.Id, cmd.Epoch, cmd.Data, Origin(cmd.Origin), ct);
        return Unit.Value;
    }
}
