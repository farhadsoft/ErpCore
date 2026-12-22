using System.Reflection;
using ErpCore.Infrastructure.Configuration;
using ErpCore.Modules.Identity.Infrastructure;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The Data Protection certificate's password never leaves the call that loads the file (GH #703, T79-02): it is in no error the
/// loader raises, and no options object holds it, so an options dump, a diagnostics page or a support bundle cannot print it. Each
/// test uses a canary password that appears nowhere else, then looks for it.
/// </summary>
public sealed class DataProtectionPasswordTests
{
    private static string Canary() => $"PW-CANARY-{Guid.NewGuid():N}";

    [Fact]
    public void A_missing_file_does_not_print_the_password()
    {
        var canary = Canary();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pfx");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, canary));

        AssertCanaryAbsent(canary, exception);
    }

    [Fact]
    public void A_wrong_password_is_not_printed()
    {
        var canary = Canary();
        using var certificates = new TestCertificates();
        var path = certificates.CreateValid("dataprotection");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, canary));

        Assert.NotNull(exception.InnerException);
        AssertCanaryAbsent(canary, exception);
    }

    [Fact]
    public void A_file_that_is_not_a_pfx_does_not_print_the_password()
    {
        var canary = Canary();
        using var certificates = new TestCertificates();
        var path = Path.Combine(certificates.Directory, "not-a.pfx");
        File.WriteAllText(path, "this is not a PKCS#12 archive");

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, canary));

        AssertCanaryAbsent(canary, exception);
    }

    [Fact]
    public void A_certificate_without_its_private_key_does_not_print_its_correct_password()
    {
        var canary = Canary();
        using var certificates = new TestCertificates(canary);
        var path = certificates.Create(
            "public-only",
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(30),
            withPrivateKey: false);

        var exception = Assert.Throws<ConfigurationErrorException>(() => IdentityModule.LoadDataProtectionCertificate(path, canary));

        AssertCanaryAbsent(canary, exception);
    }

    [Fact]
    public void The_certificate_options_hold_no_password()
    {
        // The configuration key stays (the module reads the password straight from configuration); a property or field would put
        // the value into an object any options consumer can resolve and serialise.
        var members = typeof(DataProtectionCertificateOptions)
            .GetMembers(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(member => member is PropertyInfo or FieldInfo { IsLiteral: false })
            .Where(member => member.Name.Contains("Password", StringComparison.OrdinalIgnoreCase))
            .Select(member => member.Name);

        Assert.Empty(members);
    }

    private static void AssertCanaryAbsent(string canary, Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            Assert.DoesNotContain(canary, current.Message, StringComparison.Ordinal);
        }

        Assert.DoesNotContain(canary, exception.ToString(), StringComparison.Ordinal);
    }
}
