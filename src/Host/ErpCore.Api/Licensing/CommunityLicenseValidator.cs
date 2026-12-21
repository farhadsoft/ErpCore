using ErpCore.Contracts.V1;

namespace ErpCore.Api.Licensing;

/// <summary>The open-source core: every installation runs as the community edition, no key needed.</summary>
internal sealed class CommunityLicenseValidator : ILicenseValidator
{
    private static readonly LicenseValidationResult Community =
        new(IsValid: true, Edition: "community", ExpiresAt: null, Features: new HashSet<string>());

    public LicenseValidationResult Validate(string? licenseKey) => Community;
}
