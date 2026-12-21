using ErpCore.Infrastructure.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The PFX is loaded before OpenIddict's options run, so a bad deployment gets one instruction instead of a stack trace at the first
/// token request. These are the two ways that load fails in practice: no file, and a file that is not a certificate. The Data
/// Protection certificate (GH #7) adds a wrong password and a certificate without its private key, and each of its messages names
/// the setting and the documentation anchor.
/// </summary>
public sealed class CertificateLoadingTests
{
    [Fact]
    public void A_missing_certificate_names_the_path_and_the_documentation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pfx");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadCertificate(path, "secret", "signing"));

        Assert.Equal(
            $"OpenIddict signing certificate not found at {path} — see docs/self-hosting.md#openiddict-certificates",
            exception.Message);
    }

    [Fact]
    public void A_file_that_is_not_a_pfx_is_reported_with_its_cause()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "this is not a PKCS#12 archive");

            var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadCertificate(path, "secret", "signing"));

            Assert.StartsWith($"OpenIddict signing certificate at {path} could not be loaded (", exception.Message, StringComparison.Ordinal);
            Assert.Contains("see docs/self-hosting.md#openiddict-certificates", exception.Message, StringComparison.Ordinal);
            Assert.NotNull(exception.InnerException);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private const string DataProtectionHint = "see docs/self-hosting.md#data-protection-keys";

    [Fact]
    public void A_missing_data_protection_certificate_names_the_setting_and_the_documentation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pfx");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, "secret"));

        Assert.Equal(
            $"Data Protection certificate (DataProtection:Certificate:Path) not found at {path} — {DataProtectionHint}",
            exception.Message);
    }

    [Fact]
    public void A_data_protection_certificate_with_a_wrong_password_names_the_setting_and_the_documentation()
    {
        using var certificates = new TestCertificates();
        var path = certificates.CreateValid("dataprotection");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, "wrong"));

        Assert.StartsWith(
            $"Data Protection certificate (DataProtection:Certificate:Path) at {path} could not be loaded (",
            exception.Message,
            StringComparison.Ordinal);
        Assert.EndsWith(DataProtectionHint, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', exception.Message);
        Assert.NotNull(exception.InnerException);
    }

    [Fact]
    public void A_data_protection_certificate_without_its_private_key_is_refused()
    {
        using var certificates = new TestCertificates();
        var path = certificates.Create(
            "public-only",
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30),
            withPrivateKey: false);

        var exception = Assert.Throws<ConfigurationErrorException>(
            () => IdentityModule.LoadDataProtectionCertificate(path, certificates.Password));

        Assert.Equal(
            $"Data Protection certificate (DataProtection:Certificate:Path) at {path} has no private key: keys encrypted with it could "
            + $"not be read after a restart — {DataProtectionHint}",
            exception.Message);
    }

    [Fact]
    public void A_data_protection_certificate_whose_dates_have_passed_still_protects_and_unprotects()
    {
        // docs/self-hosting.md says the certificate's validity dates do not end the key ring: the key encryption does not check
        // them. This pins that, through a ring written to disk by one provider and read back by a fresh one.
        using var certificates = new TestCertificates();
        var path = certificates.Create("expired", DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(-1));
        var keys = Path.Combine(certificates.Directory, "keys");

        string protectedText;
        using (var writer = Provider(path, certificates.Password, keys))
        {
            protectedText = writer.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("payload");
        }

        Assert.Contains("<encryptedSecret", File.ReadAllText(Directory.GetFiles(keys, "*.xml").Single()), StringComparison.Ordinal);
        using var reader = Provider(path, certificates.Password, keys);
        Assert.Equal("payload", reader.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Unprotect(protectedText));
    }

    /// <summary>A Data Protection provider like the host's: the file ring and the certificate loaded the way the module loads it.</summary>
    internal static ServiceProvider Provider(string? certificatePath, string? password, string keysPath)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var builder = services.AddDataProtection()
            .SetApplicationName("ErpCore")
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        if (certificatePath is not null)
        {
            builder.ProtectKeysWithCertificate(IdentityModule.LoadDataProtectionCertificate(certificatePath, password));
        }

        return services.BuildServiceProvider();
    }
}
