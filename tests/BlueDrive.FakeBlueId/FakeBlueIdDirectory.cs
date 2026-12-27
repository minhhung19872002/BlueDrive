using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BlueDrive.Testing.BlueId;

/// <summary>
/// The directory of one tenant as BlueID's <c>/directory/v1</c> serves it (contract 8): the answer envelope (8.1), objects (8.3),
/// <c>{kind}/delta</c> rounds (8.5) — first round = everything (groups with every member in <c>membersDelta.added</c>), later rounds =
/// each changed object once in its latest state, removed ones as <c>{ id, @removed }</c>, group members as the net result of the round —
/// and <c>410 delta_token_expired</c> for a token the test expires.
/// </summary>
public sealed class FakeBlueIdDirectory
{
    private readonly Lock _gate = new();
    private long _seq;
    private readonly Dictionary<string, Dictionary<Guid, Entry>> _objects = new()
    {
        ["orgUnits"] = [], ["users"] = [], ["groups"] = [],
    };
    private readonly Dictionary<Guid, HashSet<(string Type, Guid Id)>> _members = [];
    private readonly List<(long Seq, Guid Group, string Type, Guid Id, bool Added)> _memberLog = [];
    private readonly HashSet<string> _expired = [];
    private readonly Dictionary<Guid, List<Guid>> _owners = [];

    /// <summary>The organisation's switch <c>policies/collaboration-groups</c> (contract 1.89); null = a BlueID that does not know it. Changes no group.</summary>
    public bool? GuestsMayAccess { get; set; } = true;

    private sealed record Entry(JsonObject? Object, long Seq, string? RemovedReason);

    public void PutUnit(Guid id, Guid? parentId, string name) =>
        Put("orgUnits", id, new JsonObject { ["id"] = id.ToString(), ["parentId"] = parentId?.ToString(), ["name"] = name });

    public void PutUser(FakeBlueId.Person p, Guid? orgUnitId = null, string status = "ACTIVE", string accountType = "MEMBER") =>
        Put("users", p.Sub, new JsonObject
        {
            ["id"] = p.Sub.ToString(), ["tenantId"] = p.Tenant, ["userPrincipalName"] = p.Upn, ["displayName"] = p.Name, ["mail"] = p.Upn,
            ["orgUnitId"] = orgUnitId?.ToString(), ["accountType"] = accountType, ["status"] = status, ["accountEnabled"] = status == "ACTIVE",
            ["licenses"] = new JsonArray(p.Licenses.Select(l => (JsonNode)l).ToArray()), ["source"] = "LOCAL",
        });

    /// <summary>
    /// A person who gets a token is in BlueID's directory (step B9a): listed once, unless a test already put (or removed) them — so a full
    /// delta round never takes away people the tests signed in.
    /// </summary>
    public void EnsureUser(FakeBlueId.Person p)
    {
        lock (_gate)
            if (_objects["users"].ContainsKey(p.Sub)) return;
        PutUser(p, accountType: p.Guest ? "GUEST" : "MEMBER");
    }

    /// <summary>Moves a listed person to another unit (a new version of their directory entry).</summary>
    public void MoveUser(Guid sub, Guid? orgUnitId)
    {
        lock (_gate)
        {
            var entry = _objects["users"][sub].Object ?? throw new InvalidOperationException("The person is not in the directory.");
            var moved = (JsonObject)entry.DeepClone();
            moved["orgUnitId"] = orgUnitId?.ToString();
            _objects["users"][sub] = new Entry(moved, ++_seq, null);
        }
    }

    public void PutGroup(Guid id, string name, string type = "SECURITY") =>
        Put("groups", id, new JsonObject
        {
            ["id"] = id.ToString(), ["displayName"] = name, ["description"] = null, ["type"] = type, ["membership"] = "ASSIGNED", ["visibility"] = "PUBLIC",
        });

    /// <summary>A collaboration group (contract 1.84, 8.7) and who owns it.</summary>
    public void PutCollaborationGroup(Guid id, string name, IReadOnlyList<Guid> owners, bool allowGuests = false, string visibility = "PRIVATE")
    {
        lock (_gate) _owners[id] = [.. owners];
        Put("groups", id, new JsonObject
        {
            ["id"] = id.ToString(), ["displayName"] = name, ["description"] = null, ["type"] = "COLLABORATION", ["membership"] = "ASSIGNED",
            ["visibility"] = visibility, ["allowGuests"] = allowGuests, ["mail"] = $"g{id.ToString("N")[..10]}@acme.test",
        });
    }

    /// <summary><c>GET /directory/v1/groups/{id}/owners</c>, two to a page so that following the cursor is tried too.</summary>
    public HttpResponseMessage Owners(string id, string? cursor)
    {
        lock (_gate)
        {
            if (!Guid.TryParse(id, out var g) || !_objects["groups"].TryGetValue(g, out var e) || e.Object is null)
                return Envelope(HttpStatusCode.NotFound, null, "group_not_found");
            var from = cursor is null ? 0 : int.Parse(cursor);
            var all = _owners.GetValueOrDefault(g) ?? [];
            var items = new JsonArray(all.Skip(from).Take(2).Select(o => (JsonNode)new JsonObject { ["id"] = o.ToString() }).ToArray());
            return Envelope(HttpStatusCode.OK, new JsonObject { ["items"] = items, ["nextCursor"] = from + 2 < all.Count ? (from + 2).ToString() : null }, null);
        }
    }

    public void Remove(string kind, Guid id, string reason = "deleted")
    {
        lock (_gate) _objects[kind][id] = new Entry(null, ++_seq, reason);
    }

    public void AddMember(Guid group, string type, Guid id) => Member(group, type, id, true);

