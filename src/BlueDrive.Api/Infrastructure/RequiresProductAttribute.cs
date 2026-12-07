using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BlueDrive.Api.Infrastructure;

/// <summary>
/// Endpoints of a product sold apart (BlueSite: spec 0.3, Z4). A signed-in person without its licence gets 404 — the product does not
/// show it exists — before any permission check could answer 403. Runs first among the authorization filters; unauthenticated calls go on
/// to the usual 401.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequiresProductAttribute : TypeFilterAttribute
{
    public RequiresProductAttribute(string product) : base(typeof(ProductFilter))
    {
        Product = product;
        Arguments = [product];
        Order = int.MinValue;
    }

    public string Product { get; }

    private sealed class ProductFilter(string product, ICurrentUser me, IProductEntitlements entitlements) : IAsyncAuthorizationFilter
    {
        public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
        {
            if (me.UserId is not { } uid) return;
            if (!await entitlements.HasAsync(product, uid, context.HttpContext.RequestAborted))
                // Still a 404 (the product's API is not shown to people without it); the code tells a calling product why.
                throw new NotFoundException("Không tìm thấy trang.") { Code = ErrorCodes.ProductNotLicensed };
        }
    }
}
