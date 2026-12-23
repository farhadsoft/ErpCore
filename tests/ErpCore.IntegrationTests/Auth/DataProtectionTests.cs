using System.Net;
using ErpCore.Api.Bff;
using ErpCore.IntegrationTests.Api;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The key ring that protects the session cookie lives in the database, so a restart keeps every session and a second instance
/// accepts a cookie the first one issued. Both are checked here: the rows exist, and another host decrypts the cookie. Every stored
/// key is encrypted with the Data Protection certificate (GH #7): a new key holds no plaintext master key, and a host with another
/// certificate cannot read the cookie.
/// </summary>
public sealed class DataProtectionTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _first = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _first = new BffHarness(postgres);
        return _first.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _first.DisposeAsync();

    [Fact]
    public async Task The_key_ring_is_stored_with_the_database_and_a_second_host_accepts_the_cookie()
    {
        var email = $"keys-{Guid.NewGuid():N}@example.com";
        await _first.SignUpAsync(email);
        await _first.ConfirmAsync(email);
        var cookie = await SignInAsync(_first, email);

        // The keys are rows in the identity schema, not a file inside one process's memory.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        Assert.True(
            await TestDatabase.CountAsync(owner, "SELECT count(*) FROM identity.data_protection_keys", Ct) > 0,
            "the key ring must be persisted in identity.data_protection_keys");

        // A second host on the same database decrypts the first host's cookie.
        await using var second = new BffHarness(postgres);
        await second.InitializeAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", cookie);
        var response = await second.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(email, BffHarness.Json(await response.Content.ReadAsStringAsync(Ct)).GetProperty("email").GetString());
    }

    [Fact]
    public async Task A_new_key_is_stored_encrypted_with_the_certificate()
    {
        // The collection's test classes share this table, so only the rows added by this test's own host are asserted.
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var baseline = await TestDatabase.CountAsync(owner, "SELECT coalesce(max(id), 0)::bigint FROM identity.data_protection_keys", Ct);

        _first.Factory.Services.GetRequiredService<IKeyManager>()
            .CreateNewKey(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(90));

        var added = await TestDatabase.StringsAsync(
            owner,
            $"SELECT xml FROM identity.data_protection_keys WHERE id > {baseline} ORDER BY id",
            Ct);
        Assert.NotEmpty(added);
        Assert.All(added, xml =>
        {
            Assert.Contains("<encryptedSecret", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_host_with_another_certificate_cannot_read_the_cookie()
    {
        // A key folder of its own (DataProtection:KeysPath), so the other certificate never writes a key into the database ring the
        // collection shares. The first host of the pair proves the folder ring is encrypted too.
        using var certificates = new IdentityCertificates();
        var keys = Path.Combine(Path.GetTempPath(), $"erpcore-keys-{Guid.NewGuid():N}");
        try
        {
            await using var issuer = new BffHarness(postgres, FolderRing(keys, IdentityCertificates.SharedDataProtectionPath, IdentityCertificates.SharedDataProtectionPassword));
            await issuer.InitializeAsync();
            var email = $"other-cert-{Guid.NewGuid():N}@example.com";
            await issuer.SignUpAsync(email);
            await issuer.ConfirmAsync(email);
            var cookie = await SignInAsync(issuer, email);

            var stored = Directory.GetFiles(keys, "key-*.xml").Select(File.ReadAllText).ToList();
            Assert.NotEmpty(stored);
            Assert.All(stored, xml =>
            {
                Assert.Contains("<encryptedSecret", xml, StringComparison.Ordinal);
                Assert.DoesNotContain("<masterKey", xml, StringComparison.Ordinal);
            });

            // The same certificate on the same folder reads it; another certificate on the same folder does not.
            await using (var sameCertificate = new BffHarness(postgres, FolderRing(keys, IdentityCertificates.SharedDataProtectionPath, IdentityCertificates.SharedDataProtectionPassword)))
            {
                await sameCertificate.InitializeAsync();
                Assert.Equal(HttpStatusCode.OK, (await UserAsync(sameCertificate, cookie)).StatusCode);
            }

            await using var otherCertificate = new BffHarness(postgres, FolderRing(keys, certificates.DataProtectionPath, certificates.Password));
            await otherCertificate.InitializeAsync();
            Assert.Equal(HttpStatusCode.Unauthorized, (await UserAsync(otherCertificate, cookie)).StatusCode);
        }
        finally
        {
            if (Directory.Exists(keys))
            {
                Directory.Delete(keys, recursive: true);
            }
        }
    }

    private static Dictionary<string, string?> FolderRing(string keys, string certificatePath, string password) => new()
    {
        ["DataProtection__KeysPath"] = keys,
        ["DataProtection__Certificate__Path"] = certificatePath,
        ["DataProtection__Certificate__Password"] = password,
    };

    private static Task<HttpResponseMessage> UserAsync(BffHarness harness, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/bff/user");
        request.Headers.Add("Cookie", cookie);
        return harness.Client.SendAsync(request, Ct);
    }

    /// <summary>Walks the login and returns the session cookie the callback set.</summary>
    internal static async Task<string> SignInAsync(BffHarness harness, string email)
    {
        var client = harness.Client;
        var login = await client.GetAsync("/bff/login", Ct);
        var authorize = await client.GetAsync(BffHarness.PathOf(login), Ct);
        var page = await client.GetAsync(BffHarness.PathOf(authorize), Ct);
        var html = await page.Content.ReadAsStringAsync(Ct);
        var posted = await client.PostAsync("/Account/Login", new FormUrlEncodedContent(BffHarness.LoginForm(html, email, BffHarness.Password)), Ct);
        var formPage = await client.GetAsync(BffHarness.PathOf(posted), Ct);
        var form = await formPage.Content.ReadAsStringAsync(Ct);
        var callback = await client.PostAsync(BffHarness.AutoPostAction(form), new FormUrlEncodedContent(BffHarness.AutoPostFields(form)), Ct);

        // The session may be split over several cookies (a browser sends them all); the other host needs every part.
        var sessionCookies = callback.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Where(value => value.Contains(BffAuthentication.DevelopmentSessionCookie, StringComparison.Ordinal))
                .Select(value => value[..value.IndexOf(';', StringComparison.Ordinal)])
                .ToList()
            : [];
        return sessionCookies.Count > 0
            ? string.Join("; ", sessionCookies)
            : throw new InvalidOperationException("The login did not set the session cookie.");
    }

}
