using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Sales.Endpoints;

/// <summary>What of an invoice the caller may read besides the invoice: what the goods cost, and the money taken for it.</summary>
internal readonly record struct CallerSees(bool Costs, bool Payments);

/// <summary>
/// An answer that depends on what the caller may read (ERPCO-398), for a place that has no request to ask with: it asks when it is
/// written. The idempotency key of a command stores what this writes, so a repeat of the key gets what its first caller was shown.
/// </summary>
internal sealed class CallerAwareResult(int statusCode, Func<CallerSees, IResult> answer) : IResult, IStatusCodeHttpResult
{
    public int? StatusCode => statusCode;

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var costs = httpContext.RequestServices.GetRequiredService<ICostAccess>();
        var authorization = httpContext.RequestServices.GetRequiredService<IAuthorizationService>();
        var sees = new CallerSees(
            await costs.CanReadAsync(httpContext.RequestAborted),
            await authorization.HasPermissionAsync(httpContext.User, PaymentsPermissions.Read));
        await answer(sees).ExecuteAsync(httpContext);
    }
}
