using ErpCore.Modules.Identity.Application;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// <c>Identity:Invitations:ExpiryDays</c> is 1 to 30, 14 when unset; <c>DefaultTimeZone</c> is an IANA id, Asia/Baku when unset. A value
/// outside that stops the host.
/// </summary>
public sealed class InvitationOptionsTests
{
    [Theory]
    [InlineData("0")]
    [InlineData("31")]
    public void An_expiry_outside_one_to_thirty_days_is_refused(string days)
    {
        using var provider = Build(days);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<InvitationOptions>>().Value);
        Assert.Contains("Identity:Invitations:ExpiryDays", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, 14)]
    [InlineData("1", 1)]
    [InlineData("30", 30)]
    public void The_default_and_the_bounds_are_accepted(string? days, int expected)
    {
        using var provider = Build(days);

        Assert.Equal(TimeSpan.FromDays(expected), provider.GetRequiredService<IOptions<InvitationOptions>>().Value.Lifetime);
    }

    [Fact]
    public void The_time_zone_is_Baku_when_unset()
    {
        using var provider = Build(expiryDays: null);

        Assert.Equal("Asia/Baku", provider.GetRequiredService<IOptions<InvitationOptions>>().Value.TimeZone.Id);
    }

    [Theory]
    [InlineData("Europe/Warsaw")]
    [InlineData("Europe/Berlin")]
    [InlineData("UTC")]
    public void An_iana_time_zone_is_accepted(string zone)
    {
        using var provider = Build(expiryDays: null, zone);

        Assert.Equal(zone, provider.GetRequiredService<IOptions<InvitationOptions>>().Value.TimeZone.Id);
    }

    [Theory]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Azerbaijan Standard Time")]
    [InlineData("")]
    public void An_unknown_or_windows_time_zone_is_refused(string zone)
    {
        using var provider = Build(expiryDays: null, zone);

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<InvitationOptions>>().Value);
        Assert.Contains("Identity:Invitations:DefaultTimeZone", refused.Message, StringComparison.Ordinal);
    }

    private static ServiceProvider Build(string? expiryDays, string? timeZone = null)
    {
        // Unset means absent, as in a real configuration: a key with a null value would bind as 0.
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:erpcore"] = "Host=unused;Database=unused" };
        if (expiryDays is not null)
        {
            settings["Identity:Invitations:ExpiryDays"] = expiryDays;
        }

        if (timeZone is not null)
        {
            settings["Identity:Invitations:DefaultTimeZone"] = timeZone;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        new IdentityModule().Register(services, configuration);
        return services.BuildServiceProvider();
    }
}
