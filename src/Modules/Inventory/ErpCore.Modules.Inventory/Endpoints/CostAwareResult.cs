using ErpCore.Modules.Inventory.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Inventory.Endpoints;

/// <summary>
/// An answer whose costs depend on the caller (ERPCO-398), for a place that has no request to ask with: it asks when it is written.
/// The idempotency key of a posting stores what this writes, so a repeat of the key gets what its first caller was shown.
/// </summary>
internal sealed class CostAwareResult(int statusCode, Func<bool, IResult> answer) : IResult, IStatusCodeHttpResult
{
    public int? StatusCode => statusCode;

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var costs = httpContext.RequestServices.GetRequiredService<ICostAccess>();
        await answer(await costs.CanReadAsync(httpContext.RequestAborted)).ExecuteAsync(httpContext);
    }
}
