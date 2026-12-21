using System.Xml.Linq;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity;
using ErpCore.Modules.Identity.Infrastructure.Migrations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Identity;

/// <summary>
/// <c>RetireUnencryptedDataProtectionKeys</c> (GH #7) deletes the plaintext keys written before the certificate and keeps encrypted
/// keys and revocations. Its one statement runs here against a scratch table of the same shape as
/// <c>identity.data_protection_keys</c>, filled with XML the framework itself wrote, stored the way the database ring stores it.
/// </summary>
public sealed class DataProtectionKeyRetirementMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_plaintext_keys_are_deleted_and_encrypted_keys_and_revocations_stay()
    {
        using var certificates = new IdentityCertificates();
        var root = Path.Combine(Path.GetTempPath(), $"erpcore-key-retirement-{Guid.NewGuid():N}");
        var table = $"public.data_protection_keys_scratch_{Guid.NewGuid():N}";
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        try
        {
            var rows = new Dictionary<string, string>
            {
                ["plaintext"] = Write(Path.Combine(root, "plaintext"), null, null, revoke: false),
                ["encrypted"] = Write(Path.Combine(root, "encrypted"), certificates.DataProtectionPath, certificates.Password, revoke: false),
                ["revocation"] = Write(Path.Combine(root, "revocation"), certificates.DataProtectionPath, certificates.Password, revoke: true),
            };

            await TestDatabase.ExecuteAsync(owner, $"CREATE TABLE {table} (LIKE identity.data_protection_keys INCLUDING ALL)", Ct);
            foreach (var (name, xml) in rows)
            {
                await using var insert = new NpgsqlCommand($"INSERT INTO {table} (friendly_name, xml) VALUES (@name, @xml)", owner);
                insert.Parameters.AddWithValue("name", name);
                insert.Parameters.AddWithValue("xml", xml);
                await insert.ExecuteNonQueryAsync(Ct);
            }

            var deleted = await TestDatabase.ExecuteAsync(owner, RetireUnencryptedDataProtectionKeys.DeleteStatement(table), Ct);

            Assert.Equal(1, deleted);
            Assert.Equal(
                ["encrypted", "revocation"],
                await TestDatabase.StringsAsync(owner, $"SELECT friendly_name FROM {table} ORDER BY friendly_name", Ct));
        }
        finally
        {
            await TestDatabase.ExecuteAsync(owner, $"DROP TABLE IF EXISTS {table}", Ct);
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// One key (or one revocation) written by the framework to a folder ring, returned as the database ring stores it: the element
    /// without formatting (<c>EntityFrameworkCoreXmlRepository</c>).
    /// </summary>
    private static string Write(string keys, string? certificatePath, string? password, bool revoke)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddDataProtection().SetApplicationName("ErpCore").PersistKeysToFileSystem(new DirectoryInfo(keys));
        if (certificatePath is not null)
        {
            builder.ProtectKeysWithCertificate(IdentityModule.LoadDataProtectionCertificate(certificatePath, password));
        }

        using (var provider = services.BuildServiceProvider())
        {
            var keyManager = provider.GetRequiredService<IKeyManager>();
            if (revoke)
            {
                keyManager.RevokeAllKeys(DateTimeOffset.UtcNow, "test");
            }
            else
            {
                keyManager.CreateNewKey(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(90));
            }
        }

        var file = Directory.GetFiles(keys, revoke ? "revocation-*.xml" : "key-*.xml").Single();
        return XElement.Parse(File.ReadAllText(file)).ToString(SaveOptions.DisableFormatting);
    }
}
