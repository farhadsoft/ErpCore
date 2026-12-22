using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ErpCore.IntegrationTests.Api;

/// <summary>
/// The signing and encryption certificates a host demands outside Development (<c>Identity:SigningCertificate</c> and
/// <c>Identity:EncryptionCertificate</c>, see docs/self-hosting.md), plus a Data Protection certificate of this instance
/// (<see cref="DataProtectionPath"/>): generated for one test and deleted afterwards.
/// </summary>
internal sealed class IdentityCertificates : IDisposable
{
    /// <summary>
    /// The one Data Protection certificate every test host uses (<see cref="ApiFactory"/> sets it). The test classes of a collection
    /// share one database and with it one key ring, so a host with a certificate of its own would write a key the next host cannot
    /// decrypt. A test that needs another certificate passes <see cref="DataProtectionPath"/> with its own key folder.
    /// </summary>
    private static readonly Lazy<string> SharedDataProtection = new(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), $"erpcore-dataprotection-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return Create(directory, "dataprotection", X509KeyUsageFlags.KeyEncipherment, SharedDataProtectionPassword);
    });

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"erpcore-identity-{Guid.NewGuid():N}");

    public IdentityCertificates()
    {
        Directory.CreateDirectory(_directory);
        SigningPath = Create(_directory, "signing", X509KeyUsageFlags.DigitalSignature, Password);
        EncryptionPath = Create(_directory, "encryption", X509KeyUsageFlags.KeyEncipherment, Password);
        DataProtectionPath = Create(_directory, "dataprotection", X509KeyUsageFlags.KeyEncipherment, Password);
    }

    public const string SharedDataProtectionPassword = "erpcore-test-dataprotection";

    public static string SharedDataProtectionPath => SharedDataProtection.Value;

    public string Password { get; } = Guid.NewGuid().ToString("N");

    public string SigningPath { get; }

    public string EncryptionPath { get; }

    /// <summary>A Data Protection certificate of this instance, different from <see cref="SharedDataProtectionPath"/>.</summary>
    public string DataProtectionPath { get; }

    /// <summary>A Data Protection certificate in this instance's folder, with a password the test chooses (a canary it then looks for).</summary>
    public string CreateDataProtection(string name, string password) =>
        Create(_directory, name, X509KeyUsageFlags.KeyEncipherment, password);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static string Create(string directory, string name, X509KeyUsageFlags usage, string password)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=erpcore-test-{name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var path = Path.Combine(directory, $"{name}.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        return path;
    }
}
