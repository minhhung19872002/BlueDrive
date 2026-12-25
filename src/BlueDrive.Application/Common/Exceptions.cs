namespace BlueDrive.Application.Common;

/// <summary>Business error mapped to a ProblemDetails response with a Vietnamese message.</summary>
public class AppException(string message, int statusCode = 400, IDictionary<string, string[]>? errors = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public IDictionary<string, string[]>? Errors { get; } = errors;
    /// <summary>
    /// A stable machine-readable reason (<c>quota_exceeded</c>, <c>file_too_large</c>, <c>file_type_blocked</c>…), written as <c>code</c> in the
    /// ProblemDetails: other products (BlueMail) branch on it instead of the HTTP status or the Vietnamese text.
    /// </summary>
    public string? Code { get; init; }
    /// <summary>More members of the ProblemDetails (a redirect address, …).</summary>
    public IReadOnlyDictionary<string, object?>? Extensions { get; init; }
}

/// <summary>The <see cref="AppException.Code"/> values clients may rely on.</summary>
public static class ErrorCodes
{
    public const string QuotaExceeded = "quota_exceeded";
    public const string FileTooLarge = "file_too_large";
    public const string FileTypeBlocked = "file_type_blocked";
    /// <summary>Review B2: the server's disk is nearly full (507); uploads wait until the administrator frees space.</summary>
    public const string DiskFull = "disk_full";
    public const string NotLicensed = "not_licensed";
    public const string ProductNotLicensed = "product_not_licensed";
    /// <summary>The address is one organisation's BlueSite, the signed-in person belongs to another.</summary>
    public const string WrongTenant = "wrong_tenant";
    public const string InsufficientScope = "insufficient_scope";
    /// <summary>A site locked "no access" (S-113); <c>redirectUrl</c> when the organisation sends such visits elsewhere.</summary>
    public const string SiteLocked = "site_locked";
    /// <summary>SP-297: the request comes from outside the networks the organisation allows.</summary>
    public const string NetworkLocation = "network_location";
    /// <summary>OD-086, SP-296: the organisation or the site keeps out devices that are not the organisation's.</summary>
    public const string UnmanagedDevice = "unmanaged_device";
    /// <summary>OD-013: the Personal Vault opens only after signing in again with two steps.</summary>
    public const string VaultSignIn = "vault_sign_in";
}

public sealed class NotFoundException(string message = "Không tìm thấy dữ liệu yêu cầu.") : AppException(message, 404);

public sealed class ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này.") : AppException(message, 403);

public sealed class ConflictException(string message) : AppException(message, 409);

public sealed class UnauthorizedException(string message = "Phiên đăng nhập không hợp lệ hoặc đã hết hạn.") : AppException(message, 401);

public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : AppException("Dữ liệu nhập không hợp lệ.", 400, errors);

/// <summary>412: If-Match does not match the item's current ETag (desktop sync). <see cref="Current"/> is returned to the client.</summary>
public sealed class PreconditionFailedException(object? current) : AppException("Tài liệu đã thay đổi trên máy chủ kể từ lần đồng bộ trước.", 412)
{
    public object? Current { get; } = current;
}
