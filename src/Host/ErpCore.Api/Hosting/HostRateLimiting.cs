using System.Threading.RateLimiting;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Api.Hosting;

/// <summary>
/// The limits of the sign-in flow. The account pages carry the <c>auth-strict</c> policy (per client address), the two pages a
/// sign-in passes carry <c>auth-sign-in</c> (per client address, higher: one shop, one address, many cashiers) and the confirmation
/// link carries <c>auth-confirm</c> (per client address, a bucket of its own); the token endpoint
/// applies <see cref="AuthRateLimits"/> itself, because only it knows the user a refresh belongs to. The sign-in callback gets the
/// sign-in pages' per-address limit through the global limiter, so the code redemption cannot be hammered either.
/// </summary>
internal static class HostRateLimiting
{
    public const string StrictPolicy = "auth-strict";

    public const string SignInPolicy = "auth-sign-in";

    public const string ConfirmPolicy = "auth-confirm";

    public static IServiceCollection AddHostRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The module registers the limits as well; the first registration wins, so one instance serves every partition.
        services.TryAddSingleton<AuthRateLimits>();
        services.TryAddSingleton<AuthRateLimitChecks>();
        services.TryAddSingleton<PublicLinks>();
        services.TryAddSingleton<SignUpSwitch>();
        services.AddOptions<SignUpSwitchOptions>()
            .Configure(options => options.Enabled = configuration[SignUpSwitch.Key])
            .Validate(options => options.IsValid, $"{SignUpSwitch.Key} must be true or false.")
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(StrictPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<AuthRateLimits>();
                return RateLimitPartition.GetFixedWindowLimiter(AuthRateLimits.ClientIp(context), _ => limits.Strict);
            });
            options.AddPolicy(SignInPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<AuthRateLimits>();
                return RateLimitPartition.GetFixedWindowLimiter(AuthRateLimits.ClientIp(context), _ => limits.SignIn);
            });
            options.AddPolicy(ConfirmPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<AuthRateLimits>();
                return RateLimitPartition.GetFixedWindowLimiter(AuthRateLimits.ClientIp(context), _ => limits.Confirm);
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments(BffClient.SignInPath, StringComparison.OrdinalIgnoreCase)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        AuthRateLimits.ClientIp(context),
                        _ => context.RequestServices.GetRequiredService<AuthRateLimits>().SignIn)
                    : RateLimitPartition.GetNoLimiter("none"));

            options.OnRejected = async (rejected, _) => await RejectAsync(rejected.HttpContext);
        });

        return services;
    }

    /// <summary>
    /// A browser asking for a page gets a page in its reader's language; every other caller (the app, the token request) keeps the
    /// problem answer it can read.
    /// </summary>
    private static Task RejectAsync(HttpContext context)
    {
        if (!context.Request.GetTypedHeaders().Accept.Any(
                entry => entry.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase) && entry.Quality is null or > 0))
        {
            return Results.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many attempts",
                    detail: AuthRateLimitChecks.TooMany)
                .ExecuteAsync(context);
        }

        var page = new ViewResult
        {
            ViewName = "/Pages/Shared/_TooManyAttempts.cshtml",
            StatusCode = StatusCodes.Status429TooManyRequests,
            ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()),
        };
        return page.ExecuteResultAsync(new ActionContext(context, context.GetRouteData(), new ActionDescriptor()));
    }
}
