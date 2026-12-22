using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>Throwaway PFX files for the certificate tests, in one temporary folder deleted with the instance.</summary>
internal sealed class TestCertificates : IDisposable
{
    public string Directory { get; } = Path.Combine(Path.GetTempPath(), $"erpcore-identity-unit-{Guid.NewGuid():N}");

    /// <summary>The password of every PFX this instance writes; a test may pass its own, such as a canary it then looks for.</summary>
    public string Password { get; }

    public TestCertificates(string? password = null)
    {
        Password = password ?? Guid.NewGuid().ToString("N");
        System.IO.Directory.CreateDirectory(Directory);
    }

    /// <summary>A key-encipherment certificate valid between the two dates; without its private key when asked.</summary>
    public string Create(string name, DateTimeOffset notBefore, DateTimeOffset notAfter, bool withPrivateKey = true)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=erpcore-test-{name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyEncipherment, critical: true));
        using var certificate = request.CreateSelfSigned(notBefore, notAfter);
        using var exported = withPrivateKey ? null : X509CertificateLoader.LoadCertificate(certificate.RawData);
        var path = Path.Combine(Directory, $"{name}.pfx");
        File.WriteAllBytes(path, (exported ?? certificate).Export(X509ContentType.Pfx, Password));
        return path;
    }

    public string CreateValid(string name) => Create(name, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

    public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
}
