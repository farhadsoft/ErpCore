using System.Text.Json;
using System.Text.Json.Serialization;
using ErpCore.Modules.Identity.Contracts;

namespace ErpCore.Modules.Sales.Infrastructure;

/// <summary>
/// The seller's address as posting stores it on the document, with the phone the company had that day. A document posted before the
/// phone was stored has none, and none is printed: today's phone is not what it was issued with.
/// </summary>
internal sealed record SellerAddressSnapshot(
    string? Line1,
    string? Line2,
    string? City,
    string? PostalCode,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Phone = null)
{
    /// <summary>The JSON to store, or null when the company has neither an address nor a phone.</summary>
    public static string? Of(TenantProfile profile)
    {
        var phone = string.IsNullOrWhiteSpace(profile.Phone) ? null : profile.Phone.Trim();
        var address = profile.Address;
        return address is null && phone is null
            ? null
            : JsonSerializer.Serialize(new SellerAddressSnapshot(address?.Line1, address?.Line2, address?.City, address?.PostalCode, phone));
    }
}
