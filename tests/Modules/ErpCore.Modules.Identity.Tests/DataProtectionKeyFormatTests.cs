using ErpCore.Modules.Identity.Infrastructure;
using ErpCore.Modules.Identity.Infrastructure.Migrations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// <c>RetireUnencryptedDataProtectionKeys</c> deletes a stored key that holds <see cref="RetireUnencryptedDataProtectionKeys.PlaintextMarker"/>
/// and not <see cref="RetireUnencryptedDataProtectionKeys.EncryptedMarker"/>. The markers are checked here against what the framework
/// really writes, not taken from memory: a key without a certificate, a key with one, and a revocation.
/// </summary>
public sealed class DataProtectionKeyFormatTests
{
    [Fact]
    public void Only_a_key_written_without_a_certificate_matches_the_retirement_markers()
    {
        using var certificates = new TestCertificates();
        var certificate = certificates.CreateValid("dataprotection");

        var plaintext = WriteKey(certificates.Directory, "plain", certificatePath: null, null);
        var encrypted = WriteKey(certificates.Directory, "encrypted", certificate, certificates.Password);
        var revocation = WriteRevocation(certificates.Directory, certificate, certificates.Password);

        Assert.True(Retired(plaintext), $"a plaintext key must be retired:\n{plaintext}");
        Assert.False(Retired(encrypted), $"an encrypted key must stay:\n{encrypted}");
        Assert.False(Retired(revocation), $"a revocation must stay:\n{revocation}");
        Assert.Contains(RetireUnencryptedDataProtectionKeys.EncryptedMarker, encrypted, StringComparison.Ordinal);

        // The start-up check (GH #703, T79-01) uses the same predicate, so a key the migration retires is the key it reports.
        Assert.True(UnencryptedKeyCheck.IsUnencrypted(plaintext), "the start-up check must report a plaintext key");
        Assert.False(UnencryptedKeyCheck.IsUnencrypted(encrypted), "the start-up check must not report an encrypted key");
        Assert.False(UnencryptedKeyCheck.IsUnencrypted(revocation), "the start-up check must not report a revocation");
    }

    /// <summary>The migration's SQL predicate, <c>strpos(xml, plaintext) &gt; 0 AND strpos(xml, encrypted) = 0</c>, in C#.</summary>
    private static bool Retired(string xml) =>
        xml.Contains(RetireUnencryptedDataProtectionKeys.PlaintextMarker, StringComparison.Ordinal)
        && !xml.Contains(RetireUnencryptedDataProtectionKeys.EncryptedMarker, StringComparison.Ordinal);

    private static string WriteKey(string root, string name, string? certificatePath, string? password)
    {
        var keys = Path.Combine(root, name);
        using var provider = CertificateLoadingTests.Provider(certificatePath, password, keys);
        provider.GetRequiredService<IKeyManager>().CreateNewKey(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(90));
        return File.ReadAllText(Directory.GetFiles(keys, "key-*.xml").Single());
    }

    private static string WriteRevocation(string root, string certificatePath, string password)
    {
        var keys = Path.Combine(root, "revoked");
        using var provider = CertificateLoadingTests.Provider(certificatePath, password, keys);
        provider.GetRequiredService<IKeyManager>().RevokeAllKeys(DateTimeOffset.UtcNow, "test");
        return File.ReadAllText(Directory.GetFiles(keys, "revocation-*.xml").Single());
    }
}
