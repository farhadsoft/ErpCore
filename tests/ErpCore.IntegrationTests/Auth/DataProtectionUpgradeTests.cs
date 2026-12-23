using System.Net;
using ErpCore.Infrastructure.Persistence;
using ErpCore.IntegrationTests.Api;
using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.Modules.Identity.Infrastructure.Migrations;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The upgrade to encrypted Data Protection keys (GH #7), end to end (GH #703, T79-07b): a host from before the certificate writes
/// a plaintext key and issues a cookie; the real migration <see cref="RetireUnencryptedDataProtectionKeys"/> runs through the same
/// migrator the host uses; a host with the certificate then holds only encrypted keys, refuses the old cookie and signs in anew.
/// The class has a database of its own, so the plaintext key never reaches another test's ring.
/// </summary>
public sealed class DataProtectionUpgradeTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string MigrationId = "20261217140000_RetireUnencryptedDataProtectionKeys";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string PlaintextKeys =>
        "SELECT count(*) FROM identity.data_protection_keys WHERE strpos(xml, '<masterKey') > 0 AND strpos(xml, '<encryptedSecret') = 0";

    private static string EncryptedKeys =>
        "SELECT count(*) FROM identity.data_protection_keys WHERE strpos(xml, '<encryptedSecret') > 0 AND strpos(xml, '<masterKey') = 0";

    [Fact]
    public async Task A_plaintext_key_from_before_the_certificate_is_retired_by_the_migration_and_its_cookie_ends()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var email = $"upgrade-{Guid.NewGuid():N}@example.com";

        // Before the upgrade: no certificate, so the ring holds plaintext keys only, and a user is signed in with one of them.
        string oldCookie;
        await using (var before = new BffHarness(postgres, WithoutCertificate()))
        {
            await before.InitializeAsync();
            await before.SignUpAsync(email);
            await before.ConfirmAsync(email);
            oldCookie = await DataProtectionTests.SignInAsync(before, email);
            Assert.Equal(HttpStatusCode.OK, (await UserAsync(before, oldCookie)).StatusCode);
        }

        Assert.True(await TestDatabase.CountAsync(owner, PlaintextKeys, Ct) >= 1, "the host without a certificate wrote no plaintext key");
        Assert.Equal(0, await TestDatabase.CountAsync(owner, EncryptedKeys, Ct));

        // The upgrade: the retirement migration is pending again (its history row removed) and the host's migrator applies it.
        var history = ModuleDbContextExtensions.MigrationsHistoryTableName(typeof(IdentityDbContext));
        Assert.Equal(1, await TestDatabase.ExecuteAsync(
            owner, $"""DELETE FROM public."{history}" WHERE migration_id = '{MigrationId}'""", Ct));
        await new ModuleMigrator<IdentityDbContext>().MigrateAsync(postgres.MigrationsConnectionString, Ct);

        Assert.Equal(1, await TestDatabase.CountAsync(
            owner, $"""SELECT count(*) FROM public."{history}" WHERE migration_id = '{MigrationId}'""", Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, PlaintextKeys, Ct));

        // Running the statement a second time finds nothing left to delete.
        Assert.Equal(0, await TestDatabase.ExecuteAsync(
            owner, RetireUnencryptedDataProtectionKeys.DeleteStatement("identity.data_protection_keys"), Ct));

        // After the upgrade: the host with the certificate refuses the old cookie, signs the user in again and stores only encrypted keys.
        await using var after = new BffHarness(postgres);
        await after.InitializeAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await UserAsync(after, oldCookie)).StatusCode);
        var newCookie = await DataProtectionTests.SignInAsync(after, email);
        var user = await UserAsync(after, newCookie);
        Assert.Equal(HttpStatusCode.OK, user.StatusCode);
        Assert.Equal(email, BffHarness.Json(await user.Content.ReadAsStringAsync(Ct)).GetProperty("email").GetString());
        Assert.Equal(0, await TestDatabase.CountAsync(owner, PlaintextKeys, Ct));
        Assert.True(await TestDatabase.CountAsync(owner, EncryptedKeys, Ct) >= 1, "the host with the certificate wrote no encrypted key");
    }

    /// <summary>A Development host as it ran before GH #7: no Data Protection certificate (null clears the shared test one).</summary>
    private static Dictionary<string, string?> WithoutCertificate() => new()
    {
        ["DataProtection__Certificate__Path"] = null,
        ["DataProtection__Certificate__Password"] = null,
    };

    private static Task<HttpResponseMessage> UserAsync(BffHarness harness, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", cookie);
        return harness.Client.SendAsync(request, Ct);
    }
}
