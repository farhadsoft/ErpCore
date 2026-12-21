using ErpCore.Infrastructure.Configuration;
using ErpCore.Infrastructure.Email;

namespace ErpCore.Api.Demo;

/// <summary>
/// The opt-in demo company behind <c>Demo:Seed</c>, for manual testing of the local Docker stack. It is refused outside Development:
/// the seed signs a user up with a password the whole world knows and would otherwise leave a company behind on a real deployment.
/// </summary>
internal static class DemoSeed
{
    public const string ConfigurationKey = "Demo:Seed";

    public const string AdminEmail = "admin@demo.example.com";

    public const string SalesEmail = "sales@demo.example.com";

    public const string Password = "Demo!Passw0rd#1";

    public static IServiceCollection AddDemoSeed(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        if (!configuration.GetValue(ConfigurationKey, false))
        {
            return services;
        }

        if (!environment.IsDevelopment())
        {
            throw new ConfigurationErrorException($"{ConfigurationKey} is allowed only in Development.");
        }

        // An unknown locale stops the host at startup, with the list of the ones that have a demo company, instead of failing in the seed.
        _ = DemoProfile.Resolve(configuration);

        // The mailbox is the transport as well: this registration comes after AddErpEmail's, so the host logs the mail exactly as a
        // Development host does today, and the seed can read the links it needs without a browser.
        services.AddSingleton<DemoMailbox>();
        services.AddSingleton<IEmailTransport>(serviceProvider => serviceProvider.GetRequiredService<DemoMailbox>());
        services.AddHostedService<DemoSeeder>();
        return services;
    }
}
