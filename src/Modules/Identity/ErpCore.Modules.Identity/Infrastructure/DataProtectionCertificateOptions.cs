namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The certificate that encrypts the stored Data Protection keys (GH #7). Required outside Development; the host refuses to start
/// without it, see docs/self-hosting.md#data-protection-keys.
/// </summary>
internal sealed class DataProtectionCertificateOptions
{
    public const string Section = "DataProtection:Certificate";

    public const string PathKey = Section + ":Path";

    /// <summary>
    /// The PFX password's configuration key. The module reads it straight from configuration when it loads the file; it is
    /// deliberately not a property here, so no options dump, diagnostics page or support bundle can print it (GH #703, T79-02).
    /// </summary>
    public const string PasswordKey = Section + ":Password";

    public const string Hint = "see docs/self-hosting.md#data-protection-keys";

    /// <summary>The PFX file, with its private key.</summary>
    public string? Path { get; set; }
}
