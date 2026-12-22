using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The start-up check for plaintext Data Protection keys (GH #703, T79-01), on a folder ring (<c>DataProtection:KeysPath</c>) written
/// by the real framework: a plaintext key is reported once, with its count and the documentation anchor and no key data; an encrypted
/// key and a revocation are not; Development is not checked. The database ring is covered by the integration tests.
/// </summary>
public sealed class UnencryptedKeyCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_plaintext_key_file_is_reported_once_with_its_count_and_no_key_data()
    {
        using var certificates = new TestCertificates();
        var keys = Path.Combine(certificates.Directory, "keys");
        var keyId = WriteKey(keys, certificatePath: null, password: null);
        var xml = File.ReadAllText(Directory.GetFiles(keys, "key-*.xml").Single());

        var logs = await RunAsync(keys, "Production");

        var line = Assert.Single(logs);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Equal(
            "1 Data Protection key(s) in DataProtection:KeysPath are stored unencrypted and are still accepted; delete them — "
            + "see docs/self-hosting.md#data-protection-keys",
            line.Message);
        Assert.DoesNotContain('<', line.Message);
        Assert.DoesNotContain(keyId.ToString(), line.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<masterKey", xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_encrypted_key_and_a_revocation_are_not_reported()
    {
        using var certificates = new TestCertificates();
        var certificate = certificates.CreateValid("dataprotection");
        var keys = Path.Combine(certificates.Directory, "keys");
        WriteKey(keys, certificate, certificates.Password);
        using (var provider = CertificateLoadingTests.Provider(certificate, certificates.Password, keys))
        {
            provider.GetRequiredService<IKeyManager>().RevokeAllKeys(DateTimeOffset.UtcNow, "test");
        }

        Assert.Single(Directory.GetFiles(keys, "revocation-*.xml"));
        Assert.Empty(await RunAsync(keys, "Production"));
    }

    [Fact]
    public async Task Two_plaintext_keys_among_an_encrypted_one_are_counted_as_two()
    {
        using var certificates = new TestCertificates();
        var certificate = certificates.CreateValid("dataprotection");
        var keys = Path.Combine(certificates.Directory, "keys");
        WriteKey(keys, certificatePath: null, password: null);
        WriteKey(keys, certificatePath: null, password: null);
        WriteKey(keys, certificate, certificates.Password);

        var line = Assert.Single(await RunAsync(keys, "Production"));

        Assert.StartsWith("2 Data Protection key(s) in DataProtection:KeysPath", line.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_is_not_checked()
    {
        using var certificates = new TestCertificates();
        var keys = Path.Combine(certificates.Directory, "keys");
        WriteKey(keys, certificatePath: null, password: null);

        Assert.Empty(await RunAsync(keys, "Development"));
    }

    private static Guid WriteKey(string keys, string? certificatePath, string? password)
    {
        using var provider = CertificateLoadingTests.Provider(certificatePath, password, keys);
        return provider.GetRequiredService<IKeyManager>().CreateNewKey(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(90)).KeyId;
    }

    private static async Task<List<(LogLevel Level, string Message)>> RunAsync(string keys, string environmentName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keys })
            .Build();
        await using var services = new ServiceCollection().BuildServiceProvider();
        var logger = new ListLogger();
        var check = new UnencryptedKeyCheck(
            services.GetRequiredService<IServiceScopeFactory>(),
            configuration,
            new Environment(environmentName),
            logger);

        await check.StartAsync(Ct);

        return logger.Lines;
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "ErpCore";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ListLogger : ILogger<UnencryptedKeyCheck>
    {
        public List<(LogLevel Level, string Message)> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add((logLevel, formatter(state, exception)));
    }
}
