using System.Threading.RateLimiting;
using ErpCore.Infrastructure.RateLimiting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Api.Hosting;

/// <summary>
/// The limits of the sign-in flow. The account pages carry the <c>auth-strict</c> policy (per client address) and the confirmation
/// link carries <c>auth-confirm</c> (per client address, a bucket of its own); the token endpoint
/// applies <see cref="AuthRateLimits"/> itself, because only it knows the user a refresh belongs to. The sign-in callback gets the
/// same per-address limit through the global limiter, so the code redemption cannot be hammered either.
/// </summary>
internal static class HostRateLimiting
{
    public const string StrictPolicy = "auth-strict";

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
            options.AddPolicy(ConfirmPolicy, context =>
            {
                var limits = context.RequestServices.GetRequiredService<AuthRateLimits>();
                return RateLimitPartition.GetFixedWindowLimiter(AuthRateLimits.ClientIp(context), _ => limits.Confirm);
            });

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.Request.Path.StartsWithSegments(BffClient.SignInPath, StringComparison.OrdinalIgnoreCase)
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        AuthRateLimits.ClientIp(context),
                        _ => context.RequestServices.GetRequiredService<AuthRateLimits>().Strict)
                    : RateLimitPartition.GetNoLimiter("none"));

            options.OnRejected = async (rejected, cancellationToken) => await Results.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too many attempts",
                    detail: "Too many attempts. Try again later.")
                .ExecuteAsync(rejected.HttpContext);
        });

        return services;
    }
}