    public void RemoveMember(Guid group, string type, Guid id) => Member(group, type, id, false);

    /// <summary>Every delta token handed out so far stops working (BlueID: 30 days unused → 410).</summary>
    public void ExpireTokens()
    {
        lock (_gate)
            for (var s = 0; s <= _seq; s++)
                foreach (var k in _objects.Keys) _expired.Add($"{k}:{s}");
    }

    private void Put(string kind, Guid id, JsonObject obj)
    {
        lock (_gate) _objects[kind][id] = new Entry(obj, ++_seq, null);
    }

    private void Member(Guid group, string type, Guid id, bool added)
    {
        lock (_gate)
        {
            var set = _members.TryGetValue(group, out var s) ? s : _members[group] = [];
            if (added ? set.Add((type, id)) : set.Remove((type, id))) _memberLog.Add((++_seq, group, type, id, added));
        }
    }

    /// <summary>One answer of <c>GET /directory/v1/{kind}/delta[?deltaToken=…]</c> (one page: the round is small).</summary>
    public HttpResponseMessage Delta(string kind, string? token)
    {
        lock (_gate)
        {
            if (token is not null && _expired.Contains(token))
                return Envelope(HttpStatusCode.Gone, null, "delta_token_expired");
            long since = -1;
            if (token is not null && (!token.StartsWith(kind + ":", StringComparison.Ordinal) || !long.TryParse(token[(kind.Length + 1)..], out since)))
                return Envelope(HttpStatusCode.BadRequest, null, "delta_token_invalid");
            var items = new JsonArray();
            var full = token is null;
            var changedGroups = full ? [] : _memberLog.Where(l => l.Seq > since).Select(l => l.Group).ToHashSet();
            foreach (var (id, entry) in _objects[kind])
            {
                if (full && entry.Object is null) continue;
                if (!full && entry.Seq <= since && !(kind == "groups" && changedGroups.Contains(id))) continue;
                if (entry.Object is null)
                {
                    items.Add(new JsonObject { ["id"] = id.ToString(), ["@removed"] = new JsonObject { ["reason"] = entry.RemovedReason } });
                    continue;
                }
                var obj = (JsonObject)entry.Object.DeepClone();
                WithGuestAccess(obj);
                if (kind == "groups") obj["membersDelta"] = full ? MembersNow(id) : NetMembers(id, since);
                items.Add(obj);
            }
            return Envelope(HttpStatusCode.OK, new JsonObject { ["items"] = items, ["nextCursor"] = null, ["deltaToken"] = $"{kind}:{_seq}" }, null);
        }
    }

    /// <summary><c>GET /directory/v1/groups?filter=type eq "COLLABORATION"</c>, two to a page.</summary>
    public HttpResponseMessage CollaborationGroups(string? cursor)
    {
        lock (_gate)
        {
            var from = cursor is null ? 0 : int.Parse(cursor);
            var all = _objects["groups"].Values.Select(e => e.Object).OfType<JsonObject>().Where(o => o["type"]!.GetValue<string>() == "COLLABORATION").ToList();
            var items = new JsonArray(all.Skip(from).Take(2).Select(o => (JsonNode)WithGuestAccess((JsonObject)o.DeepClone())).ToArray());
            return Envelope(HttpStatusCode.OK, new JsonObject { ["items"] = items, ["nextCursor"] = from + 2 < all.Count ? (from + 2).ToString() : null }, null);
        }
    }

    private JsonObject WithGuestAccess(JsonObject o)
    {
        if (GuestsMayAccess is { } may && o["type"]?.GetValue<string>() == "COLLABORATION") o["guestAccess"] = may;
        return o;
    }

    /// <summary><c>GET /directory/v1/users/{id}</c>.</summary>
    public HttpResponseMessage User(string id)
    {
        lock (_gate)
            return Guid.TryParse(id, out var g) && _objects["users"].TryGetValue(g, out var e) && e.Object is { } o
                ? Envelope(HttpStatusCode.OK, o.DeepClone(), null)
                : Envelope(HttpStatusCode.NotFound, null, "user_not_found");
    }

    private JsonObject MembersNow(Guid group) => new()
    {
        ["added"] = new JsonArray((_members.TryGetValue(group, out var s) ? s : []).Select(m => (JsonNode)Ref(m.Type, m.Id)).ToArray()),
        ["removed"] = new JsonArray(),
    };

    /// <summary>The net result since the token (contract 8.5, 1.3): added then removed in the round = not there.</summary>
    private JsonObject NetMembers(Guid group, long since)
    {
        var added = new JsonArray();
        var removed = new JsonArray();
        foreach (var g in _memberLog.Where(l => l.Group == group && l.Seq > since).GroupBy(l => (l.Type, l.Id)))
        {
            var wasThere = !g.First().Added;
            var isThere = g.Last().Added;
            if (wasThere == isThere) continue;
            (isThere ? added : removed).Add(Ref(g.Key.Type, g.Key.Id));
        }
        return new JsonObject { ["added"] = added, ["removed"] = removed };
    }

    private static JsonObject Ref(string type, Guid id) => new() { ["type"] = type, ["id"] = id.ToString() };

    /// <summary>The answer envelope of BlueID's own APIs (contract 8.1).</summary>
    private static HttpResponseMessage Envelope(HttpStatusCode status, JsonNode? data, string? error)
    {
        var body = new JsonObject
        {
            ["success"] = error is null, ["data"] = data, ["message"] = error,
            ["errors"] = error is null ? new JsonArray() : new JsonArray(new JsonObject { ["code"] = error, ["field"] = null }),
        };
        return new HttpResponseMessage(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
