namespace ErpCore.Infrastructure.Auditing;

/// <summary>
/// An entity that keeps company-defined values in a JSON document, where the keys are personal data only for some fields of the
/// definition. <see cref="AuditCapture"/> asks which top-level keys of a property must be blanked, so a custom field declared personal
/// never reaches the audit trail while its siblings stay readable.
/// </summary>
public interface IJsonPersonalData
{
    /// <summary>The top-level JSON keys of <paramref name="propertyName"/> whose values are personal data; empty when none are.</summary>
    IReadOnlyCollection<string> PersonalKeys(string propertyName);
}
