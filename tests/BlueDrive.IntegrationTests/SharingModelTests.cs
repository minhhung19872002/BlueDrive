using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueDrive.Domain.Permissions;
using BlueDrive.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueDrive.IntegrationTests;

/// <summary>Perm-Phase 4: sharing on the new permission model (spec 5.1; items/{id}/permissions, inheritance, general-access).</summary>
[Collection(ApiCollection.Name)]
public class SharingModelTests(ApiFactory factory)
{
    private static object User(Guid id) => new { kind = "user", id };

    [Fact]
    public async Task Sharing_with_a_group_space_reaches_everyone_in_it_and_whoever_joins_later()
    {
        // "DEV" is a group Space of the system (menu Nhóm), not anyone's own: sharing with it gives the level to all its members.
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (lead, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (late, lateId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var dev = (await (await lead.PostAsJsonAsync("/api/v1/workspaces", new { name = "DEV", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await lead.PostAsJsonAsync($"/api/v1/workspaces/{dev}/members", new { userIds = new[] { memberId }, role = "viewer" })).ReadJsonAsync();
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "dac-ta-dev.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        (await member.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "space_group", id = dev } }, levelId = levels["viewer"], notify = false }))
            .ReadJsonAsync()).ValueKind.Should().Be(JsonValueKind.Object);
        (await member.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await lead.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK, "the group's leader is in it too");
        (await outsider.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // One row for DEV (not one per group of the Space: "Chủ sở hữu — DEV", "Thành viên — DEV").
        async Task<List<JsonElement>> DevRows() => (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("principalKind").GetString() == "space_group" && e.GetProperty("origin").GetString() == "direct").ToList();
        var rows = await DevRows();
        rows.Should().ContainSingle().Which.GetProperty("principalName").GetString().Should().Be("DEV");
        rows[0].GetProperty("principalId").GetGuid().Should().Be(dev);

        // The member list tells who can see documents at all (a member whose system role cannot is flagged).
        (await (await lead.GetAsync($"/api/v1/workspaces/{dev}/members")).ReadJsonAsync()).EnumerateArray().Should().OnlyContain(m => m.GetProperty("canViewDocs").GetBoolean());

        // Someone added to DEV afterwards gets it without sharing again, and finds it in "Được chia sẻ".
        (await late.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await late.GetAsync("/api/v1/shares/with-me")).ReadJsonAsync()).GetProperty("total").GetInt32().Should().Be(0);
        await (await lead.PostAsJsonAsync($"/api/v1/workspaces/{dev}/members", new { userIds = new[] { lateId }, role = "editor" })).ReadJsonAsync();
        (await late.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await late.GetAsync("/api/v1/shares/with-me")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("item").GetProperty("id").GetGuid()).Should().Contain(file);
        (await (await member.GetAsync("/api/v1/shares/with-me")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("item").GetProperty("id").GetGuid()).Should().Contain(file, "a member from the start sees it too");

        // Changing the row changes it for the whole Space (the leader too), and removing it takes it back from everyone in DEV.
        (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{rows[0].GetProperty("id").GetGuid()}", new { levelId = levels["editor"] })).EnsureSuccessStatusCode();
        rows = await DevRows();
        rows.Should().ContainSingle().Which.GetProperty("levelId").GetGuid().Should().Be(levels["editor"]);
        (await owner.DeleteAsync($"/api/v1/items/{file}/permissions/{rows[0].GetProperty("id").GetGuid()}")).EnsureSuccessStatusCode();
        (await DevRows()).Should().BeEmpty();
        (await member.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await lead.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Changing_a_level_keeps_the_row_where_it_is()
    {
        // "Người có quyền truy cập" lists grants in the order they were given: picking another level must not move the row.
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, firstId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, secondId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "thu-tu.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        foreach (var (who, level) in new[] { (firstId, "viewer"), (secondId, "editor") })
            (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(who) }, levelId = levels[level], notify = false })).EnsureSuccessStatusCode();
        async Task<List<JsonElement>> Rows() => (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("origin").GetString() == "direct").ToList();
        var rows = await Rows();
        rows.Select(r => r.GetProperty("principalId").GetGuid()).Should().Equal(firstId, secondId);

        // Swap the levels: the first stays first, the second stays second.
        (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{rows[0].GetProperty("id").GetGuid()}", new { levelId = levels["owner"] })).EnsureSuccessStatusCode();
        (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{rows[1].GetProperty("id").GetGuid()}", new { levelId = levels["view_only"] })).EnsureSuccessStatusCode();
        (await Rows()).Select(r => r.GetProperty("principalId").GetGuid()).Should().Equal(firstId, secondId);
    }

    [Fact]
    public async Task Share_with_levels_list_sources_change_and_take_back()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (editor, editorId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (commenter, commenterId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (stranger, strangerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space chia sẻ mới", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { editorId }, role = "editor" })).ReadJsonAsync();
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Chiến dịch" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var file = (await StorageTests.UploadAsync(owner, ws, folder, "ke-hoach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();

        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        levels.Keys.Should().Contain(["owner", "content_manager", "editor", "contributor", "commenter", "viewer", "view_only", "approver"]);

        // The owner shares the file "Bình luận" with someone outside the Space, until a date; they are told.
        var until = DateTime.UtcNow.AddDays(10);
        var granted = await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { User(commenterId) }, levelId = levels["commenter"], expiresAt = until, notify = true, message = "Nhờ góp ý" })).ReadJsonAsync();
        granted.GetProperty("granted").GetInt32().Should().Be(1);
        (await commenter.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await commenter.GetAsync($"/api/v1/workspaces/{ws}/items?folderId={folder}")).StatusCode.Should().Be(HttpStatusCode.OK, "the shared file shows in its folder");
        (await commenter.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.NotFound, "nothing on the folder above");
        var notes = await (await commenter.GetAsync("/api/v1/notifications")).ReadJsonAsync();
        notes.GetProperty("items").EnumerateArray().Should().Contain(n => n.GetProperty("title").GetString()!.Contains("ke-hoach.png") && n.GetProperty("title").GetString()!.Contains("Bình luận"));

        var list = await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync();
        list.GetProperty("hasUniqueAcl").GetBoolean().Should().BeTrue("sharing one item gives it its own permissions, like SharePoint");
        list.GetProperty("canManage").GetBoolean().Should().BeTrue();
        var entries = list.GetProperty("entries").EnumerateArray().ToList();
        var mine = entries.Single(e => e.GetProperty("principalId").GetGuid() == commenterId);
        mine.GetProperty("levelName").GetString().Should().Be("Bình luận");
        mine.GetProperty("origin").GetString().Should().Be("direct");
        mine.GetProperty("editable").GetBoolean().Should().BeTrue();
        mine.GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(until, TimeSpan.FromSeconds(2));
        entries.Should().Contain(e => e.GetProperty("origin").GetString() == "space" && e.GetProperty("originLabel").GetString() == "Thành viên Space");

        // A Space member with "Chỉnh sửa" may share, but not above their own rights; someone without rights cannot share at all.
        (await editor.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(strangerId) }, levelId = levels["owner"] }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await (await editor.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(strangerId) }, levelId = levels["viewer"], notify = false })).ReadJsonAsync())
            .GetProperty("granted").GetInt32().Should().Be(1);
        (await commenter.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(ownerId) }, levelId = levels["viewer"] }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "Bình luận cannot share");
        (await editor.GetAsync($"/api/v1/items/{file}/permissions")).StatusCode.Should().Be(HttpStatusCode.OK);
        var strangerEntry = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("principalId").GetGuid() == strangerId).GetProperty("id").GetGuid();
        (await editor.DeleteAsync($"/api/v1/items/{file}/permissions/{strangerEntry}")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "removing others needs Quản lý");

        // Change the level, then take it back.
        var entryId = mine.GetProperty("id").GetGuid();
        (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{entryId}", new { levelId = levels["view_only"], clearExpiry = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var rights = await (await commenter.GetAsync($"/api/v1/items/{file}/effective-permissions")).ReadJsonAsync();
        rights.GetProperty("rights").EnumerateArray().Select(r => r.GetString()).Should().Contain("OpenItems").And.NotContain("Download");
        (await owner.DeleteAsync($"/api/v1/items/{file}/permissions/{entryId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await commenter.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // The stranger leaves the grant given to them.
        (await stranger.DeleteAsync($"/api/v1/items/{file}/permissions/{strangerEntry}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await stranger.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Break_and_restore_inheritance_and_general_access_for_the_whole_unit()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (anyone, _, _) = await factory.CreateUserClientAsync("chi_xem");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space kế thừa", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).ReadJsonAsync();
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Riêng" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        // Start empty (only who manages): the Space member loses access; restore brings it back.
        (await owner.PostAsync($"/api/v1/items/{folder}/inheritance?copy=false", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var why = await (await owner.GetAsync($"/api/v1/items/{folder}/permissions")).ReadJsonAsync();
        why.GetProperty("hasUniqueAcl").GetBoolean().Should().BeTrue();
        (await owner.DeleteAsync($"/api/v1/items/{folder}/inheritance")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await member.PostAsync($"/api/v1/items/{folder}/inheritance", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "Chỉnh sửa does not manage permissions");

        // "Mọi người trong đơn vị": anyone signed in may open it (here: view), then it is restricted again.
        (await anyone.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.PutAsJsonAsync($"/api/v1/items/{folder}/general-access", new { mode = "organization", levelId = levels["viewer"] })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anyone.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await owner.GetAsync($"/api/v1/items/{folder}/permissions")).ReadJsonAsync()).GetProperty("generalAccess").GetString().Should().Be("organization");
        (await owner.PutAsJsonAsync($"/api/v1/items/{folder}/general-access", new { mode = "restricted" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anyone.GetAsync($"/api/v1/items/{folder}/permissions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Request_access_then_approve_with_another_level()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (asker, askerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "bao-cao-rieng.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        // Opened by its address: no access, the owner's name but not the file's.
        (await asker.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var info = await (await asker.GetAsync($"/api/v1/items/{file}/access-info")).ReadJsonAsync();
        info.GetProperty("hasAccess").GetBoolean().Should().BeFalse();
        info.GetProperty("ownerName").GetString().Should().NotBeNullOrEmpty();
        info.ToString().Should().NotContain("bao-cao-rieng");

        (await asker.PostAsJsonAsync($"/api/v1/items/{file}/access-requests", new { levelId = levels["editor"], message = "Cần sửa số liệu" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await asker.GetAsync($"/api/v1/items/{file}/access-info")).ReadJsonAsync()).GetProperty("requestPending").GetBoolean().Should().BeTrue();
        var notes = await (await owner.GetAsync("/api/v1/notifications")).ReadJsonAsync();
        notes.GetProperty("items").EnumerateArray().Should().Contain(n => n.GetProperty("type").GetString() == "access_request");
        (await asker.GetAsync($"/api/v1/items/{file}/access-requests")).StatusCode.Should().Be(HttpStatusCode.NotFound, "only who manages the item sees its requests");

        var pending = (await (await owner.GetAsync("/api/v1/access-requests")).ReadJsonAsync()).EnumerateArray().Single(r => r.GetProperty("itemId").GetGuid() == file);
        pending.GetProperty("requesterId").GetGuid().Should().Be(askerId);
        pending.GetProperty("requestedLevelName").GetString().Should().Be("Chỉnh sửa");
        // Approved, but as "Người xem".
        (await owner.PostAsJsonAsync($"/api/v1/access-requests/{pending.GetProperty("id").GetGuid()}/decide", new { approve = true, levelId = levels["viewer"] }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asker.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var rights = await (await asker.GetAsync($"/api/v1/items/{file}/effective-permissions")).ReadJsonAsync();
        rights.GetProperty("rights").EnumerateArray().Select(r => r.GetString()).Should().Contain("Download").And.NotContain("EditItems");
        (await (await asker.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().Contain(n => n.GetProperty("type").GetString() == "access_request" && n.GetProperty("title").GetString()!.Contains("đã được duyệt"));
        (await owner.PostAsJsonAsync($"/api/v1/access-requests/{pending.GetProperty("id").GetGuid()}/decide", new { approve = false }))
            .StatusCode.Should().Be(HttpStatusCode.Conflict, "already decided");
    }

    [Fact]
    public async Task Old_share_api_changes_only_its_own_principal()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (newModel, newModelId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (legacy, legacyId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "chia-se-hai-cach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(newModelId) }, levelId = levels["commenter"], notify = false })).ReadJsonAsync();
        // Shared through the old API (mobile / scripts): the grant made with the new dialog stays.
        await (await owner.PostAsJsonAsync("/api/v1/shares", new { resourceType = "file", resourceId = file, targets = new[] { new { type = "user", id = legacyId } }, accessLevel = 1 })).ReadJsonAsync();
        (await newModel.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await legacy.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var share = (await (await owner.GetAsync($"/api/v1/shares?resourceType=file&resourceId={file}")).ReadJsonAsync()).EnumerateArray().Single();
        (await owner.DeleteAsync($"/api/v1/shares/{share.GetProperty("id").GetGuid()}")).IsSuccessStatusCode.Should().BeTrue();
        (await legacy.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await newModel.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var entries = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray().ToList();
        entries.Should().ContainSingle(e => e.GetProperty("principalId").GetGuid() == newModelId).Which.GetProperty("levelName").GetString().Should().Be("Bình luận");
    }

    [Fact]
    public async Task Four_kinds_of_link_with_levels_hashed_tokens_and_revocation()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (listed, listedId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (colleague, colleagueId, _) = await factory.CreateUserClientAsync("bien_tap");
        var anon = factory.CreateClient();
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "lien-ket-bon-loai.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        async Task<JsonElement> Save(object body, Guid? id = null) => id is { } x
            ? await (await owner.PutAsJsonAsync($"/api/v1/share-links/{x}", body)).ReadJsonAsync()
            : await (await owner.PostAsJsonAsync("/api/v1/share-links", body)).ReadJsonAsync();
        string Token(JsonElement link) => link.GetProperty("token").GetString()!;

        // "Người cụ thể": only the listed person, who gets "Bình luận" through the link (also in their own drive views).
        var specific = await Save(new { resourceType = "file", resourceId = file, scope = "specific", levelId = levels["commenter"], allowDownload = true, people = new[] { listedId } });
        specific.GetProperty("people").EnumerateArray().Single().GetProperty("id").GetGuid().Should().Be(listedId);
        Token(specific).Should().NotBeNullOrEmpty();
        (await listed.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK, "a listed person's access comes from the model");
        (await (await listed.GetAsync($"/api/v1/items/{file}/effective-permissions")).ReadJsonAsync()).GetProperty("rights").EnumerateArray()
            .Select(r => r.GetString()).Should().Contain("Comment").And.NotContain("EditItems");
        (await colleague.PostAsJsonAsync($"/api/v1/public/s/{Token(specific)}/open", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{Token(specific)}/open", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await listed.PostAsJsonAsync($"/api/v1/public/s/{Token(specific)}/open", new { })).StatusCode.Should().Be(HttpStatusCode.OK);

        // "Mọi người trong tổ chức": whoever signed in opens it gets its level; not before.
        var org = await Save(new { resourceType = "file", resourceId = file, scope = "organization", levelId = levels["viewer"], allowDownload = true });
        (await colleague.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await colleague.PostAsJsonAsync($"/api/v1/public/s/{Token(org)}/open", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await colleague.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var entries = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray().ToList();
        entries.Where(e => e.GetProperty("principalKind").GetString() == "link").Should().HaveCount(2)
            .And.OnlyContain(e => !e.GetProperty("editable").GetBoolean() && e.GetProperty("originLabel").GetString() == "Qua liên kết chia sẻ");

        // "Người đã có quyền": just the address; "Bất kỳ ai": no sign-in, the link's level (Chỉ xem: no download).
        var existing = await Save(new { resourceType = "file", resourceId = file, scope = "existing", allowDownload = true });
        existing.GetProperty("levelId").ValueKind.Should().Be(JsonValueKind.Null);
        var anyone = await Save(new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["view_only"], allowDownload = true });
        anyone.GetProperty("allowDownload").GetBoolean().Should().BeFalse("Chỉ xem never downloads");
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{Token(anyone)}/open", new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["owner"] }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Only hashes are stored; the address is shown again from the server key.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Abstractions.IAppDbContext>();
            var row = await db.ShareLinks.AsNoTracking().SingleAsync(l => l.Id == anyone.GetProperty("id").GetGuid());
            row.TokenHash.Should().HaveLength(64).And.NotContain(Token(anyone));
        }
        var list = (await (await owner.GetAsync($"/api/v1/share-links?resourceType=file&resourceId={file}")).ReadJsonAsync()).EnumerateArray().ToList();
        list.Should().HaveCount(4).And.OnlyContain(l => l.GetProperty("url").GetString()!.EndsWith("/s/" + l.GetProperty("token").GetString()));

        // Revoked: the access it gave goes with it.
        (await owner.DeleteAsync($"/api/v1/share-links/{org.GetProperty("id").GetGuid()}")).IsSuccessStatusCode.Should().BeTrue();
        (await colleague.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Turning "Người cụ thể" into "Người đã có quyền" takes the listed person's access away too.
        await Save(new { resourceType = "file", resourceId = file, scope = "existing", allowDownload = true }, specific.GetProperty("id").GetGuid());
        (await listed.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Sharing_policies_strictest_tier_wins_and_the_space_rules_hold()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, otherMemberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (outsider, outsiderId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space chính sách", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId, otherMemberId }, role = "editor" })).ReadJsonAsync();
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Nội bộ" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var file = (await StorageTests.UploadAsync(owner, ws, folder, "chinh-sach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        object Anyone(DateTime? until = null) => new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["viewer"], allowDownload = true, expiresAt = until };

        // An "anyone" link: at most 30 days by default (none given = 30 days).
        var link = await (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone())).ReadJsonAsync();
        link.GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(5));
        (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone(DateTime.UtcNow.AddDays(60)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // The links made so far follow the policy: the file's own, and one to a folder holding a file that is stricter.
        var outer = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Ngoài" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var inside = (await StorageTests.UploadAsync(owner, ws, outer, "rieng.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var onFolder = await (await owner.PostAsJsonAsync("/api/v1/share-links", new { resourceType = "folder", resourceId = outer, scope = "anyone", levelId = levels["viewer"], allowDownload = true })).ReadJsonAsync();
        var anon = factory.CreateClient();
        async Task<string> Opened(JsonElement l)
        {
            var address = $"/api/v1/public/s/{l.GetProperty("token").GetString()}";
            var access = (await (await anon.PostAsJsonAsync($"{address}/open", new { })).ReadJsonAsync()).GetProperty("accessToken").GetString()!;
            return $"{address}/{{0}}?access={Uri.EscapeDataString(access)}";
        }
        async Task<HttpStatusCode> Status(string address) => (await anon.GetAsync(address)).StatusCode;
        var (filePage, folderPage) = (await Opened(link), await Opened(onFolder));
        var (content, items) = (string.Format(filePage, "content"), string.Format(folderPage, "items"));
        var below = string.Format(folderPage, "content") + $"&fileId={inside}";
        (await Status(content)).Should().Be(HttpStatusCode.OK);
        (await Status(below)).Should().Be(HttpStatusCode.OK);
        (await owner.PutAsJsonAsync($"/api/v1/items/{inside}/external-sharing", new { external = "off" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Status(below)).Should().Be(HttpStatusCode.Forbidden);
        (await (await anon.GetAsync(items)).ReadJsonAsync()).GetProperty("items").GetArrayLength().Should().Be(0);

        // The folder says "Chỉ nội bộ": no anyone link below it, and the policy says why.
        (await owner.PutAsJsonAsync($"/api/v1/items/{folder}/external-sharing", new { external = "off" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var p = await (await owner.GetAsync($"/api/v1/items/{file}/sharing-policy")).ReadJsonAsync();
        p.GetProperty("external").GetString().Should().Be("off");
        p.GetProperty("externalSource").GetString().Should().Be("Thư mục \"Nội bộ\"");
        p.GetProperty("anyoneLinksAllowed").GetBoolean().Should().BeFalse();
        (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Status(content)).Should().Be(HttpStatusCode.Forbidden, "a link made earlier stops too, also in a page already open");
        (await anon.PostAsJsonAsync($"/api/v1/public/s/{link.GetProperty("token").GetString()}/open", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.PutAsJsonAsync($"/api/v1/items/{folder}/external-sharing", new { external = "anyone" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PutAsJsonAsync($"/api/v1/items/{folder}/external-sharing", new { external = (string?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Status(content)).Should().Be(HttpStatusCode.OK, "allowed again");

        // The Space: stricter outside sharing, members share only with members, only its owners decide access requests.
        (await member.PutAsJsonAsync($"/api/v1/workspaces/{ws}/sharing-policy", new { external = "off", membersShareOutside = false, allowItemSharing = true, accessRequestDeciders = "space_owners" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/sharing-policy", new { external = "existing_guests", membersShareOutside = false, allowItemSharing = true, accessRequestDeciders = "space_owners" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await (await owner.GetAsync($"/api/v1/items/{file}/sharing-policy")).ReadJsonAsync()).GetProperty("externalSource").GetString().Should().Be("Space \"Space chính sách\"");
        (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await member.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(outsiderId) }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "members share only inside the Space");
        (await member.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(otherMemberId) }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(outsiderId) }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK, "who manages the Space is not bound by it");

        // No single items shared by members: neither grants on a folder nor stopping inheritance.
        (await owner.PutAsJsonAsync($"/api/v1/workspaces/{ws}/sharing-policy", new { external = "existing_guests", membersShareOutside = true, allowItemSharing = false, accessRequestDeciders = "space_owners" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await member.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { User(otherMemberId) }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var space = await (await owner.GetAsync($"/api/v1/workspaces/{ws}/sharing-policy")).ReadJsonAsync();
        space.GetProperty("allowItemSharing").GetBoolean().Should().BeFalse();
        space.GetProperty("accessRequestDeciders").GetString().Should().Be("space_owners");

        // Access requests go to the Space's owners.
        var other = (await StorageTests.UploadAsync(owner, ws, null, "rieng-tu.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        (await outsider.PostAsJsonAsync($"/api/v1/items/{other}/access-requests", new { levelId = levels["viewer"] })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await owner.GetAsync("/api/v1/access-requests")).ReadJsonAsync()).EnumerateArray().Should().Contain(r => r.GetProperty("itemId").GetGuid() == other);
        (await (await member.GetAsync("/api/v1/access-requests")).ReadJsonAsync()).EnumerateArray().Should().NotContain(r => r.GetProperty("itemId").GetGuid() == other);
    }

    [Fact]
    public async Task Expiry_is_announced_three_days_ahead_and_can_be_extended()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (guest, guestId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "sap-het-han.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
            new { targets = new[] { User(guestId) }, levelId = levels["viewer"], expiresAt = DateTime.UtcNow.AddDays(2), notify = false })).ReadJsonAsync();
        var link = await (await owner.PostAsJsonAsync("/api/v1/share-links",
            new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["viewer"], allowDownload = true, expiresAt = DateTime.UtcNow.AddDays(1) })).ReadJsonAsync();
        var entry = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("principalId").GetGuid() == guestId).GetProperty("id").GetGuid();

        async Task Run()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Features.Access.ExpiryReminders>().RunAsync(CancellationToken.None);
        }
        async Task<List<JsonElement>> Notes(HttpClient c) => (await (await c.GetAsync("/api/v1/notifications?pageSize=50")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Where(n => n.GetProperty("type").GetString() == "permission_expiry").ToList();

        await Run();
        await Run(); // once only
        var toGuest = (await Notes(guest)).Where(n => n.GetProperty("title").GetString()!.Contains("sẽ hết hạn")).ToList();
        toGuest.Should().ContainSingle().Which.GetProperty("link").GetString().Should().Be($"/renew/permission/{entry}");
        var toOwner = await Notes(owner);
        toOwner.Should().Contain(n => n.GetProperty("title").GetString()!.Contains("Quyền của") && n.GetProperty("link").GetString() == $"/renew/permission/{entry}");
        toOwner.Should().Contain(n => n.GetProperty("link").GetString() == $"/renew/link/{link.GetProperty("id").GetGuid()}");

        // The guest may only ask; the owner extends (from the old end date), and the guest is told.
        var seen = await (await guest.GetAsync($"/api/v1/renewals/permission/{entry}")).ReadJsonAsync();
        seen.GetProperty("canExtend").GetBoolean().Should().BeFalse();
        seen.GetProperty("canRequest").GetBoolean().Should().BeTrue();
        (await guest.PostAsJsonAsync($"/api/v1/renewals/permission/{entry}/extend", new { days = 30 })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await guest.PostAsync($"/api/v1/renewals/permission/{entry}/request", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await owner.GetAsync("/api/v1/access-requests")).ReadJsonAsync()).EnumerateArray().Should().Contain(r => r.GetProperty("itemId").GetGuid() == file);
        var extended = await (await owner.PostAsJsonAsync($"/api/v1/renewals/permission/{entry}/extend", new { days = 30 })).ReadJsonAsync();
        extended.GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(32), TimeSpan.FromMinutes(5));
        (await Notes(guest)).Should().Contain(n => n.GetProperty("title").GetString()!.Contains("đã được gia hạn"));
        (await (await owner.PostAsJsonAsync($"/api/v1/renewals/link/{link.GetProperty("id").GetGuid()}/extend", new { days = 90 })).ReadJsonAsync())
            .GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(5), "an anyone link never lives longer than the policy allows");

        // Once it has ended: told again.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Application.Abstractions.IAppDbContext>();
            await db.AclEntries.Where(e => e.Id == entry).ExecuteUpdateAsync(u => u.SetProperty(e => e.ExpiresAt, DateTime.UtcNow.AddHours(-1)));
        }
        await Run();
        (await Notes(guest)).Should().Contain(n => n.GetProperty("title").GetString()!.Contains("đã hết hạn"));
    }

    /// <summary>
    /// A guest of the tenant (BlueID account type "guest"; invited at BlueID since step B9 — before, by email with a sign-in code) sees only
    /// what is shared with them directly: not what is shared with "everyone in the organisation", no looking people up, no sharing on.
    /// </summary>
    [Fact]
    public async Task A_guest_sees_only_what_is_shared_with_them()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        var guest = factory.BearerClient(guestPerson);
        (await (await guest.GetAsync("/api/v1/auth/me")).ReadJsonAsync()).GetProperty("isGuest").GetBoolean().Should().BeTrue();
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "cho-khach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var hidden = (await StorageTests.UploadAsync(owner, ws, null, "noi-bo.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "guest", id = guestPerson.Sub } }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.PutAsJsonAsync($"/api/v1/items/{hidden}/general-access", new { mode = "organization", levelId = levels["viewer"] })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await guest.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await guest.GetAsync($"/api/v1/files/{hidden}")).StatusCode.Should().Be(HttpStatusCode.NotFound, "\"Mọi người trong đơn vị\" is not for guests");
        (await guest.GetAsync("/api/v1/users/lookup?q=a")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var (colleague, colleagueId, _) = await factory.CreateUserClientAsync("chi_xem");
        (await guest.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { new { kind = "user", id = colleagueId } }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden, "a guest does not share on");
        (await (await guest.GetAsync("/api/v1/shares/with-me")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().Contain(i => i.GetProperty("item").GetProperty("id").GetGuid() == file);
        var entries = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray().ToList();
        entries.Should().Contain(e => e.GetProperty("principalKind").GetString() == "guest");
        colleague.Dispose();
    }

    /// <summary>
    /// SharePoint "Allow guests to share items they don't own" (<c>guest.can_share</c>, on by default): a guest given "Chỉnh sửa" shares on;
    /// turned off, they no longer share, make links or see the share rights on items of others — what they created themselves stays theirs to share.
    /// </summary>
    [Fact]
    public async Task Guests_share_on_only_while_the_organisation_lets_them()
    {
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        var guest = factory.BearerClient(guestPerson);
        (await guest.GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var (_, colleagueId, _) = await factory.CreateUserClientAsync("chi_xem");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var folder = (await (await owner.PostAsJsonAsync("/api/v1/folders", new { workspaceId = ws, name = "Với khách" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        var theirs = (await StorageTests.UploadAsync(owner, ws, folder, "cua-chu.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{folder}/permissions", new { targets = new[] { new { kind = "guest", id = guestPerson.Sub } }, levelId = levels["editor"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var mine = (await StorageTests.UploadAsync(guest, ws, folder, "cua-khach.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        Task<HttpResponseMessage> Share(Guid item) => guest.PostAsJsonAsync($"/api/v1/items/{item}/permissions",
            new { targets = new[] { new { kind = "user", id = colleagueId } }, levelId = levels["viewer"], notify = false });
        Task<HttpResponseMessage> Link(Guid item) => guest.PostAsJsonAsync("/api/v1/share-links",
            new { resourceType = "file", resourceId = item, scope = "specific", levelId = levels["viewer"], allowDownload = true, people = new[] { colleagueId } });

        (await Share(theirs)).StatusCode.Should().Be(HttpStatusCode.OK, "SharePoint's default: guests share what they may edit");
        try
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["guest.can_share"] = false })).IsSuccessStatusCode.Should().BeTrue();
            (await Share(theirs)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await Share(folder)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await Link(theirs)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            var effective = (await (await guest.GetAsync($"/api/v1/items/{theirs}/explain")).ReadJsonAsync());
            effective.GetProperty("restrictions").EnumerateArray().Select(r => r.GetString()).Should().Contain(r => r!.Contains("không do họ tạo"));
            (await guest.GetAsync($"/api/v1/files/{theirs}")).StatusCode.Should().Be(HttpStatusCode.OK, "reading and editing stay");
            (await Share(mine)).StatusCode.Should().Be(HttpStatusCode.OK, "a file the guest created is theirs to share");
            (await Link(mine)).IsSuccessStatusCode.Should().BeTrue();
            (await owner.PostAsJsonAsync($"/api/v1/items/{theirs}/permissions", new { targets = new[] { new { kind = "user", id = colleagueId } }, levelId = levels["viewer"], notify = false }))
                .StatusCode.Should().Be(HttpStatusCode.OK, "people of the organisation are not concerned");
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["guest.can_share"] = true })).IsSuccessStatusCode.Should().BeTrue();
        }
        (await Share(theirs)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>
    /// Sharing by email (step B9): the address finds a person or a BlueID guest of the tenant; BlueDrive invites nobody itself — an address
    /// unknown to the directory is refused with the way forward (invite them as a guest at BlueID first).
    /// </summary>
    [Fact]
    public async Task Sharing_by_email_finds_BlueID_guests_and_invites_nobody()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        (await factory.BearerClient(guestPerson).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "theo-email.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());

        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = Array.Empty<object>(), emails = new[] { guestPerson.Upn.ToUpperInvariant() }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.BearerClient(guestPerson).GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var entries = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray().ToList();
        entries.Should().Contain(e => e.GetProperty("principalId").GetGuid() == guestPerson.Sub && e.GetProperty("principalKind").GetString() == "guest");

        var stranger = $"nguoi-la-{Guid.NewGuid():N}@ngoai.test";
        // Nobody the directory knows: a link opened with a code (InvitedLinkTests), not an account.
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = Array.Empty<object>(), emails = new[] { stranger }, levelId = levels["viewer"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BlueDrive.Infrastructure.Persistence.AppDbContext>();
        (await db.Users.CountAsync(u => u.Username.Contains(stranger))).Should().Be(0, "no local guest is created any more");
    }
    /// <summary>
    /// SharePoint's "allow only users in specific security groups to share externally" (<c>share.external_groups</c>): outside the listed
    /// groups nobody shares with guests, makes "anyone" links or gives a guest more time; sharing inside the organisation is untouched.
    /// </summary>
    [Fact]
    public async Task Only_members_of_the_listed_groups_share_outside_the_organisation()
    {
        var admin = await factory.AdminClientAsync();
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, colleague, _) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        (await factory.BearerClient(guestPerson).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "ra-ngoai.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        object ToGuest() => new { targets = Array.Empty<object>(), emails = new[] { guestPerson.Upn }, levelId = levels["viewer"], notify = false };
        object Anyone() => new { resourceType = "file", resourceId = file, scope = "anyone", levelId = levels["viewer"], allowDownload = true };
        async Task<JsonElement> Policy() => await (await owner.GetAsync($"/api/v1/items/{file}/sharing-policy")).ReadJsonAsync();

        var groupName = $"Chia se ra ngoai {Guid.NewGuid():N}";
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.external_groups"] = new[] { groupName } })).EnsureSuccessStatusCode();
        try
        {
            (await Policy()).GetProperty("canShareOutside").GetBoolean().Should().BeFalse();
            (await Policy()).GetProperty("anyoneLinksAllowed").GetBoolean().Should().BeFalse();
            (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", ToGuest())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.PostAsJsonAsync("/api/v1/share-links",
                new { resourceType = "file", resourceId = file, scope = "specific", levelId = levels["viewer"], allowDownload = true, people = new[] { guestPerson.Sub } }))
                .StatusCode.Should().Be(HttpStatusCode.Forbidden);
            // Inside the organisation nothing changes.
            (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(colleague) }, levelId = levels["viewer"], notify = false }))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            // A member of the group (nested through the directory) shares outside again.
            await factory.CreateGroupAsync(groupName, ownerId);
            (await Policy()).GetProperty("canShareOutside").GetBoolean().Should().BeTrue();
            (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", ToGuest())).StatusCode.Should().Be(HttpStatusCode.OK);
            (await owner.PostAsJsonAsync("/api/v1/share-links", Anyone())).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.external_groups"] = Array.Empty<string>() })).EnsureSuccessStatusCode();
        }
        (await Policy()).GetProperty("canShareOutside").GetBoolean().Should().BeTrue();
    }

    /// <summary>
    /// SharePoint's guest access expiration (<c>guest.access_expire_days</c>): a guest's access given, changed or renewed ends at most N days
    /// from then — no end date asked gets that limit; people of the organisation are untouched.
    /// </summary>
    [Fact]
    public async Task A_guests_access_ends_within_the_organisations_limit()
    {
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (_, colleague, _) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        (await factory.BearerClient(guestPerson).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "khach-het-han.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        async Task<JsonElement> Entry(Guid who) => (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Single(e => e.GetProperty("principalId").GetGuid() == who);
        static DateTime? Ends(JsonElement e) => e.GetProperty("expiresAt").ValueKind == JsonValueKind.Null ? null : e.GetProperty("expiresAt").GetDateTime();

        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["guest.access_expire_days"] = 10 })).EnsureSuccessStatusCode();
        try
        {
            (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions",
                new { targets = new[] { User(colleague) }, emails = new[] { guestPerson.Upn }, levelId = levels["viewer"], notify = false })).EnsureSuccessStatusCode();
            Ends(await Entry(guestPerson.Sub)).Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(5));
            Ends(await Entry(colleague)).Should().BeNull("people of the organisation keep access without an end");

            // A shorter date stays; a longer one or none at all is brought back to the limit.
            var entry = (await Entry(guestPerson.Sub)).GetProperty("id").GetGuid();
            (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{entry}", new { expiresAt = DateTime.UtcNow.AddDays(3) })).EnsureSuccessStatusCode();
            Ends(await Entry(guestPerson.Sub)).Should().BeCloseTo(DateTime.UtcNow.AddDays(3), TimeSpan.FromMinutes(5));
            (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{entry}", new { clearExpiry = true })).EnsureSuccessStatusCode();
            Ends(await Entry(guestPerson.Sub)).Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(5));
            var extended = await (await owner.PostAsJsonAsync($"/api/v1/renewals/permission/{entry}/extend", new { days = 30 })).ReadJsonAsync();
            extended.GetProperty("expiresAt").GetDateTime().Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(5));
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["guest.access_expire_days"] = 0 })).EnsureSuccessStatusCode();
        }
    }

    /// <summary>
    /// SharePoint's default link type and permission (<c>share.default_link_scope</c>, <c>share.default_link_level</c>): the sharing policy of
    /// an item offers them narrowed to what this person may make there, and the link made from them is accepted.
    /// </summary>
    [Fact]
    public async Task The_default_link_is_narrowed_to_what_the_person_may_make()
    {
        var admin = await factory.AdminClientAsync();
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (viewer, viewerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "lien-ket-mac-dinh.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var levels = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(viewerId) }, levelId = levels["viewer"], notify = false }))
            .EnsureSuccessStatusCode();
        async Task<(string, string)> Default(HttpClient who)
        {
            var p = await (await who.GetAsync($"/api/v1/items/{file}/sharing-policy")).ReadJsonAsync();
            return (p.GetProperty("defaultLinkScope").GetString()!, p.GetProperty("defaultLinkLevel").GetString()!);
        }

        (await Default(owner)).Should().Be(("existing", "view"), "the organisation's default is a link for people who already have access");
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.default_link_scope"] = "sideways" })).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.default_link_scope"] = "anyone", ["share.default_link_level"] = "edit" }))
            .EnsureSuccessStatusCode();
        try
        {
            (await Default(owner)).Should().Be(("anyone", "edit"));
            (await Default(viewer)).Should().Be(("existing", "view"), "a viewer gives no access through a link");
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object> { ["share.link_allow_edit"] = false })).EnsureSuccessStatusCode();
            (await Default(owner)).Should().Be(("anyone", "view"), "links for anyone may not edit");
            // The item itself stays inside the organisation: the link reaches the organisation, and may edit again.
            (await owner.PutAsJsonAsync($"/api/v1/items/{file}/external-sharing", new { external = "off" })).EnsureSuccessStatusCode();
            (await Default(owner)).Should().Be(("organization", "edit"));
            (await owner.PostAsJsonAsync("/api/v1/share-links", new
            {
                resourceType = "file", resourceId = file, allowDownload = true, allowEdit = true, requireLogin = true, scope = "organization",
                levelId = levels["editor"], expiresAt = (DateTime?)null, maxAccessCount = (int?)null,
            })).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            (await admin.PutAsJsonAsync("/api/v1/settings", new Dictionary<string, object>
            {
                ["share.default_link_scope"] = "existing", ["share.default_link_level"] = "view", ["share.link_allow_edit"] = true,
            })).EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task Access_list_leaves_out_Space_groups_nobody_is_in()
    {
        var (owner, ownerId, _) = await factory.CreateUserClientAsync("bien_tap");
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        // Drive của tôi: only its owner's group, not the empty "Thành viên / Đóng góp / Khách xem / Duyệt nội dung".
        var drive = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, drive, null, "rieng.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var groups = (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("principalKind").GetString() == "space_group").Select(e => e.GetProperty("levelName").GetString()).ToList();
        groups.Should().ContainSingle().Which.Should().Be("Chủ sở hữu / Quản lý");
        // A Space shows the groups that have people.
        var ws = (await (await owner.PostAsJsonAsync("/api/v1/workspaces", new { name = "Space nhóm có người", type = "group" })).ReadJsonAsync()).GetProperty("id").GetGuid();
        await (await owner.PostAsJsonAsync($"/api/v1/workspaces/{ws}/members", new { userIds = new[] { memberId }, role = "editor" })).ReadJsonAsync();
        var inSpace = (await StorageTests.UploadAsync(owner, ws, null, "chung.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        var spaceGroups = (await (await owner.GetAsync($"/api/v1/items/{inSpace}/permissions")).ReadJsonAsync()).GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("principalKind").GetString() == "space_group").Select(e => e.GetProperty("levelName").GetString()).ToList();
        spaceGroups.Should().BeEquivalentTo(["Chủ sở hữu / Quản lý", "Chỉnh sửa"]);
    }

    /// <summary>
    /// BlueMail D3: sending a link in a mail lets each recipient open the item without any BlueDrive notification; the outcome is per
    /// recipient. The file's content is a redirect to its signed URL.
    /// </summary>
    [Fact]
    public async Task Another_products_message_grants_access_per_recipient_without_notifying()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var colleague = FakeBlueId.Person.Member();
        var colleagueClient = factory.BearerClient(colleague);
        (await colleagueClient.GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        (await factory.BearerClient(guestPerson).GetAsync("/api/v1/auth/me")).EnsureSuccessStatusCode();
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "gui-kem-thu.png", StorageTests.Png)).GetProperty("fileId").GetGuid();
        (await colleagueClient.GetAsync($"/api/v1/files/{file}")).IsSuccessStatusCode.Should().BeFalse();

        var stranger = $"nguoi-la-{Guid.NewGuid():N}@ngoai.test";
        var results = (await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/grant",
                new { recipients = new[] { colleague.Upn, guestPerson.Upn.ToUpperInvariant(), stranger }, role = "view" })).ReadJsonAsync())
            .GetProperty("results").EnumerateArray().ToDictionary(r => r.GetProperty("email").GetString()!, r => r.GetProperty("outcome").GetString());
        results[colleague.Upn.ToLowerInvariant()].Should().Be("granted");
        results[guestPerson.Upn.ToLowerInvariant()].Should().Be("granted");
        results[stranger].Should().Be("refused");
        (await colleagueClient.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await (await colleagueClient.GetAsync("/api/v1/notifications")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().NotContain(n => n.GetProperty("type").GetString() == "share", "the mail is the invitation");

        // Asked again: they can already open it at that level, nothing changes; edit is more, so it is granted.
        (await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/grant", new { recipients = new[] { colleague.Upn }, role = "view" })).ReadJsonAsync())
            .GetProperty("results")[0].GetProperty("outcome").GetString().Should().Be("link_only");
        (await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/grant", new { recipients = new[] { colleague.Upn }, role = "edit" })).ReadJsonAsync())
            .GetProperty("results")[0].GetProperty("outcome").GetString().Should().Be("granted");
        (await owner.PostAsJsonAsync($"/api/v1/items/{file}/grant", new { recipients = new[] { colleague.Upn }, role = "owner" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Someone who may not share the item cannot grant through a mail either.
        var (other, _, _) = await factory.CreateUserClientAsync("bien_tap");
        (await other.PostAsJsonAsync($"/api/v1/items/{file}/grant", new { recipients = new[] { colleague.Upn }, role = "view" })).IsSuccessStatusCode.Should().BeFalse();

        // The content: a redirect to the short-lived signed URL.
        using var noRedirect = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        noRedirect.DefaultRequestHeaders.Authorization = owner.DefaultRequestHeaders.Authorization;
        var content = await noRedirect.GetAsync($"/api/v1/files/{file}/content");
        content.StatusCode.Should().Be(HttpStatusCode.Redirect);
        content.Headers.Location!.ToString().Should().Contain("/content/");
    }

    /// <summary>
    /// OD-199: the phone's "Share with people" sheet. It finds a person and a group by name, invites them and a guest by email in one go, changes
    /// a level and removes access, reading only the fields below; someone who may only view sees who has access but cannot share.
    /// </summary>
    [Fact]
    public async Task The_phone_share_sheet_invites_by_name_or_email_and_changes_or_removes_access()
    {
        var (owner, _, _) = await factory.CreateUserClientAsync("bien_tap");
        var (colleague, colleagueId, colleagueName) = await factory.CreateUserClientAsync("bien_tap");
        var guestPerson = FakeBlueId.Person.Member(["drive.standard"]) with { Guest = true };
        (await factory.BearerClient(guestPerson).GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var (member, memberId, _) = await factory.CreateUserClientAsync("bien_tap");
        var groupName = $"Phong-ke-toan-{Guid.NewGuid():N}";
        var group = await factory.CreateGroupAsync(groupName, memberId);
        var ws = await StorageTests.PersonalWorkspaceAsync(owner);
        var file = (await StorageTests.UploadAsync(owner, ws, null, "chia-se-tu-dien-thoai.png", StorageTests.Png)).GetProperty("fileId").GetGuid();

        // Levels: the sheet offers every level but the owner's, by sortOrder, and picks "viewer" first.
        var levelRows = (await (await owner.GetAsync("/api/v1/permission-levels")).ReadJsonAsync()).EnumerateArray().ToList();
        levelRows.Should().OnlyContain(l => l.GetProperty("sortOrder").ValueKind == JsonValueKind.Number && l.GetProperty("name").GetString()!.Length > 0);
        var levels = levelRows.ToDictionary(l => l.GetProperty("code").GetString()!, l => l.GetProperty("id").GetGuid());
        levels.Should().ContainKeys("viewer", "editor");

        // Find the colleague by name.
        var found = (await (await owner.GetAsync($"/api/v1/users/lookup?q={Uri.EscapeDataString(colleagueName)}&take=20")).ReadJsonAsync()).EnumerateArray().ToList();
        var hit = found.Should().ContainSingle(u => u.GetProperty("id").GetGuid() == colleagueId).Subject;
        hit.GetProperty("username").GetString().Should().NotBeNullOrEmpty();
        hit.TryGetProperty("fullName", out _).Should().BeTrue();
        hit.TryGetProperty("organizationName", out _).Should().BeTrue();
        // …and a group by name (the list is open to everyone signed in).
        (await (await owner.GetAsync($"/api/v1/user-groups?q={groupName}&page=1&pageSize=20")).ReadJsonAsync()).GetProperty("items").EnumerateArray()
            .Should().ContainSingle(g => g.GetProperty("id").GetGuid() == group).Which.GetProperty("name").GetString().Should().Be(groupName);

        // Before sharing: the owner may share, the row list names the owner.
        var before = await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync();
        before.GetProperty("canShare").GetBoolean().Should().BeTrue();
        before.GetProperty("ownerName").GetString().Should().NotBeNullOrEmpty();

        // One send: the person and the group found and a guest typed by email, as Viewer, with a message.
        var granted = await (await owner.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new
        {
            targets = new[] { User(colleagueId), new { kind = "group", id = group } }, emails = new[] { guestPerson.Upn }, levelId = levels["viewer"], expiresAt = (DateTime?)null,
            notify = true, message = "Gửi từ điện thoại",
        })).ReadJsonAsync();
        granted.GetProperty("granted").GetInt32().Should().Be(3);
        (await member.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK, "a member of the group");
        (await colleague.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await factory.BearerClient(guestPerson).GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.OK);

        async Task<JsonElement?> RowOf(Guid principal) => (await (await owner.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync())
            .GetProperty("entries").EnumerateArray().Cast<JsonElement?>().FirstOrDefault(e => e!.Value.GetProperty("principalId").GetGuid() == principal);
        var row = (await RowOf(colleagueId))!.Value;
        row.GetProperty("principalKind").GetString().Should().Be("user");
        row.GetProperty("principalName").GetString().Should().NotBeNullOrEmpty();
        row.GetProperty("levelId").GetGuid().Should().Be(levels["viewer"]);
        row.GetProperty("levelName").GetString().Should().NotBeNullOrEmpty();
        row.GetProperty("origin").GetString().Should().Be("direct");
        row.GetProperty("originLabel").ValueKind.Should().Be(JsonValueKind.String);
        row.GetProperty("editable").GetBoolean().Should().BeTrue();
        (await RowOf(guestPerson.Sub))!.Value.GetProperty("principalKind").GetString().Should().Be("guest");
        (await RowOf(group))!.Value.GetProperty("principalKind").GetString().Should().Be("group");

        // A viewer sees who has access, but the sheet offers no invite and the server refuses one.
        var asViewer = await (await colleague.GetAsync($"/api/v1/items/{file}/permissions")).ReadJsonAsync();
        asViewer.GetProperty("canShare").GetBoolean().Should().BeFalse();
        (await colleague.PostAsJsonAsync($"/api/v1/items/{file}/permissions", new { targets = new[] { User(colleagueId) }, emails = Array.Empty<string>(), levelId = levels["editor"], notify = false }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Change the colleague to Editor, then remove the access.
        var entry = row.GetProperty("id").GetGuid();
        (await owner.PatchAsJsonAsync($"/api/v1/items/{file}/permissions/{entry}", new { levelId = levels["editor"] })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowOf(colleagueId))!.Value.GetProperty("levelId").GetGuid().Should().Be(levels["editor"]);
        (await owner.DeleteAsync($"/api/v1/items/{file}/permissions/{entry}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowOf(colleagueId)).Should().BeNull();
        (await colleague.GetAsync($"/api/v1/files/{file}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
