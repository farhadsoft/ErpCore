using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// GH #6, F2: OpenIddict's server and Data Protection stay at Information whatever the configuration says, because below it they write
/// tokens, email addresses and the raw host session id. Every way an operator can lower a level is tried here.
/// </summary>
public sealed class SecretLogCategoriesTests
{
    private const string Dispatcher = "OpenIddict.Server.OpenIddictServerDispatcher";
    private const string KeyRing = "Microsoft.AspNetCore.DataProtection.KeyManagement.KeyRingProvider";
    private const string Ours = "ErpCore.Modules.Identity.Infrastructure.HostSessionStore";

    public static TheoryData<string, string> LoweringSettings => new()
    {
        { "Logging:LogLevel:Default", "Trace" },
        { "Logging:LogLevel:OpenIddict", "Trace" },
        { "Logging:LogLevel:OpenIddict.Server", "Trace" },
        { "Logging:LogLevel:" + Dispatcher, "Trace" },
        { "Logging:LogLevel:Microsoft.AspNetCore.DataProtection", "Debug" },
        { "Logging:LogLevel:" + KeyRing, "Trace" },
        { "Logging:LogLevel:*Dispatcher", "Trace" },
        { "Logging:LogLevel:*KeyRingProvider", "Trace" },
        { "Logging:Always:LogLevel:Default", "Trace" },
        { "Logging:Always:LogLevel:" + Dispatcher, "Trace" },
        { "Logging:" + typeof(AlwaysEnabledProvider).FullName + ":LogLevel:" + KeyRing, "Trace" },
    };

    [Theory]
    [MemberData(nameof(LoweringSettings))]
    public void A_configuration_cannot_lower_the_pinned_categories_below_information(string key, string value)
    {
        using var services = Logging(new Dictionary<string, string?> { [key] = value });
        var factory = services.GetRequiredService<ILoggerFactory>();

        foreach (var category in new[] { Dispatcher, KeyRing })
        {
            var logger = factory.CreateLogger(category);
            Assert.False(logger.IsEnabled(LogLevel.Trace), $"{category} at Trace with {key}={value}");
            Assert.False(logger.IsEnabled(LogLevel.Debug), $"{category} at Debug with {key}={value}");
            Assert.True(logger.IsEnabled(LogLevel.Information), $"{category} at Information with {key}={value}");
        }
    }

    [Fact]
    public void Other_categories_keep_the_level_the_configuration_gives_them()
    {
        using var services = Logging(new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Trace" });

        Assert.True(services.GetRequiredService<ILoggerFactory>().CreateLogger(Ours).IsEnabled(LogLevel.Trace));
        Assert.True(services.GetRequiredService<ILoggerFactory>().CreateLogger("OpenIddict.Client.Something").IsEnabled(LogLevel.Trace));
    }

    [Fact]
    public void A_code_rule_for_one_provider_cannot_lower_them_either()
    {
        using var services = Logging([], logging => logging.AddFilter<AlwaysEnabledProvider>(category: null, LogLevel.Trace));

        Assert.False(services.GetRequiredService<ILoggerFactory>().CreateLogger(Dispatcher).IsEnabled(LogLevel.Debug));
        Assert.True(services.GetRequiredService<ILoggerFactory>().CreateLogger(Ours).IsEnabled(LogLevel.Trace));
    }

    [Fact]
    public void A_minimum_level_with_no_rule_at_all_cannot_lower_them()
    {
        using var services = Logging([], logging => logging.SetMinimumLevel(LogLevel.Trace));

        Assert.False(services.GetRequiredService<ILoggerFactory>().CreateLogger(KeyRing).IsEnabled(LogLevel.Debug));
        Assert.True(services.GetRequiredService<ILoggerFactory>().CreateLogger(Ours).IsEnabled(LogLevel.Trace));
    }

    [Fact]
    public void A_stricter_level_set_by_the_operator_is_kept()
    {
        using var services = Logging(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:OpenIddict.Server"] = "Warning",
            ["Logging:LogLevel:Microsoft.AspNetCore.DataProtection"] = "Error",
        });
        var factory = services.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger(Dispatcher).IsEnabled(LogLevel.Information));
        Assert.True(factory.CreateLogger(Dispatcher).IsEnabled(LogLevel.Warning));
        Assert.False(factory.CreateLogger(KeyRing).IsEnabled(LogLevel.Warning));
    }

    [Fact]
    public void A_stricter_level_on_a_broader_category_is_kept()
    {
        using var services = Logging(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Information",
            ["Logging:LogLevel:OpenIddict"] = "Warning",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
        });
        var factory = services.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger(Dispatcher).IsEnabled(LogLevel.Information), "OpenIddict=Warning was lowered for the dispatcher");
        Assert.True(factory.CreateLogger(Dispatcher).IsEnabled(LogLevel.Warning));
        Assert.False(factory.CreateLogger(KeyRing).IsEnabled(LogLevel.Information), "Microsoft.AspNetCore=Warning was lowered for the key ring");
    }

    [Fact]
    public void A_reloaded_configuration_is_pinned_too()
    {
        var source = new Dictionary<string, string?> { ["Logging:LogLevel:Default"] = "Information" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(source).Build();
        using var services = Logging(configuration);
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(Dispatcher);

        configuration["Logging:LogLevel:" + Dispatcher] = "Trace";
        configuration.Reload();

        Assert.False(logger.IsEnabled(LogLevel.Debug));
        Assert.True(services.GetRequiredService<ILoggerFactory>().CreateLogger(Ours).IsEnabled(LogLevel.Information));
    }

    [Fact]
    public void The_identity_module_registers_the_pin()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:erpcore"] = "Host=localhost;Database=unused",
        }).Build();

        new IdentityModule().Register(services, configuration);

        Assert.Single(services, descriptor => descriptor.ImplementationType == typeof(SecretLogCategories));
    }

    private static ServiceProvider Logging(Dictionary<string, string?> settings, Action<ILoggingBuilder>? extra = null) =>
        Logging(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), extra);

    private static ServiceProvider Logging(IConfigurationRoot configuration, Action<ILoggingBuilder>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddConfiguration(configuration.GetSection("Logging"));
            logging.AddProvider(new AlwaysEnabledProvider());
            extra?.Invoke(logging);
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<LoggerFilterOptions>, SecretLogCategories>());
        return services.BuildServiceProvider();
    }

    [ProviderAlias("Always")]
    private sealed class AlwaysEnabledProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Enabled();

        public void Dispose()
        {
        }

        private sealed class Enabled : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
            }
        }
    }
}
