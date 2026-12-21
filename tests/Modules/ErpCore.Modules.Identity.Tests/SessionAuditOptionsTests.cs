using ErpCore.Modules.Identity.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// <c>Audit:RefreshDedupeSeconds</c> and <c>Audit:UnknownLoginDedupeSeconds</c> are 1 to 86400, 300 when unset. A value outside that
/// stops the host instead of throwing at refresh or sign-in time.
/// </summary>
public sealed class SessionAuditOptionsTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("86401")]
    public void A_dedupe_window_outside_one_second_to_one_day_is_refused(string seconds)
    {
        using var provider = Build(seconds);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SessionAuditOptions>>().Value);
        Assert.Contains("Audit:RefreshDedupeSeconds", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 300)]
    [InlineData("1", 1)]
    [InlineData("86400", 86400)]
    public void The_default_and_the_bounds_are_accepted(string? seconds, int expected)
    {
        using var provider = Build(seconds);

        Assert.Equal(expected, provider.GetRequiredService<IOptions<SessionAuditOptions>>().Value.RefreshDedupeSeconds);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("86401")]
    public void An_unknown_login_window_outside_one_second_to_one_day_is_refused(string seconds)
    {
        using var provider = Build(refreshSeconds: null, unknownLoginSeconds: seconds);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<SessionAuditOptions>>().Value);
        Assert.Contains("Audit:UnknownLoginDedupeSeconds", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 300)]
    [InlineData("1", 1)]
    [InlineData("86400", 86400)]
    public void The_unknown_login_default_and_bounds_are_accepted(string? seconds, int expected)
    {
        using var provider = Build(refreshSeconds: null, unknownLoginSeconds: seconds);

        Assert.Equal(expected, provider.GetRequiredService<IOptions<SessionAuditOptions>>().Value.UnknownLoginDedupeSeconds);
    }

    private static ServiceProvider Build(string? seconds) => Build(seconds, unknownLoginSeconds: null);

    private static ServiceProvider Build(string? refreshSeconds, string? unknownLoginSeconds)
    {
        // Unset means absent, as in a real configuration: a key with a null value would bind as 0.
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:erpcore"] = "Host=unused;Database=unused" };
        if (refreshSeconds is not null)
        {
            settings["Audit:RefreshDedupeSeconds"] = refreshSeconds;
        }

        if (unknownLoginSeconds is not null)
        {
            settings["Audit:UnknownLoginDedupeSeconds"] = unknownLoginSeconds;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        new IdentityModule().Register(services, configuration);
        return services.BuildServiceProvider();
    }
}
