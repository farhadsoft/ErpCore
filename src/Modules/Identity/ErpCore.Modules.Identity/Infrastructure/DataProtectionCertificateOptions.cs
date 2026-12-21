namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The certificate that encrypts the stored Data Protection keys (GH #7). Required outside Development; the host refuses to start
/// without it, see docs/self-hosting.md#data-protection-keys.
/// </summary>
internal sealed class DataProtectionCertificateOptions
{
    public const string Section = "DataProtection:Certificate";

    public const string PathKey = Section + ":Path";

    public const string PasswordKey = Section + ":Password";

    public const string Hint = "see docs/self-hosting.md#data-protection-keys";

    /// <summary>The PFX file, with its private key.</summary>
    public string? Path { get; set; }

    /// <summary>The PFX password; read by the module when it loads the file, bound here only so the section is complete.</summary>
    public string? Password { get; set; }
}
