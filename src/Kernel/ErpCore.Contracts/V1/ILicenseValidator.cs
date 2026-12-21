namespace ErpCore.Contracts.V1;

public sealed record LicenseValidationResult(
    bool IsValid,
    string Edition,
    DateTimeOffset? ExpiresAt,
    IReadOnlySet<string> Features);

/// <summary>Offline license key validation. The core ships a "community" implementation that is always valid.</summary>
public interface ILicenseValidator
{
    LicenseValidationResult Validate(string? licenseKey);
}
