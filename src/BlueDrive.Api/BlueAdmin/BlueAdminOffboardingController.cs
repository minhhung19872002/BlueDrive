using System.Text.Json;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Features.Identity;
using BlueDrive.Application.Features.Users;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>
/// Contract section 6 (a person leaves: the steps BlueDrive offers, a dry run, the run) and section 8 (moving a whole drive is a long
/// operation BlueAdmin polls). The steps are those of BlueDrive's own offboarding page (<see cref="OffboardingSteps"/>).
/// </summary>
public sealed class BlueAdminOffboardingController(IAppDbContext db, OffboardingSteps steps, IAdminOperationQueue queue, ISender mediator, TimeProvider clock,
    BlueAdminPeople people)
    : BlueAdminControllerBase
{
    private const string Kind = "offboarding";
    private static readonly string[] StepIds =
        [RunAdminOperationHandler.TransferFiles, RunAdminOperationHandler.GrantDriveAccess, RunAdminOperationHandler.TransferOwnership, RunAdminOperationHandler.RevokeLinks];
    private const int DefaultDays = 30, MaxDays = 365;

    /// <summary>Section 6.1.</summary>
    [HttpGet("users/{sub}/offboarding")]
    public async Task<IActionResult> Steps(string sub, CancellationToken ct)
    {
        Caller.DemandDriveAdmin();
        // Guests and people not copied yet have nothing here to hand over (P-DRIVE-19).
        if ((await people.FindAsync(sub, ct)).Colleague is not { } user) return Envelope(new { steps = Array.Empty<object>() });
        var manager = user.ManagerId is { } m ? await db.Users.AsNoTracking().Where(u => u.Id == m && u.IsActive && !u.IsGuest)
            .Select(u => new UserRef(u.Id.ToString(), u.FullName, u.Username)).FirstOrDefaultAsync(ct) : null;
        FieldDescriptor Recipient(string help) => new("user", "user", "drive.off.param.user", T("drive.off.param.user"), manager, true,
            help, T(help), Required: true);
        object Step(string id, bool selected, string[] conflicts, params FieldDescriptor[] parameters) => new
        {
            id, titleKey = $"drive.off.{id}", title = T($"drive.off.{id}"), descriptionKey = $"drive.off.{id}.help", description = T($"drive.off.{id}.help"),
            defaultSelected = selected, destructive = false, requires = Array.Empty<string>(), conflicts, parameters,
        };
        return Envelope(new
        {
            steps = new[]
            {
                Step(RunAdminOperationHandler.TransferFiles, true, [RunAdminOperationHandler.GrantDriveAccess], Recipient("drive.off.param.user.transferFiles")),
                Step(RunAdminOperationHandler.GrantDriveAccess, false, [RunAdminOperationHandler.TransferFiles], Recipient("drive.off.param.user.grantDriveAccess"),
                    new FieldDescriptor("days", "int", "drive.off.param.days", T("drive.off.param.days"), DefaultDays, true, Required: true,
                        Constraints: new FieldConstraints(Min: 1, Max: MaxDays))),
                Step(RunAdminOperationHandler.TransferOwnership, true, [], Recipient("drive.off.param.user.transferSiteOwnership")),
                Step(RunAdminOperationHandler.RevokeLinks, false, []),
            },
        });
    }

    public sealed record StepBody(string? Id, Dictionary<string, JsonElement>? Parameters);

    public sealed record RunBody(List<StepBody>? Steps, bool DryRun, string? RequestId);

    /// <summary>Section 6.2: <c>dryRun</c> changes nothing; a run answers 200, or 202 with an operation when it moves a drive.</summary>
    [HttpPost("users/{sub}/offboarding")]
    public async Task<IActionResult> Run(string sub, [FromBody] RunBody? body, CancellationToken ct)
    {
        Caller.DemandDriveAdmin();
        if (!body?.DryRun ?? true) Caller.DemandWrite();
        // No step is offered for them (6.1), so none exists.
        if ((await people.FindAsync(sub, ct)).Colleague is not { } user) throw BlueAdminException.NotFound("step_not_found");
        var errors = new List<(string Code, string Field)>();
        Guid requestId = default;
        if (body is null || (!body.DryRun && string.IsNullOrWhiteSpace(body.RequestId))) errors.Add(("field_required", "requestId"));
        else if (!string.IsNullOrWhiteSpace(body.RequestId) && !Guid.TryParse(body.RequestId, out requestId)) errors.Add(("field_invalid", "requestId"));

        // Section 6.2: the same request again within 24 hours gets the first answer, nothing runs again.
        if (errors.Count == 0 && body is { DryRun: false })
        {
            var earlier = await db.AdminOperations.AsNoTracking().FirstOrDefaultAsync(o => o.RequestId == requestId, ct);
            if (earlier is not null)
            {
                if (earlier.SubjectId != user.Id || earlier.Kind != Kind) throw BlueAdminException.Validation([("field_invalid", "requestId")]);
                return Answer(earlier);
            }
        }

        var requested = new List<OffboardingStepRequest>();
        var recipients = new Dictionary<string, User>();
        // Dry run: why a step would fail (6.2); the others are still tried.
        var problems = new Dictionary<string, string>();
        foreach (var (step, i) in (body?.Steps ?? []).Select((s, i) => (s, i)))
        {
            var field = $"steps[{i}]";
            if (step.Id is null || !StepIds.Contains(step.Id)) throw BlueAdminException.NotFound("step_not_found");
            if (requested.Any(r => r.Id == step.Id)) { errors.Add(("field_invalid", $"{field}.id")); continue; }
            var parameters = step.Parameters ?? [];
            var before = errors.Count;
            var allowed = step.Id switch
            {
                RunAdminOperationHandler.RevokeLinks => Array.Empty<string>(),
                RunAdminOperationHandler.GrantDriveAccess => ["user", "days"],
                _ => ["user"],
            };
            foreach (var key in parameters.Keys.Where(k => !allowed.Contains(k))) errors.Add(("field_unknown", $"{field}.parameters.{key}"));
            Guid? recipient = null;
            if (allowed.Contains("user"))
            {
                // Not sent: the person's manager, the value 6.1 proposes.
                Guid? asked = parameters.TryGetValue("user", out var raw) ? UserId(raw) : user.ManagerId;
                if (parameters.ContainsKey("user") && asked is null && !IsEmpty(raw)) errors.Add(("field_invalid", $"{field}.parameters.user"));
                else if (asked is null) errors.Add(("field_required", $"{field}.parameters.user"));
                else
                {
                    var r = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == asked && u.IsActive && !u.IsGuest && !u.IsApp, ct);
                    if (r is null || r.Id == user.Id) errors.Add(("field_invalid", $"{field}.parameters.user"));
                    else { recipient = r.Id; recipients[step.Id] = r; }
                }
            }
            int? days = null;
            if (allowed.Contains("days"))
            {
                if (!parameters.TryGetValue("days", out var d)) days = DefaultDays;
                else if (d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var n) && n is >= 1 and <= MaxDays) days = n;
                else errors.Add(("field_invalid", $"{field}.parameters.days"));
            }
            if (body!.DryRun && errors.Count > before)
            {
                problems[step.Id] = Problem(errors[before]);
                errors.RemoveRange(before, errors.Count - before);
            }
            requested.Add(new OffboardingStepRequest(step.Id, recipient, days));
        }
        if (requested.Count == 0 && errors.Count == 0) errors.Add(("field_required", "steps"));
        if (errors.Count > 0) throw BlueAdminException.Validation(errors);
        if (requested.Any(r => r.Id == RunAdminOperationHandler.TransferFiles) && requested.Any(r => r.Id == RunAdminOperationHandler.GrantDriveAccess))
            throw new BlueAdminException(409, "step_conflict", "error.step_conflict");

        if (body!.DryRun) return Envelope(new { results = await DryRunAsync(user, requested, recipients, problems, ct), operation = (object?)null });

        var now = clock.GetUtcNow().UtcDateTime;
        var op = new AdminOperation
        {
            Kind = Kind, RequestId = requestId, SubjectId = user.Id, RequestedBy = Caller.Sub!.Value, CreatedAt = now, UpdatedAt = now,
            RequestJson = JsonSerializer.Serialize(requested, RunAdminOperationHandler.Json),
            ResultsJson = JsonSerializer.Serialize(requested.Select(r => new OffboardingStepResult(r.Id, "RUNNING", "drive.off.result.running")), RunAdminOperationHandler.Json),
            // Moving a whole drive takes as long as the drive is big: the Worker does it, BlueAdmin polls (section 8).
            Background = requested.Any(r => r.Id == RunAdminOperationHandler.TransferFiles),
        };
        db.AdminOperations.Add(op);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The same requestId sent twice at once: the other request won, answer with its operation.
            db.AdminOperations.Entry(op).State = EntityState.Detached;
            var winner = await db.AdminOperations.AsNoTracking().FirstAsync(o => o.RequestId == requestId, ct);
            return Answer(winner);
        }
        if (op.Background)
        {
            queue.Enqueue(op.Id);
            return Answer(op);
        }
        return Answer(await mediator.Send(new RunAdminOperationCommand(op.Id), ct));
    }

    /// <summary>Section 8.</summary>
    [HttpGet("operations/{id}")]
    public async Task<IActionResult> Operation(string id, CancellationToken ct)
    {
        Caller.DemandDriveAdmin();
        if (!id.StartsWith("op_", StringComparison.Ordinal) || !Guid.TryParseExact(id[3..], "N", out var guid))
            throw BlueAdminException.NotFound("operation_not_found");
        var op = await db.AdminOperations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == guid, ct) ?? throw BlueAdminException.NotFound("operation_not_found");
        return Envelope(OperationDto(op));
    }

    private IActionResult Answer(AdminOperation op) => op.Background
        ? Envelope(new { results = Results(op), operation = OperationDto(op) }, StatusCodes.Status202Accepted)
        : Envelope(new { results = Results(op), operation = (object?)null });

    private object OperationDto(AdminOperation op) => new
    {
        id = $"op_{op.Id:N}", kind = op.Kind, status = op.Status, createdAt = op.CreatedAt, updatedAt = op.UpdatedAt, progress = op.Progress, results = Results(op),
    };

    private List<object> Results(AdminOperation op) =>
        (JsonSerializer.Deserialize<List<OffboardingStepResult>>(op.ResultsJson, RunAdminOperationHandler.Json) ?? [])
        .Select(r => Result(r.Id, r.Status, r.MessageKey, r.Args)).ToList();

    private object Result(string id, string status, string key, Dictionary<string, string>? args) =>
        new { id, status, messageKey = key, message = Format(key, args) };

    private async Task<List<object>> DryRunAsync(User user, List<OffboardingStepRequest> requested, Dictionary<string, User> recipients,
        Dictionary<string, string> problems, CancellationToken ct)
    {
        var results = new List<object>();
        var drive = await db.Workspaces.AsNoTracking().Where(w => w.OwnerId == user.Id && w.Type == WorkspaceType.Personal).Select(w => (Guid?)w.Id).FirstOrDefaultAsync(ct);
        foreach (var step in requested)
        {
            if (problems.TryGetValue(step.Id, out var problem))
            {
                results.Add(Result(step.Id, "WOULD_FAIL", problem, null));
                continue;
            }
            var name = recipients.GetValueOrDefault(step.Id)?.FullName ?? "";
            results.Add(step.Id switch
            {
                RunAdminOperationHandler.TransferFiles => drive is null
                    ? Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.noDrive", null)
                    : Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.transferFiles", new()
                    {
                        ["count"] = (await db.Files.CountAsync(f => f.WorkspaceId == drive && !f.IsDeleted, ct)).ToString(), ["name"] = name,
                    }),
                RunAdminOperationHandler.GrantDriveAccess => drive is null
                    ? Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.noDrive", null)
                    : Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.grantDriveAccess", new() { ["name"] = name, ["days"] = (step.Days ?? DefaultDays).ToString() }),
                RunAdminOperationHandler.TransferOwnership =>
                    Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.transferSiteOwnership", new() { ["count"] = (await steps.OwnedSpacesAsync(user.Id, ct)).Count.ToString(), ["name"] = name }),
                _ => Result(step.Id, "WOULD_SUCCEED", "drive.off.dry.revokeSharingLinks", new() { ["count"] = (await steps.ActiveLinksAsync(user.Id, ct)).ToString() }),
            });
        }
        return results;
    }

    private string T(string key) => BlueAdminText.Get(key, Lang);

    private string Format(string key, Dictionary<string, string>? args)
    {
        var text = T(key);
        foreach (var (k, v) in args ?? []) text = text.Replace("{" + k + "}", v, StringComparison.Ordinal);
        return text;
    }

    /// <summary>What to tell the administrator about a refused parameter.</summary>
    private static string Problem((string Code, string Field) error) => error switch
    {
        ("field_unknown", _) => "drive.off.dry.parameterUnknown",
        ("field_required", _) => "drive.off.dry.chooseRecipient",
        (_, var f) when f.EndsWith(".days", StringComparison.Ordinal) => "drive.off.dry.daysInvalid",
        _ => "drive.off.dry.recipientInvalid",
    };

    /// <summary>A choice left or made empty: nobody chosen, rather than a wrong person.</summary>
    private static bool IsEmpty(JsonElement raw) =>
        raw.ValueKind == JsonValueKind.Null || (raw.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(raw.GetString()));

    /// <summary>A <c>user</c> value as sent (section 3.3): the <c>sub</c>, or <c>{ "id": sub }</c>.</summary>
    private static Guid? UserId(JsonElement raw)
    {
        var text = raw.ValueKind switch
        {
            JsonValueKind.String => raw.GetString(),
            JsonValueKind.Object when raw.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String => id.GetString(),
            _ => null,
        };
        return BlueIdIds.TryParse(text, out var guid) ? guid : null;
    }
}
