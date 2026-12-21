namespace ErpCore.SharedKernel;

/// <summary>
/// Says that a property whose name looks personal (an email, a phone number, a name, an address, a tax id) is not personal data. The
/// reason is required, because the reviewer of the next schema change reads it.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class NotPersonalDataAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
