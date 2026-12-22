using System.Net;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// What a host outside Development does with its Data Protection settings at start (GH #703): the certificate password reaches no
/// log line and no health body (T79-02), and a plaintext key in the database ring is reported once, with its count and no key data,
/// while encrypted keys and a revocation are not (T79-01). The folder ring's check is covered by <c>UnencryptedKeyCheckTests</c>.
/// </summary>
public sealed class DataProtectionStartupTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_certificate_password_is_in_no_log_line_and_no_health_body()
    {
        var canary = $"PW-CANARY-{Guid.NewGuid():N}";
        using var certificates = new IdentityCertificates();
        var keys = Path.Combine(Path.GetTempPath(), $"erpcore-keys-{Guid.NewGuid():N}");
        var logs = new CapturingLoggerProvider();
        try
        {
            // A key folder of its own, so this certificate never writes a key into the database ring the class shares.
            await using var factory = Host(certificates, logs, new Dictionary<string, string?>
            {
                ["DataProtection__KeysPath"] = keys,
                ["DataProtection__Certificate__Path"] = certificates.CreateDataProtection("canary", canary),
                ["DataProtection__Certificate__Password"] = canary,
            });
            using var client = Client(factory);

            var bodies = new List<string>();
            foreach (var path in new[] { "/health", "/alive" })
            {
                using var response = await client.GetAsync(path, Ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                bodies.Add(await response.Content.ReadAsStringAsync(Ct));
            }

            // The host really used the canary certificate: a protect call writes the first key into the folder, encrypted.
            factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("canary").Protect("payload");
            Assert.Contains("<encryptedSecret", File.ReadAllText(Directory.GetFiles(keys, "key-*.xml").First()), StringComparison.Ordinal);
            Assert.NotEmpty(logs.Lines);
            Assert.All(bodies, body => Assert.DoesNotContain(canary, body, StringComparison.Ordinal));
            Assert.All(logs.Lines, line => Assert.DoesNotContain(canary, line.Text, StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(keys))
            {
                Directory.Delete(keys, recursive: true);
            }
        }
    }

    [Fact]
    public async Task A_plaintext_key_in_the_database_ring_is_reported_once_and_encrypted_keys_and_a_revocation_are_not()
    {
        using var certificates = new IdentityCertificates();
        var (plaintext, revocation) = FrameworkXml();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var revocationId = await InsertKeyAsync(owner, "test-revocation", revocation);

        // A host on the ring as it is: encrypted keys (its own, written at start) and a revocation of an unknown key, nothing else.
        var clean = new CapturingLoggerProvider();
        await using (var factory = Host(certificates, clean))
        {
            using var client = Client(factory);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", Ct)).StatusCode);
        }

        Assert.Empty(CheckLines(clean));

        var plaintextId = await InsertKeyAsync(owner, "test-plaintext", plaintext);
        try
        {
            var reported = new CapturingLoggerProvider();
            await using (var factory = Host(certificates, reported))
            {
                using var client = Client(factory);
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/alive", Ct)).StatusCode);
            }

            var line = Assert.Single(CheckLines(reported));
            Assert.Equal(LogLevel.Error, line.Level);
            Assert.Equal(
                "1 Data Protection key(s) in identity.data_protection_keys are stored unencrypted and are still accepted; delete them — "
                + "see docs/self-hosting.md#data-protection-keys",
                line.Text);
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DELETE FROM identity.data_protection_keys WHERE id IN ({plaintextId}, {revocationId})", Ct);
        }
    }

    private static List<CapturedLog> CheckLines(CapturingLoggerProvider logs) =>
        [.. logs.Lines.Where(line => line.Category == typeof(UnencryptedKeyCheck).FullName)];

    private ApiFactory Host(IdentityCertificates certificates, CapturingLoggerProvider logs, Dictionary<string, string?>? settings = null) =>
        new(
            postgres,
            ApiFactory.EmptyPluginsDirectory(),
            "Production",
            certificates,
            settings,
            services => services.AddLogging(logging => logging
                .AddProvider(logs)
                .AddFilter<CapturingLoggerProvider>(category: null, LogLevel.Trace)));

    private static HttpClient Client(ApiFactory factory) => factory.CreateClient(new()
    {
        BaseAddress = new Uri(BffHarness.PublicOrigin),
        AllowAutoRedirect = false,
    });

    /// <summary>A plaintext key and a revocation of one unknown key, as the framework writes them (no certificate, a scratch folder).</summary>
    private static (string Plaintext, string Revocation) FrameworkXml()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"erpcore-scratch-keys-{Guid.NewGuid():N}");
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDataProtection().SetApplicationName("ErpCore").PersistKeysToFileSystem(new DirectoryInfo(folder));
            using var provider = services.BuildServiceProvider();
            var keys = provider.GetRequiredService<IKeyManager>();
            keys.CreateNewKey(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-1));
            keys.RevokeKey(Guid.NewGuid(), "test");
            return (
                File.ReadAllText(Directory.GetFiles(folder, "key-*.xml").Single()),
                File.ReadAllText(Directory.GetFiles(folder, "revocation-*.xml").Single()));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static async Task<long> InsertKeyAsync(NpgsqlConnection owner, string name, string xml)
    {
        await using var command = new NpgsqlCommand(
            "INSERT INTO identity.data_protection_keys (friendly_name, xml) VALUES (@name, @xml) RETURNING id",
            owner);
        command.Parameters.AddWithValue("name", name);
        command.Parameters.AddWithValue("xml", xml);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }
}
