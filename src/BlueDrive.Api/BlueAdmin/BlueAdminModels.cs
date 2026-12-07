using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BlueDrive.Api.BlueAdmin;

/// <summary>A displayed string of the contract (3.2): stable key and its translation for the caller's language.</summary>
public sealed record Label(string Key, string Text);

/// <summary>A field descriptor (contract 3.3).</summary>
public sealed record FieldDescriptor(
    string Key, string Type, string LabelKey, string Label, object? Value, bool Editable,
    string? DescriptionKey = null, string? Description = null, bool? Required = null, string? Group = null,
    FieldConstraints? Constraints = null, string? DeepLink = null, bool? Sensitive = null, IReadOnlyList<string>? Tags = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public object? Value { get; init; } = Value;
}

public sealed record FieldConstraints(long? Min = null, long? Max = null, int? MaxLength = null, int? MinLength = null, string? Pattern = null,
    IReadOnlyList<FieldOption>? Options = null, int? MaxItems = null);

public sealed record FieldOption(string Value, string LabelKey, string Label);

public sealed record FieldGroup(string Key, string LabelKey, string Label);

public sealed record DeepLink(string Key, string LabelKey, string Label, string? Url = null, string? UrlTemplate = null);

/// <summary>A person value of a field or report cell (contract 3.3 type <c>user</c>, 10.2 column <c>user</c>).</summary>
public sealed record UserRef(string Id, string? DisplayName, string? UserPrincipalName = null);

/// <summary>
/// Base of the contract's controllers: answers in the envelope (3.1), errors with their stable codes (14), no ASP.NET ProblemDetails.
/// </summary>
[Route("blueadmin/v1")]
[Produces("application/json")]
[BlueAdminErrors]
public abstract class BlueAdminControllerBase : ControllerBase
{
    protected BlueAdminCaller Caller => BlueAdminCaller.Of(HttpContext);
    protected string Lang => BlueAdminText.Language(HttpContext);
    protected Label L(string key) => new(key, BlueAdminText.Get(key, Lang));

    protected IActionResult Envelope(object? data) => new JsonResult(BlueAdminContract.Ok(data), BlueAdminContract.Json);

    protected IActionResult Envelope(object? data, int status) =>
        new JsonResult(BlueAdminContract.Ok(data), BlueAdminContract.Json) { StatusCode = status };
}

/// <summary>Turns <see cref="BlueAdminException"/> (and BlueDrive's own errors) into the contract's error envelope.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class BlueAdminErrorsAttribute : Attribute, IAsyncExceptionFilter
{
    public Task OnExceptionAsync(ExceptionContext context)
    {
        var error = context.Exception switch
        {
            BlueAdminException e => e,
            Application.Common.NotFoundException => BlueAdminException.NotFound("not_found"),
            Application.Common.ForbiddenException => BlueAdminException.Forbidden(),
            Application.Common.AppException { StatusCode: 400 or 409 or 422 } app => new BlueAdminException(app.StatusCode == 409 ? 409 : 400,
                app.StatusCode == 409 ? "conflict" : "validation_failed", "error.validation_failed"),
            _ => null,
        };
        if (error is null) return Task.CompletedTask;
        foreach (var (name, value) in error.Headers) context.HttpContext.Response.Headers[name] = value;
        context.Result = new JsonResult(error.Body(BlueAdminText.Language(context.HttpContext)), BlueAdminContract.Json) { StatusCode = error.Status };
        context.ExceptionHandled = true;
        return Task.CompletedTask;
    }
}
